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
    public bool IsOpen { get; private set; }

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        if (IsOpen)
        {
            return;
        }

        RfcommDeviceService? service = await RfcommDeviceService.FromIdAsync(Descriptor.DeviceId);
        if (service is null)
        {
            throw new IOException($"Unable to open Bluetooth RFCOMM service for {Descriptor.DeviceName} ({Descriptor.ServiceClassId}).");
        }

        var socket = new StreamSocket();
        try
        {
            try
            {
                await socket.ConnectAsync(
                    service.ConnectionHostName,
                    service.ConnectionServiceName,
                    SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication);
            }
            catch (COMException)
            {
                await socket.ConnectAsync(
                    service.ConnectionHostName,
                    service.ConnectionServiceName,
                    service.ProtectionLevel);
            }

            _service = service;
            _socket = socket;
            _inputStream = socket.InputStream.AsStreamForRead(bufferSize: 4096);
            _outputStream = socket.OutputStream.AsStreamForWrite(bufferSize: 4096);
            IsOpen = true;
        }
        catch
        {
            socket.Dispose();
            service.Dispose();
            throw;
        }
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

    public Task CloseAsync(CancellationToken cancellationToken = default)
    {
        IsOpen = false;

        try { _inputStream?.Dispose(); } catch { }
        try { _outputStream?.Dispose(); } catch { }
        try { _socket?.Dispose(); } catch { }
        try { _service?.Dispose(); } catch { }

        _inputStream = null;
        _outputStream = null;
        _socket = null;
        _service = null;

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        _writeLock.Dispose();
    }
}
