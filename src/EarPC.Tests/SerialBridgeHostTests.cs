using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using EarPC.Bluetooth;
using Xunit;

namespace EarPC.Tests;

public sealed class SerialBridgeHostTests
{
    [Fact]
    public void FormatBluetoothAddress_ProducesStandardColonHex()
    {
        string formatted = WinRtRfcommTransport.FormatBluetoothAddress(0xAABBCC112233UL);
        Assert.Equal("AA:BB:CC:11:22:33", formatted);
    }

    [Fact]
    public async Task RequestPort_AuthorizesBothFastPairAndSppPorts_ForSelectedDevice()
    {
        var transport = new MockNothingBluetoothTransport();
        var picker = new FixedChoicePicker(selectFirst: true);
        var messenger = new RecordingMessenger();
        await using var bridge = new SerialBridgeHost(transport, picker, messenger);

        string requestJson = JsonSerializer.Serialize(new
        {
            type = "serial:requestPort",
            reqId = "r1",
            filterServiceClassIds = new[] { BluetoothProtocolConstants.FastPairServiceUuid.ToString("D") },
            allowedBluetoothServiceClassIds = new[]
            {
                BluetoothProtocolConstants.NothingSppServiceUuid.ToString("D"),
                BluetoothProtocolConstants.FastPairServiceUuid.ToString("D")
            }
        });

        Assert.True(await bridge.HandleWebMessageAsync(requestJson));

        using JsonDocument reqReply = JsonDocument.Parse(messenger.Messages.Single());
        Assert.True(reqReply.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(
            BluetoothProtocolConstants.FastPairServiceUuid.ToString("D"),
            reqReply.RootElement.GetProperty("data").GetProperty("bluetoothServiceClassId").GetString());

        Assert.True(await bridge.HandleWebMessageAsync("""{"type":"serial:getPorts","reqId":"r2"}"""));
        using JsonDocument portsReply = JsonDocument.Parse(messenger.Messages.Last());
        JsonElement ports = portsReply.RootElement.GetProperty("data");
        Assert.Equal(2, ports.GetArrayLength());

        string[] uuids = ports.EnumerateArray()
            .Select(p => p.GetProperty("bluetoothServiceClassId").GetString()!)
            .ToArray();
        Assert.Contains(BluetoothProtocolConstants.FastPairServiceUuid.ToString("D"), uuids);
        Assert.Contains(BluetoothProtocolConstants.NothingSppServiceUuid.ToString("D"), uuids);
    }

    [Fact]
    public async Task RequestPort_ReturnsNotFoundError_WhenPickerCancelled()
    {
        var transport = new MockNothingBluetoothTransport();
        var picker = new FixedChoicePicker(selectFirst: false);
        var messenger = new RecordingMessenger();
        await using var bridge = new SerialBridgeHost(transport, picker, messenger);

        string requestJson = JsonSerializer.Serialize(new
        {
            type = "serial:requestPort",
            reqId = "r1",
            filterServiceClassIds = new[] { BluetoothProtocolConstants.FastPairServiceUuid.ToString("D") }
        });

        Assert.True(await bridge.HandleWebMessageAsync(requestJson));

        using JsonDocument reply = JsonDocument.Parse(messenger.Messages.Single());
        Assert.False(reply.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("NotFoundError", reply.RootElement.GetProperty("errorName").GetString());
    }

    [Fact]
    public async Task FastPairAndSppLifecycle_StreamsRxRepliesAndSetAck()
    {
        var transport = new MockNothingBluetoothTransport();
        var picker = new FixedChoicePicker(selectFirst: true);
        var messenger = new RecordingMessenger();
        await using var bridge = new SerialBridgeHost(transport, picker, messenger);

        // 1. Authorize device via FastPair requestPort
        string requestJson = JsonSerializer.Serialize(new
        {
            type = "serial:requestPort",
            reqId = "r1",
            filterServiceClassIds = new[] { BluetoothProtocolConstants.FastPairServiceUuid.ToString("D") },
            allowedBluetoothServiceClassIds = new[]
            {
                BluetoothProtocolConstants.NothingSppServiceUuid.ToString("D"),
                BluetoothProtocolConstants.FastPairServiceUuid.ToString("D")
            }
        });
        await bridge.HandleWebMessageAsync(requestJson);

        string fastPairPortId = bridge.AuthorizedPorts
            .Single(p => p.ServiceClassId == BluetoothProtocolConstants.FastPairServiceUuid)
            .PortId;
        string sppPortId = bridge.AuthorizedPorts
            .Single(p => p.ServiceClassId == BluetoothProtocolConstants.NothingSppServiceUuid)
            .PortId;

        // 2. Open FastPair port and verify 7-byte FEB1C7 ID payload arrives via serial:rx
        await bridge.HandleWebMessageAsync(JsonSerializer.Serialize(new { type = "serial:open", reqId = "r2", portId = fastPairPortId }));
        JsonElement fastPairRx = await messenger.WaitForEventAsync("serial:rx", fastPairPortId);
        byte[] fpBytes = Convert.FromBase64String(fastPairRx.GetProperty("dataBase64").GetString()!);
        Assert.Equal(7, fpBytes.Length);
        Assert.Equal("00010203FEB1C7", Convert.ToHexString(fpBytes));

        await bridge.HandleWebMessageAsync(JsonSerializer.Serialize(new { type = "serial:close", reqId = "r3", portId = fastPairPortId }));

        // 3. Open SPP port and send Battery read (0xC007), Firmware read (0xC042), and Set ANC (0xF00F)
        await bridge.HandleWebMessageAsync(JsonSerializer.Serialize(new { type = "serial:open", reqId = "r4", portId = sppPortId }));

        byte[] batteryReq = MockNothingBluetoothTransport.BuildNothingFrame(0xC007, [], opId: 1);
        await bridge.HandleWebMessageAsync(JsonSerializer.Serialize(new
        {
            type = "serial:write",
            reqId = "r5",
            portId = sppPortId,
            dataBase64 = Convert.ToBase64String(batteryReq)
        }));

        JsonElement batRx = await messenger.WaitForEventAsync("serial:rx", sppPortId, msg =>
        {
            byte[] bytes = Convert.FromBase64String(msg.GetProperty("dataBase64").GetString()!);
            return bytes.Length >= 8 && (bytes[3] | (bytes[4] << 8)) == 0x4007;
        });
        byte[] batBytes = Convert.FromBase64String(batRx.GetProperty("dataBase64").GetString()!);
        Assert.Equal(85, batBytes[10]); // Left 85%
        Assert.Equal(90, batBytes[12]); // Right 90%

        byte[] setAncReq = MockNothingBluetoothTransport.BuildNothingFrame(0xF00F, [0x01, 0x01, 0x00], opId: 2);
        await bridge.HandleWebMessageAsync(JsonSerializer.Serialize(new
        {
            type = "serial:write",
            reqId = "r6",
            portId = sppPortId,
            dataBase64 = Convert.ToBase64String(setAncReq)
        }));

        JsonElement ackRx = await messenger.WaitForEventAsync("serial:rx", sppPortId, msg =>
        {
            byte[] bytes = Convert.FromBase64String(msg.GetProperty("dataBase64").GetString()!);
            return bytes.Length >= 8 && (bytes[3] | (bytes[4] << 8)) == 0x700F && bytes[7] == 2;
        });
        Assert.Equal("serial:rx", ackRx.GetProperty("type").GetString());
        Assert.Contains(transport.ReceivedSppCommands, c => c.Command == 0xF00F && c.OpId == 2);

        // 4. Forget port removes authorization
        await bridge.HandleWebMessageAsync(JsonSerializer.Serialize(new { type = "serial:forget", reqId = "r7", portId = sppPortId }));
        Assert.DoesNotContain(bridge.AuthorizedPorts, p => p.PortId == sppPortId);
    }

    private sealed class FixedChoicePicker : IDevicePicker
    {
        private readonly bool _selectFirst;

        public FixedChoicePicker(bool selectFirst) => _selectFirst = selectFirst;

        public Task<BluetoothDeviceChoice?> PickDeviceAsync(
            IReadOnlyList<BluetoothDeviceChoice> availableDevices,
            Func<Task<IReadOnlyList<BluetoothDeviceChoice>>> refreshAsync,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_selectFirst ? availableDevices.FirstOrDefault() : null);
        }
    }

    private sealed class RecordingMessenger : IWebBridgeMessenger
    {
        private readonly ConcurrentQueue<string> _messages = new();
        private readonly SemaphoreSlim _signal = new(0);

        public IReadOnlyCollection<string> Messages => _messages.ToArray();

        public void PostJson(string json)
        {
            _messages.Enqueue(json);
            _signal.Release();
        }

        public async Task<JsonElement> WaitForEventAsync(
            string eventType,
            string portId,
            Func<JsonElement, bool>? predicate = null)
        {
            var seen = new List<string>();
            DateTime deadline = DateTime.UtcNow.AddSeconds(3);

            while (DateTime.UtcNow < deadline)
            {
                foreach (string raw in _messages)
                {
                    if (seen.Contains(raw))
                    {
                        continue;
                    }
                    seen.Add(raw);

                    using JsonDocument doc = JsonDocument.Parse(raw);
                    JsonElement root = doc.RootElement.Clone();
                    if (root.TryGetProperty("type", out var t) && t.GetString() == eventType &&
                        root.TryGetProperty("portId", out var p) && p.GetString() == portId &&
                        (predicate is null || predicate(root)))
                    {
                        return root;
                    }
                }

                TimeSpan remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }
                await _signal.WaitAsync(remaining);
            }

            throw new TimeoutException($"Timed out waiting for event '{eventType}' on port '{portId}'.");
        }
    }
}
