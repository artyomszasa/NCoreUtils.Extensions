using System.Net;
using System.Net.Http.Headers;

namespace NCoreUtils;

public class DefaultRetryDelegatingHandler
    : RetryDelegatingHandler<DefaultRetryDelegatingHandler.Context>
{
    public sealed class Context
    {
        public int Value { get; set; }

        /// <summary>
        /// Whether the request may be repeated regardless of the failure kind (see
        /// <see cref="IsIdempotent(HttpRequestMessage)" />). Non-idempotent requests are only retried if the failure
        /// guarantees that the request has not been processed by the server.
        /// </summary>
        public bool IsIdempotent { get; init; }

        /// <summary>
        /// Whether retries has been explicitly disabled for the request (see <see cref="AllowRetry" />).
        /// </summary>
        public bool IsRetryDisabled { get; init; }
    }

    /// <summary>
    /// Per-request option that explicitly allows (<c>true</c>) or disables (<c>false</c>) retrying the request.
    /// When <c>true</c> the request is treated as idempotent regardless of its method (e.g. POST requests that are
    /// deduplicated by the server). When <c>false</c> the request is never retried, not even on failures that
    /// guarantee the request has not been processed.
    /// </summary>
    public static HttpRequestOptionsKey<bool> AllowRetry { get; } = new("NCoreUtils.HttpRetry.AllowRetry");

    /// <summary>
    /// Name of the Idempotency-Key header. Requests carrying the header are considered idempotent as the server is
    /// expected to deduplicate them.
    /// </summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    public static TimeSpan DefaultRetryDelay { get; } = TimeSpan.FromMilliseconds(75);

    public static TimeSpan DefaultMaxRetryAfterDelay { get; } = TimeSpan.FromSeconds(30);

    public int MaxRetries { get; init; } = 5;

    /// <summary>
    /// Fixed delay between attempts, used unless the server specifies a different one via the Retry-After header.
    /// </summary>
    public TimeSpan RetryDelay { get; init; } = DefaultRetryDelay;

    /// <summary>
    /// Maximum delay accepted from the Retry-After header. If the server asks to wait longer the response is returned
    /// to the caller as is instead of blocking the request.
    /// </summary>
    public TimeSpan MaxRetryAfterDelay { get; init; } = DefaultMaxRetryAfterDelay;

    protected virtual bool ShouldRetryOn(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.BadGateway
            or HttpStatusCode.GatewayTimeout
            or HttpStatusCode.RequestTimeout
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.TooManyRequests;

    protected virtual bool ShouldRetryOn(Exception exn)
        => exn is HttpRequestException or TimeoutException;

    /// <summary>
    /// Determines whether the request can be safely repeated. Explicit <see cref="AllowRetry" /> option takes
    /// precedence, then presence of the <see cref="IdempotencyKeyHeader" /> header, then the request method
    /// (idempotent methods as defined in RFC 9110). NOTE: <see cref="AllowRetry" /> = <c>false</c> additionally
    /// disables retries completely (see <see cref="InitializeContextAsync" />).
    /// </summary>
    protected virtual bool IsIdempotent(HttpRequestMessage request)
    {
        if (request.Options.TryGetValue(AllowRetry, out var allowRetry))
        {
            return allowRetry;
        }
        if (request.Headers.Contains(IdempotencyKeyHeader))
        {
            return true;
        }
        var method = request.Method;
        return method.Equals(HttpMethod.Get)
            || method.Equals(HttpMethod.Head)
            || method.Equals(HttpMethod.Options)
            || method.Equals(HttpMethod.Trace)
            || method.Equals(HttpMethod.Put)
            || method.Equals(HttpMethod.Delete);
    }

    /// <summary>
    /// Determines whether the failure guarantees that the request has not been sent, i.e. no connection could be
    /// established. Such failures are retried for non-idempotent requests as well.
    /// </summary>
    protected virtual bool IsUnprocessed(Exception exn)
        => exn is HttpRequestException
        {
            HttpRequestError: HttpRequestError.NameResolutionError
                or HttpRequestError.ConnectionError
                or HttpRequestError.SecureConnectionError
                or HttpRequestError.ProxyTunnelError
        };

    /// <summary>
    /// Determines whether the response indicates that the request has been rejected without being processed. Such
    /// responses are retried for non-idempotent requests as well.
    /// </summary>
    protected virtual bool IsUnprocessed(HttpResponseMessage response)
        => response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout
            || (response.StatusCode == HttpStatusCode.ServiceUnavailable && response.Headers.RetryAfter is not null);

    /// <summary>
    /// Returns the delay requested by the server via the Retry-After header (either delta-seconds or HTTP-date form),
    /// or <c>null</c> if no valid header is present.
    /// </summary>
    protected virtual TimeSpan? GetRetryAfterDelay(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter is not RetryConditionHeaderValue retryAfter)
        {
            return null;
        }
        // NOTE: RetryConditionHeaderValue always holds either delta-seconds or HTTP-date.
        var delay = retryAfter.Delta ?? retryAfter.Date - DateTimeOffset.UtcNow;
        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }

    protected override ValueTask<RetryDecision> ShouldRetryAsync(Context context, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (context.IsRetryDisabled || !(ShouldRetryOn(response.StatusCode) && (context.IsIdempotent || IsUnprocessed(response)) && ++context.Value < MaxRetries))
        {
            return new(false);
        }
        var delay = GetRetryAfterDelay(response) ?? RetryDelay;
        if (delay > MaxRetryAfterDelay)
        {
            // NOTE: server asked to wait longer than acceptable, the response is returned to the caller.
            return new(false);
        }
        return new(new RetryDecision(true, delay));
    }

    protected override ValueTask<RetryDecision> ShouldRetryAsync(Context counter, Exception exn, CancellationToken cancellationToken)
    {
        if (counter.IsRetryDisabled || !(ShouldRetryOn(exn) && (counter.IsIdempotent || IsUnprocessed(exn)) && ++counter.Value < MaxRetries))
        {
            return new(false);
        }
        return new(new RetryDecision(true, RetryDelay));
    }

    protected override ValueTask<Context> InitializeContextAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => new(new Context
        {
            IsIdempotent = IsIdempotent(request),
            IsRetryDisabled = request.Options.TryGetValue(AllowRetry, out var allowRetry) && !allowRetry
        });
}
