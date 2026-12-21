using System.Text.Json;
using EarPC.Bluetooth;
using EarPC.Linux.Bluetooth;
using Tmds.DBus;
using Xunit;

namespace EarPC.Linux.Tests;

public sealed class BlueZPhase2Tests
{
    [Fact]
    public void ParseManagedObjectsFiltersPairedDevicesAndSortsConnectedFirst()
    {
        var objects = new Dictionary<ObjectPath, IDictionary<string, IDictionary<string, object>>>
        {
            [new ObjectPath("/org/bluez/hci0")] = new Dictionary<string, IDictionary<string, object>>
            {
                ["org.bluez.Adapter1"] = new Dictionary<string, object>
                {
                    ["Address"] = "00:1A:7D:DA:71:13",
                    ["Alias"] = "laptop-bt",
                    ["Powered"] = true
                }
            },
            [new ObjectPath("/org/bluez/hci0/dev_11_22_33_44_55_66")] = new Dictionary<string, IDictionary<string, object>>
            {
                ["org.bluez.Device1"] = new Dictionary<string, object>
                {
                    ["Address"] = "11:22:33:44:55:66",
                    ["Name"] = "Nothing Ear (a)",
                    ["Alias"] = "Nothing Ear (a)",
                    ["Paired"] = true,
                    ["Connected"] = false,
                    ["UUIDs"] = new[]
                    {
                        BluetoothProtocolConstants.NothingSppServiceUuid.ToString("D").ToUpperInvariant(),
                        "0000110b-0000-1000-8000-00805f9b34fb"
                    }
                }
            },
            [new ObjectPath("/org/bluez/hci0/dev_AA_BB_CC_DD_EE_FF")] = new Dictionary<string, IDictionary<string, object>>
            {
                ["org.bluez.Device1"] = new Dictionary<string, object>
                {
                    ["Address"] = "aa:bb:cc:dd:ee:ff",
                    ["Name"] = "",
                    ["Alias"] = "CMF Buds 2",
                    ["Paired"] = true,
                    ["Connected"] = true,
                    ["UUIDs"] = new[]
                    {
                        BluetoothProtocolConstants.FastPairServiceUuid.ToString("D"),
                        BluetoothProtocolConstants.NothingSppServiceUuid.ToString("D")
                    }
                }
            },
            [new ObjectPath("/org/bluez/hci0/dev_99_88_77_66_55_44")] = new Dictionary<string, IDictionary<string, object>>
            {
                ["org.bluez.Device1"] = new Dictionary<string, object>
                {
                    ["Address"] = "99:88:77:66:55:44",
                    ["Name"] = "Unpaired Nearby Buds",
                    ["Paired"] = false,
                    ["Connected"] = false,
                    ["UUIDs"] = new[] { BluetoothProtocolConstants.NothingSppServiceUuid.ToString("D") }
                }
            },
            [new ObjectPath("/org/bluez/hci0/dev_22_22_22_22_22_22")] = new Dictionary<string, IDictionary<string, object>>
            {
                ["org.bluez.Device1"] = new Dictionary<string, object>
                {
                    ["Address"] = "22:22:22:22:22:22",
                    ["Name"] = "Generic Keyboard",
                    ["Paired"] = true,
                    ["Connected"] = true,
                    ["UUIDs"] = new[] { "00001124-0000-1000-8000-00805f9b34fb" }
                }
            }
        };

        var snapshot = BlueZDeviceParser.ParseManagedObjects(
            objects,
            [BluetoothProtocolConstants.NothingSppServiceUuid, BluetoothProtocolConstants.FastPairServiceUuid]);

        Assert.Single(snapshot.Adapters);
        Assert.True(snapshot.Adapters[0].Powered);

        // Connected CMF Buds 2 (2 UUIDs) sorted before disconnected Nothing Ear (a) (1 UUID).
        // Unpaired device and non-matching keyboard are filtered out.
        Assert.Equal(3, snapshot.Ports.Count);
        Assert.Equal("AA:BB:CC:DD:EE:FF", snapshot.Ports[0].BluetoothAddress);
        Assert.Equal("CMF Buds 2", snapshot.Ports[0].DeviceName);
        Assert.True(snapshot.Ports[0].IsConnected);
        Assert.True(snapshot.Ports[1].IsConnected);
        Assert.Equal("11:22:33:44:55:66", snapshot.Ports[2].BluetoothAddress);
        Assert.False(snapshot.Ports[2].IsConnected);

        Assert.True(snapshot.DeviceConnectionByAddress["AA:BB:CC:DD:EE:FF"]);
        Assert.False(snapshot.DeviceConnectionByAddress["11:22:33:44:55:66"]);
    }

