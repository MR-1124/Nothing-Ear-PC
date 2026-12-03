using System.Collections.Concurrent;
using EarPC.Bluetooth;
using EarPC.Linux.Bluetooth.DBus;
using Tmds.DBus;

namespace EarPC.Linux.Bluetooth;

/// <summary>
/// Native Linux Bluetooth Classic RFCOMM transport backed by BlueZ 5 over D-Bus
/// (<c>org.freedesktop.DBus.ObjectManager</c>, <c>org.bluez.ProfileManager1</c>, and <c>org.bluez.Device1</c>).
/// </summary>
public sealed class BlueZTransport : IBluetoothSerialTransport, IAsyncDisposable
{
    private const string BlueZService = "org.bluez";
    private const int ConnectTimeoutMs = 10_000;

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, BlueZProfileHandler> _profiles = new();
    private readonly string _profilePrefix = $"/io/earpc/bluez/p{Environment.ProcessId}";
    private readonly string _serviceName;
    private readonly string? _systemBusAddressOverride;

    private Connection? _systemConnection;
    private string? _localBusName;
    private bool _ownsConnection;

    internal string? LocalBusName => _localBusName;

    public BlueZTransport(
        Connection? connection = null,
        string serviceName = BlueZService,
        string? systemBusAddressOverride = null)
    {
        _systemConnection = connection;
        _serviceName = string.IsNullOrWhiteSpace(serviceName) ? BlueZService : serviceName;
        _systemBusAddressOverride = string.IsNullOrWhiteSpace(systemBusAddressOverride) ? null : systemBusAddressOverride;
    }

