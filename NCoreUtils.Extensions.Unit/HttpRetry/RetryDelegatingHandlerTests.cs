using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using NCoreUtils.HttpRetry;
using Xunit;

namespace NCoreUtils.Extensions.Unit.HttpRetry;

[Collection(HttpRetryCollection.Name)]
public class RetryDelegatingHandlerTests(HttpRetryTempPathFixture fixture)
{
    private const string Uri = "http://example.invalid/start";

    private static HttpClient CreateClient(RetryDelegatingHandler<DefaultRetryDelegatingHandler.Context>? handler, FakeHandler inner)
        => CreateClient((DelegatingHandler?)handler, inner);

    private static HttpClient CreateClient(DelegatingHandler? handler, FakeHandler inner)
    {
        handler ??= new DefaultRetryDelegatingHandler { RetryDelay = TimeSpan.Zero };
        handler.InnerHandler = inner;
        return new HttpClient(handler);
    }

    private static TestRetryHandler<object> CreateTestHandler(
        Func<HttpResponseMessage, RetryDecision> onResponse,
        Func<Exception, RetryDecision>? onException = default)
        => new(_ => new object(), (_, r) => onResponse(r), (_, e) => (onException ?? (_ => false))(e));

    #region basic usage

    [Fact]
    public async Task SuccessWithoutRetry()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.OK);
        using var client = CreateClient(null, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, inner.Attempts);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task RetriesTransientStatusCodes(HttpStatusCode statusCode)
    {
        var inner = FakeHandler.FromStatuses(statusCode, statusCode);
        using var client = CreateClient(null, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Attempts);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task DoesNotRetryOtherStatusCodes(HttpStatusCode statusCode)
    {
        var inner = FakeHandler.FromStatuses(statusCode);
        using var client = CreateClient(null, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(statusCode, response.StatusCode);
        Assert.Equal(1, inner.Attempts);
    }

    [Fact]
    public async Task LimitsNumberOfAttempts()
    {
        var inner = FakeHandler.FromFunc(_ => new TrackedResponse(HttpStatusCode.ServiceUnavailable));
        using var client = CreateClient(null, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(5, inner.Attempts);
    }

    /// <summary>
    /// NOTE: with the current implementation MaxRetries limits the total number of attempts (including the first one).
    /// </summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    public async Task CustomMaxRetries(int maxRetries, int expectedAttempts)
    {
        var inner = FakeHandler.FromFunc(_ => new TrackedResponse(HttpStatusCode.ServiceUnavailable));
        using var client = CreateClient(new DefaultRetryDelegatingHandler { MaxRetries = maxRetries, RetryDelay = TimeSpan.Zero }, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(expectedAttempts, inner.Attempts);
    }

    [Fact]
    public async Task RetriesHttpRequestException()
    {
        var inner = FakeHandler.FromFunc(n => n < 3 ? throw new HttpRequestException("failure") : new TrackedResponse(HttpStatusCode.OK));
        using var client = CreateClient(null, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Attempts);
    }

    [Fact]
    public async Task RethrowsOriginalExceptionWhenAttemptsExhausted()
    {
        var inner = FakeHandler.FromFunc(n => throw new HttpRequestException($"failure {n}"));
        using var client = CreateClient(null, inner);
        var exn = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(Uri));
        Assert.Equal("failure 5", exn.Message);
        Assert.Equal(5, inner.Attempts);
    }

    [Fact]
    public async Task DoesNotRetryOtherExceptions()
    {
        var inner = FakeHandler.FromFunc(_ => throw new InvalidOperationException("failure"));
        using var client = CreateClient(null, inner);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync(Uri));
        Assert.Equal(1, inner.Attempts);
    }

    /// <summary>
    /// Synchronous sending would bypass the retry logic, thus it is explicitly not supported.
    /// </summary>
    [Fact]
    public void SynchronousSendIsNotSupported()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.OK);
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(HttpMethod.Get, Uri);
        var exn = Assert.Throws<NotSupportedException>(() => client.Send(request));
        Assert.Contains(nameof(DefaultRetryDelegatingHandler), exn.Message);
        Assert.Equal(0, inner.Attempts);
    }

    [Fact]
    public async Task HeadersAndOptionsArePassedToEveryAttempt()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable);
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(HttpMethod.Get, Uri);
        request.Headers.Add("X-Test", "value");
        request.Options.Set(new HttpRequestOptionsKey<int>("key"), 42);
        using var response = await client.SendAsync(request);
        Assert.Equal(2, inner.Attempts);
        Assert.All(inner.Requests, r =>
        {
            Assert.Equal("value", r.Headers.GetValues("X-Test").Single());
            Assert.True(r.Options.TryGetValue(new HttpRequestOptionsKey<int>("key"), out var value));
            Assert.Equal(42, value);
        });
    }

    #endregion

    #region request bodies (#1, #8, #15)

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(HttpRetryTestUtils.MaxInMemorySize + 1)]
    [InlineData(500_000)]
    public async Task NonSeekableStreamBodyIsResentOnEveryAttempt(int size)
    {
        var data = HttpRetryTestUtils.RandomBytes(size);
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(HttpMethod.Put, Uri)
        {
            Content = new StreamContent(new NonSeekableStream(new MemoryStream(data)))
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Attempts);
        Assert.All(inner.Bodies, body => Assert.Equal(data, body));
        Assert.All(inner.Requests, r =>
        {
            Assert.Equal("application/octet-stream", r.Content!.Headers.ContentType?.MediaType);
            Assert.Equal(size, r.Content.Headers.ContentLength);
        });
        // NOTE: buffer must be released once the request has completed
        Assert.Empty(fixture.GetFiles());
    }

    [Fact]
    public async Task ReusableContentIsSentAsIs()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable);
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(HttpMethod.Put, Uri) { Content = new StringContent("body") };
        using var response = await client.SendAsync(request);
        Assert.Equal(2, inner.Attempts);
        Assert.All(inner.Requests, r => Assert.Same(request.Content, r.Content));
        Assert.All(inner.Bodies, body => Assert.Equal("body"u8.ToArray(), body));
    }

    #endregion

    #region ownership and lifetime (#2, #5, #6)

    /// <summary>
    /// #2: responses that trigger a retry must be disposed, the final one must not.
    /// </summary>
    [Fact]
    public async Task DiscardedResponsesAreDisposed()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable, HttpStatusCode.BadGateway);
        using var client = CreateClient(null, inner);
        using var response = await client.GetAsync(Uri);
        var responses = inner.Responses.Cast<TrackedResponse>().ToArray();
        Assert.Equal(3, responses.Length);
        Assert.True(responses[0].IsDisposed);
        Assert.True(responses[1].IsDisposed);
        Assert.False(responses[2].IsDisposed);
        Assert.Same(responses[2], response);
    }

    /// <summary>
    /// #5, #6: response references the original (not disposed) request, final URI is propagated.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResponseReferencesOriginalRequest(bool largeStreamContent)
    {
        var finalUri = new System.Uri("http://example.invalid/final");
        var inner = new FakeHandler((n, request, _) =>
        {
            // NOTE: simulates redirect handling which updates the request URI in place
            request.RequestUri = finalUri;
            return Task.FromResult<HttpResponseMessage>(new TrackedResponse(n < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                RequestMessage = request
            });
        });
        using var client = CreateClient(null, inner);
        var data = HttpRetryTestUtils.RandomBytes(largeStreamContent ? 200_000 : 100);
        using var request = new HttpRequestMessage(HttpMethod.Put, Uri)
        {
            Content = largeStreamContent ? new StreamContent(new MemoryStream(data)) : new ByteArrayContent(data)
        };
        using var response = await client.SendAsync(request);
        Assert.Equal(3, inner.Attempts);
        Assert.Same(request, response.RequestMessage);
        Assert.Equal(finalUri, request.RequestUri);
        // NOTE: original content has not been disposed
        Assert.Equal(data, await response.RequestMessage!.Content!.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task DisposableContextIsDisposed()
    {
        var context = new DisposableContext();
        var handler = new TestRetryHandler<DisposableContext>(_ => context, (_, _) => false, (_, _) => false);
        using var client = CreateClient(handler, FakeHandler.FromStatuses(HttpStatusCode.OK));
        using var response = await client.GetAsync(Uri);
        Assert.True(context.IsDisposed);
    }

    [Fact]
    public async Task AsyncDisposableContextIsDisposedOnFailure()
    {
        var context = new AsyncDisposableContext();
        var handler = new TestRetryHandler<AsyncDisposableContext>(_ => context, (_, _) => false, (_, _) => false);
        using var client = CreateClient(handler, FakeHandler.FromFunc(_ => throw new HttpRequestException("failure")));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(Uri));
        Assert.True(context.IsDisposed);
    }

    #endregion

    #region policy failures (#3)

    /// <summary>
    /// #3: buffering failures are not transport failures, they are neither passed to the policy nor retried.
    /// </summary>
    [Fact]
    public async Task BufferingFailureIsNotRetried()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.OK);
        var handler = CreateTestHandler(_ => false, _ => true);
        using var client = CreateClient(handler, inner);
        using var request = new HttpRequestMessage(HttpMethod.Post, Uri)
        {
            Content = new FailingContent(HttpRetryTestUtils.RandomBytes(100_000), new HttpRequestException("source failed"))
        };
        var exn = await Assert.ThrowsAsync<BufferingFailureException>(() => client.SendAsync(request));
        Assert.IsType<HttpRequestException>(exn.InnerException);
        Assert.Equal(0, inner.Attempts);
        Assert.Empty(handler.Exceptions);
        Assert.Empty(fixture.GetFiles());
    }

    /// <summary>
    /// #3: failure of the response based policy propagates as is (not passed to the exception based policy) and the
    /// response is disposed.
    /// </summary>
    [Fact]
    public async Task ResponsePolicyFailurePropagates()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable);
        var handler = CreateTestHandler(_ => throw new InvalidOperationException("policy failed"), _ => true);
        using var client = CreateClient(handler, inner);
        var exn = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync(Uri));
        Assert.Equal("policy failed", exn.Message);
        Assert.Equal(1, inner.Attempts);
        Assert.Empty(handler.Exceptions);
        Assert.True(((TrackedResponse)inner.Responses.Single()).IsDisposed);
    }

    #endregion

    #region delays (#11)

    [Fact]
    public async Task DefaultFixedDelay()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(75), DefaultRetryDelegatingHandler.DefaultRetryDelay);
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        using var client = CreateClient(new DefaultRetryDelegatingHandler(), inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(3, inner.Attempts);
        AssertGaps(inner, TimeSpan.FromMilliseconds(60));
    }

    [Fact]
    public async Task DefaultFixedDelayOnException()
    {
        var inner = FakeHandler.FromFunc(n => n < 3 ? throw new HttpRequestException("failure") : new TrackedResponse(HttpStatusCode.OK));
        using var client = CreateClient(new DefaultRetryDelegatingHandler(), inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(3, inner.Attempts);
        AssertGaps(inner, TimeSpan.FromMilliseconds(60));
    }

    [Fact]
    public async Task CustomFixedDelay()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable);
        using var client = CreateClient(new DefaultRetryDelegatingHandler { RetryDelay = TimeSpan.FromMilliseconds(300) }, inner);
        using var response = await client.GetAsync(Uri);
        AssertGaps(inner, TimeSpan.FromMilliseconds(280));
    }

    [Fact]
    public async Task RetryAfterDelta()
    {
        var inner = FakeHandler.FromFunc(n =>
        {
            var response = new TrackedResponse(n < 2 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
            return response;
        });
        using var client = CreateClient(new DefaultRetryDelegatingHandler(), inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertGaps(inner, TimeSpan.FromMilliseconds(950));
    }

    [Fact]
    public async Task RetryAfterDate()
    {
        var inner = FakeHandler.FromFunc(n =>
        {
            var response = new TrackedResponse(n < 2 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddSeconds(1));
            return response;
        });
        using var client = CreateClient(new DefaultRetryDelegatingHandler(), inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertGaps(inner, TimeSpan.FromMilliseconds(800));
    }

    [Fact]
    public async Task RetryAfterInThePastMeansNoDelay()
    {
        var inner = FakeHandler.FromFunc(n =>
        {
            var response = new TrackedResponse(n < 2 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddHours(-1));
            return response;
        });
        using var client = CreateClient(new DefaultRetryDelegatingHandler { RetryDelay = TimeSpan.FromSeconds(10) }, inner);
        var sw = Stopwatch.StartNew();
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task RetryAfterAboveMaximumReturnsResponse()
    {
        var inner = FakeHandler.FromFunc(_ =>
        {
            var response = new TrackedResponse(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(1));
            return response;
        });
        using var client = CreateClient(new DefaultRetryDelegatingHandler(), inner);
        var sw = Stopwatch.StartNew();
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(1, inner.Attempts);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task CustomMaxRetryAfterDelay()
    {
        var inner = FakeHandler.FromFunc(_ =>
        {
            var response = new TrackedResponse(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(2));
            return response;
        });
        using var client = CreateClient(new DefaultRetryDelegatingHandler { MaxRetryAfterDelay = TimeSpan.FromSeconds(1) }, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(1, inner.Attempts);
    }

    /// <summary>
    /// Zero or negative delays (including -1ms which would mean infinite wait) are treated as no delay.
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(-1000)]
    [InlineData(0)]
    public async Task NonPositiveDelayMeansNoDelay(int delayMs)
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        var handler = CreateTestHandler(r => new RetryDecision(r.StatusCode != HttpStatusCode.OK, TimeSpan.FromMilliseconds(delayMs)));
        using var client = CreateClient(handler, inner);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await client.GetAsync(Uri, cancellation.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Attempts);
    }

    [Fact]
    public async Task NonPositiveDelayMeansNoDelayOnException()
    {
        var inner = FakeHandler.FromFunc(n => n < 2 ? throw new HttpRequestException("failure") : new TrackedResponse(HttpStatusCode.OK));
        var handler = CreateTestHandler(_ => false, _ => new RetryDecision(true, Timeout.InfiniteTimeSpan));
        using var client = CreateClient(handler, inner);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await client.GetAsync(Uri, cancellation.Token);
        Assert.Equal(2, inner.Attempts);
    }

    [Fact]
    public async Task UnsupportedDelayFailsAndDisposesResponse()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable);
        var handler = CreateTestHandler(_ => new RetryDecision(true, TimeSpan.FromDays(100)));
        using var client = CreateClient(handler, inner);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync(Uri));
        Assert.Equal(1, inner.Attempts);
        Assert.True(((TrackedResponse)inner.Responses.Single()).IsDisposed);
    }

    [Fact]
    public void RetryDecisionEquality()
    {
        RetryDecision no = false;
        Assert.Equal(new RetryDecision(false, TimeSpan.FromSeconds(1)), no);
        Assert.Equal(new RetryDecision(true, TimeSpan.FromSeconds(1)), new RetryDecision(true, TimeSpan.FromSeconds(1)));
        Assert.NotEqual(new RetryDecision(true, TimeSpan.FromSeconds(1)), new RetryDecision(true, TimeSpan.FromSeconds(2)));
        Assert.True(new RetryDecision(true) != no);
        Assert.Equal(new RetryDecision(false, TimeSpan.FromSeconds(1)).GetHashCode(), no.GetHashCode());
    }

    private static void AssertGaps(FakeHandler inner, TimeSpan minimum)
    {
        var timestamps = inner.Timestamps.ToArray();
        Assert.True(timestamps.Length > 1);
        for (var i = 1; i < timestamps.Length; ++i)
        {
            var gap = timestamps[i] - timestamps[i - 1];
            Assert.True(gap >= minimum, $"Gap {gap.TotalMilliseconds}ms is less than expected {minimum.TotalMilliseconds}ms.");
        }
    }

    #endregion

    #region timeouts and cancellation

    [Fact]
    public async Task AttemptTimeoutIsRetried()
    {
        var inner = new FakeHandler((n, _, ct) => n < 3
            ? FakeHandler.HangAsync(ct)
            : Task.FromResult<HttpResponseMessage>(new TrackedResponse(HttpStatusCode.OK)));
        using var client = CreateClient(new DefaultRetryDelegatingHandler { AttemptTimeout = TimeSpan.FromMilliseconds(100), RetryDelay = TimeSpan.Zero }, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Attempts);
    }

    [Fact]
    public async Task AttemptTimeoutIsReportedAsTimeoutException()
    {
        var inner = new FakeHandler((_, _, ct) => FakeHandler.HangAsync(ct));
        var handler = new TestRetryHandler<object>(_ => new object(), (_, _) => false, (_, _) => false)
        {
            AttemptTimeout = TimeSpan.FromMilliseconds(100)
        };
        using var client = CreateClient(handler, inner);
        // NOTE: original exception is rethrown when the policy declines the retry
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync(Uri));
        var exn = Assert.IsType<TimeoutException>(handler.Exceptions.Single());
        Assert.IsAssignableFrom<OperationCanceledException>(exn.InnerException);
    }

    [Fact]
    public async Task AllAttemptsTimingOutRethrowsOriginalException()
    {
        var inner = new FakeHandler((_, _, ct) => FakeHandler.HangAsync(ct));
        using var client = CreateClient(new DefaultRetryDelegatingHandler { AttemptTimeout = TimeSpan.FromMilliseconds(50), RetryDelay = TimeSpan.Zero }, inner);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync(Uri));
        Assert.Equal(5, inner.Attempts);
    }

    [Fact]
    public async Task CallerCancellationIsNotRetried()
    {
        var inner = new FakeHandler((_, _, ct) => FakeHandler.HangAsync(ct));
        var handler = new DefaultRetryDelegatingHandler { AttemptTimeout = TimeSpan.FromSeconds(10), RetryDelay = TimeSpan.Zero };
        using var client = CreateClient(handler, inner);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync(Uri, cancellation.Token));
        Assert.Equal(1, inner.Attempts);
    }

    [Fact]
    public async Task HttpClientTimeoutIsNotRetried()
    {
        var inner = new FakeHandler((_, _, ct) => FakeHandler.HangAsync(ct));
        using var client = CreateClient(null, inner);
        client.Timeout = TimeSpan.FromMilliseconds(200);
        var exn = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync(Uri));
        Assert.IsType<TimeoutException>(exn.InnerException);
        Assert.Equal(1, inner.Attempts);
    }

    [Fact]
    public async Task CancellationDuringDelayIsNotRetried()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.ServiceUnavailable);
        using var client = CreateClient(new DefaultRetryDelegatingHandler { RetryDelay = TimeSpan.FromSeconds(30) }, inner);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync(Uri, cancellation.Token));
        Assert.Equal(1, inner.Attempts);
    }

    /// <summary>
    /// Cancellation originated within the inner handlers (caller still waiting) is treated as a timeout.
    /// </summary>
    [Fact]
    public async Task InnerCancellationIsTreatedAsTimeout()
    {
        var inner = FakeHandler.FromFunc(n => n < 2 ? throw new TaskCanceledException("inner timeout") : new TrackedResponse(HttpStatusCode.OK));
        using var client = CreateClient(null, inner);
        using var response = await client.GetAsync(Uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, inner.Attempts);
    }

    /// <summary>
    /// Cancellation during buffering is propagated as is (not wrapped, not retried) and leaves no temporary files.
    /// </summary>
    [Fact]
    public async Task CancellationDuringBufferingLeavesNoFiles()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.OK);
        using var client = CreateClient(null, inner);
        var content = new FailingContent(HttpRetryTestUtils.RandomBytes(100_000), failure: null);
        using var request = new HttpRequestMessage(HttpMethod.Post, Uri) { Content = content };
        using var cancellation = new CancellationTokenSource();
        var pending = client.SendAsync(request, cancellation.Token);
        await content.PrefixWritten.Task;
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, inner.Attempts);
        Assert.Empty(fixture.GetFiles());
    }

    #endregion

    #region idempotency

    [Theory]
    // NOTE: idempotent methods are retried on any transient failure
    [InlineData("GET", HttpStatusCode.BadGateway, 3)]
    [InlineData("HEAD", HttpStatusCode.GatewayTimeout, 3)]
    [InlineData("OPTIONS", HttpStatusCode.BadGateway, 3)]
    [InlineData("PUT", HttpStatusCode.GatewayTimeout, 3)]
    [InlineData("DELETE", HttpStatusCode.ServiceUnavailable, 3)]
    // NOTE: non-idempotent methods are not retried if the request may have been processed
    [InlineData("POST", HttpStatusCode.BadGateway, 1)]
    [InlineData("POST", HttpStatusCode.GatewayTimeout, 1)]
    [InlineData("POST", HttpStatusCode.ServiceUnavailable, 1)]
    [InlineData("PATCH", HttpStatusCode.BadGateway, 1)]
    // NOTE: ... unless the response guarantees that the request has not been processed
    [InlineData("POST", HttpStatusCode.TooManyRequests, 3)]
    [InlineData("POST", HttpStatusCode.RequestTimeout, 3)]
    [InlineData("PATCH", HttpStatusCode.TooManyRequests, 3)]
    public async Task IdempotencyByResponse(string method, HttpStatusCode statusCode, int expectedAttempts)
    {
        var inner = FakeHandler.FromStatuses(statusCode, statusCode);
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(new HttpMethod(method), Uri);
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedAttempts, inner.Attempts);
    }

    [Fact]
    public async Task NonIdempotentRetriedOnServiceUnavailableWithRetryAfter()
    {
        var inner = FakeHandler.FromFunc(n =>
        {
            var response = new TrackedResponse(n < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
            return response;
        });
        using var client = CreateClient(null, inner);
        using var response = await client.PostAsync(Uri, new StringContent("x"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Attempts);
    }

    [Theory]
    [InlineData("GET", HttpRequestError.ResponseEnded, 3)]
    [InlineData("POST", HttpRequestError.NameResolutionError, 3)]
    [InlineData("POST", HttpRequestError.ConnectionError, 3)]
    [InlineData("POST", HttpRequestError.SecureConnectionError, 3)]
    [InlineData("POST", HttpRequestError.ProxyTunnelError, 3)]
    [InlineData("POST", HttpRequestError.ResponseEnded, 1)]
    [InlineData("POST", HttpRequestError.InvalidResponse, 1)]
    [InlineData("POST", HttpRequestError.HttpProtocolError, 1)]
    [InlineData("POST", HttpRequestError.Unknown, 1)]
    [InlineData("PATCH", HttpRequestError.ConnectionError, 3)]
    [InlineData("PATCH", HttpRequestError.ResponseEnded, 1)]
    public async Task IdempotencyByException(string method, HttpRequestError error, int expectedAttempts)
    {
        var inner = FakeHandler.FromFunc(n => n < 3 ? throw new HttpRequestException(error, "failure") : new TrackedResponse(HttpStatusCode.OK));
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(new HttpMethod(method), Uri);
        try
        {
            using var response = await client.SendAsync(request);
        }
        catch (HttpRequestException exn)
        {
            Assert.Equal(error, exn.HttpRequestError);
        }
        Assert.Equal(expectedAttempts, inner.Attempts);
    }

    [Theory]
    [InlineData("GET", 3)]
    [InlineData("POST", 1)]
    public async Task IdempotencyOnTimeout(string method, int expectedAttempts)
    {
        var inner = FakeHandler.FromFunc(n => n < 3 ? throw new TaskCanceledException("inner timeout") : new TrackedResponse(HttpStatusCode.OK));
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(new HttpMethod(method), Uri);
        try
        {
            using var response = await client.SendAsync(request);
        }
        catch (OperationCanceledException) { /* expected for non-idempotent requests */ }
        Assert.Equal(expectedAttempts, inner.Attempts);
    }

    [Fact]
    public async Task IdempotencyKeyAllowsRetry()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.BadGateway, HttpStatusCode.BadGateway);
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(HttpMethod.Post, Uri) { Content = new StringContent("x") };
        request.Headers.Add(DefaultRetryDelegatingHandler.IdempotencyKeyHeader, "key-1");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Attempts);
        // NOTE: the same key is sent on every attempt
        Assert.All(inner.Requests, r => Assert.Equal("key-1", r.Headers.GetValues(DefaultRetryDelegatingHandler.IdempotencyKeyHeader).Single()));
    }

    [Fact]
    public async Task AllowRetryOptionAllowsRetry()
    {
        var inner = FakeHandler.FromStatuses(HttpStatusCode.BadGateway, HttpStatusCode.BadGateway);
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(HttpMethod.Post, Uri) { Content = new StringContent("x") };
        request.Options.Set(DefaultRetryDelegatingHandler.AllowRetry, true);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, inner.Attempts);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task AllowRetryOptionDisablesRetry(HttpStatusCode statusCode)
    {
        var inner = FakeHandler.FromStatuses(statusCode, statusCode);
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(HttpMethod.Get, Uri);
        request.Options.Set(DefaultRetryDelegatingHandler.AllowRetry, false);
        using var response = await client.SendAsync(request);
        Assert.Equal(statusCode, response.StatusCode);
        Assert.Equal(1, inner.Attempts);
    }

    [Fact]
    public async Task AllowRetryOptionDisablesRetryOnConnectionError()
    {
        var inner = FakeHandler.FromFunc(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "failure"));
        using var client = CreateClient(null, inner);
        using var request = new HttpRequestMessage(HttpMethod.Get, Uri);
        request.Options.Set(DefaultRetryDelegatingHandler.AllowRetry, false);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(request));
        Assert.Equal(1, inner.Attempts);
    }

    #endregion
}
