using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using NCoreUtils.HttpRetry;
using Xunit;

namespace NCoreUtils.Extensions.Unit.HttpRetry;

[Collection(HttpRetryCollection.Name)]
public class RequestMessageFactoryTests(HttpRetryTempPathFixture fixture)
{
    private const string Uri = "http://example.invalid/path";

    private sealed class DerivedStringContent() : StringContent("derived") { }

    public static IEnumerable<object?[]> FactorySelectionData() =>
    [
        // NOTE: content-less requests
        [null, typeof(ReusableContentRequestMessageFactory)],
        // #15: in-memory content types are reused
        [new ByteArrayContent([1, 2, 3]), typeof(ReusableContentRequestMessageFactory)],
        [new StringContent("text"), typeof(ReusableContentRequestMessageFactory)],
        [new FormUrlEncodedContent([new("a", "b")]), typeof(ReusableContentRequestMessageFactory)],
        [new ReadOnlyMemoryContent(new byte[] { 1, 2, 3 }), typeof(ReusableContentRequestMessageFactory)],
        // NOTE: derived types may override serialization
        [new DerivedStringContent(), typeof(CloningRequestMessageFactory)],
        [new StreamContent(new MemoryStream([1, 2, 3])), typeof(CloningRequestMessageFactory)],
        // #8: zero-length content of non-reusable type must be buffered
        [new StreamContent(new NonSeekableStream(new MemoryStream())), typeof(CloningRequestMessageFactory)],
    ];

    [Theory]
    [MemberData(nameof(FactorySelectionData))]
    public void FactorySelection(HttpContent? content, Type expectedFactoryType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Uri) { Content = content };
        using var factory = HttpRequestMessageFactory.CreateRequestMessageFactory(request);
        Assert.IsType(expectedFactoryType, factory);
    }

    private static HttpRequestMessage CreateSource(HttpContent? content)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Uri)
        {
            Content = content,
            Version = new Version(2, 0),
            VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
        request.Headers.Add("X-Test", ["a", "b"]);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        request.Options.Set(new HttpRequestOptionsKey<string>("key"), "value");
        return request;
    }

    private static void AssertClonedMessage(HttpRequestMessage source, HttpRequestMessage clone)
    {
        Assert.NotSame(source, clone);
        Assert.Equal(source.Method, clone.Method);
        Assert.Equal(source.RequestUri, clone.RequestUri);
        Assert.Equal(source.Version, clone.Version);
        Assert.Equal(source.VersionPolicy, clone.VersionPolicy);
        Assert.Equal(["a", "b"], clone.Headers.GetValues("X-Test"));
        Assert.Equal("Bearer token", clone.Headers.Authorization?.ToString());
        Assert.True(clone.Options.TryGetValue(new HttpRequestOptionsKey<string>("key"), out var value));
        Assert.Equal("value", value);
    }

    [Fact]
    public async Task ReusableClonesShareContent()
    {
        using var source = CreateSource(new StringContent("body"));
        using var factory = HttpRequestMessageFactory.CreateRequestMessageFactory(source);
        var first = await factory.CreateHttpRequestMessageAsync(CancellationToken.None);
        var second = await factory.CreateHttpRequestMessageAsync(CancellationToken.None);
        AssertClonedMessage(source, first);
        AssertClonedMessage(source, second);
        Assert.NotSame(first, second);
        Assert.Same(source.Content, first.Content);
        Assert.Same(source.Content, second.Content);
    }

    [Fact]
    public async Task ReusableFactoryHonorsCancellation()
    {
        using var source = CreateSource(null);
        using var factory = HttpRequestMessageFactory.CreateRequestMessageFactory(source);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => factory.CreateHttpRequestMessageAsync(new CancellationToken(true)).AsTask());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(200_000)]
    public async Task CloningReproducesBodyOnEveryClone(int size)
    {
        var data = HttpRetryTestUtils.RandomBytes(size);
        var content = new StreamContent(new NonSeekableStream(new MemoryStream(data)));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var source = CreateSource(content);
        using (var factory = HttpRequestMessageFactory.CreateRequestMessageFactory(source))
        {
            Assert.IsType<CloningRequestMessageFactory>(factory);
            for (var i = 0; i < 3; ++i)
            {
                var clone = await factory.CreateHttpRequestMessageAsync(CancellationToken.None);
                AssertClonedMessage(source, clone);
                Assert.IsType<BufferedHttpContent>(clone.Content);
                Assert.Equal("application/octet-stream", clone.Content!.Headers.ContentType?.MediaType);
                Assert.Equal(size, clone.Content.Headers.ContentLength);
                Assert.Equal(data, await clone.Content.ReadAsByteArrayAsync());
            }
        }
        Assert.Empty(fixture.GetFiles());
    }

    /// <summary>
    /// #5: factory must not dispose the caller owned source request.
    /// </summary>
    [Fact]
    public async Task FactoriesDoNotDisposeSource()
    {
        using var reusableSource = CreateSource(new StringContent("body"));
        HttpRequestMessageFactory.CreateRequestMessageFactory(reusableSource).Dispose();
        Assert.Equal("body", await reusableSource.Content!.ReadAsStringAsync());

        using var cloningSource = CreateSource(new StreamContent(new MemoryStream([1, 2, 3])));
        using (var factory = HttpRequestMessageFactory.CreateRequestMessageFactory(cloningSource))
        {
            await factory.CreateHttpRequestMessageAsync(CancellationToken.None);
        }
        // NOTE: seekable stream content can be read again once the factory has been disposed
        Assert.Equal([1, 2, 3], await cloningSource.Content!.ReadAsByteArrayAsync());
    }

    /// <summary>
    /// #4, A, B: buffering failures are wrapped and the partially written temporary file is deleted.
    /// </summary>
    [Fact]
    public async Task BufferingFailureIsWrappedAndCleanedUp()
    {
        var failure = new IOException("source failed");
        using var source = new HttpRequestMessage(HttpMethod.Post, Uri)
        {
            Content = new FailingContent(HttpRetryTestUtils.RandomBytes(100_000), failure)
        };
        using var factory = HttpRequestMessageFactory.CreateRequestMessageFactory(source);
        var exn = await Assert.ThrowsAsync<BufferingFailureException>(
            () => factory.CreateHttpRequestMessageAsync(CancellationToken.None).AsTask());
        // NOTE: HttpContent.CopyToAsync wraps IO failures into HttpRequestException (which would be considered a
        // transport failure by the retry policy if not wrapped into BufferingFailureException).
        var copyFailure = Assert.IsType<HttpRequestException>(exn.InnerException);
        Assert.Same(failure, copyFailure.InnerException);
        Assert.Equal("Failed to buffer the request.", exn.Message);
        Assert.Empty(fixture.GetFiles());
    }

    /// <summary>
    /// A, D: cancellation during buffering is not wrapped and the partially written temporary file is deleted.
    /// </summary>
    [Fact]
    public async Task BufferingCancellationIsNotWrappedAndCleanedUp()
    {
        var content = new FailingContent(HttpRetryTestUtils.RandomBytes(100_000), failure: null);
        using var source = new HttpRequestMessage(HttpMethod.Post, Uri) { Content = content };
        using var factory = HttpRequestMessageFactory.CreateRequestMessageFactory(source);
        using var cancellation = new CancellationTokenSource();
        var pending = factory.CreateHttpRequestMessageAsync(cancellation.Token).AsTask();
        await content.PrefixWritten.Task;
        Assert.NotEmpty(fixture.GetFiles());
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Empty(fixture.GetFiles());
    }
}
