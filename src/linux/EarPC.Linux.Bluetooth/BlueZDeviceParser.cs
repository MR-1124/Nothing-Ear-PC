using EarPC.Bluetooth;
using Tmds.DBus;

namespace EarPC.Linux.Bluetooth;

public sealed record BlueZAdapterInfo(
    string ObjectPath,
    string Address,
    string Alias,
    bool Powered);

public sealed record BlueZManagedSnapshot(
    IReadOnlyList<BlueZAdapterInfo> Adapters,
    IReadOnlyList<BluetoothPortDescriptor> Ports,
    IReadOnlyDictionary<string, bool> DeviceConnectionByAddress);

/// <summary>
/// Pure parser converting BlueZ <c>org.freedesktop.DBus.ObjectManager</c> dictionaries into
/// <see cref="BluetoothPortDescriptor"/> endpoints and adapter diagnostics.
/// </summary>
public static class BlueZDeviceParser
{
    public static BlueZManagedSnapshot ParseManagedObjects(
        IDictionary<ObjectPath, IDictionary<string, IDictionary<string, object>>> managedObjects,
        IReadOnlyCollection<Guid> requestedServiceUuids)
    {
        var adapters = new List<BlueZAdapterInfo>();
        var ports = new List<BluetoothPortDescriptor>();
        var connectionByAddress = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var normalizedTargets = requestedServiceUuids
            .Distinct()
            .ToArray();

        foreach (var (objectPath, interfaces) in managedObjects)
        {
            var pathString = objectPath.ToString();

            if (interfaces.TryGetValue("org.bluez.Adapter1", out var adapterProps))
            {
                var address = ReadString(adapterProps, "Address");
                var alias = ReadString(adapterProps, "Alias");
                var powered = ReadBool(adapterProps, "Powered");
                adapters.Add(new BlueZAdapterInfo(pathString, address, alias, powered));
            }

            if (interfaces.TryGetValue("org.bluez.Device1", out var deviceProps))
            {
                var address = ReadString(deviceProps, "Address").Trim().ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(address))
                {
                    continue;
                }

                var connected = ReadBool(deviceProps, "Connected");
                if (connectionByAddress.TryGetValue(address, out var prevConnected))
                {
                    connectionByAddress[address] = prevConnected || connected;
                }
                else
                {
                    connectionByAddress[address] = connected;
                }

                var paired = ReadBool(deviceProps, "Paired");
                if (!paired)
                {
                    continue;
                }

                var name = ReadString(deviceProps, "Name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = ReadString(deviceProps, "Alias");
                }
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = address;
                }

                var deviceUuids = ReadUuidSet(deviceProps);
                foreach (var targetUuid in normalizedTargets)
                {
                    if (!deviceUuids.Contains(targetUuid))
                    {
                        continue;
                    }

                    ports.Add(new BluetoothPortDescriptor(
                        PortId: $"{address}_{targetUuid:N}",
                        DeviceId: pathString,
                        DeviceName: name,
                        BluetoothAddress: address,
                        ServiceClassId: targetUuid,
                        IsConnected: connected));
                }
            }
        }

        var orderedPorts = ports
            .GroupBy(p => p.PortId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(p => p.IsConnected).First())
            .OrderByDescending(p => p.IsConnected)
            .ThenBy(p => p.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new BlueZManagedSnapshot(adapters, orderedPorts, connectionByAddress);
    }

    public static string MapDBusException(string deviceName, DBusException ex)
    {
        return ex.ErrorName switch
        {
            "org.bluez.Error.NotReady" =>
                "Bluetooth adapter is turned off or not ready. Enable Bluetooth in your desktop settings and retry.",
            "org.bluez.Error.AlreadyConnected" =>
                $"{deviceName} already has an active RFCOMM connection held by another process.",
            "org.bluez.Error.InProgress" =>
                $"A Bluetooth connection attempt to {deviceName} is already in progress. Wait a few seconds and retry.",
            "org.bluez.Error.AuthenticationFailed" or "org.bluez.Error.AuthenticationRejected" =>
                $"Bluetooth authentication failed for {deviceName}. Try forgetting and re-pairing the earbuds.",
            "org.bluez.Error.DoesNotExist" =>
                $"{deviceName} is no longer registered with BlueZ or does not expose the Nothing/FastPair RFCOMM service.",
            "org.bluez.Error.Failed" =>
                $"BlueZ could not connect to {deviceName} ({ex.ErrorMessage}). Keep the earbuds out of the case, connected for audio, and not held by another app.",
            "org.freedesktop.DBus.Error.AccessDenied" =>
                "D-Bus denied access to BlueZ. Verify your user has permission to talk to org.bluez on the system bus.",
            "org.freedesktop.DBus.Error.ServiceUnknown" or "org.freedesktop.DBus.Error.NameHasNoOwner" =>
                "BlueZ daemon (bluetoothd) is not running on the system D-Bus. Start the bluetooth service (e.g. sudo systemctl start bluetooth).",
            _ =>
                $"Bluetooth error ({ex.ErrorName}) connecting to {deviceName}: {ex.ErrorMessage}"
        };
    }

    private static HashSet<Guid> ReadUuidSet(IDictionary<string, object> props)
    {
        var set = new HashSet<Guid>();
        if (!props.TryGetValue("UUIDs", out var raw) || raw is not IEnumerable<string> strings)
        {
            return set;
        }

        foreach (var item in strings)
        {
            if (Guid.TryParse(item, out var parsed))
            {
                set.Add(parsed);
            }
        }

        return set;
    }

    private static string ReadString(IDictionary<string, object> props, string key)
    {
        return props.TryGetValue(key, out var raw) && raw is string s ? s : string.Empty;
    }

    private static bool ReadBool(IDictionary<string, object> props, string key)
    {
        return props.TryGetValue(key, out var raw) && raw is bool b && b;
    }
}
