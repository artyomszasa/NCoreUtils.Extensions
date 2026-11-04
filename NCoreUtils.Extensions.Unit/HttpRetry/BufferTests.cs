using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NCoreUtils.HttpRetry.Internal;
using Xunit;
using RetryBuffer = NCoreUtils.HttpRetry.Internal.Buffer;

namespace NCoreUtils.Extensions.Unit.HttpRetry;

[Collection(HttpRetryCollection.Name)]
public class BufferTests(HttpRetryTempPathFixture fixture)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1000)]
    [InlineData(HttpRetryTestUtils.MaxInMemorySize)]
    public async Task InMemoryRoundtrip(int size)
    {
        var data = HttpRetryTestUtils.RandomBytes(size);
        using var buffer = await HttpRetryTestUtils.CreateBufferAsync(data);
        Assert.Null(HttpRetryTestUtils.GetFilePath(buffer));
        Assert.Equal(size, buffer.Stored);
        Assert.Equal(data, await HttpRetryTestUtils.ReadAllAsync(buffer));
        await using var stream = buffer.CreateReadableStream();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        Assert.Equal(data, ms.ToArray());
    }

    /// <summary>
    /// #1: switching to the file backend must only transfer the valid part of the inline buffer.
    /// </summary>
    [Theory]
    [InlineData(HttpRetryTestUtils.MaxInMemorySize + 1)]
    [InlineData(100_000)]
    [InlineData(1_000_000)]
    public async Task FileBackedRoundtrip(int size)
    {
        var data = HttpRetryTestUtils.RandomBytes(size);
        using var buffer = await HttpRetryTestUtils.CreateBufferAsync(data);
        var path = HttpRetryTestUtils.GetFilePath(buffer);
        Assert.NotNull(path);
        Assert.Equal(size, buffer.Stored);
        Assert.Equal(size, new FileInfo(path!).Length);
        Assert.Equal(data, await HttpRetryTestUtils.ReadAllAsync(buffer));
    }

    /// <summary>
    /// #1: data spilled after multiple in-memory writes must be preserved.
    /// </summary>
    [Fact]
    public async Task SpillAfterMultipleWrites()
    {
        var data = HttpRetryTestUtils.RandomBytes(200_000);
        using var buffer = new RetryBuffer(HttpRetryTestUtils.MaxInMemorySize);
        await using (var stream = new CopyToBufferStream(buffer))
        {
            for (var offset = 0; offset < data.Length; offset += 7000)
            {
                await stream.WriteAsync(data.AsMemory(offset, Math.Min(7000, data.Length - offset)));
            }
        }
        Assert.Equal(data.Length, buffer.Stored);
        Assert.Equal(data, await HttpRetryTestUtils.ReadAllAsync(buffer));
    }

    /// <summary>
    /// #13: internal stream supports both synchronous and asynchronous writes.
    /// </summary>
    [Fact]
    public async Task MixedSyncAndAsyncWrites()
    {
        var data = HttpRetryTestUtils.RandomBytes(200_000);
        using var buffer = new RetryBuffer(HttpRetryTestUtils.MaxInMemorySize);
        using (var stream = new CopyToBufferStream(buffer))
        {
            stream.Write(data, 0, 30_000);                     // in-memory, byte[] overload
            stream.Write(data.AsSpan(30_000, 70_000));         // spills to file, span overload
            await stream.WriteAsync(data.AsMemory(100_000));   // async
            Assert.Equal(data.Length, stream.Position);
        }
        Assert.NotNull(HttpRetryTestUtils.GetFilePath(buffer));
        Assert.Equal(data, await HttpRetryTestUtils.ReadAllAsync(buffer));
    }

    [Fact]
    public async Task PublicPushAsync()
    {
        var data = HttpRetryTestUtils.RandomBytes(100_000);
        using var buffer = new RetryBuffer(HttpRetryTestUtils.MaxInMemorySize);
        await Task.WhenAll(
            buffer.PushAsync(data.AsMemory(0, 50_000), CancellationToken.None).AsTask(),
            buffer.PushAsync(data.AsMemory(50_000), CancellationToken.None).AsTask());
        buffer.Complete();
        Assert.Equal(data.Length, buffer.Stored);
        var result = await HttpRetryTestUtils.ReadAllAsync(buffer);
        // NOTE: concurrent pushes are serialized but their order is not defined
        Assert.True(result.SequenceEqual(data)
            || result.SequenceEqual(data.AsSpan(50_000).ToArray().Concat(data.AsSpan(0, 50_000).ToArray())));
    }

    [Fact]
    public async Task ReadingIncompleteFileBufferFails()
    {
        using var buffer = new RetryBuffer(HttpRetryTestUtils.MaxInMemorySize);
        await buffer.PushAsync(HttpRetryTestUtils.RandomBytes(100_000), CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => HttpRetryTestUtils.ReadAllAsync(buffer));
    }

    [Fact]
    public async Task EmptyBuffer()
    {
        using var buffer = await HttpRetryTestUtils.CreateBufferAsync([]);
        Assert.Equal(0, buffer.Stored);
        Assert.Empty(await HttpRetryTestUtils.ReadAllAsync(buffer));
        await using var stream = buffer.CreateReadableStream();
        Assert.Equal(-1, stream.ReadByte());
        Assert.False(stream.CanWrite);
    }

    /// <summary>
    /// EnsureBuffer off-by-one: exact fit must not reallocate the inline buffer.
    /// </summary>
    [Fact]
    public async Task ExactFitDoesNotReallocate()
    {
        using var buffer = new RetryBuffer(128 * 1024);
        await buffer.PushAsync(new byte[32 * 1024], CancellationToken.None);
        var before = HttpRetryTestUtils.GetPrivateField<byte[]>(buffer, "_inlineBuffer");
        await buffer.PushAsync(new byte[32 * 1024], CancellationToken.None);
        var after = HttpRetryTestUtils.GetPrivateField<byte[]>(buffer, "_inlineBuffer");
        Assert.NotNull(before);
        Assert.Same(before, after);
        Assert.Equal(64 * 1024, buffer.Stored);
    }

    /// <summary>
    /// #9: temporary files are created within NCOREUTILS_TEMP_PATH when set.
    /// </summary>
    [Fact]
    public async Task FileCreatedInConfiguredTempPath()
    {
        using var buffer = await HttpRetryTestUtils.CreateBufferAsync(HttpRetryTestUtils.RandomBytes(100_000));
        var path = HttpRetryTestUtils.GetFilePath(buffer);
        Assert.Equal(fixture.TempPath, Path.GetDirectoryName(path));
    }

    /// <summary>
    /// #9: system temp path is used when NCOREUTILS_TEMP_PATH is not set (or empty).
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task FileCreatedInSystemTempPathWhenNotConfigured(string? value)
    {
        Environment.SetEnvironmentVariable(HttpRetryTempPathFixture.EnvironmentVariable, value);
        try
        {
            using var buffer = await HttpRetryTestUtils.CreateBufferAsync(HttpRetryTestUtils.RandomBytes(100_000));
            var path = HttpRetryTestUtils.GetFilePath(buffer);
            Assert.Equal(
                Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(path)!));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HttpRetryTempPathFixture.EnvironmentVariable, fixture.TempPath);
        }
    }

    [Fact]
    public async Task DisposeDeletesFile()
    {
        var buffer = await HttpRetryTestUtils.CreateBufferAsync(HttpRetryTestUtils.RandomBytes(100_000));
        var path = HttpRetryTestUtils.GetFilePath(buffer)!;
        Assert.True(File.Exists(path));
        buffer.Dispose();
        Assert.False(File.Exists(path));
        // NOTE: dispose is idempotent
        buffer.Dispose();
    }

    /// <summary>
    /// #7: readable stream holds a reference, the file outlives the owner until the stream is disposed.
    /// </summary>
    [Fact]
    public async Task ReadableStreamOutlivesOwner()
    {
        var data = HttpRetryTestUtils.RandomBytes(200_000);
        var buffer = await HttpRetryTestUtils.CreateBufferAsync(data);
        var path = HttpRetryTestUtils.GetFilePath(buffer)!;
        var stream = buffer.CreateReadableStream();
        buffer.Dispose();
        buffer.Dispose();
        Assert.True(File.Exists(path));
        using (var ms = new MemoryStream())
        {
            await stream.CopyToAsync(ms);
            Assert.Equal(data, ms.ToArray());
        }
        await stream.DisposeAsync();
        Assert.False(File.Exists(path));
        // NOTE: repeated dispose must not release the reference twice
        stream.Dispose();
    }

    /// <summary>
    /// #7: repeated disposal of one reader must not release the reference held by another one.
    /// </summary>
    [Fact]
    public async Task ReaderReleasesReferenceOnce()
    {
        var buffer = await HttpRetryTestUtils.CreateBufferAsync(HttpRetryTestUtils.RandomBytes(100_000));
        var path = HttpRetryTestUtils.GetFilePath(buffer)!;
        var first = buffer.CreateReadableStream();
        var second = buffer.CreateReadableStream();
        buffer.Dispose();
        first.Dispose();
        first.Dispose();
        await first.DisposeAsync();
        Assert.True(File.Exists(path));
        second.Dispose();
        Assert.False(File.Exists(path));
    }

    /// <summary>
    /// #7: in-flight copy (e.g. HTTP/2 request body still being sent) keeps the file alive.
    /// </summary>
    [Fact]
    public async Task CopyInProgressOutlivesOwner()
    {
        var data = HttpRetryTestUtils.RandomBytes(200_000);
        var buffer = await HttpRetryTestUtils.CreateBufferAsync(data);
        var path = HttpRetryTestUtils.GetFilePath(buffer)!;
        var target = new GatedStream();
        var copy = buffer.CopyToAsync(target, CancellationToken.None).AsTask();
        await target.Started.Task;
        buffer.Dispose();
        Assert.True(File.Exists(path));
        target.Gate.SetResult();
        await copy;
        Assert.Equal(data, target.Inner.ToArray());
        Assert.False(File.Exists(path));
    }

    /// <summary>
    /// #7: once all references are released the buffer cannot be resurrected.
    /// </summary>
    [Theory]
    [InlineData(1000)]
    [InlineData(100_000)]
    public async Task ReadingAfterReleaseFails(int size)
    {
        var buffer = await HttpRetryTestUtils.CreateBufferAsync(HttpRetryTestUtils.RandomBytes(size));
        buffer.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => HttpRetryTestUtils.ReadAllAsync(buffer));
        Assert.Throws<ObjectDisposedException>(() => buffer.CreateReadableStream());
    }

    /// <summary>
    /// #14: synchronization primitive is disposed on final release and cannot be re-created.
    /// </summary>
    [Fact]
    public async Task GuardDisposedOnRelease()
    {
        var buffer = new RetryBuffer(HttpRetryTestUtils.MaxInMemorySize);
        await buffer.PushAsync(new byte[10], CancellationToken.None);
        Assert.NotNull(HttpRetryTestUtils.GetPrivateField<SemaphoreSlim>(buffer, "_guard"));
        buffer.Dispose();
        Assert.Null(HttpRetryTestUtils.GetPrivateField<SemaphoreSlim>(buffer, "_guard"));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => buffer.PushAsync(new byte[10], CancellationToken.None).AsTask());
        Assert.Null(HttpRetryTestUtils.GetPrivateField<SemaphoreSlim>(buffer, "_guard"));
    }

    private sealed class GatedStream : Stream
    {
        public MemoryStream Inner { get; } = new();
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Gate.Task;
            Inner.Write(buffer.Span);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => Inner.Length;
        public override long Position { get => Inner.Length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

[Collection(HttpRetryCollection.Name)]
public class ReleasingReadStreamTests
{
    private static async Task<(RetryBuffer Buffer, Stream Stream, byte[] Data)> CreateAsync(int size)
    {
        var data = HttpRetryTestUtils.RandomBytes(size);
        var buffer = await HttpRetryTestUtils.CreateBufferAsync(data);
        return (buffer, buffer.CreateReadableStream(), data);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(100_000)]
    public async Task Properties(int size)
    {
        var (buffer, stream, _) = await CreateAsync(size);
        using (buffer)
        using (stream)
        {
            Assert.IsType<ReleasingReadStream>(stream);
            Assert.True(stream.CanRead);
            Assert.True(stream.CanSeek);
            Assert.False(stream.CanWrite);
            Assert.Equal(size, stream.Length);
            Assert.Throws<NotSupportedException>(() => stream.Write(new byte[1], 0, 1));
            Assert.Throws<NotSupportedException>(() => stream.SetLength(1));
        }
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(100_000)]
    public async Task ReadOverloads(int size)
    {
        var (buffer, stream, data) = await CreateAsync(size);
        using (buffer)
        using (stream)
        {
            var result = new byte[size];
            var chunk = size / 10;
            var offset = 0;
            offset += stream.Read(result, offset, chunk);
            offset += stream.Read(result.AsSpan(offset, chunk));
            offset += await stream.ReadAsync(result, offset, chunk, CancellationToken.None);
            offset += await stream.ReadAsync(result.AsMemory(offset, chunk));
            offset += await Task.Factory.FromAsync(stream.BeginRead, stream.EndRead, result, offset, chunk, null);
            result[offset] = (byte)stream.ReadByte();
            offset += 1;
            stream.ReadExactly(result, offset, size - offset);
            Assert.Equal(data, result);
            Assert.Equal(-1, stream.ReadByte());
        }
    }

    [Fact]
    public async Task SeekAndPosition()
    {
        var (buffer, stream, data) = await CreateAsync(100_000);
        using (buffer)
        using (stream)
        {
            stream.Position = 10;
            Assert.Equal(data[10], stream.ReadByte());
            Assert.Equal(50_000, stream.Seek(50_000, SeekOrigin.Begin));
            Assert.Equal(data[50_000], stream.ReadByte());
            Assert.Equal(50_001, stream.Position);
        }
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(100_000)]
    public async Task CopyOverloads(int size)
    {
        var (buffer, stream, data) = await CreateAsync(size);
        using (buffer)
        {
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                Assert.Equal(data, ms.ToArray());
            }
            stream.Position = 0;
            using (var ms = new MemoryStream())
            {
                await stream.CopyToAsync(ms);
                Assert.Equal(data, ms.ToArray());
            }
            stream.Dispose();
        }
    }
}
