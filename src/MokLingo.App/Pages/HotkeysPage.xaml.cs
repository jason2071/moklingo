using System.Windows;
using System.Windows.Controls;
using MokLingo.App.Services;
using MokLingo.Core.Settings;

namespace MokLingo.App.Pages;

public partial class HotkeysPage : SettingsPageBase
{
    public HotkeysPage(SettingsSession session) : base(session)
    {
        InitializeComponent();
        Reload();
    }

    public override void Reload()
    {
        base.Reload();
        Init(() =>
        {
            var h = Session.Settings.Hotkeys;
            ToggleAutoBox.Text = h.ToggleAuto;
            TranslateNowBox.Text = h.TranslateNow;
            VisionOnceBox.Text = h.VisionOnce;
            ToggleInspectorBox.Text = h.ToggleInspector;
            ToggleOverlayBox.Text = h.ToggleOverlay;
            HotkeyWarningText.Text = Session.HotkeyWarning;
            HotkeyWarningText.Visibility = string.IsNullOrWhiteSpace(Session.HotkeyWarning) ? Visibility.Collapsed : Visibility.Visible;
        });
    }

    private void Hotkey_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Loading) return;
        var h = Session.Settings.Hotkeys;
        h.ToggleAuto = ToggleAutoBox.Text ?? "";
        h.TranslateNow = TranslateNowBox.Text ?? "";
        h.VisionOnce = VisionOnceBox.Text ?? "";
        h.ToggleInspector = ToggleInspectorBox.Text ?? "";
        h.ToggleOverlay = ToggleOverlayBox.Text ?? "";
        Session.MarkDirty();
    }

    private void ResetHotkeys_Click(object sender, RoutedEventArgs e)
    {
        Session.Settings.Hotkeys = new HotkeySettings();
        Session.MarkDirty();
        Reload();
    }
}
