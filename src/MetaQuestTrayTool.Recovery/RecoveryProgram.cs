using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using MetaQuestTrayTool.Bridge.Recovery;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Recovery;

internal static class RecoveryProgram
{
    [STAThread]
    internal static int Main(string[] args)
    {
        if (InstallerActivity.UpgradeInProgress)
            return 1;

        using var session = TryConnect(args);
        if (session is null)
        {
            MessageBox.Show(RecoveryLaunchWire.LaunchRequired, "PureFusion VR Update Recovery Center",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }

        using var instance = RecoverySession.TryOwnWindow(BridgeTokenInspector.CurrentProcess());
        if (instance is null)
            return 1;

        var app = new Application();
        using var lifetime = new CancellationTokenSource();
        var window = new RecoveryWindow(lifetime.Token);
        window.Closed += (_, _) => lifetime.Cancel();
        var watcher = WatchHostAsync(session, window, lifetime);
        try { return app.Run(window); }
        finally
        {
            lifetime.Cancel();
            watcher.GetAwaiter().GetResult();
        }
    }

    private static NamedPipeClientStream? TryConnect(string[] args)
    {
        var directory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if (args.Length != 0 || GetFileType(GetStdHandle(-10)) != 3 // FILE_TYPE_PIPE, STD_INPUT_HANDLE
            || !string.Equals(Path.GetFileName(directory), RecoveryLaunchWire.DirectoryName, StringComparison.OrdinalIgnoreCase))
            return null;

        using var startup = new CancellationTokenSource(RecoveryLaunchWire.Timeout);
        try
        {
            // Standard input is inherited and the bootstrap is a single bounded frame. Connect before
            // constructing any diagnostics, journals, or windows.
            return Task.Run(async () =>
            {
                using var input = Console.OpenStandardInput();
                var expectedTray = Path.Combine(Path.GetDirectoryName(directory)!, RecoveryLaunchWire.TrayExeName);
                return await RecoverySession.ConnectAsync(input, BridgeTokenInspector.CurrentProcess(),
                    RecoveryLaunchWire.BuildOf(typeof(RecoveryProgram).Assembly), expectedTray, startup.Token).ConfigureAwait(false);
            }).WaitAsync(startup.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException
            or OperationCanceledException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            return null;
        }
    }

    private static async Task WatchHostAsync(NamedPipeClientStream session, RecoveryWindow window, CancellationTokenSource lifetime)
    {
        var token = lifetime.Token;
        var message = new byte[1];
        try
        {
            while (await session.ReadAsync(message, token).ConfigureAwait(false) == 1 && message[0] == RecoveryLaunchWire.Focus)
            {
                await window.Dispatcher.InvokeAsync(() =>
                {
                    if (window.WindowState == WindowState.Minimized)
                        window.WindowState = WindowState.Normal;
                    window.Activate();
                }, DispatcherPriority.Normal, token).Task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException) { }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                lifetime.Cancel();
                if (!window.Dispatcher.HasShutdownStarted)
                    _ = window.Dispatcher.BeginInvoke(new Action(window.Close));
            }
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetStdHandle(int handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFileType(IntPtr handle);
}
