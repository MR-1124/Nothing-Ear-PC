using System.Runtime.InteropServices;
using EarPC.App.Services;
using EarPC.Bluetooth;
using Xunit;

namespace EarPC.Tests;

public sealed class Win32RfcommTransportTests
{
    [Fact]
    public void StructSizes_MatchWindowsAbi()
    {
        Assert.Equal(16, Marshal.SizeOf<Win32RfcommTransport.SYSTEMTIME>());
        Assert.Equal(30, Marshal.SizeOf<Win32RfcommTransport.SOCKADDR_BTH>());
        Assert.Equal(560, Marshal.SizeOf<Win32RfcommTransport.BLUETOOTH_DEVICE_INFO>());

        int expectedSearchParamsSize = IntPtr.Size == 8 ? 40 : 32;
        Assert.Equal(expectedSearchParamsSize, Marshal.SizeOf<Win32RfcommTransport.BLUETOOTH_DEVICE_SEARCH_PARAMS>());
    }

    [Fact]
    public void SockAddrBth_FieldOffsetsArePacked()
    {
        Assert.Equal(0, Marshal.OffsetOf<Win32RfcommTransport.SOCKADDR_BTH>(nameof(Win32RfcommTransport.SOCKADDR_BTH.addressFamily)).ToInt32());
        Assert.Equal(2, Marshal.OffsetOf<Win32RfcommTransport.SOCKADDR_BTH>(nameof(Win32RfcommTransport.SOCKADDR_BTH.btAddr)).ToInt32());
        Assert.Equal(10, Marshal.OffsetOf<Win32RfcommTransport.SOCKADDR_BTH>(nameof(Win32RfcommTransport.SOCKADDR_BTH.serviceClassId)).ToInt32());
        Assert.Equal(26, Marshal.OffsetOf<Win32RfcommTransport.SOCKADDR_BTH>(nameof(Win32RfcommTransport.SOCKADDR_BTH.port)).ToInt32());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("AA:BB:CC")]
    [InlineData("ZZ:BB:CC:11:22:33")]
    [InlineData("AA:BB:CC:11:22:33:44")]
    public void TryParseBluetoothAddress_RejectsInvalidInputs(string input)
    {
        Assert.False(Win32RfcommTransport.TryParseBluetoothAddress(input, out _));
    }

    [Theory]
    [InlineData("AA:BB:CC:11:22:33", 0xAABBCC112233UL)]
    [InlineData("aa-bb-cc-11-22-33", 0xAABBCC112233UL)]
    [InlineData("aabbcc112233", 0xAABBCC112233UL)]
    public void TryParseBluetoothAddress_AcceptsCommonFormats(string input, ulong expected)
    {
        Assert.True(Win32RfcommTransport.TryParseBluetoothAddress(input, out ulong parsed));
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void FormatConnectError_MapsKnownWinsockCodes()
    {
        Assert.Contains("already in use", Win32RfcommTransport.FormatConnectError("Ear (2)", 10048), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Could not reach", Win32RfcommTransport.FormatConnectError("Ear (2)", 10060), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("denied", Win32RfcommTransport.FormatConnectError("Ear (2)", 10013), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WSA 99999", Win32RfcommTransport.FormatConnectError("Ear (2)", 99999), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DiscoverPairedPortsAsync_EmptyServiceList_ReturnsEmpty()
    {
        var transport = new Win32RfcommTransport();
        var ports = await transport.DiscoverPairedPortsAsync([]);
        Assert.Empty(ports);
    }

    [Fact]
    public async Task VirtualAssetRouter_ConcurrentReadsFromZipArchive_Succeed()
    {
        var router = new VirtualAssetRouter();
        string[] paths =
        [
            "/js/ear_config_file.json",
            "/js/bluetooth_socket.js",
            "/js/device_common.js",
            "/fonts/ndot_55.otf",
            "/assets/b171_black_duo.webp",
            "/MainControl_two"
        ];

        Task[] tasks = Enumerable.Range(0, 24).Select(i => Task.Run(() =>
        {
            string path = paths[i % paths.Length];
            bool ok = router.TryResolve($"https://ear.local{path}", out VirtualAssetResponse res);
            Assert.True(ok);
            Assert.Equal(200, res.StatusCode);
            Assert.NotEmpty(res.Body);
        })).ToArray();

        await Task.WhenAll(tasks);
    }
}
