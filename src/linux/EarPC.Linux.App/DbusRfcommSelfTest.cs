using System.Runtime.InteropServices;
using System.Text;
using EarPC.Bluetooth;
using EarPC.Linux.App.Tray;
using EarPC.Linux.Bluetooth;
using EarPC.Linux.Bluetooth.DBus;
using Tmds.DBus;

namespace EarPC.Linux.App;

/// <summary>
/// Headless Linux integration test exercising <see cref="BlueZTransport"/> against an in-process
/// fake <c>org.bluez</c> D-Bus daemon service on the active session bus with real POSIX <c>socketpair</c>
/// Unix file descriptor passing (<c>CloseSafeHandle</c>) and <c>LinuxRfcommFdStream</c> duplex I/O.
/// </summary>
internal static class DbusRfcommSelfTest
{
    private const string FakeServiceName = "io.earpc.MockBlueZ";
    private static readonly ObjectPath FakeDevicePath = new("/org/bluez/hci0/dev_AA_BB_CC_DD_EE_FF");

    public static async Task<int> RunAsync()
    {
        var serverConn = new Connection(Address.Session!);
        await serverConn.ConnectAsync().ConfigureAwait(false);
        await serverConn.RegisterServiceAsync(FakeServiceName).ConfigureAwait(false);

        var sv = new int[2];
        if (NativeSocketPair.socketpair(NativeSocketPair.AfUnix, NativeSocketPair.SockStream, 0, sv) != 0)
        {
            Console.Error.WriteLine($"[EarPC D-Bus Test] socketpair failed errno={Marshal.GetLastPInvokeError()}");
            return 1;
        }

        // Peer handle owns sv[0]; BlueZ NewConnection will transfer ownership of sv[1] over D-Bus.
        using var peerFdStream = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle((nint)sv[0], ownsHandle: true), FileAccess.ReadWrite);
        using var blueZTransferHandle = new CloseSafeHandle((nint)sv[1], ownsHandle: true);

        await using var transport = new BlueZTransport(
            connection: null,
            serviceName: FakeServiceName,
            systemBusAddressOverride: Address.Session!);

        var serverObj = new FakeBlueZServer(serverConn, blueZTransferHandle);
        await serverConn.RegisterObjectAsync(serverObj.ObjectManager).ConfigureAwait(false);
        await serverConn.RegisterObjectAsync(serverObj.ProfileManager).ConfigureAwait(false);
        await serverConn.RegisterObjectAsync(serverObj.Device).ConfigureAwait(false);

