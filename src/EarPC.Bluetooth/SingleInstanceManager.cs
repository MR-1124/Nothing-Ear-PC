using System.IO.Pipes;
using System.Text;

namespace EarPC.Bluetooth;

/// <summary>
/// Ensures only one interactive desktop instance runs at a time and handles bidirectional
/// CLI/IPC control commands over a local Named Pipe.
/// </summary>
public sealed class SingleInstanceManager : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenTask;
    private int _disposed;

    private SingleInstanceManager(Mutex mutex, string pipeName, bool isPrimary)
    {
        _mutex = mutex;
        _pipeName = pipeName;
        IsPrimary = isPrimary;
    }

    public bool IsPrimary { get; }

    public static SingleInstanceManager Acquire(string instanceKey = "NothingEarPC_Main")
    {
        string mutexName = $"Local\\{instanceKey}_Mutex";
        string pipeName = $"{instanceKey}_Pipe";
        var mutex = new Mutex(initiallyOwned: true, name: mutexName, createdNew: out bool createdNew);
        return new SingleInstanceManager(mutex, pipeName, createdNew);
    }

    public void StartListening(Action onActivate) =>
        StartListening(req =>
        {
            if (string.Equals(req.Command, IpcCommandProtocol.CmdActivate, StringComparison.OrdinalIgnoreCase))
            {
                onActivate();
            }
            return Task.FromResult(IpcResponse.Success());
        });

    public void StartListening(Func<IpcRequest, Task<IpcResponse>> handler)
    {
        if (!IsPrimary || _listenTask is not null)
        {
            return;
        }

        _listenTask = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.InOut,
                        4,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                    await using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                    string? line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                    IpcResponse response;
                    if (IpcCommandProtocol.TryParseRequest(line, out var request) && request is not null)
                    {
                        response = await handler(request).ConfigureAwait(false);
                    }
                    else
                    {
                        response = IpcResponse.Fail("Invalid IPC command.");
                    }

                    await writer.WriteLineAsync(IpcCommandProtocol.SerializeResponse(response)).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(150, _cts.Token).ConfigureAwait(false);
                }
            }
        }, _cts.Token);
    }

    public async Task<bool> TryNotifyPrimaryAsync(TimeSpan? timeout = null)
    {
        var resp = await TrySendRequestAsync(new IpcRequest { Command = IpcCommandProtocol.CmdActivate }, timeout).ConfigureAwait(false);
        return resp is { Ok: true };
    }

    public async Task<IpcResponse?> TrySendRequestAsync(IpcRequest request, TimeSpan? timeout = null)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut);
            await client.ConnectAsync((int)(timeout ?? TimeSpan.FromSeconds(2)).TotalMilliseconds).ConfigureAwait(false);
            using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            await writer.WriteLineAsync(IpcCommandProtocol.SerializeRequest(request)).ConfigureAwait(false);
            string? responseLine = await reader.ReadLineAsync().WaitAsync(timeout ?? TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            return IpcCommandProtocol.TryParseResponse(responseLine, out var parsed) ? parsed : IpcResponse.Success();
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        try { _cts.Cancel(); } catch { }
        if (_listenTask is not null)
        {
            try { _listenTask.Wait(TimeSpan.FromMilliseconds(500)); } catch { }
        }
        if (IsPrimary)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
        _cts.Dispose();
    }
}