    public async Task<IReadOnlyList<BluetoothPortDescriptor>> DiscoverPairedPortsAsync(
        IReadOnlyCollection<Guid> serviceClassIds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var conn = await EnsureSystemConnectionAsync().ConfigureAwait(false);
            var objectManager = conn.CreateProxy<IObjectManager>(_serviceName, ObjectPath.Root);
            var objects = await objectManager.GetManagedObjectsAsync().ConfigureAwait(false);
            var snapshot = BlueZDeviceParser.ParseManagedObjects(objects, serviceClassIds);
            return snapshot.Ports;
        }
        catch (DBusException ex)
        {
            throw new IOException(BlueZDeviceParser.MapDBusException("BlueZ", ex), ex);
        }
    }

    public async Task<bool> IsDeviceConnectedAsync(string bluetoothAddress, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(bluetoothAddress))
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var conn = await EnsureSystemConnectionAsync().ConfigureAwait(false);
            var objectManager = conn.CreateProxy<IObjectManager>(_serviceName, ObjectPath.Root);
            var objects = await objectManager.GetManagedObjectsAsync().ConfigureAwait(false);
            var snapshot = BlueZDeviceParser.ParseManagedObjects(
                objects,
                [BluetoothProtocolConstants.NothingSppServiceUuid, BluetoothProtocolConstants.FastPairServiceUuid]);

            return snapshot.DeviceConnectionByAddress.TryGetValue(bluetoothAddress.Trim(), out var connected) && connected;
        }
        catch
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<BlueZAdapterInfo>> GetAdaptersAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var conn = await EnsureSystemConnectionAsync().ConfigureAwait(false);
            var objectManager = conn.CreateProxy<IObjectManager>(_serviceName, ObjectPath.Root);
            var objects = await objectManager.GetManagedObjectsAsync().ConfigureAwait(false);
            var snapshot = BlueZDeviceParser.ParseManagedObjects(objects, []);
            return snapshot.Adapters;
        }
        catch
        {
            return Array.Empty<BlueZAdapterInfo>();
        }
    }

    public Task<IBluetoothSerialPort> CreatePortAsync(
        BluetoothPortDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IBluetoothSerialPort port = new BlueZRfcommPort(this, descriptor);
        return Task.FromResult(port);
    }

    internal async Task<(LinuxRfcommFdStream Stream, BlueZProfileHandler Profile)> OpenProfileStreamAsync(
        BluetoothPortDescriptor descriptor,
        Action onRemoteDisconnect,
        CancellationToken cancellationToken)
    {
        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var conn = await EnsureSystemConnectionAsync().ConfigureAwait(false);
            var profile = await EnsureProfileRegisteredAsync(conn, descriptor.ServiceClassId).ConfigureAwait(false);

            var devicePath = new ObjectPath(descriptor.DeviceId);
            var deviceProxy = conn.CreateProxy<IDevice1>(_serviceName, devicePath);
            var uuidString = descriptor.ServiceClassId.ToString("D");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ConnectTimeoutMs);

            var fdTask = profile.ExpectConnectionAsync(devicePath, timeoutCts.Token);

            try
            {
                try
                {
                    await deviceProxy.ConnectProfileAsync(uuidString).WaitAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (DBusException ex) when (ex.ErrorName == "org.bluez.Error.InProgress")
                {
                    await Task.Delay(550, timeoutCts.Token).ConfigureAwait(false);
                    await deviceProxy.ConnectProfileAsync(uuidString).WaitAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (DBusException ex) when (ex.ErrorName == "org.bluez.Error.AlreadyConnected")
                {
                    await BestEffortDisconnectProfileAsync(descriptor).ConfigureAwait(false);
                    await Task.Delay(250, timeoutCts.Token).ConfigureAwait(false);
                    await deviceProxy.ConnectProfileAsync(uuidString).WaitAsync(timeoutCts.Token).ConfigureAwait(false);
                }

                var fd = await fdTask.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
                profile.SetDisconnectionCallback(devicePath, onRemoteDisconnect);
                return (new LinuxRfcommFdStream(fd), profile);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                profile.CancelPendingWaiter(devicePath);
                throw new IOException(
                    $"Timed out connecting to {descriptor.DeviceName} over BlueZ RFCOMM. " +
                    "Make sure the earbuds are out of the case, connected to this PC, and not held by another app.");
            }
            catch (DBusException ex)
            {
                var mapped = new IOException(BlueZDeviceParser.MapDBusException(descriptor.DeviceName, ex), ex);
                profile.CancelPendingWaiter(devicePath, mapped);
                throw mapped;
            }
            catch
            {
                profile.CancelPendingWaiter(devicePath);
                throw;
            }
        }
        finally
        {
            _connectLock.Release();
        }
    }

    internal async Task BestEffortDisconnectProfileAsync(BluetoothPortDescriptor descriptor)
    {
        try
        {
            var conn = await EnsureSystemConnectionAsync().ConfigureAwait(false);
            var deviceProxy = conn.CreateProxy<IDevice1>(_serviceName, new ObjectPath(descriptor.DeviceId));
            await deviceProxy.DisconnectProfileAsync(descriptor.ServiceClassId.ToString("D"))
                .WaitAsync(TimeSpan.FromMilliseconds(1500))
                .ConfigureAwait(false);
        }
        catch
        {
            // Device may already be disconnected or sleeping in the charging case.
        }
    }

    internal static Connection CreateExplicitSystemConnection(string? addressOverride = null)
    {
        var address = string.IsNullOrWhiteSpace(addressOverride) ? Address.System : addressOverride;
        if (string.IsNullOrWhiteSpace(address))
        {
            throw new IOException(
                "System D-Bus socket address is unavailable (DBUS_SYSTEM_BUS_ADDRESS / /run/dbus/system_bus_socket).");
        }

        // Explicitly disable AutoConnect: Tmds.DBus forbids RegisterObjectAsync (required by BlueZ Profile1)
        // on AutoConnect connections such as Connection.System.
        return new Connection(new ClientConnectionOptions(address) { AutoConnect = false });
    }

    private async Task<Connection> EnsureSystemConnectionAsync()
    {
        if (_systemConnection is not null)
        {
            return _systemConnection;
        }

        await _initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_systemConnection is null)
            {
                var connection = CreateExplicitSystemConnection(_systemBusAddressOverride);
                connection.StateChanged += HandleOwnedConnectionStateChanged;
                var info = await connection.ConnectAsync().ConfigureAwait(false);
                _systemConnection = connection;
                _localBusName = info.LocalName;
                _ownsConnection = true;
            }

            return _systemConnection;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private void HandleOwnedConnectionStateChanged(object? sender, ConnectionStateChangedEventArgs e)
    {
        if (e.State == ConnectionState.Disconnected && sender is Connection dropped)
        {
            dropped.StateChanged -= HandleOwnedConnectionStateChanged;
            if (ReferenceEquals(_systemConnection, dropped))
            {
                _systemConnection = null;
                _localBusName = null;
                _profiles.Clear();
            }

            try
            {
                dropped.Dispose();
            }
            catch
            {
                // Ignore cleanup failure on dropped D-Bus connection.
            }
        }
    }

    private async Task<BlueZProfileHandler> EnsureProfileRegisteredAsync(Connection conn, Guid serviceUuid)
    {
        if (_profiles.TryGetValue(serviceUuid, out var existing) && !existing.IsReleased)
        {
            return existing;
        }

        await _initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_profiles.TryGetValue(serviceUuid, out existing) && !existing.IsReleased)
            {
                return existing;
            }

            var path = new ObjectPath($"{_profilePrefix}/{serviceUuid:N}");
            var handler = new BlueZProfileHandler(path, serviceUuid);
            await conn.RegisterObjectAsync(handler).ConfigureAwait(false);

            var profileManager = conn.CreateProxy<IProfileManager1>(_serviceName, new ObjectPath("/org/bluez"));
            var options = new Dictionary<string, object>
            {
                ["Name"] = "NothingEarPC RFCOMM Client",
                ["Role"] = "client",
                ["AutoConnect"] = false,
                ["RequireAuthentication"] = false,
                ["RequireAuthorization"] = false
            };

            try
            {
                await profileManager.RegisterProfileAsync(path, serviceUuid.ToString("D"), options).ConfigureAwait(false);
            }
            catch (DBusException ex) when (ex.ErrorName == "org.bluez.Error.AlreadyExists")
            {
                try
                {
                    await profileManager.UnregisterProfileAsync(path).ConfigureAwait(false);
                    await profileManager.RegisterProfileAsync(path, serviceUuid.ToString("D"), options).ConfigureAwait(false);
                }
                catch
                {
                    // Reuse existing client profile registration if BlueZ still holds it.
                }
            }
            catch (DBusException ex)
            {
                conn.UnregisterObject(handler);
                throw new IOException(BlueZDeviceParser.MapDBusException("BlueZ ProfileManager", ex), ex);
            }

            _profiles[serviceUuid] = handler;
            return handler;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_systemConnection is not null)
        {
            var profileManager = _systemConnection.CreateProxy<IProfileManager1>(_serviceName, new ObjectPath("/org/bluez"));
            foreach (var (uuid, profile) in _profiles)
            {
                try
                {
                    await profileManager.UnregisterProfileAsync(profile.ObjectPath).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore teardown errors when system bus or bluetoothd is shutting down.
                }

                try
                {
                    _systemConnection.UnregisterObject(profile);
                }
                catch
                {
                    // Ignore.
                }

                _profiles.TryRemove(uuid, out _);
            }

            if (_ownsConnection)
            {
                _systemConnection.Dispose();
            }
        }

        _initLock.Dispose();
        _connectLock.Dispose();
    }
}

