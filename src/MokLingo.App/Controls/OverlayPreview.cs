using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MokLingo.App.Rendering;
using MokLingo.Core.Settings;

namespace MokLingo.App.Controls;

/// <summary>
/// Live preview of the overlay cards, drawn with the same <see cref="OverlayText"/> fit/color rules as the real overlay.
/// Fixed virtual canvas 560 x 240 DIP (set Width/Height in XAML). Updates instantly when OverlaySettings change.
/// </summary>
public sealed class OverlayPreview : FrameworkElement
{
    private OverlaySettings _settings = new();

    public OverlaySettings Settings
    {
        get => _settings;
        set
        {
            _settings = value ?? new OverlaySettings();
            InvalidateVisual();
        }
    }

    private sealed record Demo(Rect Box, double GlyphH, string Text, Color? SampledBg);

    private static readonly Color Cream = Color.FromRgb(0xF3, 0xED, 0xE3);
    private static readonly Color Red = Color.FromRgb(0xD5, 0x1F, 0x28);
    private static readonly Color Navy = Color.FromRgb(0x1B, 0x23, 0x40);

    // SampledBg = null simulates text over a busy background (photo/gradient) -> fallback dark card.
    private static readonly Demo[] Demos =
    {
        new(new Rect(214, 18, 150, 26), 18, "เกมใหม่", Cream),
        new(new Rect(214, 63, 150, 25), 18, "เล่นต่อ", Red),
        new(new Rect(180, 112, 110, 22), 15, "ความเร็วข้อความ", Navy),
        new(new Rect(318, 112, 150, 24), 16, "เอฟเฟกต์เสียง", Navy),
        new(new Rect(214, 192, 160, 32), 21, "ตั้งค่า", null),
    };

    private static readonly Typeface CaptionTypeface = new(new FontFamily("Segoe UI, Leelawadee UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 20 || h < 20) return;

        var p = OverlayRenderParams.FromSettings(_settings);

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x0B, 0x10, 0x17)), null, new Rect(0, 0, w, h), 8, 8);

        // Bands that simulate different game UIs.
        dc.DrawRectangle(new SolidColorBrush(Cream), null, new Rect(0, 6, w, 46));
        dc.DrawRectangle(new SolidColorBrush(Red), null, new Rect(0, 52, w, 44));
        dc.DrawRectangle(new SolidColorBrush(Navy), null, new Rect(0, 96, w, 74));

        var busy = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };
        busy.GradientStops.Add(new GradientStop(Color.FromRgb(0x2C, 0x6E, 0x7E), 0));
        busy.GradientStops.Add(new GradientStop(Color.FromRgb(0xE3, 0xB7, 0x78), 0.5));
        busy.GradientStops.Add(new GradientStop(Color.FromRgb(0x3F, 0x7A, 0x52), 1));
        dc.DrawRectangle(busy, null, new Rect(0, 170, w, 70));

        // Captions
        DrawCaption(dc, "ปุ่มสีครีม", 14, 30, new SolidColorBrush(Color.FromArgb(0xCC, 0x2A, 0x2E, 0x38)));
        DrawCaption(dc, "ปุ่มสีแดง", 14, 82, new SolidColorBrush(Color.FromArgb(0xDD, 0xE9, 0xED, 0xF5)));
        DrawCaption(dc, "พาเนลเข้ม", 14, 120, new SolidColorBrush(Color.FromArgb(0xDD, 0xE9, 0xED, 0xF5)));
        DrawCaption(dc, "พื้นหลังซับซ้อน", 14, 186, new SolidColorBrush(Color.FromArgb(0xDD, 0xE9, 0xED, 0xF5)));

        foreach (var d in Demos)
        {
            Color? sampled = d.SampledBg is Color c && _settings.SampleBackground ? c : null;
            var cardColor = OverlayText.CardColor(sampled, p);
            var textColor = OverlayText.TextColor(cardColor, p);
            var fit = OverlayText.Fit(d.Text, d.Box.Width, d.Box.Height, d.GlyphH, p);

            var card = new Rect(d.Box.X + fit.OffsetX, d.Box.Y + fit.OffsetY, fit.CardW, fit.CardH);
            dc.DrawRoundedRectangle(new SolidColorBrush(cardColor), null, card, p.CornerRadius, p.CornerRadius);

            var fg = new SolidColorBrush(textColor);
            double availW = Math.Max(4, card.Width - 2 * p.PadX);
            var ft = OverlayText.Measure(d.Text, fit.FontSize, availW, fit.Wrap ? 2 : 1, p.FontFamily, fg);
            dc.PushClip(new RectangleGeometry(card));
            dc.DrawText(ft, new Point(card.X + p.PadX, card.Y + (card.Height - ft.Height) / 2));
            dc.Pop();
        }

        dc.Pop();
    }

    private static void DrawCaption(DrawingContext dc, string text, double x, double y, Brush brush)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, CaptionTypeface, 11.5, brush, 1.0);
        dc.DrawText(ft, new Point(x, y));
    }
}
