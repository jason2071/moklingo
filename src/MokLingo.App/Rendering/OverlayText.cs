using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MokLingo.Core.Settings;

namespace MokLingo.App.Rendering;

/// <summary>Renderer parameters derived from <see cref="OverlaySettings"/> (DIP units).</summary>
public sealed class OverlayRenderParams
{
    public FontFamily FontFamily { get; init; } = new("Leelawadee UI");
    public double FontScale { get; init; } = 1.0;
    public double ShrinkFloorRatio { get; init; } = 0.72;
    public double MinFontDip { get; init; } = 9;
    public double MaxFontDip { get; init; } = 0;
    public double PadX { get; init; } = 3;
    public double PadY { get; init; } = 1;
    public double CornerRadius { get; init; } = 3;
    public double CardOpacity { get; init; } = 1.0;
    public Color FallbackCardColor { get; init; } = Color.FromRgb(0x10, 0x10, 0x10);
    public bool AutoTextColor { get; init; } = true;
    public Color TextColor { get; init; } = Colors.White;

    public static OverlayRenderParams FromSettings(OverlaySettings s) => new()
    {
        FontFamily = new FontFamily(string.IsNullOrWhiteSpace(s.FontFamily) ? "Leelawadee UI" : s.FontFamily),
        FontScale = Math.Clamp(s.FontScalePercent, 50, 150) / 100.0,
        ShrinkFloorRatio = Math.Clamp(s.ShrinkFloorPercent, 40, 100) / 100.0,
        MinFontDip = Math.Clamp(s.MinFontDip, 6, 24),
        MaxFontDip = Math.Max(0, s.MaxFontDip),
        PadX = Math.Clamp(s.PadX, 0, 12),
        PadY = Math.Clamp(s.PadY, 0, 8),
        CornerRadius = Math.Clamp(s.CornerRadius, 0, 16),
        CardOpacity = Math.Clamp(s.CardOpacityPercent, 20, 100) / 100.0,
        FallbackCardColor = ParseColor(s.FallbackCardColor, Color.FromRgb(0x10, 0x10, 0x10)),
        AutoTextColor = s.AutoTextColor,
        TextColor = ParseColor(s.TextColor, Colors.White),
    };

    public static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            if (ColorConverter.ConvertFromString(hex.Trim()) is Color c) return c;
        }
        catch
        {
            // invalid hex in the text box while the user is typing -> keep fallback
        }
        return fallback;
    }
}

public sealed class FittedText
{
    public double FontSize;   // DIP
    public bool Wrap;
    public double CardW;      // DIP
    public double CardH;      // DIP
    public double OffsetX;    // DIP relative to the original box left (negative = grew leftwards)
    public double OffsetY;    // DIP relative to the original box top (negative = grew upward)
}

/// <summary>
/// Overlay text layout (D-011 "same-size replacement"): the translation starts at the same visual size as
/// the original text it replaces (em size = original glyph-box height x FontScale), then:
///   1) fits on one line -> draw at that size;
///   2) slightly too long -> shrink to fit one line, not below the shrink floor (or MinFontDip);
///   3) still too long -> wrap to two lines when the text has spaces (card grows upward),
///      otherwise grow the card horizontally, centered on the original box (typical Thai single phrase).
/// </summary>
public static class OverlayText
{
    public const double WidthSlack = 0.93;

    public static FittedText Fit(string text, double cardW, double cardH, double glyphH, OverlayRenderParams p)
    {
        if (string.IsNullOrEmpty(text)) text = " ";
        double baseFs = glyphH * p.FontScale;
        if (p.MaxFontDip > 0) baseFs = Math.Min(baseFs, p.MaxFontDip);
        baseFs = Math.Max(baseFs, p.MinFontDip);
        double availW = Math.Max(8, cardW - 2 * p.PadX);

        // 1) Same size as the original, single line.
        var one = Measure(text, baseFs, 0, 1, p.FontFamily, Brushes.White);
        double natural = one.WidthIncludingTrailingWhitespace;
        if (natural <= availW * 0.98)
            return Make(baseFs, wrap: false, cardW, offsetX: 0, cardH, one.Height + 2 * p.PadY);

        // 2) Slightly long -> shrink to fit one line, but not below the floor.
        double floor = Math.Max(p.MinFontDip, baseFs * p.ShrinkFloorRatio);
        double fs = baseFs * availW / natural * WidthSlack;
        if (fs >= floor)
        {
            var shrunk = Measure(text, fs, 0, 1, p.FontFamily, Brushes.White);
            if (shrunk.WidthIncludingTrailingWhitespace <= availW * 0.97)
                return Make(fs, wrap: false, cardW, 0, cardH, shrunk.Height + 2 * p.PadY);
        }

        // 3) Too long even at the floor.
        double fs2 = Math.Max(p.MinFontDip, baseFs * 0.9);
        var nat2 = Measure(text, fs2, 0, 1, p.FontFamily, Brushes.White);
        double n2 = nat2.WidthIncludingTrailingWhitespace;

        if (text.Contains(' ') && n2 > availW)
        {
            var wrapped = Measure(text, fs2, availW, 2, p.FontFamily, Brushes.White);
            return Make(fs2, wrap: true, cardW, 0, cardH, wrapped.Height + 2 * p.PadY);
        }

        if (n2 > availW * 0.97)
        {
            double newW = Math.Min(n2 / 0.97 + 2 * p.PadX, cardW * 2.6);
            return Make(fs2, wrap: false, newW, (cardW - newW) / 2, cardH, nat2.Height + 2 * p.PadY);
        }

        return Make(fs2, wrap: false, cardW, 0, cardH, nat2.Height + 2 * p.PadY);
    }

    private static FittedText Make(double fs, bool wrap, double cardW, double offsetX, double cardH, double neededH)
    {
        double finalH = Math.Max(cardH, neededH);
        return new FittedText
        {
            FontSize = fs,
            Wrap = wrap,
            CardW = cardW,
            CardH = finalH,
            OffsetX = offsetX,
            OffsetY = cardH - finalH,
        };
    }

    /// <summary>maxWidth &lt;= 0 measures the natural single-line width; when drawing always pass an explicit
    /// layout width so TextAlignment.Center centers inside the card.</summary>
    public static FormattedText Measure(string text, double fontSize, double maxWidth, int maxLines, FontFamily family, Brush foreground)
    {
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            foreground,
            1.0)
        {
            TextAlignment = TextAlignment.Center,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = maxLines,
        };
        if (maxWidth > 0) ft.MaxTextWidth = Math.Max(4, maxWidth);
        return ft;
    }

    public static Color WithAlpha(Color c, double opacity) =>
        Color.FromArgb((byte)Math.Clamp(Math.Round(opacity * 255), 0, 255), c.R, c.G, c.B);

    /// <summary>Card color: sampled (opaque) background color with the configured opacity, or the fallback color.</summary>
    public static Color CardColor(Color? sampledOpaque, OverlayRenderParams p)
    {
        var rgb = sampledOpaque ?? p.FallbackCardColor;
        return WithAlpha(rgb, p.CardOpacity);
    }

    /// <summary>Text color: automatic black/white contrast on the card brightness, or the fixed color from settings.</summary>
    public static Color TextColor(Color cardColor, OverlayRenderParams p)
    {
        if (!p.AutoTextColor) return p.TextColor;
        double luma = 0.299 * cardColor.R + 0.587 * cardColor.G + 0.114 * cardColor.B;
        return luma > 150 ? Color.FromRgb(0x14, 0x16, 0x1A) : Colors.White;
    }
}
