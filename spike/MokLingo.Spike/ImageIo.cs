using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MokLingo.Spike;

internal static class ImageIo
{
    public static BitmapSource ToBitmap(FrameSnapshot s)
    {
        var bmp = BitmapSource.Create(s.Width, s.Height, 96, 96, PixelFormats.Bgr32, null, s.Bgra, s.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    public static void SavePng(BitmapSource src, string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    public static byte[] EncodeJpeg(BitmapSource src, int quality = 85, int maxLongSide = 1600)
    {
        BitmapSource img = src;
        int maxSide = Math.Max(src.PixelWidth, src.PixelHeight);
        if (maxLongSide > 0 && maxSide > maxLongSide)
        {
            double scale = (double)maxLongSide / maxSide;
            var scaled = new TransformedBitmap(src, new ScaleTransform(scale, scale));
            scaled.Freeze();
            img = scaled;
        }
        var enc = new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(img));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Renders boxes (ocr outlines + translation cards) over the frame and saves a PNG for visual verification.</summary>
    public static void SaveAnnotated(BitmapSource src, IReadOnlyList<OverlayBox> boxes, string path)
    {
        int w = src.PixelWidth, h = src.PixelHeight;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(src, new Rect(0, 0, w, h));
            foreach (var b in boxes)
            {
                var rect = new Rect(b.X, b.Y, Math.Max(1, b.W), Math.Max(1, b.H));
                if (b.Kind == "ocr")
                {
                    dc.DrawRectangle(
                        new SolidColorBrush(Color.FromArgb(0x22, 0x7C, 0xFF, 0x00)),
                        new Pen(new SolidColorBrush(Color.FromRgb(0x7C, 0xFF, 0x00)), 2),
                        rect);
                }
                else if (b.Kind == "tr")
                {
                    // Keep the annotated dump identical to what the live overlay draws.
                    double glyphH = b.GlyphH > 0 ? b.GlyphH : rect.Height - 2 * OverlayText.PadY;
                    var fit = OverlayText.Fit(b.Text, rect.Width, rect.Height, glyphH);
                    var card = new Rect(rect.X + fit.OffsetX, rect.Y + fit.OffsetY, fit.CardW, fit.CardH);

                    var bg = new SolidColorBrush(OverlayText.CardColor(b));
                    var fg = new SolidColorBrush(OverlayText.TextColor(b));
                    dc.DrawRoundedRectangle(bg, null, card, 3, 3);

                    // Always give FormattedText an explicit layout width = card inner width, so TextAlignment.Center
                    // centers inside the card (without MaxTextWidth the text is laid out around the origin and clips).
                    double availW = Math.Max(4, card.Width - 2 * OverlayText.PadX);
                    var ft = OverlayText.Measure(b.Text, fit.FontSize, availW, fit.Wrap ? 2 : 1);
                    ft.SetForegroundBrush(fg);

                    dc.PushClip(new RectangleGeometry(card));
                    double tx = card.X + OverlayText.PadX;
                    double ty = card.Y + (card.Height - ft.Height) / 2;
                    dc.DrawText(ft, new Point(tx, ty));
                    dc.Pop();
                }
            }
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        SavePng(rtb, path);
    }
}
