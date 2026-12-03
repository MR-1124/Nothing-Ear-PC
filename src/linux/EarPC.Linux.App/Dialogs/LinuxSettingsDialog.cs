using System.Runtime.InteropServices;
using EarPC.Bluetooth;
using EarPC.Linux.App.Interop;
using EarPC.Linux.Core;

namespace EarPC.Linux.App.Dialogs;

/// <summary>
/// Modal GTK3 Settings &amp; Packet Diagnostics dialog matching Windows <c>SettingsDialog</c>:
/// startup via XDG Autostart, background auto-connect, tray behavior, Light/Dark theme,
/// remembered device forget, data directory launcher, and live RFCOMM log inspection.
/// </summary>
internal sealed class LinuxSettingsDialog
{
    private readonly IntPtr _parentWindow;
    private readonly AppEnvironment _env;
    private readonly AppSettings _settings;
    private readonly ProtocolDiagnosticsLog _diagnostics;
    private readonly Action<bool> _onThemeChanged;
    private readonly Action<string> _openFolder;
    private readonly Action _onSaved;
    private readonly bool _isTrayHostAvailable;
    private readonly List<Delegate> _pinnedDelegates = [];
    private readonly string _initialTheme;

    private IntPtr _dialog;
    private IntPtr _autostartCheck;
    private IntPtr _autoConnectCheck;
    private IntPtr _closeToTrayCheck;
    private IntPtr _minimizeToTrayCheck;
    private IntPtr _darkRadio;
    private IntPtr _lightRadio;
    private IntPtr _rememberedLabel;
    private IntPtr _forgetBtn;
    private IntPtr _diagnosticsView;

    public LinuxSettingsDialog(
        IntPtr parentWindow,
        AppEnvironment env,
        AppSettings settings,
        ProtocolDiagnosticsLog diagnostics,
        bool isTrayHostAvailable,
        Action<bool> onThemeChanged,
        Action<string> openFolder,
        Action onSaved)
    {
        _parentWindow = parentWindow;
        _env = env;
        _settings = settings;
        _diagnostics = diagnostics;
        _isTrayHostAvailable = isTrayHostAvailable;
        _onThemeChanged = onThemeChanged;
        _openFolder = openFolder;
        _onSaved = onSaved;
        _initialTheme = settings.Theme;
    }

