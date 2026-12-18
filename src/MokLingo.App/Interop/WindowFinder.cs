using System.Diagnostics;

namespace MokLingo.App.Interop;

/// <summary>A visible top-level window the user can pick as the translation target.</summary>
public sealed record WindowInfo(IntPtr Hwnd, string Title, string ExeName, int Pid, Native.RECT Rect, Native.RECT Client)
{
    public string Display => $"{ExeName} — {Title}  ({Rect.Width}×{Rect.Height})";
    public override string ToString() => Display;
}

internal static class WindowFinder
{
    public static List<WindowInfo> ListVisible()
    {
        var list = new List<WindowInfo>();
        int ownPid = Environment.ProcessId;

        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd)) return true;
            var title = Native.GetTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == ownPid) return true;

            var rect = Native.GetExtendedFrameBounds(hwnd);
            if (rect.Width < 200 || rect.Height < 150) return true;

            Native.GetClientRect(hwnd, out var client);

            string exe = "";
            try { exe = Process.GetProcessById((int)pid).ProcessName + ".exe"; } catch { /* elevated / gone */ }
            if (exe.Length == 0) return true;

            list.Add(new WindowInfo(hwnd, title.Trim(), exe, (int)pid, rect, client));
            return true;
        }, IntPtr.Zero);

        return list
            .OrderByDescending(w => w.Rect.Width * w.Rect.Height)
            .ToList();
    }
}
