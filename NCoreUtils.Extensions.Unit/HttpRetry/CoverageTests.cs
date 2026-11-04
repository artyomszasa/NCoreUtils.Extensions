using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NCoreUtils.HttpRetry;
using NCoreUtils.HttpRetry.Internal;
using Xunit;
using RetryBuffer = NCoreUtils.HttpRetry.Internal.Buffer;

namespace NCoreUtils.Extensions.Unit.HttpRetry;

/// <summary>
/// Edge cases of the public/internal API surface not exercised by the main scenarios.
/// </summary>
[Collection(HttpRetryCollection.Name)]
public class CoverageTests
{
    #region Buffer

    [Fact]
    public async Task PushAfterCompleteFails()
    {
        using var buffer = new RetryBuffer(HttpRetryTestUtils.MaxInMemorySize);
        await buffer.PushAsync(HttpRetryTestUtils.RandomBytes(100_000), CancellationToken.None);
        buffer.Complete();
        var exn = await Assert.ThrowsAsync<InvalidOperationException>(
            () => buffer.PushAsync(new byte[10], CancellationToken.None).AsTask());
        Assert.Equal("Buffer has already been completed.", exn.Message);
    }

    [Fact]
    public async Task InlineBufferGrowsWithLargerInMemoryLimit()
    {
        var data = HttpRetryTestUtils.RandomBytes(200_000);
        using var buffer = new RetryBuffer(256 * 1024);
        await buffer.PushAsync(data.AsMemory(0, 100_000), CancellationToken.None);
        await buffer.PushAsync(data.AsMemory(100_000), CancellationToken.None);
        buffer.Complete();
        Assert.Null(HttpRetryTestUtils.GetFilePath(buffer));
        // NOTE: inline buffer grows in ChunkSize steps
        Assert.Equal(4 * RetryBuffer.ChunkSize, HttpRetryTestUtils.GetPrivateField<byte[]>(buffer, "_inlineBuffer")!.Length);
        Assert.Equal(data, await HttpRetryTestUtils.ReadAllAsync(buffer));
    }

    [Fact]
    public async Task NeverWrittenBufferIsEmpty()
    {
        using var buffer = new RetryBuffer(HttpRetryTestUtils.MaxInMemorySize);
        buffer.Complete();
        Assert.Empty(await HttpRetryTestUtils.ReadAllAsync(buffer));
        await using var stream = buffer.CreateReadableStream();
        Assert.Equal(0, stream.Length);
        Assert.Equal(-1, stream.ReadByte());
    }

    #endregion

    #region CopyToBufferStream

    [Fact]
    public async Task CopyToBufferStreamMembers()
    {
        var data = HttpRetryTestUtils.RandomBytes(100_000);
        using var buffer = new RetryBuffer(HttpRetryTestUtils.MaxInMemorySize);
        var stream = new CopyToBufferStream(buffer);
        Assert.False(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.True(stream.CanWrite);
        Assert.Same(buffer, stream.Buffer);
        await stream.WriteAsync(data, 0, data.Length, CancellationToken.None);
        stream.Flush();
        Assert.Equal(data.Length, stream.Length);
        Assert.Equal(data.Length, stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Read(new byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        // NOTE: explicit completion allows reading before the stream is disposed
        stream.Complete();
        Assert.Equal(data, await HttpRetryTestUtils.ReadAllAsync(buffer));
        // NOTE: completion on dispose is idempotent
        await stream.DisposeAsync();
    }

    #endregion

    #region ReleasingReadStream

    [Theory]
    [InlineData(1000)]
    [InlineData(100_000)]
    public async Task ReleasingReadStreamTimeoutMembers(int size)
    {
        using var buffer = await HttpRetryTestUtils.CreateBufferAsync(HttpRetryTestUtils.RandomBytes(size));
        using var stream = buffer.CreateReadableStream();
        stream.Flush();
        // NOTE: both memory and file streams do not support timeouts, the behavior of the inner stream is exposed
        Assert.False(stream.CanTimeout);
        Assert.Throws<InvalidOperationException>(() => stream.ReadTimeout);
        Assert.Throws<InvalidOperationException>(() => stream.ReadTimeout = 1000);
    }

    #endregion

    #region BufferedHttpContent

    [Theory]
    [InlineData(1000)]
    [InlineData(100_000)]
    public async Task BufferedHttpContentReadAsStream(int size)
    {
        var data = HttpRetryTestUtils.RandomBytes(size);
        var buffer = await HttpRetryTestUtils.CreateBufferAsync(data);
        using var content = new BufferedHttpContent(buffer);
        Assert.Equal(size, content.Headers.ContentLength);
        var stream = await content.ReadAsStreamAsync(CancellationToken.None);
        // NOTE: content read stream holds a buffer reference
        buffer.Dispose();
        using (var ms = new MemoryStream())
        {
            await stream.CopyToAsync(ms);
            Assert.Equal(data, ms.ToArray());
        }
        await stream.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => HttpRetryTestUtils.ReadAllAsync(buffer));
    }

    /// <summary>
    /// The token-less overload is abstract (thus must be implemented) but is not called by HttpContent on .NET 5+.
    /// </summary>
    [Fact]
    public async Task BufferedHttpContentTokenlessSerialize()
    {
        var data = HttpRetryTestUtils.RandomBytes(1000);
        using var buffer = await HttpRetryTestUtils.CreateBufferAsync(data);
        using var content = new BufferedHttpContent(buffer);
        using var ms = new MemoryStream();
        var method = typeof(BufferedHttpContent).GetMethod(
            "SerializeToStreamAsync",
            BindingFlags.NonPublic | BindingFlags.Instance,
            [typeof(Stream), typeof(TransportContext)])!;
        await (Task)method.Invoke(content, [ms, null])!;
        Assert.Equal(data, ms.ToArray());
    }

    #endregion

    #region factories, exceptions, decisions

    [Fact]
    public void CloningFactoryRequiresContent()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://example.invalid/");
        var exn = Assert.Throws<ArgumentException>(() => new CloningRequestMessageFactory(request));
        Assert.Equal("source", exn.ParamName);
    }

    [Fact]
    public void BufferingFailureExceptionMessageOnly()
    {
        var exn = new BufferingFailureException("message");
        Assert.Equal("message", exn.Message);
        Assert.Null(exn.InnerException);
    }

    [Fact]
    public void RetryDecisionObjectEquality()
    {
        var decision = new RetryDecision(true, TimeSpan.FromSeconds(1));
        Assert.True(decision.Equals((object)new RetryDecision(true, TimeSpan.FromSeconds(1))));
        Assert.False(decision.Equals((object)new RetryDecision(true, TimeSpan.FromSeconds(2))));
        Assert.False(decision.Equals("not a decision"));
        Assert.False(decision.Equals(null));
    }

    #endregion
}
