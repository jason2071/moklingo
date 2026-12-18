using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MokLingo.App.Rendering;
using MokLingo.App.Services;
using MokLingo.Core.Settings;

namespace MokLingo.App.Pages;

public partial class OverlayPage : SettingsPageBase
{
    private static readonly string[] FontChoices =
    {
        "Leelawadee UI", "Tahoma", "Segoe UI", "Noto Sans Thai", "Sarabun", "Prompt", "Kanit",
    };

    public OverlayPage(SettingsSession session) : base(session)
    {
        InitializeComponent();
        FontBox.ItemsSource = FontChoices;

        static OverlaySettings O(SettingsSession s) => s.Settings.Overlay;

        BindNumber(FontScaleBox, 50, 150, () => O(Session).FontScalePercent, v => { O(Session).FontScalePercent = v; RefreshPreview(); }, "0");
        BindNumber(ShrinkBox, 40, 100, () => O(Session).ShrinkFloorPercent, v => { O(Session).ShrinkFloorPercent = v; RefreshPreview(); }, "0");
        BindNumber(MinFontBox, 6, 24, () => O(Session).MinFontDip, v => { O(Session).MinFontDip = v; RefreshPreview(); }, "0");
        BindNumber(MaxFontBox, 0, 96, () => O(Session).MaxFontDip, v => { O(Session).MaxFontDip = v; RefreshPreview(); }, "0");
        BindNumber(CardOpacityBox, 20, 100, () => O(Session).CardOpacityPercent, v => { O(Session).CardOpacityPercent = v; RefreshPreview(); }, "0");
        BindNumber(PadXBox, 0, 12, () => O(Session).PadX, v => { O(Session).PadX = v; RefreshPreview(); }, "0.##");
        BindNumber(PadYBox, 0, 8, () => O(Session).PadY, v => { O(Session).PadY = v; RefreshPreview(); }, "0.##");
        BindNumber(RadiusBox, 0, 16, () => O(Session).CornerRadius, v => { O(Session).CornerRadius = v; RefreshPreview(); }, "0.##");

        Reload();
    }

    public override void Reload()
    {
        base.Reload();
        Init(() =>
        {
            var o = Session.Settings.Overlay;
            FontBox.Text = o.FontFamily;
            SampleBgBox.IsChecked = o.SampleBackground;
            AutoTextBox.IsChecked = o.AutoTextColor;
            FallbackColorBox.Text = o.FallbackCardColor;
            TextColorBox.Text = o.TextColor;
            TextColorBox.IsEnabled = !o.AutoTextColor;
            UpdateSwatches();
            Preview.Settings = o;
        });
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        Preview.Settings = Session.Settings.Overlay;
    }

    private void UpdateSwatches()
    {
        FallbackSwatch.Fill = SwatchBrush(FallbackColorBox.Text, Color.FromRgb(0x10, 0x10, 0x10));
        TextSwatch.Fill = SwatchBrush(TextColorBox.Text, Colors.White);
    }

    private static Brush SwatchBrush(string? hex, Color fallback)
    {
        var text = hex?.Trim() ?? "";
        return new SolidColorBrush(AppSettings.IsValidHexColor(text) ? OverlayRenderParams.ParseColor(text, fallback) : fallback);
    }

    private void FontBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Loading) return;
        CommitFont();
    }

    private void FontBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Loading) return;
        CommitFont();
    }

    private void CommitFont()
    {
        var text = (FontBox.Text ?? "").Trim();
        if (text.Length == 0) return;
        var o = Session.Settings.Overlay;
        if (o.FontFamily == text) return;
        o.FontFamily = text;
        Init(() => FontBox.Text = text);
        RefreshPreview();
        Session.MarkDirty();
    }

    private void ColorOption_Changed(object sender, RoutedEventArgs e)
    {
        if (Loading) return;
        var o = Session.Settings.Overlay;
        o.SampleBackground = SampleBgBox.IsChecked == true;
        o.AutoTextColor = AutoTextBox.IsChecked == true;
        TextColorBox.IsEnabled = !o.AutoTextColor;
        RefreshPreview();
        Session.MarkDirty();
    }

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Loading) return;
        var o = Session.Settings.Overlay;
        bool changed = false;

        // Store exactly what the user typed (even while invalid) so SettingsSession.Validate can show an error
        // and Save cannot silently ignore/overwrite a bad colour. Preview/Swatch fall back safely while invalid.
        var fb = (FallbackColorBox.Text ?? "").Trim();
        if (!string.Equals(o.FallbackCardColor, fb, StringComparison.Ordinal))
        {
            o.FallbackCardColor = fb;
            changed = true;
        }
        var tc = (TextColorBox.Text ?? "").Trim();
        if (!string.Equals(o.TextColor, tc, StringComparison.Ordinal))
        {
            o.TextColor = tc;
            changed = true;
        }

        UpdateSwatches();
        if (changed)
        {
            RefreshPreview();
            Session.MarkDirty();
        }
    }

    private void ResetOverlay_Click(object sender, RoutedEventArgs e)
    {
        Session.Settings.Overlay = new OverlaySettings();
        Session.Settings.Normalize();
        Session.MarkDirty();
        Reload();
    }
}
