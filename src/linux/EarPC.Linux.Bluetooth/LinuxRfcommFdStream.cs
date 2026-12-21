using System.Runtime.InteropServices;

namespace EarPC.Linux.Bluetooth;

/// <summary>
/// Full-duplex non-blocking POSIX poll + read/write stream wrapping a Unix socket SafeHandle
/// received from BlueZ <c>Profile1.NewConnection</c>. Uses <see cref="SafeHandle.DangerousAddRef"/>
/// around every syscall so concurrent <see cref="Dispose"/> calls cannot race on reused descriptors.
/// </summary>
internal sealed class LinuxRfcommFdStream : IDisposable, IAsyncDisposable
{
    private const short PollIn = 0x0001;
    private const short PollOut = 0x0004;
    private const short PollErr = 0x0008;
    private const short PollHup = 0x0010;
    private const short PollNval = 0x0020;

    private const int EIntr = 4;
    private const int EAgain = 11;
    private const int PollIntervalMs = 150;
    private const int WriteTimeoutMs = 10_000;

    private readonly SafeHandle _handle;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _disposed;

    public LinuxRfcommFdStream(SafeHandle handle)
    {
        _handle = handle ?? throw new ArgumentNullException(nameof(handle));
        if (_handle.IsInvalid || _handle.IsClosed)
        {
            throw new ArgumentException("Bluetooth RFCOMM file descriptor is invalid or closed.", nameof(handle));
        }
    }

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0 || _handle.IsClosed;

    public Task<int> ReadAsync(byte[] buffer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (buffer.Length == 0)
        {
            return Task.FromResult(0);
        }

        if (IsDisposed)
        {
            return Task.FromResult(0);
        }

        return Task.Run(() => BlockingPollRead(buffer, cancellationToken), cancellationToken);
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        if (data.IsEmpty)
        {
            return;
        }

        ThrowIfDisposed();

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await Task.Run(() => BlockingPollWrite(data, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private int BlockingPollRead(byte[] buffer, CancellationToken ct)
    {
        var refAdded = false;
        try
        {
            _handle.DangerousAddRef(ref refAdded);
            var fd = _handle.DangerousGetHandle().ToInt32();

            while (!ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
            {
                var pfd = new PollFd
                {
                    Fd = fd,
                    Events = PollIn,
                    Revents = 0
                };

                var pollResult = NativeMethods.poll(ref pfd, 1, PollIntervalMs);
                if (pollResult < 0)
                {
                    var err = Marshal.GetLastPInvokeError();
                    if (err == EIntr)
                    {
                        continue;
                    }

                    throw new IOException($"RFCOMM poll failed with errno {err}.");
                }

                if (pollResult == 0)
                {
                    continue;
                }

                if ((pfd.Revents & (PollErr | PollNval)) != 0)
                {
                    throw new IOException($"Bluetooth RFCOMM socket error during read (revents=0x{pfd.Revents:X}).");
                }

                if ((pfd.Revents & PollIn) != 0)
                {
                    var bytesRead = NativeMethods.read(fd, buffer, (nuint)buffer.Length);
                    if (bytesRead > 0)
                    {
                        return (int)bytesRead;
                    }

                    if (bytesRead == 0)
                    {
                        return 0;
                    }

                    var err = Marshal.GetLastPInvokeError();
                    if (err is EIntr or EAgain)
                    {
                        continue;
                    }

                    throw new IOException($"Bluetooth RFCOMM read failed with errno {err}.");
                }

                if ((pfd.Revents & PollHup) != 0)
                {
                    return 0;
                }
            }

            ct.ThrowIfCancellationRequested();
            return 0;
        }
        catch (ObjectDisposedException)
        {
            return 0;
        }
        finally
        {
            if (refAdded)
            {
                _handle.DangerousRelease();
            }
        }
    }

    private unsafe void BlockingPollWrite(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        var refAdded = false;
        try
        {
            _handle.DangerousAddRef(ref refAdded);
            var fd = _handle.DangerousGetHandle().ToInt32();
            var span = data.Span;
            var offset = 0;
            var deadlineTick = Environment.TickCount64 + WriteTimeoutMs;

            while (offset < span.Length)
            {
                ct.ThrowIfCancellationRequested();
                ThrowIfDisposed();

                if (Environment.TickCount64 >= deadlineTick)
                {
                    throw new IOException("Timed out writing to Bluetooth RFCOMM socket.");
                }

                var pfd = new PollFd
                {
                    Fd = fd,
                    Events = PollOut,
                    Revents = 0
                };

                var pollResult = NativeMethods.poll(ref pfd, 1, PollIntervalMs);
                if (pollResult < 0)
                {
                    var err = Marshal.GetLastPInvokeError();
                    if (err == EIntr)
                    {
                        continue;
                    }

                    throw new IOException($"RFCOMM write poll failed with errno {err}.");
                }

                if (pollResult == 0)
                {
                    continue;
                }

                if ((pfd.Revents & (PollErr | PollHup | PollNval)) != 0)
                {
                    throw new IOException("Bluetooth RFCOMM socket closed while writing.");
                }

                fixed (byte* ptr = &span[offset])
                {
                    var written = NativeMethods.write(fd, ptr, (nuint)(span.Length - offset));
                    if (written > 0)
                    {
                        offset += (int)written;
                        deadlineTick = Environment.TickCount64 + WriteTimeoutMs;
                        continue;
                    }

                    var err = Marshal.GetLastPInvokeError();
                    if (err is EIntr or EAgain)
                    {
                        continue;
                    }

                    throw new IOException($"Bluetooth RFCOMM write failed with errno {err}.");
                }
            }
        }
        catch (ObjectDisposedException ex)
        {
            throw new IOException("Bluetooth RFCOMM socket was closed.", ex);
        }
        finally
        {
            if (refAdded)
            {
                _handle.DangerousRelease();
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (IsDisposed)
        {
            throw new IOException("Bluetooth RFCOMM socket is closed.");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _handle.Dispose();
        // Do not dispose _writeLock here: an in-flight WriteAsync may still hold/release it
        // (SemaphoreSlim holds no unmanaged handle unless AvailableWaitHandle is accessed).
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd
    {
        public int Fd;
        public short Events;
        public short Revents;
    }

    private static class NativeMethods
    {
        [DllImport("libc", SetLastError = true)]
        public static extern int poll(ref PollFd fds, nuint nfds, int timeout);

        [DllImport("libc", SetLastError = true)]
        public static extern nint read(int fd, byte[] buf, nuint count);

        [DllImport("libc", SetLastError = true)]
        public static extern unsafe nint write(int fd, byte* buf, nuint count);
    }
}
