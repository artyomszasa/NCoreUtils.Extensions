namespace NCoreUtils.HttpRetry;

public interface IHttpRequestMessageFactory : IDisposable
{
    ValueTask<HttpRequestMessage> CreateHttpRequestMessageAsync(CancellationToken cancellationToken);
}