    public void Show()
    {
        var ver = LinuxDesktopBridgeHelpers.GetAppVersion();
        _dialog = LinuxGtkInterop.gtk_window_new(LinuxGtkInterop.GtkWindowToplevel);
        LinuxGtkInterop.gtk_window_set_title(_dialog, $"Nothing Ear (PC) v{ver} — Settings & Diagnostics");
        LinuxGtkInterop.gtk_window_set_default_size(_dialog, 560, 620);
        LinuxGtkInterop.gtk_window_set_resizable(_dialog, false);

        if (_parentWindow != IntPtr.Zero)
        {
            LinuxGtkInterop.gtk_window_set_transient_for(_dialog, _parentWindow);
            LinuxGtkInterop.gtk_window_set_position(_dialog, LinuxGtkInterop.GtkWindowPositionCenterOnParent);
        }
        else
        {
            LinuxGtkInterop.gtk_window_set_position(_dialog, LinuxGtkInterop.GtkWindowPositionCenter);
        }

        LinuxGtkInterop.gtk_window_set_modal(_dialog, true);
        AddCssClass(_dialog, _settings.IsLightTheme ? "ear-light" : "ear-dark");
        AddCssClass(_dialog, "ear-picker-window");

        var deleteCb = PinDelegate<LinuxGtkInterop.DeleteEventCallback>((_, _, _) =>
        {
            CancelAndClose();
            return true;
        });
        LinuxGtkInterop.g_signal_connect_data(_dialog, "delete-event", Marshal.GetFunctionPointerForDelegate(deleteCb), IntPtr.Zero, IntPtr.Zero, 0);

        var root = LinuxGtkInterop.gtk_box_new(LinuxGtkInterop.GtkOrientationVertical, 10);
        LinuxGtkInterop.gtk_widget_set_margin_start(root, 18);
        LinuxGtkInterop.gtk_widget_set_margin_end(root, 18);
        LinuxGtkInterop.gtk_widget_set_margin_top(root, 16);
        LinuxGtkInterop.gtk_widget_set_margin_bottom(root, 16);

        // Startup & Tray toggles
        AddSectionTitle(root, "Behavior & System Tray");
        _autostartCheck = CreateCheck("Start automatically on login (XDG Autostart)", _settings.StartWithWindows);
        _autoConnectCheck = CreateCheck("Auto-connect remembered earbuds in background", _settings.AutoConnectRemembered);
        _closeToTrayCheck = CreateCheck("Close button hides window to system tray", _settings.CloseToTray);
        _minimizeToTrayCheck = CreateCheck("Minimize button hides window to system tray", _settings.MinimizeToTray);

        LinuxGtkInterop.gtk_box_pack_start(root, _autostartCheck, false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(root, _autoConnectCheck, false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(root, _closeToTrayCheck, false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(root, _minimizeToTrayCheck, false, false, 0);

        var trayStatusText = _isTrayHostAvailable
            ? "System tray host active (StatusNotifierItem detected)."
            : "No system tray host detected (common on stock GNOME) — close button exits instead of hiding.";
        var trayStatusLabel = LinuxGtkInterop.gtk_label_new(trayStatusText);
        LinuxGtkInterop.gtk_label_set_xalign(trayStatusLabel, 0f);
        LinuxGtkInterop.gtk_label_set_line_wrap(trayStatusLabel, true);
        AddCssClass(trayStatusLabel, "ear-picker-subtitle");
        LinuxGtkInterop.gtk_box_pack_start(root, trayStatusLabel, false, false, 0);

        // Theme selection
        AddSectionTitle(root, "Appearance");
        var themeRow = LinuxGtkInterop.gtk_box_new(LinuxGtkInterop.GtkOrientationHorizontal, 16);
        _darkRadio = LinuxGtkInterop.gtk_radio_button_new_with_label_from_widget(IntPtr.Zero, "Dark Mode");
        _lightRadio = LinuxGtkInterop.gtk_radio_button_new_with_label_from_widget(_darkRadio, "Light Mode");
        LinuxGtkInterop.gtk_toggle_button_set_active(_settings.IsLightTheme ? _lightRadio : _darkRadio, true);

        var lightToggleCb = PinDelegate<LinuxGtkInterop.ToggledCallback>((_, _) =>
        {
            var isLight = LinuxGtkInterop.gtk_toggle_button_get_active(_lightRadio);
            ApplyDialogThemeClass(isLight);
            _onThemeChanged(isLight);
        });
        LinuxGtkInterop.g_signal_connect_data(_lightRadio, "toggled", Marshal.GetFunctionPointerForDelegate(lightToggleCb), IntPtr.Zero, IntPtr.Zero, 0);

        LinuxGtkInterop.gtk_box_pack_start(themeRow, _darkRadio, false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(themeRow, _lightRadio, false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(root, themeRow, false, false, 0);

        // Storage & Remembered Devices
        AddSectionTitle(root, "Storage & Remembered Devices");
        var modeLabel = _env.IsPortable ? "Portable" : "Installed";
        var storageLabel = LinuxGtkInterop.gtk_label_new($"{modeLabel} · v{ver} · {_env.DataDirectory}");
        LinuxGtkInterop.gtk_label_set_xalign(storageLabel, 0f);
        LinuxGtkInterop.gtk_label_set_line_wrap(storageLabel, true);
        AddCssClass(storageLabel, "ear-picker-subtitle");
        LinuxGtkInterop.gtk_box_pack_start(root, storageLabel, false, false, 0);

        var storageBtnRow = LinuxGtkInterop.gtk_box_new(LinuxGtkInterop.GtkOrientationHorizontal, 8);
        _rememberedLabel = LinuxGtkInterop.gtk_label_new(string.Empty);
        LinuxGtkInterop.gtk_label_set_xalign(_rememberedLabel, 0f);
        AddCssClass(_rememberedLabel, "ear-picker-subtitle");
        LinuxGtkInterop.gtk_box_pack_start(storageBtnRow, _rememberedLabel, true, true, 0);

        _forgetBtn = CreateButton("Forget Saved Devices", () =>
        {
            _settings.ClearRememberedDevices();
            AppSettingsStore.Save(_env, _settings);
            RefreshRememberedText();
        });
        var openFolderBtn = CreateButton("Open Data Folder", () =>
        {
            _env.EnsureDirectoriesExist();
            _openFolder(_env.DataDirectory);
        });
        LinuxGtkInterop.gtk_box_pack_start(storageBtnRow, _forgetBtn, false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(storageBtnRow, openFolderBtn, false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(root, storageBtnRow, false, false, 0);

        // Packet Diagnostics
        AddSectionTitle(root, "Bluetooth RFCOMM Packet Diagnostics");
        var diagScrolled = LinuxGtkInterop.gtk_scrolled_window_new(IntPtr.Zero, IntPtr.Zero);
        LinuxGtkInterop.gtk_scrolled_window_set_policy(diagScrolled, LinuxGtkInterop.GtkPolicyAutomatic, LinuxGtkInterop.GtkPolicyAutomatic);
        LinuxGtkInterop.gtk_widget_set_size_request(diagScrolled, -1, 155);

        _diagnosticsView = LinuxGtkInterop.gtk_text_view_new();
        LinuxGtkInterop.gtk_text_view_set_editable(_diagnosticsView, false);
        LinuxGtkInterop.gtk_text_view_set_monospace(_diagnosticsView, true);
        AddCssClass(_diagnosticsView, "ear-diag-view");

        LinuxGtkInterop.gtk_container_add(diagScrolled, _diagnosticsView);
        LinuxGtkInterop.gtk_box_pack_start(root, diagScrolled, true, true, 0);

        var diagActions = LinuxGtkInterop.gtk_box_new(LinuxGtkInterop.GtkOrientationHorizontal, 8);
        LinuxGtkInterop.gtk_box_pack_start(diagActions, CreateButton("Refresh Log", RefreshDiagnostics), false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(diagActions, CreateButton("Copy Log", CopyDiagnosticsToClipboard), false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(diagActions, CreateButton("Clear Log", () =>
        {
            _diagnostics.Clear();
            RefreshDiagnostics();
        }), false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(root, diagActions, false, false, 0);

        // Footer Save / Cancel
        var footer = LinuxGtkInterop.gtk_box_new(LinuxGtkInterop.GtkOrientationHorizontal, 8);
        var spacer = LinuxGtkInterop.gtk_box_new(LinuxGtkInterop.GtkOrientationHorizontal, 0);
        LinuxGtkInterop.gtk_box_pack_start(footer, spacer, true, true, 0);
        LinuxGtkInterop.gtk_box_pack_start(footer, CreateButton("Cancel", CancelAndClose), false, false, 0);

        var saveBtn = CreateButton("Save", SaveAndClose);
        AddCssClass(saveBtn, "ear-primary-btn");
        LinuxGtkInterop.gtk_box_pack_start(footer, saveBtn, false, false, 0);
        LinuxGtkInterop.gtk_box_pack_start(root, footer, false, false, 0);

        LinuxGtkInterop.gtk_container_add(_dialog, root);
        RefreshRememberedText();
        RefreshDiagnostics();
        LinuxGtkInterop.gtk_widget_show_all(_dialog);
    }

    private void SaveAndClose()
    {
        var autostart = LinuxGtkInterop.gtk_toggle_button_get_active(_autostartCheck);
        var autoConnect = LinuxGtkInterop.gtk_toggle_button_get_active(_autoConnectCheck);
        var closeToTray = LinuxGtkInterop.gtk_toggle_button_get_active(_closeToTrayCheck);
        var minimizeToTray = LinuxGtkInterop.gtk_toggle_button_get_active(_minimizeToTrayCheck);
        var isLight = LinuxGtkInterop.gtk_toggle_button_get_active(_lightRadio);

        _settings.StartWithWindows = autostart;
        _settings.AutoConnectRemembered = autoConnect;
        _settings.CloseToTray = closeToTray;
        _settings.MinimizeToTray = minimizeToTray;
        _settings.Theme = isLight ? "light" : "dark";

        AppSettingsStore.Save(_env, _settings);
        try
        {
            XdgAutostartService.SetEnabled(autostart, isPortable: _env.IsPortable);
        }
        catch
        {
            // Non-fatal in read-only or restricted environments.
        }

        _onThemeChanged(isLight);
        _onSaved();
        DestroyDialog();
    }

    private void CancelAndClose()
    {
        var wasLight = string.Equals(_initialTheme, "light", StringComparison.OrdinalIgnoreCase);
        _settings.Theme = _initialTheme;
        _onThemeChanged(wasLight);
        DestroyDialog();
    }

    private void DestroyDialog()
    {
        if (_dialog != IntPtr.Zero)
        {
            var dlg = _dialog;
            _dialog = IntPtr.Zero;
            LinuxGtkInterop.gtk_widget_destroy(dlg);
        }
    }

    private void RefreshRememberedText()
    {
        var count = _settings.RememberedDevices.Count;
        string summary;
        if (string.IsNullOrWhiteSpace(_settings.LastDeviceAddress) && count == 0)
        {
            summary = "Remembered devices: None";
            LinuxGtkInterop.gtk_widget_set_sensitive(_forgetBtn, false);
        }
        else if (!string.IsNullOrWhiteSpace(_settings.LastDeviceAddress))
        {
            var extra = count > 1 ? $" (+{count - 1} more)" : string.Empty;
            summary = $"Last: {_settings.LastDeviceName} ({_settings.LastDeviceAddress}){extra}";
            LinuxGtkInterop.gtk_widget_set_sensitive(_forgetBtn, true);
        }
        else
        {
            summary = $"Remembered devices: {count}";
            LinuxGtkInterop.gtk_widget_set_sensitive(_forgetBtn, true);
        }

        LinuxGtkInterop.gtk_label_set_text(_rememberedLabel, summary);
    }

    private void RefreshDiagnostics()
    {
        var text = _diagnostics.FormatAsText();
        if (string.IsNullOrWhiteSpace(text))
        {
            text = "(No Bluetooth packet activity recorded yet)";
        }

        var buffer = LinuxGtkInterop.gtk_text_view_get_buffer(_diagnosticsView);
        if (buffer != IntPtr.Zero)
        {
            LinuxGtkInterop.gtk_text_buffer_set_text(buffer, text, -1);
        }
    }

    private void CopyDiagnosticsToClipboard()
    {
        var text = _diagnostics.FormatAsText();
        var atom = LinuxGtkInterop.gdk_atom_intern("CLIPBOARD", true);
        if (atom == IntPtr.Zero)
        {
            return;
        }

        var clipboard = LinuxGtkInterop.gtk_clipboard_get(atom);
        if (clipboard != IntPtr.Zero)
        {
            LinuxGtkInterop.gtk_clipboard_set_text(clipboard, text, -1);
        }
    }

    private void ApplyDialogThemeClass(bool isLight)
    {
        var ctx = LinuxGtkInterop.gtk_widget_get_style_context(_dialog);
        if (ctx == IntPtr.Zero)
        {
            return;
        }

        if (isLight)
        {
            LinuxGtkInterop.gtk_style_context_remove_class(ctx, "ear-dark");
            LinuxGtkInterop.gtk_style_context_add_class(ctx, "ear-light");
        }
        else
        {
            LinuxGtkInterop.gtk_style_context_remove_class(ctx, "ear-light");
            LinuxGtkInterop.gtk_style_context_add_class(ctx, "ear-dark");
        }
    }

    private static void AddSectionTitle(IntPtr container, string title)
    {
        var label = LinuxGtkInterop.gtk_label_new(title);
        LinuxGtkInterop.gtk_label_set_xalign(label, 0f);
        AddCssClass(label, "ear-title");
        LinuxGtkInterop.gtk_box_pack_start(container, label, false, false, 2);
    }

    private static IntPtr CreateCheck(string label, bool initialActive)
    {
        var check = LinuxGtkInterop.gtk_check_button_new_with_label(label);
        LinuxGtkInterop.gtk_toggle_button_set_active(check, initialActive);
        return check;
    }

    private IntPtr CreateButton(string text, Action onClick)
    {
        var btn = LinuxGtkInterop.gtk_button_new_with_label(text);
        AddCssClass(btn, "ear-header-btn");
        var cb = PinDelegate<LinuxGtkInterop.ButtonClickedCallback>((_, _) => onClick());
        LinuxGtkInterop.g_signal_connect_data(btn, "clicked", Marshal.GetFunctionPointerForDelegate(cb), IntPtr.Zero, IntPtr.Zero, 0);
        return btn;
    }

    private static void AddCssClass(IntPtr widget, string className)
    {
        var ctx = LinuxGtkInterop.gtk_widget_get_style_context(widget);
        if (ctx != IntPtr.Zero)
        {
            LinuxGtkInterop.gtk_style_context_add_class(ctx, className);
        }
    }

    private TDelegate PinDelegate<TDelegate>(TDelegate del) where TDelegate : Delegate
    {
        _pinnedDelegates.Add(del);
        return del;
    }
}
