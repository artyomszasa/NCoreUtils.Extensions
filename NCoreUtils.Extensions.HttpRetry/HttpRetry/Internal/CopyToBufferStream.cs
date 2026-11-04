using System.Buffers;

namespace NCoreUtils.HttpRetry.Internal;

internal sealed class CopyToBufferStream(Buffer buffer)
    : Stream
{
    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => Position;

    public override long Position { get => Buffer.Stored; set => throw new NotSupportedException(); }

    public Buffer Buffer { get; } = buffer;

    public override void Flush() { /* noop */ }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        var buf = ArrayPool<byte>.Shared.Rent(8 * 1024);
        var bufLength = buf.Length;
        try
        {
            var written = 0;
            while (written < buffer.Length)
            {
                var toCopy = Math.Min(bufLength, buffer.Length - written);
                buffer[written..(written + toCopy)].CopyTo(buf);
                Buffer.DoPush(buf.AsMemory(0, toCopy));
                written += toCopy;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
        => Buffer.DoPush(buffer.AsMemory(offset, count));

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => Buffer.DoPushAsync(buffer, cancellationToken);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Buffer.Complete();
        }
        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync()
    {
        Buffer.Complete();
        return base.DisposeAsync();
    }

    public void Complete() => Buffer.Complete();
}