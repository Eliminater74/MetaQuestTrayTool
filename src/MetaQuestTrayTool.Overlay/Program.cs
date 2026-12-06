#nullable enable
using System.ComponentModel;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Overlay;

internal static class Program
{
    private static int Main()
    {
        if (InstallerActivity.UpgradeInProgress)
            return 1;

        try
        {
            using var single = new Mutex(true, @"Local\MetaQuestTrayTool.Overlay", out var ownsCompanion);
            if (!ownsCompanion)
            {
                Console.Error.WriteLine("overlay: another companion is already running.");
                return 0;
            }

            try
            {
                var identity = BridgeTokenInspector.CurrentProcess();
                if (identity.Elevated || identity.IntegrityRid >= IntegrityLevels.High)
                {
                    Console.Error.WriteLine("overlay: requires an unelevated process.");
                    return 1;
                }

                var token = Console.In.ReadLine()?.Trim();
                if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
                {
                    Console.Error.WriteLine("overlay: no valid session token was supplied on stdin.");
                    return 1;
                }

                return Run(token);
            }
            finally
            {
                single.ReleaseMutex();
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
            or IOException or InvalidOperationException or Win32Exception)
        {
            Console.Error.WriteLine("overlay: " + ex.GetType().Name + " " + ex.Message);
            return 1;
        }
    }

    private static int Run(string token)
    {
        using var stop = new ManualResetEventSlim();
        var reader = Task.Run(() =>
        {
            try
            {
                while (Console.In.ReadLine() is { } line && !line.Equals("quit", StringComparison.OrdinalIgnoreCase))
                {
                }
            }
            finally
            {
                stop.Set();
            }
        });

        using (var pipe = new DashboardPipePump(token))
        using (var runtime = new DashboardRuntimeConnection<OpenVrDashboardSession>(OpenVrDashboardSession.TryConnect))
        {
            var state = new DashboardState();
            while (!stop.IsSet)
            {
                var now = Environment.TickCount64;
                var session = runtime.Update(now);
                if (session is null)
                {
                    stop.Wait(1000);
                    continue;
                }

                if (!session.Tick(state, pipe, now))
                {
                    state.SetActive(false);
                    pipe.SetScene(null, DashboardSteamSceneState.Offline);
                    pipe.SetDemand(DashboardDemand.Hidden);
                    pipe.DiscardFrames();
                    runtime.Disconnect(now);
                    Console.Error.WriteLine("overlay: SteamVR disconnected. Waiting for the runtime to return.");
                }

                stop.Wait(state.Active ? (session.WorkspaceCaptureActive ? 16 : 33) : 200);
            }
        }

        reader.GetAwaiter().GetResult();
        return 0;
    }
}
