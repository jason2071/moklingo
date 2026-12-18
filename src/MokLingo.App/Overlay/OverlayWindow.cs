using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using MokLingo.App.Interop;
using MokLingo.App.Rendering;
using MokLingo.Core.Settings;

namespace MokLingo.App.Overlay;

/// <summary>One translated text block: the translation card replacing the original text at Rect (frame pixels).</summary>
public sealed record TranslatedBlock(string Source, string Translation, double X, double Y, double W, double H, double GlyphH, uint? BgRgb);

/// <summary>
/// The real screen overlay: transparent, topmost, click-through (WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW)
/// window that tracks the target window's extended frame bounds and draws translation cards with the same
/// "same-size replacement" rules as the settings preview (OverlayText + sampled background colors).
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly Canvas _canvas = new();
    private IntPtr _target;
    private IntPtr _hwnd;
    private Native.RECT _lastRect;
    private bool _shown;

    private IReadOnlyList<TranslatedBlock> _blocks = Array.Empty<TranslatedBlock>();
    private int _frameW, _frameH;
    private OverlaySettings _style = new();

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.Manual;
        Width = 200;
        Height = 100;
        Left = -5000;
        Top = -5000;
        Title = "MokLingo Overlay";

        _canvas.ClipToBounds = true;
        _canvas.IsHitTestVisible = false;
        _canvas.SizeChanged += (_, _) => Render();
        Content = _canvas;
    }

    public IntPtr Hwnd => _hwnd;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED;
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>Call on the UI thread: position the overlay on the target's visible bounds, or hide it.</summary>
    public bool Follow(IntPtr target, bool show)
    {
        if (_hwnd == IntPtr.Zero) return false;
        _target = target;

        if (!show || target == IntPtr.Zero || !Native.IsWindow(target) || !Native.IsWindowVisible(target) || Native.IsIconic(target))
        {
            if (_shown)
            {
                Native.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
                    Native.SWP_HIDEWINDOW | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                _shown = false;
            }
            return false;
        }

        var r = Native.GetExtendedFrameBounds(target);
        if (r.Width <= 0 || r.Height <= 0) return false;

        if (!_shown || r.Left != _lastRect.Left || r.Top != _lastRect.Top || r.Width != _lastRect.Width || r.Height != _lastRect.Height)
        {
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            _lastRect = r;
            _shown = true;
        }
        return true;
    }

    /// <summary>Thread-safe: replaces the visible cards (blocks are in frame pixels, mapped by ratio -> DPI independent).</summary>
    public void ShowBlocks(IReadOnlyList<TranslatedBlock> blocks, int frameW, int frameH, OverlaySettings style)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => ShowBlocks(blocks, frameW, frameH, style));
            return;
        }
        _blocks = blocks;
        _frameW = frameW;
        _frameH = frameH;
        _style = style;
        Render();
    }

    public void Clear()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(Clear);
            return;
        }
        _blocks = Array.Empty<TranslatedBlock>();
        Render();
    }

    private void Render()
    {
        _canvas.Children.Clear();
        if (_blocks.Count == 0 || _frameW <= 0 || _frameH <= 0) return;

        double cw = _canvas.ActualWidth, ch = _canvas.ActualHeight;
        if (cw < 1 || ch < 1) return;

        double sx = cw / _frameW, sy = ch / _frameH;
        var p = OverlayRenderParams.FromSettings(_style);

        foreach (var b in _blocks)
        {
            if (string.IsNullOrWhiteSpace(b.Translation)) continue;
            double x = b.X * sx, y = b.Y * sy;
            double w = Math.Max(1, b.W * sx), h = Math.Max(1, b.H * sy);
            double glyphH = Math.Max(4, (b.GlyphH > 0 ? b.GlyphH : b.H) * sy);

            var fit = OverlayText.Fit(b.Translation, w, h, glyphH, p);

            Color? sampled = b.BgRgb is uint rgb ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb) : null;
            var cardColor = OverlayText.CardColor(sampled, p);
            var textColor = OverlayText.TextColor(cardColor, p);

            var tb = new TextBlock
            {
                Text = b.Translation,
                Foreground = new SolidColorBrush(textColor),
                FontFamily = p.FontFamily,
                FontSize = fit.FontSize,
                TextWrapping = fit.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var border = new Border
            {
                Width = fit.CardW,
                Height = fit.CardH,
                Background = new SolidColorBrush(cardColor),
                CornerRadius = new CornerRadius(p.CornerRadius),
                Padding = new Thickness(p.PadX, p.PadY, p.PadX, p.PadY),
                ClipToBounds = true,
                Child = tb,
            };
            Canvas.SetLeft(border, x + fit.OffsetX);
            Canvas.SetTop(border, y + fit.OffsetY);
            _canvas.Children.Add(border);
        }
    }
}
