using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MokLingo.App.Engine;
using MokLingo.App.Interop;
using MokLingo.App.Overlay;
using MokLingo.App.Services;

namespace MokLingo.App;

/// <summary>
/// Control center / inspector (always on top, normal window): pick the game window, start/stop the engine,
/// trigger "translate now" / "Vision once", toggle auto and overlay visibility, and inspect current translations
/// (original + Thai, copy button) with live status and timing.
/// </summary>
public partial class InspectorWindow : Window
{
    private readonly EngineHost _host;
    private readonly SettingsSession _session;
    private bool _loading;

    public InspectorWindow(EngineHost host, SettingsSession session)
    {
        _host = host;
        _session = session;
        InitializeComponent();

        _host.StatusChanged += OnStatus;
        _host.BlocksChanged += OnBlocks;
        _session.Reloaded += OnSessionReloaded;
        Closed += (_, _) =>
        {
            _host.StatusChanged -= OnStatus;
            _host.BlocksChanged -= OnBlocks;
            _session.Reloaded -= OnSessionReloaded;
        };

        RefreshTargets();
        ApplyStatus(_host.LastStatus ?? StoppedStatus());
        ApplyBlocks(_host.LastBlocks);
        UpdateFooter();
    }

    private EngineStatus StoppedStatus() => new(false, true, true, "", "", _session.Settings.Engine.Mode, "หยุดอยู่", false, 0, 0, 0, 0, 0, "");

    private void OnStatus(EngineStatus st) => ApplyStatus(st);

    private void OnBlocks(IReadOnlyList<TranslatedBlock> blocks) => ApplyBlocks(blocks);

    private void OnSessionReloaded() => UpdateFooter();

    private void RefreshTargets()
    {
        var wanted = _host.DefaultTargetExe;
        var list = _host.ListTargets().ToList();
        _loading = true;
        TargetBox.ItemsSource = list;
        var pick = list.FirstOrDefault(w => string.Equals(w.ExeName, wanted, StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault();
        TargetBox.SelectedItem = pick;
        _loading = false;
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
            MessageBox.Show("ยังไม่ได้เลือกหน้าต่างเกม — เปิดเกมก่อน แล้วกด \"รีเฟรช\"", "MokLingo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var (ok, error) = _host.StartEngine(target);
        if (!ok)
        {
            MessageBox.Show("เริ่มแปลไม่ได้: " + error, "MokLingo", MessageBoxButton.OK, MessageBoxImage.Warning);
            ApplyStatus(_host.LastStatus ?? StoppedStatus());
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

        MessageText.Text = string.IsNullOrWhiteSpace(st.Message) ? (st.Running ? "พร้อม" : "หยุดอยู่") : st.Message;
        MessageText.Foreground = Res(st.IsError ? "Warn" : "TextPrimary");
        StatsText.Text = st.Running
            ? $"OCR {st.OcrMs} ms · LLM {st.LlmMs} ms · จุดที่แปล {st.BlockCount} · cache {st.CacheHits} · LLM {st.LlmCalls} คำขอ"
            : "";
        ProviderText.Text = st.Running && st.Provider.Length > 0 ? st.Provider : "";
        EngineInfoText.Text = st.Running
            ? $"กำลังทำงาน • {st.TargetExe} • โหมด {ModeLabel(st.Mode)} • Auto {(st.Auto ? "เปิด" : "ปิด")} • overlay {(st.OverlayVisible ? "แสดง" : "ซ่อน")}"
            : "ยังไม่เริ่ม — เลือกหน้าต่างเกมแล้วกด \"เริ่มแปล\"";
    }

    private static string ModeLabel(string mode) => mode switch
    {
        "vision" => "Vision",
        "ocr+llm" => "OCR+LLM",
        _ => "Hybrid (OCR+LLM)",
    };

    private void ApplyBlocks(IReadOnlyList<TranslatedBlock> blocks)
    {
        BlocksList.ItemsSource = null;
        BlocksList.ItemsSource = blocks;
    }

    private void CopyBlock_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TranslatedBlock b })
        {
            try { Clipboard.SetText(b.Translation); } catch { /* clipboard busy: ignore */ }
        }
    }

    private void UpdateFooter()
    {
        var hotkeys = _host.RegisteredHotkeys();
        var text = hotkeys.Count > 0 ? "ปุ่มลัด: " + string.Join(" · ", hotkeys) : "ปุ่มลัดยังไม่ได้ลงทะเบียน";
        if (!string.IsNullOrEmpty(_host.LastHotkeyWarning)) text += "\n⚠ " + _host.LastHotkeyWarning;
        FooterText.Text = text + "\noverlay จะแสดงเฉพาะเมื่อหน้าต่างเกมอยู่ด้านหน้า (ตั้งได้ที่หน้า ทั่วไป)";
    }

    private Brush Res(string key) => (Brush)FindResource(key);
}
