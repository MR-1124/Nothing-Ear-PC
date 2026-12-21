using EarPC.Bluetooth;

namespace EarPC.Linux.Bluetooth;

/// <summary>
/// Watches BlueZ paired/remembered devices via a 3-second polling timer (and optional D-Bus
/// immediate wakeups) to trigger background RFCOMM connection once a remembered headset connects.
/// </summary>
public sealed class BlueZConnectionMonitor : IAsyncDisposable
{
    private readonly SerialBridgeHost _serialBridge;
    private readonly Func<AppSettings> _getSettings;
    private readonly Func<bool> _canAttemptAutoConnect;
    private readonly Func<BluetoothDeviceChoice, RememberedBluetoothDevice, Task> _onAutoConnectReady;
    private readonly AutoConnectStateTracker _tracker = new();
    private readonly SemaphoreSlim _wakeSignal = new(0, 8);
    private readonly CancellationTokenSource _cts = new();

    private Task? _loopTask;

    public BlueZConnectionMonitor(
        SerialBridgeHost serialBridge,
        Func<AppSettings> getSettings,
        Func<bool> canAttemptAutoConnect,
        Func<BluetoothDeviceChoice, RememberedBluetoothDevice, Task> onAutoConnectReady)
    {
        _serialBridge = serialBridge;
        _getSettings = getSettings;
        _canAttemptAutoConnect = canAttemptAutoConnect;
        _onAutoConnectReady = onAutoConnectReady;
    }

    public void Start()
    {
        if (_loopTask is not null)
        {
            return;
        }

        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public void NotifyDeviceDisconnectedManually(string? bluetoothAddress)
    {
        if (!string.IsNullOrWhiteSpace(bluetoothAddress))
        {
            _tracker.SuppressUntilDisconnect(bluetoothAddress);
        }
    }

    public void NotifyDeviceAuthorized(string? bluetoothAddress)
    {
        if (!string.IsNullOrWhiteSpace(bluetoothAddress))
        {
            _tracker.ClearSuppression(bluetoothAddress);
        }
    }

    public void WakeNow()
    {
        try
        {
            if (_wakeSignal.CurrentCount == 0)
            {
                _wakeSignal.Release();
            }
        }
        catch
        {
            // Ignore semaphore full / disposed races.
        }
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using (var iterCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    var delayTask = Task.Delay(TimeSpan.FromSeconds(3), iterCts.Token);
                    var wakeTask = _wakeSignal.WaitAsync(iterCts.Token);
                    await Task.WhenAny(delayTask, wakeTask).ConfigureAwait(false);
                    await iterCts.CancelAsync().ConfigureAwait(false);
                }
                ct.ThrowIfCancellationRequested();

                var settings = _getSettings();
                if (!settings.AutoConnectRemembered ||
                    settings.RememberedDevices.Count == 0 ||
                    _serialBridge.HasOpenPorts ||
                    !_canAttemptAutoConnect())
                {
                    continue;
                }

                var snapshot = settings.RememberedDevices
                    .Where(d => !string.IsNullOrWhiteSpace(d.BluetoothAddress) && !string.IsNullOrWhiteSpace(d.Sku))
                    .OrderByDescending(d => d.LastConnectedUtc)
                    .ToList();

                foreach (var remembered in snapshot)
                {
                    ct.ThrowIfCancellationRequested();

                    BluetoothDeviceChoice? connectedChoice = null;
                    try
                    {
                        connectedChoice = await _serialBridge
                            .FindConnectedDeviceChoiceAsync(remembered.BluetoothAddress, ct)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        continue;
                    }

                    if (!_tracker.ShouldAttempt(
                        remembered.BluetoothAddress,
                        connectedChoice is not null,
                        out var needsSettleDelay) ||
                        connectedChoice is null)
                    {
                        continue;
                    }

                    if (needsSettleDelay)
                    {
                        await Task.Delay(1200, ct).ConfigureAwait(false);
                    }

                    if (_serialBridge.HasOpenPorts || !_canAttemptAutoConnect())
                    {
                        break;
                    }

                    _tracker.MarkAttempted(remembered.BluetoothAddress);
                    await _onAutoConnectReady(connectedChoice, remembered).ConfigureAwait(false);
                    break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Keep monitor loop alive across transient D-Bus/UI exceptions.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loopTask is not null)
        {
            try
            {
                await _loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ignore
            }
        }

        _cts.Dispose();
        _wakeSignal.Dispose();
    }
}