internal sealed class BlueZRfcommPort : IBluetoothSerialPort
{
    private readonly BlueZTransport _transport;
    private LinuxRfcommFdStream? _stream;
    private BlueZProfileHandler? _profile;

    public BlueZRfcommPort(BlueZTransport transport, BluetoothPortDescriptor descriptor)
    {
        _transport = transport;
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

        var (stream, profile) = await _transport.OpenProfileStreamAsync(
            Descriptor,
            HandleRemoteDisconnect,
            cancellationToken).ConfigureAwait(false);

        _stream = stream;
        _profile = profile;
        IsOpen = true;
    }

    public Task<int> ReadAsync(byte[] buffer, CancellationToken cancellationToken = default)
    {
        if (!IsOpen || _stream is null)
        {
            return Task.FromResult(0);
        }

        return _stream.ReadAsync(buffer, cancellationToken);
    }

    public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        if (!IsOpen || _stream is null)
        {
            throw new IOException($"BlueZ RFCOMM port for {Descriptor.DeviceName} is not open.");
        }

        return _stream.WriteAsync(data, cancellationToken);
    }

    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        IsOpen = false;
        if (_profile is not null)
        {
            _profile.ClearDisconnectionCallback(new ObjectPath(Descriptor.DeviceId));
            _profile = null;
        }

        if (_stream is not null)
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
            _stream = null;
        }

        await _transport.BestEffortDisconnectProfileAsync(Descriptor).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        return new ValueTask(CloseAsync());
    }

    private void HandleRemoteDisconnect()
    {
        IsOpen = false;
        _stream?.Dispose();
    }
}
