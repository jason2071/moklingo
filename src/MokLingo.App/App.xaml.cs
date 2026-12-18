using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MokLingo.App.Engine;
using MokLingo.App.Services;
using MokLingo.Core;

namespace MokLingo.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private TrayIconService? _tray;
    private SettingsWindow? _window;
    private SettingsSession? _session;
    private EngineHost? _host;
    private InspectorWindow? _inspector;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.EnsureDirectories();
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        AppLog.Info($"MokLingo {version} starting (args: {string.Join(" ", e.Args)})");

        _mutex = new Mutex(true, @"Local\MokLingo.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("MokLingo กำลังทำงานอยู่แล้ว — เปิดได้จากไอคอน MokLingo ใน System Tray", "MokLingo", MessageBoxButton.OK, MessageBoxImage.Information);
            _mutex.Dispose();
            _mutex = null;
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => AppLog.Error("Unhandled exception", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };

        try
        {
            _session = new SettingsSession(AppPaths.SettingsFile, AppPaths.SecretsFile);
            _host = new EngineHost(_session);
            _host.InspectorToggleRequested += ToggleInspector;
            _window = new SettingsWindow(_session);
            _tray = new TrayIconService(ShowInspector, ShowSettings, ExitApp);

            // Normal launch opens the MAIN window = Inspector (control center). The settings window is secondary:
            // opened from the Inspector's "ตั้งค่า" button, the tray menu, or Ctrl+Alt+I / F1-style flows.
            // "--tray" starts hidden (for autostart later).
            if (e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase))
                AppLog.Info("started hidden in tray (--tray)");
            else
                ShowInspector();
        }
        catch (Exception ex)
        {
            AppLog.Error("Startup failed", ex);
            MessageBox.Show("เปิด MokLingo ไม่สำเร็จ: " + ex.Message, "MokLingo", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    public void ShowSettings()
    {
        if (_window is null) return;
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void ShowInspector()
    {
        if (_host is null || _session is null) return;
        if (_inspector is null)
        {
            _inspector = new InspectorWindow(_host, _session);
            _inspector.Closed += (_, _) => _inspector = null;
            _inspector.Show();
        }
        else if (!_inspector.IsVisible)
        {
            _inspector.Show();
        }
        if (_inspector.WindowState == WindowState.Minimized) _inspector.WindowState = WindowState.Normal;
        _inspector.Activate();
    }

    public void ToggleInspector()
    {
        if (_inspector is { IsVisible: true, IsActive: true })
        {
            _inspector.Hide();
            return;
        }
        ShowInspector();
    }

    public void ExitApp()
    {
        AppLog.Info("Exit requested from tray");
        try { _inspector?.Close(); } catch { /* ignore */ }
        try { _host?.Dispose(); } catch { /* ignore */ }
        try { _window?.ForceExit(); } catch { /* ignore */ }
        try { _tray?.Dispose(); } catch { /* ignore */ }
        _tray = null;
        Shutdown(0);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs args)
    {
        AppLog.Error("Unhandled UI exception", args.Exception);
        args.Handled = true;
        MessageBox.Show("เกิดข้อผิดพลาด: " + args.Exception.Message + "\n(รายละเอียดถูกบันทึกไว้ใน log)", "MokLingo", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _tray?.Dispose(); } catch { /* ignore */ }
        if (_ownsMutex)
        {
            try { _mutex?.ReleaseMutex(); } catch { /* ignore */ }
        }
        _mutex?.Dispose();
        AppLog.Info("MokLingo exiting");
        base.OnExit(e);
    }
}
