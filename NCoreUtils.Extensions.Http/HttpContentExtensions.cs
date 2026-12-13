using NCoreUtils.Internal;

namespace NCoreUtils;

public static class HttpContentExtensions
{
    public static async Task<OwningReponseStream> ToOwningStreamAsync(
        this HttpResponseMessage message,
        CancellationToken cancellationToken)
    {
        Preconditions.ThrowIfNull(message);
        if (message.Content is not { } content)
        {
            throw new InvalidOperationException("Response message content is null.");
        }
        return new OwningReponseStream(
            responseMessage: message,
            stream: await content.ReadAsStreamAsync(cancellationToken)
        );
    }
}