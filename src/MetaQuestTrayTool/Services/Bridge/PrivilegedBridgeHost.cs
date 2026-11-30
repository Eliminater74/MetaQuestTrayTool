using System.IO;
using System.Text;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Bridge.Server;

namespace MetaQuestTrayTool.Services.Bridge;

/// <summary>
/// Runs the privileged bridge inside the tray (SEC-010). The tray is the backend: it is already the process that
/// holds the user's one-time Administrator approval, so the bridge adds no elevated process, service, scheduled task
/// or UAC prompt, and it stops with the tray. Only the main tray instance hosts it (never the session helper, a
/// second instance or a Bridge Control client).
/// </summary>
public sealed class PrivilegedBridgeHost
{
    private static readonly TimeSpan RepeatLogInterval = TimeSpan.FromMinutes(1);
    private readonly App _app;
    private readonly object _sync = new();
    private readonly Dictionary<string, DateTime> _lastLogged = new(StringComparer.Ordinal);
    private BridgeServer? _server;
    private BridgeTokenIdentity? _self;
    private string _state = "not started";

    public PrivilegedBridgeHost(App app) => _app = app;

    public bool IsListening => _server?.IsListening == true;

    /// <summary>Starts the bridge when it is enabled. Returns a log line.</summary>
    public string Start()
    {
        lock (_sync)
        {
            if (_server is not null)
            {
                return "Privileged bridge already running.";
            }

            if (!_app.Settings.Current.Bridge.Enabled)
            {
                _state = "turned off";
                return "Privileged bridge is turned off (Service & Startup → Unelevated control); unelevated clients cannot reach the tray.";
            }

            try
            {
                _self = BridgeTokenInspector.CurrentProcess();
                var backend = new PrivilegedBridgeBackend(new AppBridgeBackendServices(_app, _self));
                var server = new BridgeServer(new BridgeServerOptions
                {
                    ClientImageAllowed = BridgeClientAuthorization.UnderDirectory(AppContext.BaseDirectory),
                    Policy = backend.Policy,
                    Log = OnLog,
                    BackendIdentity = _self
                });
                backend.Register(server);
                server.Start();
                _server = server;
                _state = "listening";
                return $"Privileged bridge ready for unelevated clients (protocol {BridgeProtocol.CurrentVersion}; tray {_self.IntegrityLevel} integrity, "
                       + $"{(_self.Elevated ? "elevated" : "not elevated: privileged operations unavailable")}; changes from clients "
                       + $"{(_app.Settings.Current.Bridge.AllowChanges ? "allowed" : "off")}).";
            }
            catch (BridgeEndpointException ex)
            {
                _state = "endpoint unavailable";
                return "Privileged bridge not started: " + ex.Message;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                _state = "failed to start";
                return "Privileged bridge not started: " + ex.GetType().Name + ".";
            }
        }
    }

    /// <summary>Stops the bridge and waits (bounded) for a running request.</summary>
    public string Stop(TimeSpan timeout)
    {
        BridgeServer? server;
        lock (_sync)
        {
            server = _server;
            _server = null;
            _state = "stopped";
        }

        if (server is null)
        {
            return string.Empty;
        }

        try
        {
            server.StopAsync(timeout).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            return "Privileged bridge stop: " + ex.GetType().Name + ".";
        }

        return "Privileged bridge stopped.";
    }

    /// <summary>Applies a changed Enabled setting: starts or stops the endpoint. Call off the UI thread.</summary>
    public string ApplySettings()
    {
        var enabled = _app.Settings.Current.Bridge.Enabled;
        if (enabled == IsListening)
        {
            return IsListening
                ? $"Privileged bridge running; changes from unelevated clients {(_app.Settings.Current.Bridge.AllowChanges ? "allowed" : "off")}."
                : "Privileged bridge is off.";
        }

        return enabled ? Start() : Stop(TimeSpan.FromSeconds(5));
    }

    /// <summary>Concise privilege and IPC report for the support bundle (no identities, no payloads).</summary>
    public string Describe()
    {
        var text = new StringBuilder();
        var settings = _app.Settings.Current.Bridge;
        var self = _self ?? TryReadSelf();
        text.AppendLine("Privileged bridge (SEC-010, Experimental)");
        text.AppendLine($"  Enabled: {settings.Enabled}; changes from unelevated clients: {(settings.AllowChanges ? "allowed" : "off")}");
        text.AppendLine($"  State: {_state}; listening: {IsListening}");
        text.AppendLine($"  Protocol: {BridgeProtocol.MinimumSupportedVersion}-{BridgeProtocol.CurrentVersion}; endpoint: \\\\.\\pipe\\{BridgeProtocol.PipeName}");
        if (self is not null)
        {
            text.AppendLine($"  Backend (this tray): {self.Describe()}");
        }

        text.AppendLine($"  Observe Only: {_app.Automation.ObserveOnly}");
        if (_server?.Snapshot() is { } snapshot)
        {
            text.AppendLine($"  Endpoint layout: {snapshot.Layout}; instances: {snapshot.Instances}; since: {snapshot.StartedUtc:yyyy-MM-dd HH:mm:ss}Z");
            text.AppendLine($"  Connections accepted: {snapshot.ConnectionsAccepted}; refused: {snapshot.ConnectionsRejected}");
            if (snapshot.Rejections.Count > 0)
            {
                text.AppendLine("  Refusals: " + string.Join(", ", snapshot.Rejections.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")));
            }

            if (snapshot.Outcomes.Count > 0)
            {
                text.AppendLine("  Request outcomes: " + string.Join(", ", snapshot.Outcomes.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}")));
            }

            if (!string.IsNullOrWhiteSpace(snapshot.LastError))
            {
                text.AppendLine("  Last endpoint error: " + snapshot.LastError);
            }
        }

        text.AppendLine("  Desktop UI migration: the tray UI still runs in the backend process; only Bridge Control runs unelevated.");
        return text.ToString();
    }

    private static BridgeTokenIdentity? TryReadSelf()
    {
        try
        {
            return BridgeTokenInspector.CurrentProcess();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Changes and endpoint events are always logged; routine successful reads are only counted (Bridge Control polls
    /// every few seconds); repeated refusals are logged at most once a minute per kind.
    /// </summary>
    private void OnLog(BridgeLogEntry entry)
    {
        if (entry.Category == "request" && !entry.Mutating && entry.Status == BridgeStatus.Success)
        {
            return;
        }

        var repeatable = entry.Category is "authorization" || (entry.Category == "request" && !entry.Mutating);
        if (repeatable)
        {
            var key = entry.Category + "|" + (entry.Operation?.ToString() ?? string.Empty) + "|" + (entry.Status?.ToString() ?? entry.Message);
            var now = DateTime.UtcNow;
            lock (_lastLogged)
            {
                if (_lastLogged.TryGetValue(key, out var last) && now - last < RepeatLogInterval)
                {
                    return;
                }

                _lastLogged[key] = now;
                if (_lastLogged.Count > 256)
                {
                    _lastLogged.Clear();
                }
            }
        }

        switch (entry.Level)
        {
            case BridgeLogLevel.Error:
                _app.Log.Error(entry.Message);
                break;
            case BridgeLogLevel.Warning:
                _app.Log.Warn(entry.Message);
                break;
            default:
                _app.Log.Info(entry.Message);
                break;
        }
    }
}
