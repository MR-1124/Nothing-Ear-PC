using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace EarPC.Bluetooth;

/// <summary>
/// Native Windows Bluetooth Classic RFCOMM transport backed by Win32 Winsock (ws2_32.dll)
/// and Bluetooth APIs (bthprops.cpl), eliminating the ~24 MB WinRT SDK projection dependency.
/// </summary>
public sealed class Win32RfcommTransport : IBluetoothSerialTransport
{
    private const int AfBth = 32;
    private const int SockStream = 1;
    private const int BthProtoRfcomm = 3;
    private const int ErrorMoreData = 234;

    public Task<IReadOnlyList<BluetoothPortDescriptor>> DiscoverPairedPortsAsync(
        IReadOnlyCollection<Guid> serviceClassIds,
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<BluetoothPortDescriptor>>(() =>
        {
            var results = new List<BluetoothPortDescriptor>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Guid[] targetUuids = serviceClassIds.Distinct().ToArray();
            if (targetUuids.Length == 0)
            {
                return results;
            }

            var targetSet = new HashSet<Guid>(targetUuids);

            var searchParams = new BLUETOOTH_DEVICE_SEARCH_PARAMS
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
                fReturnAuthenticated = 1,
                fReturnRemembered = 1,
                fReturnConnected = 1,
                fReturnUnknown = 0,
                fIssueInquiry = 0,
                cTimeoutMultiplier = 1,
                hRadio = IntPtr.Zero
            };

            var deviceInfo = new BLUETOOTH_DEVICE_INFO
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>()
            };

            IntPtr findHandle = NativeMethods.BluetoothFindFirstDevice(ref searchParams, ref deviceInfo);
            if (findHandle == IntPtr.Zero)
            {
                return results;
            }

            try
            {
                do
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    Guid[] installedServices = EnumerateInstalledServices(ref deviceInfo);
                    string address = FormatBluetoothAddress(deviceInfo.Address);
                    bool isConnected = deviceInfo.fConnected != 0;
                    string name = string.IsNullOrWhiteSpace(deviceInfo.szName) ? address : deviceInfo.szName.Trim();

                    foreach (Guid serviceUuid in installedServices)
                    {
                        if (!targetSet.Contains(serviceUuid))
                        {
                            continue;
                        }

                        string portId = $"{address}_{serviceUuid:N}";
                        if (!seenKeys.Add(portId))
                        {
                            continue;
                        }

                        results.Add(new BluetoothPortDescriptor(
                            PortId: portId,
                            DeviceId: portId,
                            DeviceName: name,
                            BluetoothAddress: address,
                            ServiceClassId: serviceUuid,
                            IsConnected: isConnected));
                    }

                    deviceInfo.dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>();
                }
                while (NativeMethods.BluetoothFindNextDevice(findHandle, ref deviceInfo));
            }
            finally
            {
                NativeMethods.BluetoothFindDeviceClose(findHandle);
            }

