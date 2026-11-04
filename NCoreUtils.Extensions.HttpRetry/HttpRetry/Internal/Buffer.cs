using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;

namespace NCoreUtils.HttpRetry.Internal;

public sealed class Buffer(int maxInMemorySize)
    : IDisposable
{
    private sealed class FileBackend
        : IDisposable
    {
        [DoesNotReturn]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ThrowAlreadyCompleted()
            => throw new InvalidOperationException("Buffer has already been completed.");

        private InterlockedBoolean _completed;

        private int _written;

        private SafeFileHandle? _handle;

        public const string TempPathEnvironmentVariable = "NCOREUTILS_TEMP_PATH";

        // NOTE: NCOREUTILS_TEMP_PATH allows specifying a safe (e.g. private to the current user) directory for
        // buffered request bodies, system temp directory is used if not set.
        private static string GetTempPath()
            => Environment.GetEnvironmentVariable(TempPathEnvironmentVariable) is { Length: > 0 } path
                ? path
                : System.IO.Path.GetTempPath();

        public string Path { get; } = System.IO.Path.Combine(
            GetTempPath(),
            Guid.NewGuid().ToString()
        );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DisposeHandler()
            => Interlocked.Exchange(ref _handle, null)?.Dispose();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ThrowIfNotCompleted()
        {
            if (!_completed.Value)
            {
                throw new InvalidOperationException("Buffer has not been completed.");
            }
        }

        public async ValueTask PushAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            // NOTE: _completed only transitioned to 1 once buffering is done, it never goes back to false thus
            // if relaxed access already sees true we don't need a synchronized value
            if (_completed.RelaxedValue || _completed.Value)
            {
                ThrowAlreadyCompleted();
            }
            // NOTE: concurrency exclusion handled outside this method
            _handle ??= File.OpenHandle(
                path: Path,
                mode: FileMode.CreateNew,
                access: FileAccess.Write,
                share: FileShare.None,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan,
                preallocationSize: 0
            );
            await RandomAccess.WriteAsync(_handle, data, _written, cancellationToken).ConfigureAwait(false);
            _written += data.Length;
        }

        public bool TryComplete()
        {
            ThrowIfDisposed();
            if (_completed.TrySet())
            {
                // NOTE: dispose the write handle but keep file
                DisposeHandler();
                return true;
            }
            return false;
        }

        public async ValueTask CopyToAsync(Stream stream, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            ThrowIfNotCompleted();
            await using var fileStream = CreateReadableStream();
            await fileStream.CopyToAsync(stream, 32 * 1024, cancellationToken).ConfigureAwait(false);
        }

        public FileStream CreateReadableStream()
            => new(
                path: Path,
                mode: FileMode.Open,
                access: FileAccess.Read,
                // NOTE: FileShare.Delete prevents open read handles from blocking file deletion (Windows).
                share: FileShare.Read | FileShare.Delete,
                bufferSize: 32 * 1024,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan
            );

        #region disposable

        private InterlockedBoolean IsDisposed;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ThrowIfDisposed()
        {
            // NOTE: IsDisposed only transitioned to 1 once buffering is done, it never goes back to false thus
            // if relaxed access already sees true we don't need a synchronized value
            ObjectDisposedException.ThrowIf(IsDisposed.RelaxedValue || IsDisposed.Value, nameof(FileBackend));
        }

        public void Dispose()
        {
            if (IsDisposed.TrySet())
            {
                DisposeHandler();
                // NOTE: disposing buffer attmpts to delete the underlying file.
                try
                {
                    File.Delete(Path);
                }
                catch { /* noop */ }
            }
        }

        #endregion
    }

    public const int ChunkSize = 64 * 1024; // 64K

    private static int NextBufferSize(int desiredSize)
    {
        var (qout, rem) = Math.DivRem(desiredSize, ChunkSize);
        return qout * ChunkSize + (rem > 0 ? ChunkSize : 0);
    }

    private static byte[] EnsureBuffer(ref byte[]? data, int desiredSize)
    {
        if (data is null)
        {
            return data = new byte[NextBufferSize(desiredSize)];
        }
        if (desiredSize <= data.Length)
        {
            return data;
        }
        // NOTE: resize
        Array.Resize(ref data, NextBufferSize(desiredSize));
        return data;
    }

    private SpinLock _spinLock;

    private SemaphoreSlim? _guard;

    private int _stored;

    private byte[]? _inlineBuffer;

    private FileBackend? _file;

    // NOTE: initial reference is owned by the creator of the buffer (released on Dispose), additional references are
    // held by active readers (see CopyToAsync and CreateReadableStream). Underlying resources are released once the
    // last reference has been released, thus the buffer remains usable by the in-flight readers even if the owner
    // has already disposed it (e.g. HTTP/2 request body still being sent after the response has been returned).
    private int _refCount = 1;

    private InterlockedBoolean _ownerReleased;

    public int Stored => _stored;

    private bool TryAcquire()
    {
        var current = Volatile.Read(ref _refCount);
        while (current != 0)
        {
            var observed = Interlocked.CompareExchange(ref _refCount, current + 1, current);
            if (observed == current)
            {
                return true;
            }
            current = observed;
        }
        // NOTE: all references has been released, resurrection is not allowed.
        return false;
    }

    private void Acquire()
        => ObjectDisposedException.ThrowIf(!TryAcquire(), nameof(Buffer));

    internal void Release()
    {
        if (Interlocked.Decrement(ref _refCount) == 0)
        {
            _file?.Dispose();
            DisposeGuard();
        }
    }

    private void DisposeGuard()
    {
        SemaphoreSlim? guard;
        bool lockTaken = false;
        try
        {
            _spinLock.Enter(ref lockTaken);
            (guard, _guard) = (_guard, null);
        }
        finally
        {
            if (lockTaken)
            {
                _spinLock.Exit();
            }
        }
        guard?.Dispose();
    }

    private SemaphoreSlim EnsureSlowPathInitialized()
    {
        bool lockTaken = false;
        try
        {
            _spinLock.Enter(ref lockTaken);
            // NOTE: checked within the lock so that the guard cannot be re-created once disposed.
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _refCount) == 0, this);
            return _guard ??= new SemaphoreSlim(1, 1);
        }
        finally
        {
            if (lockTaken)
            {
                _spinLock.Exit();
            }
        }
    }

    internal async ValueTask DoPushAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        // NOTE: Either internal access or synchronized Public API access
        var newSize = _stored + data.Length;
        if (newSize > maxInMemorySize)
        {
            if (_file is not FileBackend file)
            {
                _file = file = new FileBackend();
                if (Interlocked.Exchange(ref _inlineBuffer, null) is byte[] inlineBuffer)
                {
                    // NOTE: inline buffer capacity is rounded up to ChunkSize, only first _stored bytes are valid
                    await file.PushAsync(inlineBuffer.AsMemory(0, _stored), cancellationToken).ConfigureAwait(false);
                }
            }
            await file.PushAsync(data, cancellationToken).ConfigureAwait(false);
            _stored = newSize;
        }
        else
        {
            data.Span.CopyTo(EnsureBuffer(ref _inlineBuffer, _stored + data.Length).AsSpan(_stored));
            _stored = newSize;
        }
    }

    public async ValueTask PushAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        // NOTE: Public API access must be synchronized
        var guard = EnsureSlowPathInitialized();
        await guard.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await DoPushAsync(data, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            guard.Release();
        }
    }

    /// <summary>
    /// Synchronous counterpart of <see cref="DoPushAsync" />.
    /// </summary>
    internal void DoPush(ReadOnlyMemory<byte> data)
    {
        var pending = DoPushAsync(data, CancellationToken.None);
        if (!pending.IsCompletedSuccessfully)
        {
            // NOTE: only file backed pushes may complete asynchronously
            pending.AsTask().GetAwaiter().GetResult();
        }
    }

    public void Complete()
        => _file?.TryComplete();

    public async ValueTask CopyToAsync(Stream stream, CancellationToken cancellationToken)
    {
        // NOTE: reference is held for the whole duration of the copy operation.
        Acquire();
        try
        {
            if (_inlineBuffer is byte[] inlineBuffer)
            {
                await stream.WriteAsync(inlineBuffer.AsMemory(0, _stored), cancellationToken).ConfigureAwait(false);
            }
            else if (_file is FileBackend file)
            {
                await file.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Release();
        }
    }

    /// <summary>
    /// Creates readable stream over the buffered data. Returned stream holds a reference to the buffer which is
    /// released once the stream is disposed.
    /// </summary>
    public Stream CreateReadableStream()
    {
        Acquire();
        try
        {
            Stream inner;
            if (_inlineBuffer is byte[] inlineBuffer)
            {
                inner = new MemoryStream(inlineBuffer, 0, _stored, writable: false);
            }
            else if (_file is FileBackend file)
            {
                inner = file.CreateReadableStream();
            }
            else
            {
                inner = new MemoryStream([], writable: false);
            }
            return new ReleasingReadStream(inner, this);
        }
        catch
        {
            Release();
            throw;
        }
    }

    #region disposable

    /// <summary>
    /// Releases the owner reference. Underlying resources are released once all active readers are done.
    /// </summary>
    public void Dispose()
    {
        if (_ownerReleased.TrySet())
        {
            Release();
        }
    }

    #endregion
}