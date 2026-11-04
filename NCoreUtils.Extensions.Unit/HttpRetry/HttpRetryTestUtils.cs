using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NCoreUtils.HttpRetry.Internal;
using Xunit;

namespace NCoreUtils.Extensions.Unit.HttpRetry;

/// <summary>
/// Redirects temporary buffer files into a dedicated directory (via NCOREUTILS_TEMP_PATH) so that tests can verify
/// that no temporary files are leaked.
/// </summary>
public sealed class HttpRetryTempPathFixture : IDisposable
{
    public const string EnvironmentVariable = "NCOREUTILS_TEMP_PATH";

    private readonly string? _previous;

    public string TempPath { get; }

    public HttpRetryTempPathFixture()
    {
        TempPath = Directory.CreateTempSubdirectory("ncoreutils-httpretry-tests-").FullName;
        _previous = Environment.GetEnvironmentVariable(EnvironmentVariable);
        Environment.SetEnvironmentVariable(EnvironmentVariable, TempPath);
    }

    public string[] GetFiles() => Directory.GetFiles(TempPath);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariable, _previous);
        try { Directory.Delete(TempPath, recursive: true); }
        catch { /* noop */ }
    }
}

/// <summary>
/// All HttpRetry tests share the process-wide environment variable and the temp directory, thus they are executed
/// sequentially within this collection.
/// </summary>
[CollectionDefinition(Name)]
public sealed class HttpRetryCollection : ICollectionFixture<HttpRetryTempPathFixture>
{
    public const string Name = "HttpRetry";
}

internal static class HttpRetryTestUtils
{
    public const int MaxInMemorySize = 48 * 1024;

    public static byte[] RandomBytes(int size, int seed = 1)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    public static async Task<NCoreUtils.HttpRetry.Internal.Buffer> CreateBufferAsync(byte[] data, int maxInMemorySize = MaxInMemorySize)
    {
        var buffer = new NCoreUtils.HttpRetry.Internal.Buffer(maxInMemorySize);
        await using (var stream = new CopyToBufferStream(buffer))
        {
            await stream.WriteAsync(data);
        }
        return buffer;
    }

    public static async Task<byte[]> ReadAllAsync(NCoreUtils.HttpRetry.Internal.Buffer buffer)
    {
        using var ms = new MemoryStream();
        await buffer.CopyToAsync(ms, CancellationToken.None);
        return ms.ToArray();
    }

    /// <summary>
    /// Returns path of the temporary file backing the buffer or <c>null</c> if the buffer is in-memory.
    /// </summary>
    public static string? GetFilePath(NCoreUtils.HttpRetry.Internal.Buffer buffer)
    {
        var file = typeof(NCoreUtils.HttpRetry.Internal.Buffer)
            .GetField("_file", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(buffer);
        return file?.GetType().GetProperty("Path")!.GetValue(file) as string;
    }

    public static T? GetPrivateField<T>(object instance, string name)
        => (T?)instance.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(instance);
}

internal sealed class TrackedResponse(HttpStatusCode statusCode) : HttpResponseMessage(statusCode)
{
    public bool IsDisposed { get; private set; }

    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        base.Dispose(disposing);
    }
}

/// <summary>
/// Terminal handler that records every attempt (including the request body) and delegates the response to a
/// callback receiving the 1-based attempt number.
/// </summary>
internal sealed class FakeHandler(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    public static FakeHandler FromStatuses(params HttpStatusCode[] statuses)
        => new((n, _, _) => Task.FromResult<HttpResponseMessage>(
            new TrackedResponse(n <= statuses.Length ? statuses[n - 1] : HttpStatusCode.OK)));

    public static FakeHandler FromFunc(Func<int, HttpResponseMessage> respond)
        => new((n, _, _) => Task.FromResult(respond(n)));

    private int _attempts;

    public int Attempts => _attempts;

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public ConcurrentQueue<byte[]> Bodies { get; } = new();

    public ConcurrentQueue<HttpResponseMessage> Responses { get; } = new();

    public List<TimeSpan> Timestamps { get; } = [];

    private readonly DateTime _start = DateTime.UtcNow;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var attempt = Interlocked.Increment(ref _attempts);
        lock (Timestamps)
        {
            Timestamps.Add(DateTime.UtcNow - _start);
        }
        Requests.Enqueue(request);
        if (request.Content is not null)
        {
            using var ms = new MemoryStream();
            // NOTE: CopyToAsync serializes the content on every call (as the transport does).
            await request.Content.CopyToAsync(ms, cancellationToken);
            Bodies.Enqueue(ms.ToArray());
        }
        var response = await respond(attempt, request, cancellationToken);
        response.RequestMessage ??= request;
        Responses.Enqueue(response);
        return response;
    }

    public static async Task<HttpResponseMessage> HangAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("unreachable");
    }
}

internal sealed class NonSeekableStream(Stream inner) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>
/// Content that writes the specified prefix and then fails (or waits for cancellation).
/// </summary>
internal sealed class FailingContent(byte[] prefix, Exception? failure) : HttpContent
{
    public TaskCompletionSource PrefixWritten { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        => SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(prefix, cancellationToken);
        PrefixWritten.TrySetResult();
        if (failure is not null)
        {
            throw failure;
        }
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = default;
        return false;
    }
}

internal sealed class DisposableContext : IDisposable
{
    public bool IsDisposed { get; private set; }

    public void Dispose() => IsDisposed = true;
}

internal sealed class AsyncDisposableContext : IAsyncDisposable
{
    public bool IsDisposed { get; private set; }

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return default;
    }
}

/// <summary>
/// Retry handler with delegate based policy, records exceptions passed to the exception based policy.
/// </summary>
internal sealed class TestRetryHandler<TContext>(
    Func<HttpRequestMessage, TContext> initialize,
    Func<TContext, HttpResponseMessage, RetryDecision> onResponse,
    Func<TContext, Exception, RetryDecision> onException)
    : RetryDelegatingHandler<TContext>
    where TContext : class
{
    public ConcurrentQueue<Exception> Exceptions { get; } = new();

    protected override ValueTask<TContext> InitializeContextAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => new(initialize(request));

    protected override ValueTask<RetryDecision> ShouldRetryAsync(TContext context, HttpResponseMessage response, CancellationToken cancellationToken)
        => new(onResponse(context, response));

    protected override ValueTask<RetryDecision> ShouldRetryAsync(TContext context, Exception exn, CancellationToken cancellationToken)
    {
        Exceptions.Enqueue(exn);
        return new(onException(context, exn));
    }
}