            return results
                .OrderByDescending(p => p.IsConnected)
                .ThenBy(p => p.DeviceName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);
    }

    public Task<IBluetoothSerialPort> CreatePortAsync(
        BluetoothPortDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IBluetoothSerialPort port = new Win32RfcommPort(descriptor);
        return Task.FromResult(port);
    }

    public Task<bool> IsDeviceConnectedAsync(string bluetoothAddress, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryParseBluetoothAddress(bluetoothAddress, out ulong rawAddress))
        {
            return Task.FromResult(false);
        }

        try
        {
            var deviceInfo = new BLUETOOTH_DEVICE_INFO
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>(),
                Address = rawAddress
            };

            uint result = NativeMethods.BluetoothGetDeviceInfo(IntPtr.Zero, ref deviceInfo);
            return Task.FromResult(result == 0 && deviceInfo.fConnected != 0);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public static bool TryParseBluetoothAddress(string formatted, out ulong address)
    {
        address = 0;
        if (string.IsNullOrWhiteSpace(formatted))
        {
            return false;
        }

        string hex = formatted.Replace(":", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .Trim();
        return hex.Length == 12 && ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out address);
    }

    public static string FormatBluetoothAddress(ulong address)
    {
        Span<byte> bytes = stackalloc byte[6];
        for (int i = 0; i < 6; i++)
        {
            bytes[5 - i] = (byte)((address >> (i * 8)) & 0xFF);
        }
        return $"{bytes[0]:X2}:{bytes[1]:X2}:{bytes[2]:X2}:{bytes[3]:X2}:{bytes[4]:X2}:{bytes[5]:X2}";
    }

    private static Guid[] EnumerateInstalledServices(ref BLUETOOTH_DEVICE_INFO deviceInfo)
    {
        uint count = 32;
        var buffer = new Guid[count];

        for (int attempt = 0; attempt < 4; attempt++)
        {
            uint result = NativeMethods.BluetoothEnumerateInstalledServices(IntPtr.Zero, ref deviceInfo, ref count, buffer);
            if (result == 0)
            {
                if (count == 0)
                {
                    return [];
                }

                if (count == buffer.Length)
                {
                    return buffer;
                }

                var trimmed = new Guid[count];
                Array.Copy(buffer, trimmed, count);
                return trimmed;
            }

            if (result == ErrorMoreData && count > buffer.Length && count <= 1024)
            {
                buffer = new Guid[count];
                continue;
            }

            break;
        }

        return [];
    }

    internal static void EnsureWinsockInitialized()
    {
        if (!WinsockInit.IsInitialized)
        {
            throw new IOException($"Failed to initialize Windows Sockets (WSAStartup error {WinsockInit.ErrorCode}).");
        }
    }

    internal static string FormatConnectError(string deviceName, int wsaError)
    {
        return wsaError switch
        {
            10048 => $"Bluetooth port for {deviceName} is already in use (WSA {wsaError}). Close any other Nothing/CMF companion app or tray instance and try again.",
            10061 or 10060 or 10051 or 10064 or 10065 or 10050 =>
                $"Could not reach {deviceName} over Bluetooth (WSA {wsaError}). Keep the earbuds out of the case and ensure they are actively connected in Windows Bluetooth Settings.",
            10013 => $"Windows denied Bluetooth access for {deviceName} (WSA {wsaError}). Check Windows Privacy -> Bluetooth permissions or re-pair the device.",
            _ => $"Could not connect to {deviceName} over Bluetooth RFCOMM (WSA {wsaError}). Make sure the device is connected and close any other Nothing/CMF companion app using it."
        };
    }

    private static class WinsockInit
    {
        public static readonly bool IsInitialized;
        public static readonly int ErrorCode;

        static WinsockInit()
        {
            // WSAData is 408 bytes on x64 and 400 bytes on x86.
            var wsaData = new byte[512];
            ErrorCode = NativeMethods.WSAStartup(0x0202, wsaData);
            IsInitialized = ErrorCode == 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SYSTEMTIME
    {
        public ushort wYear;
        public ushort wMonth;
        public ushort wDayOfWeek;
        public ushort wDay;
        public ushort wHour;
        public ushort wMinute;
        public ushort wSecond;
        public ushort wMilliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        public uint dwSize;
        public int fReturnAuthenticated;
        public int fReturnRemembered;
        public int fReturnUnknown;
        public int fReturnConnected;
        public int fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct BLUETOOTH_DEVICE_INFO
    {
        public uint dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        public int fConnected;
        public int fRemembered;
        public int fAuthenticated;
        public SYSTEMTIME stLastSeen;
        public SYSTEMTIME stLastUsed;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct SOCKADDR_BTH
    {
        public ushort addressFamily;
        public ulong btAddr;
        public Guid serviceClassId;
        public uint port;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TimeVal
    {
        public int tv_sec;
        public int tv_usec;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FdSet
    {
        public uint fd_count;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public IntPtr[] fd_array;

        public static FdSet Create(IntPtr socket)
        {
            var array = new IntPtr[64];
            array[0] = socket;
            return new FdSet { fd_count = 1, fd_array = array };
        }

        public static FdSet Empty()
        {
            return new FdSet { fd_count = 0, fd_array = new IntPtr[64] };
        }
    }

    internal static class NativeMethods
    {
        public static readonly IntPtr InvalidSocket = new(-1);
        public const int SocketError = -1;
        public const int FionBio = unchecked((int)0x8004667E);
        public const int SolSocket = 0xFFFF;
        public const int SoError = 0x1007;
        public const int SdBoth = 2;
        public const int WsaEWouldBlock = 10035;
        public const int WsaEInProgress = 10036;
        public const int WsaEAlready = 10037;
        public const int WsaEIsConn = 10056;

        [DllImport("bthprops.cpl", SetLastError = true)]
        public static extern IntPtr BluetoothFindFirstDevice(
            ref BLUETOOTH_DEVICE_SEARCH_PARAMS pbtsp,
            ref BLUETOOTH_DEVICE_INFO pbtdi);

        [DllImport("bthprops.cpl", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BluetoothFindNextDevice(
            IntPtr hFind,
            ref BLUETOOTH_DEVICE_INFO pbtdi);

        [DllImport("bthprops.cpl", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BluetoothFindDeviceClose(IntPtr hFind);

        [DllImport("bthprops.cpl")]
        public static extern uint BluetoothGetDeviceInfo(
            IntPtr hRadio,
            ref BLUETOOTH_DEVICE_INFO pbtdi);

        [DllImport("bthprops.cpl")]
        public static extern uint BluetoothEnumerateInstalledServices(
            IntPtr hRadio,
            ref BLUETOOTH_DEVICE_INFO pbtdi,
            ref uint pcServiceInout,
            [Out] Guid[]? pGuidServices);

        [DllImport("ws2_32.dll")]
        public static extern int WSAStartup(ushort wVersionRequested, [Out] byte[] lpWSAData);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern IntPtr socket(int af, int type, int protocol);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern int connect(IntPtr s, ref SOCKADDR_BTH addr, int namelen);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern int ioctlsocket(IntPtr s, int cmd, ref uint argp);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern int select(int nfds, ref FdSet readfds, ref FdSet writefds, ref FdSet exceptfds, ref TimeVal timeout);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern int getsockopt(IntPtr s, int level, int optname, out int optval, ref int optlen);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern int recv(IntPtr s, [Out] byte[] buf, int len, int flags);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern int send(IntPtr s, [In] byte[] buf, int len, int flags);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern int shutdown(IntPtr s, int how);

        [DllImport("ws2_32.dll", SetLastError = false)]
        public static extern int closesocket(IntPtr s);

        [DllImport("ws2_32.dll")]
        public static extern int WSAGetLastError();
    }
}

internal sealed class Win32RfcommPort : IBluetoothSerialPort
{
    private const int AfBth = 32;
    private const int SockStream = 1;
    private const int BthProtoRfcomm = 3;
    private const int ConnectTimeoutMs = 10000;

    private readonly object _socketLock = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private IntPtr _socket = Win32RfcommTransport.NativeMethods.InvalidSocket;
    private bool _isOpen;

    public Win32RfcommPort(BluetoothPortDescriptor descriptor)
    {
        Descriptor = descriptor;
    }

    public BluetoothPortDescriptor Descriptor { get; }

    public bool IsOpen
    {
        get => Volatile.Read(ref _isOpen);
        private set => Volatile.Write(ref _isOpen, value);
    }

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        if (IsOpen)
        {
            return;
        }

        if (!Win32RfcommTransport.TryParseBluetoothAddress(Descriptor.BluetoothAddress, out ulong btAddr))
        {
            throw new IOException($"Invalid Bluetooth address '{Descriptor.BluetoothAddress}' for {Descriptor.DeviceName}.");
        }

        Win32RfcommTransport.EnsureWinsockInitialized();

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            IntPtr sock = Win32RfcommTransport.NativeMethods.socket(AfBth, SockStream, BthProtoRfcomm);
            if (sock == Win32RfcommTransport.NativeMethods.InvalidSocket)
            {
                int err = Win32RfcommTransport.NativeMethods.WSAGetLastError();
                throw new IOException(Win32RfcommTransport.FormatConnectError(Descriptor.DeviceName, err));
            }

            bool ownedByInstance = false;
            try
            {
                uint nonBlocking = 1;
                _ = Win32RfcommTransport.NativeMethods.ioctlsocket(sock, Win32RfcommTransport.NativeMethods.FionBio, ref nonBlocking);

                var remoteAddr = new Win32RfcommTransport.SOCKADDR_BTH
                {
                    addressFamily = AfBth,
                    btAddr = btAddr,
                    serviceClassId = Descriptor.ServiceClassId,
                    port = 0 // BT_PORT_ANY: let Windows resolve the RFCOMM channel via SDP
                };

                int addrSize = Marshal.SizeOf<Win32RfcommTransport.SOCKADDR_BTH>();
                int connectResult = Win32RfcommTransport.NativeMethods.connect(sock, ref remoteAddr, addrSize);
                if (connectResult == Win32RfcommTransport.NativeMethods.SocketError)
                {
                    int wsaError = Win32RfcommTransport.NativeMethods.WSAGetLastError();
                    if (wsaError is not (Win32RfcommTransport.NativeMethods.WsaEWouldBlock
                        or Win32RfcommTransport.NativeMethods.WsaEInProgress
                        or Win32RfcommTransport.NativeMethods.WsaEAlready
                        or Win32RfcommTransport.NativeMethods.WsaEIsConn))
                    {
                        throw new IOException(Win32RfcommTransport.FormatConnectError(Descriptor.DeviceName, wsaError));
                    }

                    if (wsaError != Win32RfcommTransport.NativeMethods.WsaEIsConn)
                    {
                        WaitForConnect(sock, cancellationToken);
                    }
                }

                uint blocking = 0;
                _ = Win32RfcommTransport.NativeMethods.ioctlsocket(sock, Win32RfcommTransport.NativeMethods.FionBio, ref blocking);

                lock (_socketLock)
                {
                    _socket = sock;
                    IsOpen = true;
                    ownedByInstance = true;
                }
            }
            finally
            {
                if (!ownedByInstance)
                {
                    Win32RfcommTransport.NativeMethods.closesocket(sock);
                }
            }
        }, cancellationToken);
    }

    private void WaitForConnect(IntPtr sock, CancellationToken cancellationToken)
    {
        long deadlineTicks = Environment.TickCount64 + ConnectTimeoutMs;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            long remainingMs = deadlineTicks - Environment.TickCount64;
            if (remainingMs <= 0)
            {
                throw new IOException(
                    $"Timed out connecting to {Descriptor.DeviceName} over Bluetooth. " +
                    "Make sure the earbuds are out of the case, connected to this PC, and not held by another app.");
            }

            int sliceMs = (int)Math.Min(remainingMs, 100);
            var readFds = Win32RfcommTransport.FdSet.Empty();
            var writeFds = Win32RfcommTransport.FdSet.Create(sock);
            var exceptFds = Win32RfcommTransport.FdSet.Create(sock);
            var timeout = new Win32RfcommTransport.TimeVal
            {
                tv_sec = sliceMs / 1000,
                tv_usec = (sliceMs % 1000) * 1000
            };

            int ready = Win32RfcommTransport.NativeMethods.select(0, ref readFds, ref writeFds, ref exceptFds, ref timeout);
            if (ready == 0)
            {
                continue;
            }

            if (ready == Win32RfcommTransport.NativeMethods.SocketError)
            {
                int err = Win32RfcommTransport.NativeMethods.WSAGetLastError();
                throw new IOException(Win32RfcommTransport.FormatConnectError(Descriptor.DeviceName, err));
            }

            int soError = 0;
            int optLen = sizeof(int);
            if (Win32RfcommTransport.NativeMethods.getsockopt(
                sock,
                Win32RfcommTransport.NativeMethods.SolSocket,
                Win32RfcommTransport.NativeMethods.SoError,
                out soError,
                ref optLen) == Win32RfcommTransport.NativeMethods.SocketError)
            {
                soError = Win32RfcommTransport.NativeMethods.WSAGetLastError();
            }

            if (soError != 0)
            {
                throw new IOException(Win32RfcommTransport.FormatConnectError(Descriptor.DeviceName, soError));
            }

            if (exceptFds.fd_count > 0)
            {
                throw new IOException(
                    $"Could not connect to {Descriptor.DeviceName} over Bluetooth RFCOMM (socket reported an exception). " +
                    "Make sure the earbuds are out of the case, connected to this PC, and not held by another app.");
            }

            return;
        }
    }

    public async Task<int> ReadAsync(byte[] buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IntPtr sock = GetSocket();
        if (!IsOpen || sock == Win32RfcommTransport.NativeMethods.InvalidSocket)
        {
            return 0;
        }

        using CancellationTokenRegistration reg = cancellationToken.Register(() => CloseSocketSafe(sock));

        return await Task.Run(() =>
        {
            int received = Win32RfcommTransport.NativeMethods.recv(sock, buffer, buffer.Length, 0);
            if (received == Win32RfcommTransport.NativeMethods.SocketError)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsOpen)
                {
                    return 0;
                }

                int wsaError = Win32RfcommTransport.NativeMethods.WSAGetLastError();
                if (wsaError is 10054 or 10053 or 10004 or 10038) // reset, aborted, interrupted, closed
                {
                    return 0;
                }

                throw new IOException($"Bluetooth RFCOMM read failed (WSA {wsaError}).");
            }

            return received;
        }, CancellationToken.None);
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            IntPtr sock = GetSocket();
            if (!IsOpen || sock == Win32RfcommTransport.NativeMethods.InvalidSocket)
            {
                throw new IOException("Bluetooth serial port is not open.");
            }

            if (data.IsEmpty)
            {
                return;
            }

            byte[] payload = data.ToArray();
            await Task.Run(() =>
            {
                int offset = 0;
                while (offset < payload.Length)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    byte[] chunk = offset == 0 ? payload : payload[offset..];
                    int sent = Win32RfcommTransport.NativeMethods.send(sock, chunk, chunk.Length, 0);
                    if (sent == Win32RfcommTransport.NativeMethods.SocketError)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int wsaError = Win32RfcommTransport.NativeMethods.WSAGetLastError();
                        throw new IOException($"Bluetooth RFCOMM write failed (WSA {wsaError}).");
                    }

                    if (sent == 0)
                    {
                        throw new IOException("Bluetooth serial port closed during write.");
                    }

                    offset += sent;
                }
            }, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        IsOpen = false;
        CloseCurrentSocket();

        await _writeLock.WaitAsync(CancellationToken.None);
        try
        {
            CloseCurrentSocket();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        _writeLock.Dispose();
    }

    private IntPtr GetSocket()
    {
        lock (_socketLock)
        {
            return _socket;
        }
    }

    private void CloseCurrentSocket()
    {
        IntPtr sock;
        lock (_socketLock)
        {
            sock = _socket;
            _socket = Win32RfcommTransport.NativeMethods.InvalidSocket;
        }

        if (sock != Win32RfcommTransport.NativeMethods.InvalidSocket)
        {
            Win32RfcommTransport.NativeMethods.shutdown(sock, Win32RfcommTransport.NativeMethods.SdBoth);
            Win32RfcommTransport.NativeMethods.closesocket(sock);
        }
    }

    private void CloseSocketSafe(IntPtr expectedSocket)
    {
        lock (_socketLock)
        {
            if (_socket != expectedSocket || _socket == Win32RfcommTransport.NativeMethods.InvalidSocket)
            {
                return;
            }

            _socket = Win32RfcommTransport.NativeMethods.InvalidSocket;
            IsOpen = false;
        }

        Win32RfcommTransport.NativeMethods.shutdown(expectedSocket, Win32RfcommTransport.NativeMethods.SdBoth);
        Win32RfcommTransport.NativeMethods.closesocket(expectedSocket);
    }
}
