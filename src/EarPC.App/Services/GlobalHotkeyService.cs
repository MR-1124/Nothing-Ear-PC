using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace EarPC.App.Services;

/// <summary>
/// Registers opt-in system-wide Windows hotkeys (Ctrl+Alt+A/B/F) via Win32 RegisterHotKey.
/// </summary>
internal sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;

    private const int IdCycleAnc = 0x4101;
    private const int IdToggleBass = 0x4102;
    private const int IdToggleFlyout = 0x4103;

    private const uint VkA = 0x41;
    private const uint VkB = 0x42;
    private const uint VkF = 0x46;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly Window _window;
    private HwndSource? _source;
    private bool _registered;

    public event Action? CycleAncRequested;
    public event Action? ToggleBassRequested;
    public event Action? ToggleFlyoutRequested;

    public bool IsRegistered => _registered;

    public GlobalHotkeyService(Window window)
    {
        _window = window;
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            Register();
        }
        else
        {
            Unregister();
        }
    }

    private void Register()
    {
        if (_registered)
        {
            return;
        }

        var helper = new WindowInteropHelper(_window);
        if (helper.Handle == IntPtr.Zero)
        {
            return;
        }

        _source ??= HwndSource.FromHwnd(helper.Handle);
        if (_source is null)
        {
            return;
        }

        _source.AddHook(WndProc);
        const uint mods = ModControl | ModAlt | ModNoRepeat;
        RegisterHotKey(helper.Handle, IdCycleAnc, mods, VkA);
        RegisterHotKey(helper.Handle, IdToggleBass, mods, VkB);
        RegisterHotKey(helper.Handle, IdToggleFlyout, mods, VkF);
        _registered = true;
    }

    private void Unregister()
    {
        if (!_registered)
        {
            return;
        }

        var helper = new WindowInteropHelper(_window);
        if (helper.Handle != IntPtr.Zero)
        {
            UnregisterHotKey(helper.Handle, IdCycleAnc);
            UnregisterHotKey(helper.Handle, IdToggleBass);
            UnregisterHotKey(helper.Handle, IdToggleFlyout);
        }

        _source?.RemoveHook(WndProc);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            switch (wParam.ToInt32())
            {
                case IdCycleAnc:
                    CycleAncRequested?.Invoke();
                    handled = true;
                    break;
                case IdToggleBass:
                    ToggleBassRequested?.Invoke();
                    handled = true;
                    break;
                case IdToggleFlyout:
                    ToggleFlyoutRequested?.Invoke();
                    handled = true;
                    break;
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose() => Unregister();
}