        try
        {
            var adapters = await transport.GetAdaptersAsync().ConfigureAwait(false);
            if (adapters.Count != 1 || !adapters[0].Powered || string.IsNullOrWhiteSpace(transport.LocalBusName))
            {
                Console.Error.WriteLine("[EarPC D-Bus Test] Expected 1 powered BlueZ adapter and non-AutoConnect LocalBusName.");
                return 1;
            }

            serverObj.Device.ClientBusName = transport.LocalBusName!;

            var ports = await transport.DiscoverPairedPortsAsync(
                [BluetoothProtocolConstants.NothingSppServiceUuid, BluetoothProtocolConstants.FastPairServiceUuid])
                .ConfigureAwait(false);
            if (ports.Count != 2)
            {
                Console.Error.WriteLine($"[EarPC D-Bus Test] Expected 2 paired ports, got {ports.Count}.");
                return 1;
            }

            var sppPortDesc = ports.First(p => p.ServiceClassId == BluetoothProtocolConstants.NothingSppServiceUuid);
            await using var port = await transport.CreatePortAsync(sppPortDesc).ConfigureAwait(false);
            await port.OpenAsync().ConfigureAwait(false);
            if (!port.IsOpen)
            {
                Console.Error.WriteLine("[EarPC D-Bus Test] Port failed to open.");
                return 1;
            }

            // Peer -> Client
            var inboundBytes = Encoding.UTF8.GetBytes("EARPC_INBOUND_OK");
            await peerFdStream.WriteAsync(inboundBytes).ConfigureAwait(false);
            await peerFdStream.FlushAsync().ConfigureAwait(false);

            var readBuf = new byte[64];
            var readCount = await port.ReadAsync(readBuf).ConfigureAwait(false);
            var received = Encoding.UTF8.GetString(readBuf, 0, readCount);
            if (received != "EARPC_INBOUND_OK")
            {
                Console.Error.WriteLine($"[EarPC D-Bus Test] Unexpected inbound payload: '{received}'");
                return 1;
            }

            // Client -> Peer
            var outboundBytes = Encoding.UTF8.GetBytes("EARPC_OUTBOUND_OK");
            await port.WriteAsync(outboundBytes).ConfigureAwait(false);

            var peerBuf = new byte[64];
            var peerCount = await peerFdStream.ReadAsync(peerBuf).ConfigureAwait(false);
            var echoed = Encoding.UTF8.GetString(peerBuf, 0, peerCount);
            if (echoed != "EARPC_OUTBOUND_OK")
            {
                Console.Error.WriteLine($"[EarPC D-Bus Test] Unexpected outbound payload: '{echoed}'");
                return 1;
            }

            await port.CloseAsync().ConfigureAwait(false);
            if (port.IsOpen || !serverObj.Device.DisconnectProfileCalled)
            {
                Console.Error.WriteLine("[EarPC D-Bus Test] DisconnectProfile was not invoked on close.");
                return 1;
            }

            Console.WriteLine("[EarPC D-Bus Test] ObjectManager + ProfileManager1 + NewConnection(UNIX_FD) + DuplexStream OK");
            return 0;
        }
        finally
        {
            serverConn.Dispose();
        }
    }

    public static async Task<int> RunSniSelfTestAsync()
    {
        var clientConn = new Connection(Address.Session!);
        await clientConn.ConnectAsync().ConfigureAwait(false);

        await using var tray = new StatusNotifierItemTrayService();
        var activated = false;
        var quitCalled = false;
        tray.ActivateRequested += () => activated = true;
        tray.QuitRequested += () => quitCalled = true;

        await tray.InitializeAsync(IntPtr.Zero, IntPtr.Zero, isLightTheme: false).ConfigureAwait(false);
        tray.UpdateStatus("CMF Buds 2 · 85% L");

        try
        {
            var sniProxy = clientConn.CreateProxy<IStatusNotifierItem>(tray.ServiceName, new ObjectPath("/StatusNotifierItem"));
            var sniProps = await sniProxy.GetAllAsync().ConfigureAwait(false);
            if (sniProps.Id != "nothing-ear-pc" || !sniProps.ToolTip.Description.Contains("85%", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("[EarPC SNI Test] Invalid StatusNotifierItem properties.");
                return 1;
            }

            await sniProxy.ActivateAsync(100, 100).ConfigureAwait(false);
            if (!activated)
            {
                Console.Error.WriteLine("[EarPC SNI Test] Activate callback did not fire.");
                return 1;
            }

            var menuProxy = clientConn.CreateProxy<IDBusMenu>(tray.ServiceName, new ObjectPath("/MenuBar"));
            var (revision, layout) = await menuProxy.GetLayoutAsync(0, -1, []).ConfigureAwait(false);
            if (revision < 1 || layout.children.Length < 6)
            {
                Console.Error.WriteLine($"[EarPC SNI Test] Unexpected DBusMenu layout children={layout.children.Length}.");
                return 1;
            }

            await menuProxy.EventAsync(StatusNotifierItemTrayService.MenuIdQuit, "clicked", string.Empty, 0).ConfigureAwait(false);
            if (!quitCalled)
            {
                Console.Error.WriteLine("[EarPC SNI Test] DBusMenu Quit click did not fire.");
                return 1;
            }

            Console.WriteLine($"[EarPC SNI Test] StatusNotifierItem + DBusMenu (rev={revision}, items={layout.children.Length}) OK");
            return 0;
        }
        finally
        {
            clientConn.Dispose();
        }
    }

    private sealed class FakeBlueZServer
    {
        public FakeObjectManager ObjectManager { get; }
        public FakeProfileManager ProfileManager { get; }
        public FakeDevice Device { get; }

        public ObjectPath? RegisteredProfilePath { get; set; }

        public FakeBlueZServer(Connection conn, CloseSafeHandle fdToDeliver)
        {
            ObjectManager = new FakeObjectManager();
            ProfileManager = new FakeProfileManager(this);
            Device = new FakeDevice(this, conn, fdToDeliver);
        }
    }

    private sealed class FakeObjectManager : IObjectManager
    {
        public ObjectPath ObjectPath => ObjectPath.Root;

        public Task<IDictionary<ObjectPath, IDictionary<string, IDictionary<string, object>>>> GetManagedObjectsAsync()
        {
            IDictionary<ObjectPath, IDictionary<string, IDictionary<string, object>>> result =
                new Dictionary<ObjectPath, IDictionary<string, IDictionary<string, object>>>
                {
                    [new ObjectPath("/org/bluez/hci0")] = new Dictionary<string, IDictionary<string, object>>
                    {
                        ["org.bluez.Adapter1"] = new Dictionary<string, object>
                        {
                            ["Address"] = "00:11:22:33:44:55",
                            ["Alias"] = "Mock Linux Adapter",
                            ["Powered"] = true
                        }
                    },
                    [FakeDevicePath] = new Dictionary<string, IDictionary<string, object>>
                    {
                        ["org.bluez.Device1"] = new Dictionary<string, object>
                        {
                            ["Address"] = "AA:BB:CC:DD:EE:FF",
                            ["Name"] = "CMF Buds 2",
                            ["Alias"] = "CMF Buds 2",
                            ["Paired"] = true,
                            ["Connected"] = true,
                            ["UUIDs"] = new[]
                            {
                                BluetoothProtocolConstants.NothingSppServiceUuid.ToString("D"),
                                BluetoothProtocolConstants.FastPairServiceUuid.ToString("D")
                            }
                        }
                    }
                };

            return Task.FromResult(result);
        }

        public Task<IDisposable> WatchInterfacesAddedAsync(Action<(ObjectPath objectPath, IDictionary<string, IDictionary<string, object>> interfaces)> handler, Action<Exception>? onError = null) =>
            Task.FromResult<IDisposable>(NoopDisposable.Instance);

        public Task<IDisposable> WatchInterfacesRemovedAsync(Action<(ObjectPath objectPath, string[] interfaces)> handler, Action<Exception>? onError = null) =>
            Task.FromResult<IDisposable>(NoopDisposable.Instance);
    }

    private sealed class FakeProfileManager : IProfileManager1
    {
        private readonly FakeBlueZServer _owner;
        public FakeProfileManager(FakeBlueZServer owner) => _owner = owner;
        public ObjectPath ObjectPath => new("/org/bluez");

        public Task RegisterProfileAsync(ObjectPath profile, string uuid, IDictionary<string, object> options)
        {
            _owner.RegisteredProfilePath = profile;
            return Task.CompletedTask;
        }

        public Task UnregisterProfileAsync(ObjectPath profile)
        {
            _owner.RegisteredProfilePath = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDevice : IDevice1
    {
        private readonly FakeBlueZServer _owner;
        private readonly Connection _conn;
        private readonly CloseSafeHandle _fdToDeliver;

        public FakeDevice(FakeBlueZServer owner, Connection conn, CloseSafeHandle fdToDeliver)
        {
            _owner = owner;
            _conn = conn;
            _fdToDeliver = fdToDeliver;
        }

        public string ClientBusName { get; set; } = string.Empty;

        public ObjectPath ObjectPath => FakeDevicePath;
        public bool DisconnectProfileCalled { get; private set; }

        public async Task ConnectProfileAsync(string uuid)
        {
            if (_owner.RegisteredProfilePath is not { } profilePath)
            {
                throw new InvalidOperationException("No profile registered before ConnectProfile.");
            }

            var profileProxy = _conn.CreateProxy<IProfile1>(ClientBusName, profilePath);
            var props = new Dictionary<string, object> { ["Version"] = (ushort)0x0102 };
            await profileProxy.NewConnectionAsync(FakeDevicePath, _fdToDeliver, props).ConfigureAwait(false);
        }

        public Task DisconnectProfileAsync(string uuid)
        {
            DisconnectProfileCalled = true;
            return Task.CompletedTask;
        }

        public Task ConnectAsync() => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public Task<object> GetAsync(string prop) => Task.FromResult<object>(string.Empty);
        public Task<IDictionary<string, object>> GetAllAsync() => Task.FromResult<IDictionary<string, object>>(new Dictionary<string, object>());
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }

    private static class NativeSocketPair
    {
        public const int AfUnix = 1;
        public const int SockStream = 1;

        [DllImport("libc", SetLastError = true)]
        public static extern int socketpair(int domain, int type, int protocol, int[] sv);
    }
}
