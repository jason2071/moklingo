using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MokLingo.Spike;

/// <summary>
/// Transparent, topmost, click-through overlay that tracks a target window's bounds.
/// WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW -> mouse passes through,
/// never takes focus, and never shows in Alt-Tab.
/// </summary>
internal sealed class OverlayWindow : Window
{
    private readonly Canvas _canvas = new();
    private readonly IntPtr _target;
    private IntPtr _hwnd;
    private Native.RECT _lastRect;
    private bool _shown;

    private IReadOnlyList<OverlayBox>? _boxes;
    private int _frameW, _frameH;

    public OverlayWindow(IntPtr target)
    {
        _target = target;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        SizeToContent = SizeToContent.Manual;
        Width = 200;
        Height = 100;
        Left = -5000;
        Top = -5000;
        Title = "MokLingo Spike Overlay";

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

    /// <summary>Position the overlay on the target window's visible bounds. Call on the UI thread.</summary>
    public bool Follow(bool show)
    {
        if (_hwnd == IntPtr.Zero) return false;

        if (!show || !Native.IsWindow(_target) || !Native.IsWindowVisible(_target) || Native.IsIconic(_target))
        {
            if (_shown)
            {
                Native.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
                    Native.SWP_HIDEWINDOW | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                _shown = false;
            }
            return false;
        }

        var r = Native.GetExtendedFrameBounds(_target);
        if (r.Width <= 0 || r.Height <= 0) return false;

        if (!_shown || r.Left != _lastRect.Left || r.Top != _lastRect.Top ||
            r.Width != _lastRect.Width || r.Height != _lastRect.Height)
        {
            // WPF's Topmost + AllowsTransparency sets up a layered window; move/resize in physical pixels.
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            _lastRect = r;
            _shown = true;
        }
        return true;
    }

    /// <summary>Thread-safe: boxes are in frame pixels, mapped onto the canvas by ratio (DPI independent).</summary>
    public void ShowBoxes(IReadOnlyList<OverlayBox> boxes, int frameW, int frameH)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => ShowBoxes(boxes, frameW, frameH));
            return;
        }
        _boxes = boxes;
        _frameW = frameW;
        _frameH = frameH;
        Render();
    }

    private void Render()
    {
        _canvas.Children.Clear();
        if (_boxes is null || _frameW <= 0 || _frameH <= 0) return;

        double cw = _canvas.ActualWidth, ch = _canvas.ActualHeight;
        if (cw < 1 || ch < 1) return;

        double sx = cw / _frameW, sy = ch / _frameH;

        foreach (var b in _boxes)
        {
            double x = b.X * sx, y = b.Y * sy;
            double w = Math.Max(1, b.W * sx), h = Math.Max(1, b.H * sy);

            if (b.Kind == "border")
            {
                var rect = new Rectangle
                {
                    Width = w,
                    Height = h,
                    Stroke = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0x00, 0xFF)),
                    StrokeThickness = 1,
                };
                Canvas.SetLeft(rect, x);
                Canvas.SetTop(rect, y);
                _canvas.Children.Add(rect);
            }
            else if (b.Kind == "ocr")
            {
                var rect = new Rectangle
                {
                    Width = w,
                    Height = h,
                    Stroke = new SolidColorBrush(Color.FromRgb(0x7C, 0xFF, 0x00)),
                    StrokeThickness = 2,
                    Fill = new SolidColorBrush(Color.FromArgb(0x22, 0x7C, 0xFF, 0x00)),
                };
                Canvas.SetLeft(rect, x);
                Canvas.SetTop(rect, y);
                _canvas.Children.Add(rect);
            }
            else
            {
                // Same visual size as the original text: em size starts at the original glyph-box height,
                // shrinks only if the translation is wider than the box, then wraps (2 lines max).
                double glyphH = b.GlyphH > 0 ? b.GlyphH * sy : h - 2 * OverlayText.PadY;
                var fit = OverlayText.Fit(b.Text, w, h, glyphH);

                var tb = new TextBlock
                {
                    Text = b.Text,
                    Foreground = new SolidColorBrush(OverlayText.TextColor(b)),
                    FontFamily = OverlayText.FontFamily,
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
                    Background = new SolidColorBrush(OverlayText.CardColor(b)),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(OverlayText.PadX, OverlayText.PadY, OverlayText.PadX, OverlayText.PadY),
                    ClipToBounds = true,
                    Child = tb,
                };
                Canvas.SetLeft(border, x + fit.OffsetX);
                Canvas.SetTop(border, y + fit.OffsetY);
                _canvas.Children.Add(border);
            }
        }
    }
}
