using System.Diagnostics;

namespace MokLingo.Spike;

internal sealed record WindowInfo(IntPtr Hwnd, string Title, string ExeName, int Pid, Native.RECT Rect, Native.RECT Client)
{
    public long Area => (long)Math.Max(0, Rect.Width) * Math.Max(0, Rect.Height);

    public override string ToString() =>
        $"0x{Hwnd.ToInt64():X} [{ExeName}] \"{Title}\" rect={Rect} client={Client.Width}x{Client.Height}";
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
            if (rect.Width < 64 || rect.Height < 64) return true;

            Native.GetClientRect(hwnd, out var client);

            string exe = "";
            try { exe = Process.GetProcessById((int)pid).ProcessName + ".exe"; } catch { /* elevated / gone */ }

            list.Add(new WindowInfo(hwnd, title, exe, (int)pid, rect, client));
            return true;
        }, IntPtr.Zero);

        return list;
    }

    public static WindowInfo? Find(string target)
    {
        var t = target.Trim();
        if (t.Length == 0) return null;

        bool Match(WindowInfo w) =>
            string.Equals(w.ExeName, t, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(w.ExeName, t + ".exe", StringComparison.OrdinalIgnoreCase) ||
            w.Title.Contains(t, StringComparison.OrdinalIgnoreCase);

        return ListVisible()
            .Where(Match)
            .Where(w => w.Rect.Width >= 200 && w.Rect.Height >= 150)
            .OrderByDescending(w => w.Area)
            .FirstOrDefault();
    }
}
