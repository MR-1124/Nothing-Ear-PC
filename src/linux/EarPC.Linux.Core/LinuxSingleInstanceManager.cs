using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace EarPC.Linux.Core;

/// <summary>
/// Single-instance coordinator using an exclusive lock file, binary identity metadata, and a Unix
/// domain socket under <c>$XDG_RUNTIME_DIR/NothingEarPC</c> (with temp fallback). Secondary
/// invocations send <c>ACTIVATE</c> over the UDS socket, or cleanly replace stale/older-version
/// instances (e.g. a background tray process left behind after a <c>.deb</c>/<c>.tar.gz</c> upgrade).
/// </summary>
public sealed class LinuxSingleInstanceManager : IDisposable
{
    public const string ActivateCommand = "ACTIVATE";

    private readonly FileStream? _lockStream;
    private readonly Socket? _serverSocket;
    private readonly CancellationTokenSource? _serverCts;
    private readonly string _socketPath;
    private readonly string _lockPath;
    private readonly string _metaPath;
    private bool _disposed;

    public bool IsPrimary { get; }

    public event Action? ActivationRequested;

    private LinuxSingleInstanceManager(
        bool isPrimary,
        string lockPath,
        string metaPath,
        string socketPath,
        FileStream? lockStream,
        Socket? serverSocket,
        CancellationTokenSource? serverCts)
    {
        IsPrimary = isPrimary;
        _lockPath = lockPath;
        _metaPath = metaPath;
        _socketPath = socketPath;
        _lockStream = lockStream;
        _serverSocket = serverSocket;
        _serverCts = serverCts;

        if (isPrimary && _serverSocket is not null && _serverCts is not null)
        {
            _ = Task.Run(() => ListenLoopAsync(_serverSocket, _serverCts.Token));
        }
    }

    public static LinuxSingleInstanceManager Acquire(
        string? runtimeDirectoryOverride = null,
        string instanceKey = "nothing-ear-pc",
        bool replaceStaleInstance = false,
        string? binaryStampOverride = null)
    {
        var baseRuntimeDir = ResolveRuntimeDirectory(runtimeDirectoryOverride);
        var instanceDir = Path.Combine(baseRuntimeDir, "NothingEarPC");
        Directory.CreateDirectory(instanceDir);

        var lockPath = Path.Combine(instanceDir, $"{instanceKey}.lock");
        var metaPath = Path.Combine(instanceDir, $"{instanceKey}.meta");
        var socketPath = Path.Combine(instanceDir, $"{instanceKey}.sock");
        var currentStamp = binaryStampOverride ?? BuildCurrentBinaryStamp();

        var lockStream = TryAcquireLockStream(lockPath);
        if (lockStream is null && replaceStaleInstance)
        {
            TryTerminateStaleOrOutdatedHolder(lockPath, metaPath, currentStamp);
            for (var attempt = 0; attempt < 30 && lockStream is null; attempt++)
            {
                Thread.Sleep(50);
                lockStream = TryAcquireLockStream(lockPath);
            }
        }

        if (lockStream is null)
        {
            return new LinuxSingleInstanceManager(false, lockPath, metaPath, socketPath, null, null, null);
        }

        try
        {
            WriteMetadataFile(metaPath, Environment.ProcessId, currentStamp);

            if (File.Exists(socketPath))
            {
                File.Delete(socketPath);
            }

            var serverSocket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            serverSocket.Bind(new UnixDomainSocketEndPoint(socketPath));
            serverSocket.Listen(8);

            var cts = new CancellationTokenSource();
            return new LinuxSingleInstanceManager(true, lockPath, metaPath, socketPath, lockStream, serverSocket, cts);
        }
        catch
        {
            lockStream.Dispose();
            throw;
        }
    }

    private static FileStream? TryAcquireLockStream(string lockPath)
    {
        FileStream? lockStream = null;
        try
        {
            lockStream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            lockStream.SetLength(0);
            var pidBytes = Encoding.UTF8.GetBytes(Environment.ProcessId.ToString());
            lockStream.Write(pidBytes);
            lockStream.Flush();
            return lockStream;
        }
        catch (IOException)
        {
            lockStream?.Dispose();
            return null;
        }
    }

    internal static string BuildCurrentBinaryStamp()
    {
        var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
                      ?? typeof(LinuxSingleInstanceManager).Assembly.GetName().Version?.ToString()
                      ?? "0.0.0.0";
        var exePath = Environment.ProcessPath ?? AppContext.BaseDirectory;
        try
        {
            if (File.Exists(exePath))
            {
                var fi = new FileInfo(exePath);
                return $"{version}|{exePath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            }
        }
        catch
        {
            // Fall through to version + path stamp.
        }

        return $"{version}|{exePath}";
    }

    internal static bool ShouldReplaceRunningInstance(
        int holderPid,
        int currentPid,
        string? holderStamp,
        string currentStamp,
        string? procExeTarget)
    {
        if (holderPid <= 1 || holderPid == currentPid)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(procExeTarget) &&
            procExeTarget.EndsWith(" (deleted)", StringComparison.Ordinal))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(holderStamp))
        {
            // Missing .meta stamp indicates an older build running in the background.
            return true;
        }

