using System.Windows;
using EarPC.App.Dialogs;
using EarPC.Bluetooth;

namespace EarPC.App.Services;

internal sealed class WpfDevicePicker : IDevicePicker
{
    private readonly Window _owner;

    public WpfDevicePicker(Window owner)
    {
        _owner = owner;
    }

    public Task<BluetoothDeviceChoice?> PickDeviceAsync(
        IReadOnlyList<BluetoothDeviceChoice> availableDevices,
        Func<Task<IReadOnlyList<BluetoothDeviceChoice>>> refreshAsync,
        CancellationToken cancellationToken = default)
    {
        return _owner.Dispatcher.InvokeAsync(() =>
        {
            var dialog = new DevicePickerDialog(availableDevices, refreshAsync)
            {
                Owner = _owner
            };

            bool? result = dialog.ShowDialog();
            return result == true ? dialog.SelectedDevice : null;
        }).Task;
    }
}
