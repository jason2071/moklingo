using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MokLingo.App.Engine;
using MokLingo.App.Interop;
using MokLingo.App.Overlay;

namespace MokLingo.App;

/// <summary>
/// Main window: pick the game window, start/stop the engine, trigger "translate now" / Vision, toggle auto and
/// overlay visibility, and inspect the current translations (source -> Thai, copy). Kept minimal on purpose:
/// one short state line in the header, status text only when there is something to say, no hotkey list
/// (hotkeys are configurable in the settings window).
/// </summary>
public partial class InspectorWindow : Window
{
    private readonly EngineHost _host;
    private bool _loading;

    public InspectorWindow(EngineHost host)
    {
        _host = host;
        InitializeComponent();

        _host.StatusChanged += OnStatus;
        _host.BlocksChanged += OnBlocks;
        Closed += (_, _) =>
        {
            _host.StatusChanged -= OnStatus;
            _host.BlocksChanged -= OnBlocks;
        };

        RefreshTargets();
        ApplyStatus(_host.LastStatus ?? IdleStatus());
        ApplyBlocks(_host.LastBlocks);
    }

    private EngineStatus IdleStatus() => new(false, true, true, "", "", "", "", false, 0, 0, 0, 0, 0, "");

    private void OnStatus(EngineStatus st) => ApplyStatus(st);

    private void OnBlocks(IReadOnlyList<TranslatedBlock> blocks) => ApplyBlocks(blocks);

    private void RefreshTargets()
    {
        var wanted = _host.DefaultTargetExe;
        var list = _host.ListTargets().ToList();
        _loading = true;
        TargetBox.ItemsSource = list;
        // Only pre-select the last game that was translated; never auto-pick an arbitrary window
        // (the shell/desktop windows are already filtered out, anything else must be chosen on purpose).
        TargetBox.SelectedItem = string.IsNullOrWhiteSpace(wanted)
            ? null
            : list.FirstOrDefault(w => string.Equals(w.ExeName, wanted, StringComparison.OrdinalIgnoreCase));
        _loading = false;
        UpdateTargetPlaceholder();
    }

    private void TargetBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateTargetPlaceholder();

    private void UpdateTargetPlaceholder()
    {
        TargetPlaceholder.Visibility = TargetBox.SelectedItem is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshTargets();

    /// <summary>The settings window is the secondary window: opened from here (or the tray menu).</summary>
    private void OpenSettings_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowSettings();

    private void StartStop_Click(object sender, RoutedEventArgs e)
    {
        if (_host.LastStatus is { Running: true })
        {
            _host.StopEngine();
            return;
        }

        if (TargetBox.SelectedItem is not WindowInfo target)
        {
            MessageBox.Show("ยังไม่ได้เลือกหน้าต่างเกม — เปิดเกมก่อน แล้วกดรีเฟรช", "MokLingo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var (ok, error) = _host.StartEngine(target);
        if (!ok)
        {
            MessageBox.Show("เริ่มแปลไม่ได้: " + error, "MokLingo", MessageBoxButton.OK, MessageBoxImage.Warning);
            ApplyStatus(_host.LastStatus ?? IdleStatus());
        }
    }

    private void TranslateNow_Click(object sender, RoutedEventArgs e) => _host.TranslateNow();

    private void Vision_Click(object sender, RoutedEventArgs e) => _host.VisionOnce();

    private void Overlay_Click(object sender, RoutedEventArgs e) => _host.SetOverlayVisible(!(_host.LastStatus?.OverlayVisible ?? true));

    private void Auto_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _host.SetAuto(AutoBox.IsChecked == true);
    }

    private void ShowOverlay_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _host.SetOverlayVisible(ShowOverlayBox.IsChecked == true);
    }

    private void ApplyStatus(EngineStatus st)
    {
        _loading = true;
        AutoBox.IsChecked = st.Auto;
        ShowOverlayBox.IsChecked = st.OverlayVisible;
        _loading = false;

        AutoBox.IsEnabled = st.Running;
        ShowOverlayBox.IsEnabled = st.Running;
        TranslateNowButton.IsEnabled = st.Running;
        VisionButton.IsEnabled = st.Running;
        OverlayButton.IsEnabled = st.Running;
        TargetBox.IsEnabled = !st.Running;
        RefreshButton.IsEnabled = !st.Running;

        OverlayButton.Content = st.OverlayVisible ? "ซ่อน overlay" : "แสดง overlay";
        StartStopButton.Content = st.Running ? "■ หยุด" : "▶ เริ่มแปล";

        EngineInfoText.Text = st.Running ? "กำลังทำงาน" : "หยุดอยู่";
        StateDot.Fill = Res(st.Running ? (st.IsError ? "Warn" : "Accent") : "TextMuted");

        MessageText.Text = (st.Message ?? "").Trim();
        MessageText.Foreground = Res(st.IsError ? "Warn" : "TextPrimary");
        StatsText.Text = st.Running && (st.OcrMs > 0 || st.LlmMs > 0 || st.CacheHits > 0)
            ? $"OCR {st.OcrMs} ms · LLM {st.LlmMs} ms · cache {st.CacheHits}"
            : "";
        StatusPanel.Visibility = MessageText.Text.Length == 0 && StatsText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyBlocks(IReadOnlyList<TranslatedBlock> blocks)
    {
        BlocksList.ItemsSource = null;
        BlocksList.ItemsSource = blocks;
        EmptyHint.Visibility = blocks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyBlock_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TranslatedBlock b })
        {
            try { Clipboard.SetText(b.Translation); } catch { /* clipboard busy: ignore */ }
        }
    }

    private Brush Res(string key) => (Brush)FindResource(key);
}
