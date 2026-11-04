using System.Net;

namespace NCoreUtils.HttpRetry;

public sealed class BufferedHttpContent(Internal.Buffer buffer)
    : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        => buffer.CopyToAsync(stream, CancellationToken.None).AsTask();

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        => buffer.CopyToAsync(stream, cancellationToken).AsTask();

    protected override bool TryComputeLength(out long length)
    {
        length = buffer.Stored;
        return true;
    }

    protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken)
        => Task.FromResult(buffer.CreateReadableStream());
}
