namespace EarPC.Bluetooth;

public sealed record LowBatteryAlert(string Component, int Percent, string DeviceName);

/// <summary>
/// Tracks per-component battery levels with hysteresis so low-battery desktop notifications
/// fire once per discharge below the configured threshold.
/// </summary>
public sealed class LowBatteryMonitor
{
    public const int HysteresisPercent = 5;

    private readonly Dictionary<string, bool> _alerted = new(StringComparer.OrdinalIgnoreCase);
    private string _activeDeviceKey = string.Empty;

    public void Reset()
    {
        _alerted.Clear();
        _activeDeviceKey = string.Empty;
    }

    public IReadOnlyList<LowBatteryAlert> Evaluate(FlyoutState state, int thresholdPercent)
    {
        if (!state.IsConnected)
        {
            Reset();
            return [];
        }

        var clampedThreshold = Math.Clamp(thresholdPercent, 5, 50);
        var deviceKey = $"{state.ModelBase}|{state.DeviceName}";
        if (!string.Equals(deviceKey, _activeDeviceKey, StringComparison.OrdinalIgnoreCase))
        {
            _alerted.Clear();
            _activeDeviceKey = deviceKey;
        }

        var alerts = new List<LowBatteryAlert>();
        var deviceName = string.IsNullOrWhiteSpace(state.DeviceName) ? "Nothing Ear" : state.DeviceName.Trim();

        if (state.Battery.IsStereo)
        {
            CheckSlot("Headphones", state.Battery.Stereo, clampedThreshold, deviceName, alerts);
        }
        else
        {
            CheckSlot("Left", state.Battery.Left, clampedThreshold, deviceName, alerts);
            CheckSlot("Right", state.Battery.Right, clampedThreshold, deviceName, alerts);
            CheckSlot("Case", state.Battery.CaseLevel, clampedThreshold, deviceName, alerts);
        }

        return alerts;
    }

    private void CheckSlot(string slot, int? level, int threshold, string deviceName, List<LowBatteryAlert> alerts)
    {
        if (!level.HasValue)
        {
            return;
        }

        var pct = level.Value;
        if (pct >= threshold + HysteresisPercent)
        {
            _alerted[slot] = false;
            return;
        }

        if (pct > 0 && pct <= threshold && !(_alerted.TryGetValue(slot, out var already) && already))
        {
            _alerted[slot] = true;
            alerts.Add(new LowBatteryAlert(slot, pct, deviceName));
        }
    }
}
