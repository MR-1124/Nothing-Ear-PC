using System.Collections.Concurrent;
using EarPC.Linux.Bluetooth.DBus;
using Tmds.DBus;

namespace EarPC.Linux.Bluetooth;

/// <summary>
/// Exports an unprivileged <c>org.bluez.Profile1</c> D-Bus object for one RFCOMM UUID,
/// handing incoming Unix file descriptors from <c>NewConnection</c> to pending <c>OpenAsync</c> waiters.
/// </summary>
internal sealed class BlueZProfileHandler : IProfile1
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<CloseSafeHandle>> _pendingWaiters =
        new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Action> _disconnectionCallbacks =
        new(StringComparer.Ordinal);

    public BlueZProfileHandler(ObjectPath objectPath, Guid serviceUuid)
    {
        ObjectPath = objectPath;
        ServiceUuid = serviceUuid;
    }

    public ObjectPath ObjectPath { get; }
    public Guid ServiceUuid { get; }
    public bool IsReleased { get; private set; }

    public Task<CloseSafeHandle> ExpectConnectionAsync(ObjectPath devicePath, CancellationToken cancellationToken)
    {
        var key = devicePath.ToString();
        var tcs = new TaskCompletionSource<CloseSafeHandle>(TaskCreationOptions.RunContinuationsAsynchronously);

        if (_pendingWaiters.TryRemove(key, out var stale))
        {
            stale.TrySetCanceled();
        }

        _pendingWaiters[key] = tcs;

        if (cancellationToken.CanBeCanceled)
        {
            var reg = cancellationToken.Register(() =>
            {
                if (_pendingWaiters.TryRemove(key, out var removed))
                {
                    removed.TrySetCanceled(cancellationToken);
                }
            });

            tcs.Task.ContinueWith(
                static (_, state) => ((CancellationTokenRegistration)state!).Dispose(),
                reg,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        return tcs.Task;
    }

    public void CancelPendingWaiter(ObjectPath devicePath, Exception? exception = null)
    {
        var key = devicePath.ToString();
        if (_pendingWaiters.TryRemove(key, out var tcs))
        {
            if (exception is not null)
            {
                tcs.TrySetException(exception);
            }
            else
            {
                tcs.TrySetCanceled();
            }
        }
    }

    public void SetDisconnectionCallback(ObjectPath devicePath, Action callback)
    {
        _disconnectionCallbacks[devicePath.ToString()] = callback;
    }

    public void ClearDisconnectionCallback(ObjectPath devicePath)
    {
        _disconnectionCallbacks.TryRemove(devicePath.ToString(), out _);
    }

    public Task ReleaseAsync()
    {
        IsReleased = true;
        foreach (var key in _pendingWaiters.Keys)
        {
            if (_pendingWaiters.TryRemove(key, out var waiter))
            {
                waiter.TrySetCanceled();
            }
        }

        foreach (var callback in _disconnectionCallbacks.Values)
        {
            try
            {
                callback();
            }
            catch
            {
                // Ignore teardown callback exceptions.
            }
        }

        _disconnectionCallbacks.Clear();
        return Task.CompletedTask;
    }

    public Task NewConnectionAsync(ObjectPath device, CloseSafeHandle fd, IDictionary<string, object> fdProperties)
    {
        var key = device.ToString();
        if (_pendingWaiters.TryRemove(key, out var waiter))
        {
            if (!waiter.TrySetResult(fd))
            {
                fd.Dispose();
            }
        }
        else
        {
            // No active opener is waiting for this FD; dispose immediately to avoid FD leaks.
            fd.Dispose();
        }

        return Task.CompletedTask;
    }

    public Task RequestDisconnectionAsync(ObjectPath device)
    {
        if (_disconnectionCallbacks.TryRemove(device.ToString(), out var callback))
        {
            try
            {
                callback();
            }
            catch
            {
                // Ignore listener cleanup errors.
            }
        }

        return Task.CompletedTask;
    }
}
