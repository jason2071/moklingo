using System.IO;
using System.Text;

namespace MokLingo.Spike;

internal static class Log
{
    private static StreamWriter? _writer;
    private static readonly object Gate = new();

    public static void Init(string? path)
    {
        lock (Gate)
        {
            _writer?.Dispose();
            _writer = null;
            if (string.IsNullOrWhiteSpace(path)) return;
            var full = Path.GetFullPath(path);
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            _writer = new StreamWriter(full, append: false, new UTF8Encoding(false)) { AutoFlush = true };
        }
    }

    public static void Line(string msg)
    {
        var s = $"{DateTime.Now:HH:mm:ss.fff} {msg}";
        lock (Gate)
        {
            try { Console.WriteLine(s); } catch { /* console may be hidden */ }
            _writer?.WriteLine(s);
        }
    }
}
