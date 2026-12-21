namespace EarPC.Bluetooth;

public sealed record BluetoothDeviceChoice(
    string DeviceName,
    string BluetoothAddress,
    bool IsConnected,
    IReadOnlyList<BluetoothPortDescriptor> Ports);

public interface IWebBridgeMessenger
{
    void PostJson(string json);
}

public interface IDevicePicker
{
    Task<BluetoothDeviceChoice?> PickDeviceAsync(
        IReadOnlyList<BluetoothDeviceChoice> availableDevices,
        Func<Task<IReadOnlyList<BluetoothDeviceChoice>>> refreshAsync,
        CancellationToken cancellationToken = default);
}
