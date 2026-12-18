using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MokLingo.App.Engine;
using MokLingo.App.Pages;
using MokLingo.App.Services;
using MokLingo.Core;

namespace MokLingo.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsSession _session;
    private readonly SettingsPageBase[] _pages;
    private bool _exiting;

    public SettingsWindow(SettingsSession session, EngineHost host)
    {
        _session = session;
        InitializeComponent();

        _pages = new SettingsPageBase[]
        {
            new GeneralPage(session),
            new ProvidersPage(session),
            new EnginePage(session),
            new OverlayPage(session),
            new GlossaryPage(session),
            new HotkeysPage(session),
            new AboutPage(session, host.ClearCache),
        };

        var version = typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        VersionText.Text = $"MokLingo {version}";
        NavList.SelectedIndex = 0;

        _session.DirtyChanged += UpdateSaveState;
        _session.Reloaded += OnSessionReloaded;
        UpdateSaveState();
        StatusText.Text = $"ข้อมูลอยู่ที่ {AppPaths.DataDir}";
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (_session.IsDirty) SaveWithFeedback();
        }
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PageHost is null || _pages is null) return;
        int i = NavList.SelectedIndex;
        if (i >= 0 && i < _pages.Length) PageHost.Content = _pages[i];
    }

    private void OnSessionReloaded()
    {
        foreach (var p in _pages) p.Reload();
        UpdateSaveState();
    }

    private void UpdateSaveState()
    {
        SaveButton.IsEnabled = _session.IsDirty;
        if (_session.IsDirty)
        {
            StatusText.Foreground = Res("Warn");
            StatusText.Text = "มีการเปลี่ยนแปลงที่ยังไม่บันทึก — กด \"บันทึก\" หรือ Ctrl+S";
        }
        else if (StatusText.Text.StartsWith("มีการเปลี่ยนแปลงที่ยังไม่บันทึก", StringComparison.Ordinal))
        {
            StatusText.Foreground = Res("TextMuted");
            StatusText.Text = $"ข้อมูลอยู่ที่ {AppPaths.DataDir}";
            StatusText.ToolTip = null;
        }
    }

    private bool SaveWithFeedback()
    {
        if (_session.Save(out var errors, out var warnings))
        {
            // Reload only the pages whose displayed text gets normalized on save (Overlay hex colours, Hotkeys
            // "alt+ctrl+t" -> "Ctrl+Alt+T"). Other pages keep their UI state (provider test result, open picker, ...).
            _pages[3].Reload();
            _pages[5].Reload();

            var time = _session.LastSavedAt?.ToString("HH:mm:ss");
            if (warnings.Count == 0)
            {
                StatusText.Foreground = Res("Good");
                StatusText.Text = $"บันทึกแล้ว • {time} • {AppPaths.SettingsFile}";
                StatusText.ToolTip = null;
            }
            else
            {
                // Saved fine, but translating is not ready yet (e.g. default provider has no model / no API key).
                StatusText.Foreground = Res("Warn");
                StatusText.Text = $"บันทึกแล้ว • {time} — ยังไม่พร้อมแปล: {warnings[0]}" + (warnings.Count > 1 ? $" (+{warnings.Count - 1} — ชี้เพื่อดูทั้งหมด)" : "");
                StatusText.ToolTip = string.Join("\n", warnings);
            }
            AppLog.Info("settings saved" + (warnings.Count > 0 ? $" (warnings: {string.Join(" | ", warnings)})" : ""));
            return true;
        }

        StatusText.Foreground = Res("Bad");
        StatusText.Text = "บันทึกไม่สำเร็จ: " + errors[0];
        StatusText.ToolTip = string.Join("\n", errors);
        MessageBox.Show("ยังบันทึกไม่ได้ เพราะ:\n\n• " + string.Join("\n• ", errors), "MokLingo — ตรวจสอบการตั้งค่า", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveWithFeedback();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_exiting)
        {
            base.OnClosing(e);
            return;
        }

        if (_session.IsDirty)
        {
            var r = MessageBox.Show(
                "มีการเปลี่ยนแปลงที่ยังไม่บันทึก — บันทึกก่อนปิดหรือไม่?",
                "MokLingo", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
            if (r == MessageBoxResult.Yes && !SaveWithFeedback())
            {
                e.Cancel = true;
                return;
            }
            if (r == MessageBoxResult.No) _session.DiscardChanges();
        }

        // Closing the window hides it to the tray; the app keeps running (exit via the tray menu).
        e.Cancel = true;
        Hide();
    }

    /// <summary>Really closes the window (used when the user exits from the tray).</summary>
    public void ForceExit()
    {
        _exiting = true;
        Close();
    }

    private Brush Res(string key) => (Brush)FindResource(key);
}
