namespace EarPC.Bluetooth;

public sealed record BluetoothPortDescriptor(
    string PortId,
    string DeviceId,
    string DeviceName,
    string BluetoothAddress,
    Guid ServiceClassId,
    bool IsConnected);

public interface IBluetoothSerialPort : IAsyncDisposable
{
    BluetoothPortDescriptor Descriptor { get; }
    bool IsOpen { get; }

    Task OpenAsync(CancellationToken cancellationToken = default);
    Task<int> ReadAsync(byte[] buffer, CancellationToken cancellationToken = default);
    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
    Task CloseAsync(CancellationToken cancellationToken = default);
}

public interface IBluetoothSerialTransport
{
    Task<IReadOnlyList<BluetoothPortDescriptor>> DiscoverPairedPortsAsync(
        IReadOnlyCollection<Guid> serviceClassIds,
        CancellationToken cancellationToken = default);

    Task<IBluetoothSerialPort> CreatePortAsync(
        BluetoothPortDescriptor descriptor,
        CancellationToken cancellationToken = default);
}
