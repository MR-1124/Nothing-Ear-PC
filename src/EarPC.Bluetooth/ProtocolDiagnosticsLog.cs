using System.Collections.Concurrent;

namespace EarPC.Bluetooth;

public sealed record DiagnosticLogEntry(
    DateTimeOffset Timestamp,
    string Direction,
    string PortId,
    string Summary);

/// <summary>
/// Thread-safe bounded ring buffer capturing Bluetooth serial lifecycle and packet diagnostics.
/// </summary>
public sealed class ProtocolDiagnosticsLog
{
    private readonly int _capacity;
    private readonly ConcurrentQueue<DiagnosticLogEntry> _entries = new();

    public ProtocolDiagnosticsLog(int capacity = 250)
    {
        _capacity = Math.Max(10, capacity);
    }

    public void Record(string direction, string portId, string summary)
    {
        _entries.Enqueue(new DiagnosticLogEntry(DateTimeOffset.Now, direction, portId, summary));
        while (_entries.Count > _capacity && _entries.TryDequeue(out _))
        {
        }
    }

    public void RecordBytes(string direction, string portId, ReadOnlySpan<byte> bytes)
    {
        string hex = Convert.ToHexString(bytes.Length > 32 ? bytes[..32] : bytes);
        string suffix = bytes.Length > 32 ? $" ... ({bytes.Length}B)" : $" ({bytes.Length}B)";
        Record(direction, portId, $"{hex}{suffix}");
    }

    public IReadOnlyList<DiagnosticLogEntry> Snapshot() => _entries.ToArray();

    public void Clear()
    {
        while (_entries.TryDequeue(out _))
        {
        }
    }

    public string FormatAsText()
    {
        var lines = _entries.Select(e => $"[{e.Timestamp:HH:mm:ss.fff}] {e.Direction,-5} {e.PortId}: {e.Summary}");
        return string.Join(Environment.NewLine, lines);
    }
}
