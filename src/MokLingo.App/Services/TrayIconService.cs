using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MokLingo.App.Services;

/// <summary>System tray icon (WinForms NotifyIcon — WPF has no built-in tray support). Icon is drawn in code.</summary>
public sealed class TrayIconService : IDisposable
{
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly NotifyIcon _icon;
    private readonly Icon _generatedIcon;

    public TrayIconService(Action openInspector, Action openSettings, Action exit)
    {
        _generatedIcon = CreateIcon();

        var menu = new ContextMenuStrip();
        var inspector = new ToolStripMenuItem("เปิด Inspector (ควบคุมการแปล)") { Font = new Font(menu.Font, FontStyle.Bold) };
        inspector.Click += (_, _) => openInspector();
        var settings = new ToolStripMenuItem("ตั้งค่า MokLingo…");
        settings.Click += (_, _) => openSettings();
        var quit = new ToolStripMenuItem("ออกจากโปรแกรม");
        quit.Click += (_, _) => exit();
        menu.Items.Add(inspector);
        menu.Items.Add(settings);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(quit);

        _icon = new NotifyIcon
        {
            Icon = _generatedIcon,
            Text = "MokLingo — หมอกคำแปลลอยทับหน้าจอเกม",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => openInspector();
    }

    /// <summary>Draws a small "mist + M" icon at runtime (32x32) so the repo needs no binary .ico asset.</summary>
    private static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using (var bg = new SolidBrush(Color.FromArgb(0xFF, 0x12, 0x1A, 0x26)))
                g.FillEllipse(bg, 1, 1, 30, 30);

            using (var mist = new SolidBrush(Color.FromArgb(0x90, 0x4C, 0xC9, 0xA8)))
                g.FillEllipse(mist, 7, 22, 18, 3);
            using (var mist2 = new SolidBrush(Color.FromArgb(0xCC, 0x4C, 0xC9, 0xA8)))
                g.FillEllipse(mist2, 10, 18, 12, 3);

            using var pen = new Pen(Color.FromArgb(0xFF, 0xE8, 0xEC, 0xF4), 2.4f);
            g.DrawLines(pen, new[]
            {
                new PointF(10, 16), new PointF(10, 7), new PointF(16, 13), new PointF(22, 7), new PointF(22, 16),
            });
        }

        var hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _generatedIcon.Dispose();
    }
}
