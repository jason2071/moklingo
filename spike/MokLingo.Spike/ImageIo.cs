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
                    double fontSize = Math.Clamp(rect.Height * 0.40, 10, 28);
                    var ft = new FormattedText(
                        b.Text,
                        CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Leelawadee UI, Tahoma"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                        fontSize,
                        Brushes.White,
                        1.0)
                    {
                        MaxTextWidth = Math.Max(1, rect.Width - 8),
                        TextAlignment = TextAlignment.Center,
                        MaxLineCount = 2,
                        Trimming = TextTrimming.CharacterEllipsis,
                    };
                    dc.DrawRoundedRectangle(
                        new SolidColorBrush(Color.FromArgb(0xCC, 0x10, 0x10, 0x10)),
                        null,
                        rect,
                        4,
                        4);
                    dc.PushClip(new RectangleGeometry(rect));
                    dc.DrawText(ft, new Point(rect.X + 4, rect.Y + 2));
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
