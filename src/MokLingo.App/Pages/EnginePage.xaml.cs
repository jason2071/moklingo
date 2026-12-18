using System.Windows;
using System.Windows.Controls;
using MokLingo.App.Services;
using MokLingo.Core.Settings;

namespace MokLingo.App.Pages;

public partial class EnginePage : SettingsPageBase
{
    public EnginePage(SettingsSession session) : base(session)
    {
        InitializeComponent();

        static EngineSettings E(SettingsSession s) => s.Settings.Engine;
        BindNumber(BatchBox, 1, 30, () => E(Session).TextBatchSize, v => E(Session).TextBatchSize = (int)Math.Round(v), "0");
        BindNumber(MaxTokensBox, 64, 8192, () => E(Session).MaxTokens, v => E(Session).MaxTokens = (int)Math.Round(v), "0");
        BindNumber(TempBox, 0, 2, () => E(Session).Temperature, v => E(Session).Temperature = v, "0.##");
        BindNumber(TimeoutBox, 5, 300, () => E(Session).RequestTimeoutSec, v => E(Session).RequestTimeoutSec = (int)Math.Round(v), "0");

        BindNumber(SampleBox, 100, 2000, () => E(Session).SampleIntervalMs, v => E(Session).SampleIntervalMs = (int)Math.Round(v), "0");
        BindNumber(DebounceBox, 50, 2000, () => E(Session).DebounceMs, v => E(Session).DebounceMs = (int)Math.Round(v), "0");
        BindNumber(StableBox, 1, 8, () => E(Session).StableSamples, v => E(Session).StableSamples = (int)Math.Round(v), "0");
        BindNumber(HiFocusBox, 1, 336, () => E(Session).HiFocusThreshold, v => E(Session).HiFocusThreshold = (int)Math.Round(v), "0");
        BindNumber(HiStableBox, 1, 336, () => E(Session).HiStableFocusThreshold, v => E(Session).HiStableFocusThreshold = (int)Math.Round(v), "0");
        BindNumber(ActivityBox, 0.01, 10, () => E(Session).ActivityMeanAbs, v => E(Session).ActivityMeanAbs = v, "0.###");
        BindNumber(PollBox, 0.2, 10, () => E(Session).OcrPollMaxPerSec, v => E(Session).OcrPollMaxPerSec = v, "0.##");
        BindNumber(BackoffBox, 0.2, 10, () => E(Session).OcrBackoffSec, v => E(Session).OcrBackoffSec = v, "0.##");

        Reload();
    }

    public override void Reload()
    {
        base.Reload();
        Init(() =>
        {
            var e = Session.Settings.Engine;
            SelectMode(e.Mode);
            AutoVisionBox.IsChecked = e.AutoVisionFallback;
            PromptBox.Text = e.CustomPrompt;
            UpdateModeDescription();
        });
    }

    private void SelectMode(string? mode)
    {
        var items = ModeBox.Items.OfType<ComboBoxItem>().ToList();
        ModeBox.SelectedItem = items.FirstOrDefault(i => (string?)i.Tag == mode) ?? items.FirstOrDefault();
    }

    private static string SelectedMode(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? EngineSettings.ModeHybrid;

    private void ModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading || ModeBox.SelectedItem is null) return;
        var mode = SelectedMode(ModeBox);
        if (Session.Settings.Engine.Mode == mode) return;
        Session.Settings.Engine.Mode = mode;
        UpdateModeDescription();
        Session.MarkDirty();
    }

    private void UpdateModeDescription()
    {
        ModeDesc.Text = SelectedMode(ModeBox) switch
        {
            EngineSettings.ModeOcrLlm => "อ่านข้อความด้วย OCR ในเครื่อง แล้วให้ LLM แปลเฉพาะข้อความ — ไม่ส่งภาพหน้าจอออกไปไหน",
            EngineSettings.ModeVision => "ส่งภาพหน้าจอทั้งเฟรมให้ Vision LLM อ่านและแปลในครั้งเดียว — ช้ากว่า/แพงกว่า และภาพออกจากเครื่อง (ต้องมีโมเดล Vision และผู้ให้บริการเริ่มต้นสำหรับ Vision)",
            _ => "อ่านข้อความด้วย OCR ในเครื่อง → ส่งเฉพาะข้อความให้ LLM แปลเป็นไทย ถ้า OCR ไม่พบข้อความแต่ภาพเปลี่ยนมาก (และเปิดสวิตช์ด้านล่าง) จะเรียก Vision ให้ช่วย",
        };
    }

    private void AutoVision_Changed(object sender, RoutedEventArgs e)
    {
        if (Loading) return;
        var on = AutoVisionBox.IsChecked == true;
        if (Session.Settings.Engine.AutoVisionFallback == on) return;
        Session.Settings.Engine.AutoVisionFallback = on;
        Session.MarkDirty();
    }

    private void PromptBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Loading) return;
        var text = PromptBox.Text ?? "";
        if (Session.Settings.Engine.CustomPrompt == text) return;
        Session.Settings.Engine.CustomPrompt = text;
        Session.MarkDirty();
    }
}