    [Theory]
    [InlineData("org.bluez.Error.NotReady", "turned off")]
    [InlineData("org.bluez.Error.AlreadyConnected", "already has an active RFCOMM connection")]
    [InlineData("org.bluez.Error.InProgress", "already in progress")]
    [InlineData("org.bluez.Error.AuthenticationFailed", "authentication failed")]
    [InlineData("org.bluez.Error.DoesNotExist", "no longer registered")]
    [InlineData("org.bluez.Error.Failed", "Keep the earbuds out of the case")]
    [InlineData("org.freedesktop.DBus.Error.AccessDenied", "D-Bus denied access")]
    [InlineData("org.freedesktop.DBus.Error.ServiceUnknown", "bluetoothd")]
    public void MapsBlueZDBusExceptionsToActionableMessages(string errorName, string expectedSubstring)
    {
        var ex = new DBusException(errorName, "simulated error");
        var mapped = BlueZDeviceParser.MapDBusException("CMF Buds 2", ex);
        Assert.Contains(expectedSubstring, mapped, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProfileHandlerDeliversHandleCancelsSafelyAndTriggersDisconnection()
    {
        var handler = new BlueZProfileHandler(
            new ObjectPath("/io/earpc/bluez/test/profile"),
            BluetoothProtocolConstants.NothingSppServiceUuid);

        var devicePath = new ObjectPath("/org/bluez/hci0/dev_AA_BB_CC_DD_EE_FF");

        // 1. Expecting connection receives delivered CloseSafeHandle
        var waitTask = handler.ExpectConnectionAsync(devicePath, CancellationToken.None);
        var fakeHandle = new CloseSafeHandle(new IntPtr(-1), ownsHandle: false);
        await handler.NewConnectionAsync(devicePath, fakeHandle, new Dictionary<string, object>());
        var resolved = await waitTask;
        Assert.Same(fakeHandle, resolved);

        // 2. RequestDisconnection invokes registered callback
        var disconnected = false;
        handler.SetDisconnectionCallback(devicePath, () => disconnected = true);
        await handler.RequestDisconnectionAsync(devicePath);
        Assert.True(disconnected);

        // 3. Cancellation cleanly removes pending waiter
        using var cts = new CancellationTokenSource();
        var canceledTask = handler.ExpectConnectionAsync(devicePath, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledTask);

        // 4. Release sets released flag cleanly
        await handler.ReleaseAsync();
        Assert.True(handler.IsReleased);
    }

    [Fact]
    public async Task SerialBridgeHostWorksWithMockTransportAcrossRequestOpenWriteAndClose()
    {
        var messages = new List<string>();
        var transport = new MockNothingBluetoothTransport();
        var picker = new FirstChoicePicker();
        var diagnostics = new ProtocolDiagnosticsLog();
        await using var host = new SerialBridgeHost(
            transport,
            picker,
            new CollectingMessenger(messages),
            diagnostics);

        var handledReq = await host.HandleWebMessageAsync(
            JsonSerializer.Serialize(new { type = "serial:requestPort", reqId = "req_1" }));
        Assert.True(handledReq);
        Assert.NotEmpty(messages);

        using var reqDoc = JsonDocument.Parse(messages.Last());
        Assert.True(reqDoc.RootElement.GetProperty("ok").GetBoolean());
        var portId = reqDoc.RootElement.GetProperty("data").GetProperty("portId").GetString()!;

        var handledOpen = await host.HandleWebMessageAsync(
            JsonSerializer.Serialize(new { type = "serial:open", reqId = "req_2", portId }));
        Assert.True(handledOpen);
        Assert.True(host.HasOpenPorts);

        var handledClose = await host.HandleWebMessageAsync(
            JsonSerializer.Serialize(new { type = "serial:close", reqId = "req_3", portId }));
        Assert.True(handledClose);
        Assert.False(host.HasOpenPorts);
    }

    [Fact]
    public async Task ExplicitSystemConnectionDoesNotUseAutoConnectModeForProfileRegistration()
    {
        using var conn = BlueZTransport.CreateExplicitSystemConnection("unix:path=/tmp/earpc-nonexistent-dbus.sock");
        var dummyHandler = new BlueZProfileHandler(
            new ObjectPath("/io/earpc/bluez/test/nonautoconnect"),
            BluetoothProtocolConstants.NothingSppServiceUuid);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => conn.RegisterObjectAsync(dummyHandler));
        Assert.DoesNotContain("AutoConnect Connection", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MultiAdapterParserMergesConnectedStateAndDeduplicatesPorts()
    {
        var sppUuid = BluetoothProtocolConstants.NothingSppServiceUuid;
        var managed = new Dictionary<ObjectPath, IDictionary<string, IDictionary<string, object>>>
        {
            [new ObjectPath("/org/bluez/hci0/dev_AA_BB_CC_11_22_33")] = new Dictionary<string, IDictionary<string, object>>
            {
                ["org.bluez.Device1"] = new Dictionary<string, object>
                {
                    ["Address"] = "AA:BB:CC:11:22:33",
                    ["Name"] = "Nothing Ear",
                    ["Paired"] = true,
                    ["Connected"] = true,
                    ["UUIDs"] = new[] { sppUuid.ToString("D") }
                }
            },
            [new ObjectPath("/org/bluez/hci1/dev_AA_BB_CC_11_22_33")] = new Dictionary<string, IDictionary<string, object>>
            {
                ["org.bluez.Device1"] = new Dictionary<string, object>
                {
                    ["Address"] = "AA:BB:CC:11:22:33",
                    ["Name"] = "Nothing Ear",
                    ["Paired"] = true,
                    ["Connected"] = false,
                    ["UUIDs"] = new[] { sppUuid.ToString("D") }
                }
            }
        };

        var snap = BlueZDeviceParser.ParseManagedObjects(managed, [sppUuid]);
        Assert.True(snap.DeviceConnectionByAddress["AA:BB:CC:11:22:33"]);
        Assert.Single(snap.Ports);
        Assert.True(snap.Ports[0].IsConnected);
        Assert.Equal("/org/bluez/hci0/dev_AA_BB_CC_11_22_33", snap.Ports[0].DeviceId);
    }

    private sealed class CollectingMessenger : IWebBridgeMessenger
    {
        private readonly List<string> _messages;
        public CollectingMessenger(List<string> messages) => _messages = messages;
        public void PostJson(string json) => _messages.Add(json);
    }

    private sealed class FirstChoicePicker : IDevicePicker
    {
        public Task<BluetoothDeviceChoice?> PickDeviceAsync(
            IReadOnlyList<BluetoothDeviceChoice> availableDevices,
            Func<Task<IReadOnlyList<BluetoothDeviceChoice>>> refreshAsync,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(availableDevices.FirstOrDefault());
    }
}
