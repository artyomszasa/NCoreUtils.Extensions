using System.Diagnostics.CodeAnalysis;
using NCoreUtils.HttpRetry;

namespace NCoreUtils;

public readonly struct RetryDecision(bool shouldRetry, TimeSpan? delay = default)
    : IEquatable<RetryDecision>
{
    public static implicit operator RetryDecision(bool shouldRetry) => new(shouldRetry);

    public bool ShouldRetry { get; } = shouldRetry;

    public TimeSpan? Delay { get; } = delay;

    #region equality

    public static bool operator ==(RetryDecision left, RetryDecision right) => left.Equals(right);

    public static bool operator !=(RetryDecision left, RetryDecision right) => !(left == right);

    public bool Equals(RetryDecision other)
        => ShouldRetry
            ? other.ShouldRetry && Delay == other.Delay
            : !other.ShouldRetry;

    public override bool Equals([NotNullWhen(true)] object? obj)
        => obj is RetryDecision other && Equals(other);

    public override int GetHashCode()
        => ShouldRetry
            ? HashCode.Combine(1, Delay)
            : default;

    #endregion
}

public abstract class RetryDelegatingHandler<TContext>
    : DelegatingHandler
    where TContext : class
{
    /// <summary>
    /// Maximum delay supported by <see cref="Task.Delay(TimeSpan, CancellationToken)" />.
    /// </summary>
    public static TimeSpan MaxRetryDelay { get; } = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    /// <summary>
    /// Optional timeout of a single attempt. When an attempt times out (while the caller is still waiting) the
    /// retry policy receives a <see cref="TimeoutException" />. Note that HttpClient.Timeout limits the whole
    /// operation (all attempts and delays included) and is indistinguishable from the caller requested cancellation
    /// within the handler, thus it is never retried.
    /// </summary>
    public TimeSpan? AttemptTimeout { get; init; }

    private static TimeSpan? ValidateDelay(RetryDecision decision)
    {
        if (decision.Delay is not TimeSpan delay || delay <= TimeSpan.Zero)
        {
            // NOTE: zero or negative delays (including -1ms which would mean infinite wait for Task.Delay) are
            // treated as no delay.
            return default;
        }
        if (delay > MaxRetryDelay)
        {
            throw new InvalidOperationException($"Retry policy returned unsupported delay {delay}, maximum supported delay is {MaxRetryDelay}.");
        }
        return delay;
    }

    protected abstract ValueTask<TContext> InitializeContextAsync(HttpRequestMessage request, CancellationToken cancellationToken);

    protected abstract ValueTask<RetryDecision> ShouldRetryAsync(TContext context, HttpResponseMessage response, CancellationToken cancellationToken);

    protected abstract ValueTask<RetryDecision> ShouldRetryAsync(TContext context, Exception exn, CancellationToken cancellationToken);

    private async Task<HttpResponseMessage> SendAttemptAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (AttemptTimeout is not TimeSpan attemptTimeout)
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        using var attemptCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attemptCancellation.CancelAfter(attemptTimeout);
        return await base.SendAsync(request, attemptCancellation.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Synchronous sending is not supported. Without this override the base implementation would pass the request to
    /// the inner handler directly, silently bypassing the retry logic.
    /// </summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new NotSupportedException($"Synchronous sending is not supported by {GetType()}, use asynchronous methods instead.");

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var context = await InitializeContextAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            using var factory = HttpRequestMessageFactory.CreateRequestMessageFactory(request);
            while (true)
            {
                // NOTE: request creation (buffering) failures are not transport failures and must not be retried,
                // thus request creation is performed outside of the retried section.
                var clonedRequest = await factory.CreateHttpRequestMessageAsync(cancellationToken).ConfigureAwait(false);
                HttpResponseMessage response;
                // NOTE: only the actual sending is subject to the exception based retry policy.
                try
                {
                    response = await SendAttemptAsync(clonedRequest, cancellationToken).ConfigureAwait(false);
                }
                // NOTE: cancellation is only retryable if it has not been requested by the caller (or HttpClient
                // timeout which shares the same token), i.e. the attempt has timed out (AttemptTimeout or some inner
                // handler/transport level timeout).
                catch (Exception exn) when (exn is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    var failure = exn is OperationCanceledException
                        ? new TimeoutException("HTTP request attempt has timed out.", exn)
                        : exn;
                    var failureDecision = await ShouldRetryAsync(context, failure, cancellationToken).ConfigureAwait(false);
                    if (!failureDecision.ShouldRetry)
                    {
                        // NOTE: original exception is rethrown so that the observable behavior matches the one
                        // without this handler.
                        throw;
                    }
                    if (ValidateDelay(failureDecision) is TimeSpan failureDelay)
                    {
                        await Task.Delay(failureDelay, cancellationToken).ConfigureAwait(false);
                    }
                    continue;
                }
                // NOTE: failures of the response based retry policy (or invalid decisions) propagate as is, response
                // is disposed.
                RetryDecision decision;
                TimeSpan? delay;
                try
                {
                    decision = await ShouldRetryAsync(context, response, cancellationToken).ConfigureAwait(false);
                    delay = decision.ShouldRetry ? ValidateDelay(decision) : default;
                }
                catch
                {
                    response.Dispose();
                    throw;
                }
                if (!decision.ShouldRetry)
                {
                    // NOTE: callers expect response to reference the original request (as it does without this
                    // handler). Redirect handling updates RequestUri of the actually sent request in place, the final
                    // URI is propagated to the original request to preserve that behavior.
                    if ((response.RequestMessage ?? clonedRequest).RequestUri is Uri finalUri)
                    {
                        request.RequestUri = finalUri;
                    }
                    response.RequestMessage = request;
                    return response;
                }
                // NOTE: discarded response must be disposed to release the underlying connection
                response.Dispose();
                if (delay.HasValue)
                {
                    await Task.Delay(delay.Value, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (context is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
            else if (context is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
