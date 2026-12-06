using System.IO;
using System.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var data = args[0];
        var app = new Application();
        var companionFile = Path.Combine(data, "companion.exe");
        using var companion = File.Open(companionFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        app.SessionEnding += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            File.AppendAllText(Path.Combine(data, "events"), "query\n");
            if (args.Length > 1)
                return;
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                var settings = Path.Combine(data, "settings.json");
                if (File.ReadAllText(settings) != "{\"profile\":\"keep\"}")
                {
                    app.Shutdown(2);
                    return;
                }
                companion.Dispose();
                File.AppendAllText(Path.Combine(data, "events"), "restored and companion released\n");
                app.Shutdown(0);
            }));
        };
        var window = new Window { Title = "Disposable Setup shutdown fixture", ShowActivated = false,
            Width = 1, Height = 1, Opacity = 0, ShowInTaskbar = false };
        window.Loaded += (_, _) => File.WriteAllText(Path.Combine(data, "instance.pid"), Environment.ProcessId.ToString());
        return app.Run(window);
    }
}