        return !string.Equals(holderStamp.Trim(), currentStamp.Trim(), StringComparison.Ordinal);
    }

    private static void TryTerminateStaleOrOutdatedHolder(string lockPath, string metaPath, string currentStamp)
    {
        var holderPid = 0;
        string? holderStamp = null;

        try
        {
            if (File.Exists(metaPath))
            {
                var lines = File.ReadAllLines(metaPath);
                if (lines.Length >= 1 && int.TryParse(lines[0].Trim(), out var parsedPid))
                {
                    holderPid = parsedPid;
                }

                if (lines.Length >= 2)
                {
                    holderStamp = lines[1].Trim();
                }
            }
            else if (File.Exists(lockPath))
            {
                using var readStream = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(readStream, Encoding.UTF8);
                var pidText = reader.ReadLine()?.Trim();
                if (int.TryParse(pidText, out var parsedPid))
                {
                    holderPid = parsedPid;
                }
            }
        }
        catch
        {
            // Ignore metadata read races.
        }

        string? procExeTarget = null;
        string? procComm = null;
        if (OperatingSystem.IsLinux() && holderPid > 1)
        {
            try
            {
                var exeLink = $"/proc/{holderPid}/exe";
                if (File.Exists(exeLink))
                {
                    procExeTarget = new FileInfo(exeLink).LinkTarget
                                    ?? File.ResolveLinkTarget(exeLink, returnFinalTarget: false)?.FullName;
                }

                var commPath = $"/proc/{holderPid}/comm";
                if (File.Exists(commPath))
                {
                    procComm = File.ReadAllText(commPath).Trim();
                }
            }
            catch
            {
                // Process may have exited concurrently or belong to another user.
            }
        }

        if (!ShouldReplaceRunningInstance(holderPid, Environment.ProcessId, holderStamp, currentStamp, procExeTarget))
        {
            return;
        }

        if (OperatingSystem.IsLinux() &&
            !string.IsNullOrWhiteSpace(procComm) &&
            !procComm.StartsWith("NothingEarPC", StringComparison.OrdinalIgnoreCase) &&
            !procComm.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            using var proc = Process.GetProcessById(holderPid);
            proc.Kill(entireProcessTree: false);
            proc.WaitForExit(1200);
        }
        catch
        {
            // Process may already have exited or be inaccessible.
        }
    }

    private static void WriteMetadataFile(string metaPath, int pid, string stamp)
    {
        try
        {
            File.WriteAllText(metaPath, $"{pid}\n{stamp}\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch
        {
            // Non-fatal.
        }
    }

    public async Task<bool> TryNotifyPrimaryAsync(CancellationToken cancellationToken = default)
    {
        if (IsPrimary || !File.Exists(_socketPath))
        {
            return false;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(1500);

            using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await client.ConnectAsync(new UnixDomainSocketEndPoint(_socketPath), timeoutCts.Token).ConfigureAwait(false);

            var payload = Encoding.UTF8.GetBytes(ActivateCommand + "\n");
            await client.SendAsync(payload, SocketFlags.None, timeoutCts.Token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task ListenLoopAsync(Socket serverSocket, CancellationToken ct)
    {
        var buffer = new byte[128];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var client = await serverSocket.AcceptAsync(ct).ConfigureAwait(false);
                var read = await client.ReceiveAsync(buffer, SocketFlags.None, ct).ConfigureAwait(false);
                if (read > 0)
                {
                    var command = Encoding.UTF8.GetString(buffer, 0, read).Trim();
                    if (string.Equals(command, ActivateCommand, StringComparison.OrdinalIgnoreCase))
                    {
                        ActivationRequested?.Invoke();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                // Keep listener alive on transient client disconnects.
            }
        }
    }

    public static string ResolveRuntimeDirectory(string? overrideDir = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            return overrideDir;
        }

        var xdgRuntime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(xdgRuntime))
        {
            return xdgRuntime;
        }

        return Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _serverCts?.Cancel();
            _serverSocket?.Dispose();
        }
        catch
        {
            // Ignore shutdown exceptions.
        }

        _serverCts?.Dispose();
        _lockStream?.Dispose();

        if (IsPrimary)
        {
            try
            {
                if (File.Exists(_socketPath))
                {
                    File.Delete(_socketPath);
                }

                if (File.Exists(_metaPath))
                {
                    File.Delete(_metaPath);
                }

                if (File.Exists(_lockPath))
                {
                    File.Delete(_lockPath);
                }
            }
            catch
            {
                // Ignore cleanup failure.
            }
        }
    }
}
