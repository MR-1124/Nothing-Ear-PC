using System.IO;
using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;

namespace EarPC.Bluetooth;

/// <summary>
/// Native Windows Bluetooth Classic RFCOMM transport backed by WinRT RfcommDeviceService and StreamSocket.
/// </summary>
public sealed class WinRtRfcommTransport : IBluetoothSerialTransport
{
    public async Task<IReadOnlyList<BluetoothPortDescriptor>> DiscoverPairedPortsAsync(
        IReadOnlyCollection<Guid> serviceClassIds,
        CancellationToken cancellationToken = default)
    {
        var results = new List<BluetoothPortDescriptor>();
        var seenDeviceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Guid serviceUuid in serviceClassIds.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();

            RfcommServiceId rfcommId = RfcommServiceId.FromUuid(serviceUuid);
            string selector = RfcommDeviceService.GetDeviceSelector(rfcommId);
            DeviceInformationCollection devices = await DeviceInformation.FindAllAsync(selector);

            foreach (DeviceInformation info in devices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!seenDeviceIds.Add(info.Id))
                {
                    continue;
                }

                try
                {
                    using RfcommDeviceService? service = await RfcommDeviceService.FromIdAsync(info.Id);
                    if (service?.Device is null)
                    {
                        continue;
                    }

                    BluetoothDevice btDevice = service.Device;
                    string address = FormatBluetoothAddress(btDevice.BluetoothAddress);
                    bool isConnected = btDevice.ConnectionStatus == BluetoothConnectionStatus.Connected;
                    string name = string.IsNullOrWhiteSpace(btDevice.Name) ? info.Name : btDevice.Name;

                    results.Add(new BluetoothPortDescriptor(
                        PortId: $"{address}_{serviceUuid:N}",
                        DeviceId: info.Id,
                        DeviceName: name,
                        BluetoothAddress: address,
                        ServiceClassId: serviceUuid,
                        IsConnected: isConnected));
                }
                catch (Exception)
                {
                    // Skip inaccessible/stale cached RFCOMM endpoints without failing discovery
                }
            }
        }

        return results
            .OrderByDescending(p => p.IsConnected)
            .ThenBy(p => p.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public Task<IBluetoothSerialPort> CreatePortAsync(
        BluetoothPortDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IBluetoothSerialPort port = new WinRtRfcommPort(descriptor);
        return Task.FromResult(port);
    }

    public async Task<bool> IsDeviceConnectedAsync(string bluetoothAddress, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryParseBluetoothAddress(bluetoothAddress, out ulong rawAddress))
        {
            return false;
        }

        try
        {
            using BluetoothDevice? device = await BluetoothDevice.FromBluetoothAddressAsync(rawAddress);
            return device is not null && device.ConnectionStatus == BluetoothConnectionStatus.Connected;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseBluetoothAddress(string formatted, out ulong address)
    {
        address = 0;
        if (string.IsNullOrWhiteSpace(formatted))
        {
            return false;
        }

        string hex = formatted.Replace(":", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .Trim();
        return hex.Length == 12 && ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out address);
    }

    public static string FormatBluetoothAddress(ulong address)
    {
        Span<byte> bytes = stackalloc byte[6];
        for (int i = 0; i < 6; i++)
        {
            bytes[5 - i] = (byte)((address >> (i * 8)) & 0xFF);
        }
        return $"{bytes[0]:X2}:{bytes[1]:X2}:{bytes[2]:X2}:{bytes[3]:X2}:{bytes[4]:X2}:{bytes[5]:X2}";
    }
}

internal sealed class WinRtRfcommPort : IBluetoothSerialPort
{
    private const int ConnectTimeoutMs = 10000;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private RfcommDeviceService? _service;
    private StreamSocket? _socket;
    private Stream? _inputStream;
    private Stream? _outputStream;

    public WinRtRfcommPort(BluetoothPortDescriptor descriptor)
    {
        Descriptor = descriptor;
    }

    public BluetoothPortDescriptor Descriptor { get; }
    public bool IsOpen
    {
        get => Volatile.Read(ref _isOpen);
        private set => Volatile.Write(ref _isOpen, value);
    }
    private bool _isOpen;

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        if (IsOpen)
        {
            return;
        }

        RfcommDeviceService? service = await RfcommDeviceService.FromIdAsync(Descriptor.DeviceId);
        if (service is null)
        {
            throw new IOException($"Unable to access Bluetooth RFCOMM service for {Descriptor.DeviceName}. Try toggling Bluetooth off/on or re-pairing in Windows Settings.");
        }

        StreamSocket socket = new();
        try
        {
            try
            {
                await ConnectWithTimeoutAsync(
                    socket,
                    service.ConnectionHostName,
                    service.ConnectionServiceName,
                    SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication,
                    cancellationToken);
            }
            catch (COMException)
            {
                socket.Dispose();
                socket = new StreamSocket();
                await ConnectWithTimeoutAsync(
                    socket,
                    service.ConnectionHostName,
                    service.ConnectionServiceName,
                    service.ProtectionLevel,
                    cancellationToken);
            }

            _service = service;
            _socket = socket;
            _inputStream = socket.InputStream.AsStreamForRead(bufferSize: 4096);
            _outputStream = socket.OutputStream.AsStreamForWrite(bufferSize: 0);
            IsOpen = true;
        }
        catch (COMException ex)
        {
            socket.Dispose();
            service.Dispose();
            throw new IOException(FormatConnectError(Descriptor.DeviceName, ex), ex);
        }
        catch (TimeoutException)
        {
            socket.Dispose();
            service.Dispose();
            throw new IOException(
                $"Timed out connecting to {Descriptor.DeviceName} over Bluetooth. " +
                "Make sure the earbuds are out of the case, connected to this PC, and not held by another app.");
        }
        catch
        {
            socket.Dispose();
            service.Dispose();
            throw;
        }
    }

    private static async Task ConnectWithTimeoutAsync(
        StreamSocket socket,
        Windows.Networking.HostName hostName,
        string serviceName,
        SocketProtectionLevel protectionLevel,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ConnectTimeoutMs);

        Task connectTask = socket.ConnectAsync(hostName, serviceName, protectionLevel).AsTask();
        var cancelTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = timeoutCts.Token.Register(() => cancelTcs.TrySetResult());

        Task finished = await Task.WhenAny(connectTask, cancelTcs.Task);
        if (finished != connectTask)
        {
            _ = connectTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            // Dispose/abort pending WinRT socket connect when cancelled or timed out
            try { socket.Dispose(); } catch { }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException();
        }

        await connectTask;
    }

    private static string FormatConnectError(string deviceName, COMException ex)
    {
        return unchecked((uint)ex.HResult) switch
        {
            0x80072740 => $"Bluetooth port for {deviceName} is already in use (0x80072740). Close any other Nothing/CMF companion app or tray instance and try again.",
            0x8007274D or 0x8007274C or 0x80072743 or 0x80072751 or 0x80070490 or 0x8007048F =>
                $"Could not reach {deviceName} over Bluetooth (0x{ex.HResult:X8}). Keep the earbuds out of the case and ensure they are actively connected in Windows Bluetooth Settings.",
            0x80070005 => $"Windows denied Bluetooth access for {deviceName} (0x80070005). Check Windows Privacy -> Bluetooth permissions or re-pair the device.",
            _ => $"Could not connect to {deviceName} over Bluetooth RFCOMM (0x{ex.HResult:X8}). Make sure the device is connected and close any other Nothing/CMF companion app using it."
        };
    }

    public async Task<int> ReadAsync(byte[] buffer, CancellationToken cancellationToken = default)
    {
        Stream? input = _inputStream;
        if (!IsOpen || input is null)
        {
            return 0;
        }

        return await input.ReadAsync(buffer.AsMemory(), cancellationToken);
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            Stream? output = _outputStream;
            if (!IsOpen || output is null)
            {
                throw new IOException("Bluetooth serial port is not open.");
            }

            await output.WriteAsync(data, cancellationToken);
            await output.FlushAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        IsOpen = false;
        await _writeLock.WaitAsync(CancellationToken.None);
        try
        {
            try { _inputStream?.Dispose(); } catch { }
            try { _outputStream?.Dispose(); } catch { }
            try { _socket?.Dispose(); } catch { }
            try { _service?.Dispose(); } catch { }

            _inputStream = null;
            _outputStream = null;
            _socket = null;
            _service = null;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        _writeLock.Dispose();
    }
}
