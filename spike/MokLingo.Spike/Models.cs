namespace MokLingo.Spike;

/// <summary>Stable snapshot of one captured frame (owned byte buffer).</summary>
internal sealed class FrameSnapshot
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] Bgra { get; init; } = Array.Empty<byte>();
    public long TimestampMs { get; init; }
    public long FrameIndex { get; init; }
}

internal sealed record OcrTextLine(string Text, double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
}

internal sealed record VisionBox(string Text, string Translation, double X, double Y, double W, double H, double Confidence);

internal sealed class OverlayBox
{
    public double X, Y, W, H;   // frame pixels
    public string Text = "";
    public string Kind = "tr";  // "tr" = translation card, "ocr" = outline, "border" = frame border
    public double GlyphH = 0;   // original glyph-box height (frame px) used to match the font size
    public uint? BgRgb = null;  // sampled background color (null = busy background -> default dark card)
}
