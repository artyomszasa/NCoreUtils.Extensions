using NCoreUtils.HttpRetry.Internal;

namespace NCoreUtils.HttpRetry;

public sealed class CloningRequestMessageFactory : IHttpRequestMessageFactory
{
    private readonly SemaphoreSlim _sync = new(1, 1);

    private Internal.Buffer? _buffer;

    private HttpRequestMessage Source { get; }

    public CloningRequestMessageFactory(HttpRequestMessage source)
    {
        if (source.Content is null)
        {
            throw new ArgumentException("Message Content must not be null.", nameof(source));
        }
        Source = source;
    }

    private async ValueTask<Internal.Buffer> PopulateBufferAsync(CancellationToken cancellationToken)
    {
        var buffer = new Internal.Buffer(48 * 1024);
        try
        {
            await using (var stream = new CopyToBufferStream(buffer))
            {
                await Source.Content!.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            buffer.Complete();
            return buffer;
        }
        catch (Exception exn)
        {
            // NOTE: partially populated buffer may own a temporary file which must be deleted (including on cancellation)
            buffer.Dispose();
            if (exn is OperationCanceledException)
            {
                throw;
            }
            throw new BufferingFailureException("Failed to buffer the request.", exn);
        }
    }

    public async ValueTask<HttpRequestMessage> CreateHttpRequestMessageAsync(CancellationToken cancellationToken)
    {
        await _sync.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _buffer ??= await PopulateBufferAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sync.Release();
        }
        var clone = new HttpRequestMessage(Source.Method, Source.RequestUri)
        {
            Version = Source.Version,
            VersionPolicy = Source.VersionPolicy,
            Content = new BufferedHttpContent(_buffer)
        };
        foreach (var header in Source.Content!.Headers)
        {
            clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        foreach (var header in Source.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        foreach (var option in Source.Options)
        {
            clone.Options.Set(new HttpRequestOptionsKey<object?>(option.Key), option.Value);
        }
        return clone;
    }

    public void Dispose()
    {
        // NOTE: only the buffer is owned by the factory, source request is owned by the caller.
        _buffer?.Dispose();
    }
}
