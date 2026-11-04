namespace NCoreUtils.HttpRetry;

public sealed class ReusableContentRequestMessageFactory(HttpRequestMessage source)
    : IHttpRequestMessageFactory
{
    public ValueTask<HttpRequestMessage> CreateHttpRequestMessageAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var clone = new HttpRequestMessage(source.Method, source.RequestUri)
        {
            Version = source.Version,
            VersionPolicy = source.VersionPolicy,
            Content = source.Content
        };
        foreach (var header in source.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        foreach (var option in source.Options)
        {
            clone.Options.Set(new HttpRequestOptionsKey<object?>(option.Key), option.Value);
        }
        return new(clone);
    }

    // NOTE: source request (and its content) is owned by the caller and must not be disposed here.
    public void Dispose() { /* noop */ }
}
