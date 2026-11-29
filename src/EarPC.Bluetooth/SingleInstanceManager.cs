using System.IO.Pipes;
using System.Text;

namespace EarPC.Bluetooth;

/// <summary>
/// Ensures only one interactive desktop instance runs at a time and forwards activation signals.
/// </summary>
public sealed class SingleInstanceManager : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenTask;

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

    public void StartListening(Action onActivate)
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
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(_cts.Token);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    string? line = await reader.ReadLineAsync(_cts.Token);
                    if (string.Equals(line, "ACTIVATE", StringComparison.Ordinal))
                    {
                        onActivate();
                    }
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
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            await client.ConnectAsync((int)(timeout ?? TimeSpan.FromSeconds(2)).TotalMilliseconds);
            await using var writer = new StreamWriter(client, Encoding.UTF8) { AutoFlush = true };
            await writer.WriteLineAsync("ACTIVATE");
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (IsPrimary)
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
        _mutex.Dispose();
        _cts.Dispose();
    }
}
