using System.Runtime.CompilerServices;
using Tmds.DBus;

[assembly: InternalsVisibleTo("Tmds.DBus.Emit")]

namespace EarPC.Linux.Bluetooth.DBus;

[DBusInterface("org.freedesktop.DBus")]
public interface IDBusDaemon : IDBusObject
{
    Task<IDisposable> WatchNameOwnerChangedAsync(Action<(string name, string oldOwner, string newOwner)> handler, Action<Exception>? onError = null);
}

[DBusInterface("org.freedesktop.DBus.ObjectManager")]
public interface IObjectManager : IDBusObject
{
    Task<IDictionary<ObjectPath, IDictionary<string, IDictionary<string, object>>>> GetManagedObjectsAsync();
    Task<IDisposable> WatchInterfacesAddedAsync(Action<(ObjectPath objectPath, IDictionary<string, IDictionary<string, object>> interfaces)> handler, Action<Exception>? onError = null);
    Task<IDisposable> WatchInterfacesRemovedAsync(Action<(ObjectPath objectPath, string[] interfaces)> handler, Action<Exception>? onError = null);
}

[DBusInterface("org.bluez.Device1")]
public interface IDevice1 : IDBusObject
{
    Task ConnectProfileAsync(string uuid);
    Task DisconnectProfileAsync(string uuid);
    Task ConnectAsync();
    Task DisconnectAsync();
    Task<object> GetAsync(string prop);
    Task<IDictionary<string, object>> GetAllAsync();
}

[DBusInterface("org.bluez.ProfileManager1")]
public interface IProfileManager1 : IDBusObject
{
    Task RegisterProfileAsync(ObjectPath profile, string uuid, IDictionary<string, object> options);
    Task UnregisterProfileAsync(ObjectPath profile);
}

[DBusInterface("org.bluez.Profile1")]
public interface IProfile1 : IDBusObject
{
    Task ReleaseAsync();
    Task NewConnectionAsync(ObjectPath device, CloseSafeHandle fd, IDictionary<string, object> fdProperties);
    Task RequestDisconnectionAsync(ObjectPath device);
}
