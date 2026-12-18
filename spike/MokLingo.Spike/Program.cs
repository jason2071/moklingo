using System.IO;
using System.Text;
using System.Windows;

namespace MokLingo.Spike;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }

        SpikeOptions o;
        try { o = SpikeOptions.Parse(args); }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 64;
        }

        if (o.List)
        {
            Console.WriteLine("visible top-level windows:");
            foreach (var w in WindowFinder.ListVisible().OrderByDescending(w => w.Area))
                Console.WriteLine("  " + w);
            return 0;
        }

        var logFile = o.LogFile;
        if (logFile is null && !string.IsNullOrEmpty(o.OutDir))
        {
            Directory.CreateDirectory(o.OutDir);
            logFile = Path.Combine(o.OutDir, $"spike-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        }
        Log.Init(logFile);
        if (logFile is not null) Log.Line("[log] " + Path.GetFullPath(logFile));

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int exitCode = 1;

        app.Startup += async (_, _) =>
        {
            try
            {
                using var runner = new SpikeRunner(o);
                exitCode = await runner.RunAsync();
            }
            catch (Exception ex)
            {
                Log.Line("[fatal] " + ex);
                exitCode = 70;
            }
            finally
            {
                app.Shutdown();
            }
        };

        app.Run();
        return exitCode;
    }
}
