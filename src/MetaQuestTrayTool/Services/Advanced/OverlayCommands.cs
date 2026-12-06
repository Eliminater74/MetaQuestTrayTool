using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Services.VrDesktop;

namespace MetaQuestTrayTool.Services;

public static class OverlayCommands
{
    public const int MaxLineLength = 1024;

    public static string Handle(string? line, Func<string>? snapshot = null, string? expectedToken = null,
        Action<SteamVrFrameBatch>? frames = null, Func<DashboardDemand, DashboardSnapshot>? dashboard = null,
        Action<Guid>? cancelDashboardBenchmark = null, DashboardLibraryAccess? library = null,
        Action<DashboardSteamScene?, DashboardSteamSceneState>? observeSteamScene = null, DesktopViewingHost? desktop = null,
        DesktopWorkspaceHost? workspace = null)
    {
        if (string.IsNullOrWhiteSpace(line) || line.Length > MaxLineLength || line.Contains('\n') || line.Contains('\r') || line.Contains('\0'))
        {
            return "ERR malformed command";
        }

        if (string.IsNullOrWhiteSpace(expectedToken))
        {
            return "ERR auth required";
        }

        if (!line.StartsWith("auth ", StringComparison.OrdinalIgnoreCase))
        {
            return "ERR auth required";
        }

        var supplied = line["auth ".Length..];
        var split = supplied.IndexOf(' ');
        var token = split < 0 ? supplied.Trim() : supplied[..split];
        var command = split < 0 ? string.Empty : supplied[(split + 1)..].Trim();
        if (!TokenEquals(token, expectedToken))
        {
            return "ERR auth rejected";
        }
        if (DashboardWire.ReadLibraryCommand(command) is { } libraryCommand)
            return library?.TryDispatch(libraryCommand) == true ? "OK dashboard library action accepted" : "ERR dashboard library action rejected";

        var hasScene = DashboardWire.TryReadStatusScene(command, out var status, out var scene, out var sceneState);
        if (DashboardWire.ReadWorkspaceRequest(status) is { } workspaceRequest)
        {
            library?.Clear();
            if (hasScene)
                observeSteamScene?.Invoke(scene, sceneState);
            return dashboard is null || workspace is null ? "ERR VR workspace unavailable"
                : DashboardWire.WriteReply(dashboard(DashboardDemand.Desktop) with { Workspace = workspace.Observe(workspaceRequest) });
        }
        if (DashboardWire.ReadDesktopRequest(status) is { } viewing)
        {
            library?.Clear();
            if (hasScene)
                observeSteamScene?.Invoke(scene, sceneState);
            return dashboard is null || desktop is null ? "ERR VR Desktop unavailable"
                : DashboardWire.WriteReply(dashboard(DashboardDemand.Desktop) with { Desktop = desktop.Observe(viewing) });
        }
        if (DashboardWire.ReadLibraryRequest(status) is { } query)
        {
            desktop?.Leave();
            workspace?.Leave();
            if (hasScene)
                observeSteamScene?.Invoke(scene, sceneState);
            return dashboard is null || library is null ? "ERR dashboard library not available"
                : DashboardWire.WriteReply(dashboard(DashboardDemand.Library) with { Library = library.Read(query) });
        }

        if (DashboardWire.ReadRequest(status) is { } demand && demand != DashboardDemand.Library)
        {
            library?.Clear();
            desktop?.Leave();
            workspace?.Leave();
            if (hasScene)
                observeSteamScene?.Invoke(scene, sceneState);
            return dashboard is null ? "ERR dashboard not available" : DashboardWire.WriteReply(dashboard(demand));
        }

        if (command.Contains("..", StringComparison.Ordinal)
            || command.Contains(';', StringComparison.Ordinal)
            || command.Contains('|', StringComparison.Ordinal)
            || command.Contains('&', StringComparison.Ordinal)
            || command.Contains("adb", StringComparison.OrdinalIgnoreCase)
            || command.Contains("shell", StringComparison.OrdinalIgnoreCase)
            || command.Contains("cmd", StringComparison.OrdinalIgnoreCase)
            || command.Contains("powershell", StringComparison.OrdinalIgnoreCase))
        {
            return "ERR command rejected";
        }

        if (command.StartsWith(SteamVrFrameBatch.Prefix, StringComparison.Ordinal))
        {
            // TEL-008: data only. The line is parsed against a strict grammar; nothing in it is executed.
            if (!SteamVrFrameBatch.TryParse(command, out var batch, out var error))
            {
                return "ERR frames " + error;
            }

            if (frames is null)
            {
                return "ERR frames not accepted";
            }

            frames(batch);
            return "OK frames " + batch.Frames.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (command.Equals("ping", StringComparison.OrdinalIgnoreCase))
        {
            return "OK pong";
        }

        if (command.Equals("overlay-status", StringComparison.OrdinalIgnoreCase))
        {
            return "OK desktop-companion " + OpenVrOverlayStatus.Describe();
        }

        if (command.Equals("snapshot", StringComparison.OrdinalIgnoreCase))
        {
            var text = snapshot?.Invoke() ?? "no-sample";
            text = text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
            return "OK " + text;
        }

        if (DashboardWire.ReadBenchmarkCancellation(command) is { } run)
        {
            if (cancelDashboardBenchmark is null)
                return "ERR dashboard cancellation not available";

            cancelDashboardBenchmark(run);
            return "OK dashboard cancellation requested";
        }

        if (command.Equals("mode compact", StringComparison.OrdinalIgnoreCase)
            || command.Equals("mode detail", StringComparison.OrdinalIgnoreCase)
            || command.Equals("mode hidden", StringComparison.OrdinalIgnoreCase))
        {
            return "OK " + command.ToLowerInvariant();
        }

        if (command.Equals("benchmark-stop", StringComparison.OrdinalIgnoreCase))
        {
            return "OK benchmark-stop acknowledged; no process was killed";
        }

        if (command.StartsWith("benchmark-start ", StringComparison.OrdinalIgnoreCase))
        {
            var duration = command["benchmark-start ".Length..].Trim();
            if (duration is "30" or "60" or "300")
            {
                return "OK benchmark-start " + duration + " acknowledged; SteamVR was not restarted";
            }

            return "ERR unsupported benchmark duration";
        }

        if (command.StartsWith("profile ", StringComparison.OrdinalIgnoreCase))
        {
            return "ERR profile changes are not available from the overlay";
        }

        return "ERR unsupported command";
    }

    public static string CreateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    private static bool TokenEquals(string supplied, string expected)
    {
        var left = Encoding.UTF8.GetBytes(supplied);
        var right = Encoding.UTF8.GetBytes(expected);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }
}

public static class OpenVrOverlayStatus
{
    public const string State = "separate-process";

    public static string Describe() =>
        "openvr-overlay=" + State
        + " binding=Valve openvr v2.5.1 IVROverlay_027"
        + " tray-loads-openvr=false"
        + " physical-acceptance=not-performed";
}

/// <summary>
/// The tray end of the overlay companion's pipe (OVL-001 / TEL-008), hardened by SEC-012:
/// <list type="bullet">
/// <item>One instance, created once (FILE_FLAG_FIRST_PIPE_INSTANCE: creation fails if anyone holds the name) and
/// reused for every client, so there is no gap in which another process could take the name.</item>
/// <item>DACL: NETWORK denied, the current user only; Medium no-write-up / no-read-up label so Low-integrity and
/// AppContainer processes cannot open it.</item>
/// <item>Each client's identity comes from its Windows token (same user, same session, Medium or higher, not
/// AppContainer or restricted) and its executable must be in this app's folder; the 128-bit token is still required
/// on every line.</item>
/// <item>Reads and writes are bounded by cancellation (an asynchronous pipe has no ReadTimeout: setting one threw and
/// dropped every connection before SEC-012).</item>
/// </list>
/// The companion verifies this endpoint before it sends the token (OverlayPipeClient).
/// </summary>
public sealed class OverlayIpcServer : IDisposable
{
    public const string PipeName = "MetaQuestTrayTool.PerformanceOverlay";
    public const int IoTimeoutMilliseconds = 2000;
    public const string MediumIntegrityLabel = "S:(ML;;NWNR;;;ME)";

    private readonly string _pipeName;
    private readonly Func<string?, bool> _clientImageAllowed;
    private CancellationTokenSource? _cancel;
    private Task? _loop;
    private Func<string>? _snapshot;
    private Action<string>? _command;
    private Action<SteamVrFrameBatch>? _frames;
    private Func<DashboardDemand, DashboardSnapshot>? _dashboard;
    private Action<Guid>? _cancelDashboardBenchmark;
    private DashboardLibraryAccess? _library;
    private Action<DashboardSteamScene?, DashboardSteamSceneState>? _observeSteamScene;
    private DesktopViewingHost? _desktop;
    private DesktopWorkspaceHost? _workspace;
    private string _token = string.Empty;
    private long _rejected;

    public OverlayIpcServer()
        : this(PipeName, null)
    {
    }

    internal OverlayIpcServer(string pipeName, Func<string?, bool>? clientImageAllowed)
    {
        _pipeName = pipeName;
        _clientImageAllowed = clientImageAllowed ?? BridgeClientAuthorization.UnderDirectory(AppContext.BaseDirectory);
    }

    public bool IsRunning { get; private set; }

    public string Token => _token;

    /// <summary>Clients refused by the token / session / integrity / image check.</summary>
    public long RejectedClients => Interlocked.Read(ref _rejected);

    public string? LastRejection { get; private set; }

    /// <summary>Why the endpoint is not serving (for example the name is held by another process).</summary>
    public string? LastError { get; private set; }

    public void Start(Func<string> snapshot, Action<string>? command = null, Action<SteamVrFrameBatch>? frames = null,
        Func<DashboardDemand, DashboardSnapshot>? dashboard = null, Action<Guid>? cancelDashboardBenchmark = null,
        Func<DashboardLibraryQuery, DashboardLibrarySnapshot>? library = null, Func<DashboardLibraryCommand, bool>? libraryCommand = null,
        Action<DashboardSteamScene?, DashboardSteamSceneState>? observeSteamScene = null, DesktopViewingHost? desktop = null,
        DesktopWorkspaceHost? workspace = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Stop();
        _snapshot = snapshot;
        _command = command;
        _frames = frames;
        _dashboard = dashboard;
        _cancelDashboardBenchmark = cancelDashboardBenchmark;
        _library = library is not null && libraryCommand is not null ? new(library, libraryCommand) : null;
        _observeSteamScene = observeSteamScene;
        _desktop = desktop;
        _workspace = workspace;
        _token = OverlayCommands.CreateToken();
        _cancel = new CancellationTokenSource();
        IsRunning = true;
        var token = _cancel.Token;
        _loop = Task.Run(() => ListenAsync(token));
    }

    public void Stop()
    {
        IsRunning = false;
        try
        {
            _cancel?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
        }

        _cancel?.Dispose();
        _cancel = null;
        _loop = null;
        _dashboard = null;
        _cancelDashboardBenchmark = null;
        _library = null;
        _observeSteamScene = null;
        _desktop?.Leave();
        _desktop = null;
        _workspace?.Leave();
        _workspace = null;
    }

    public void Dispose() => Stop();

    private async Task ListenAsync(CancellationToken token)
    {
        BridgeTokenIdentity self;
        try
        {
            self = BridgeTokenInspector.CurrentProcess();
        }
        catch (InvalidOperationException ex)
        {
            LastError = "the tray's own token could not be read: " + ex.GetType().Name;
            return;
        }

        NamedPipeServerStream? server = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    server ??= CreateServer(_pipeName);
                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                    await HandleAsync(server, self, token).ConfigureAwait(false);
                    LastError = null;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException or System.ComponentModel.Win32Exception)
                {
                    LastError = ex.GetType().Name;
                }

                if (server is not null && !BridgePipeSecurity.TryResetServerInstance(server))
                {
                    server.Dispose();
                    server = null;
                }

                if (server is null)
                {
                    // Not created (name held elsewhere) or the instance broke: back off instead of spinning.
                    try
                    {
                        await Task.Delay(500, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            server?.Dispose();
        }
    }

    private async Task HandleAsync(NamedPipeServerStream server, BridgeTokenIdentity self, CancellationToken token)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(IoTimeoutMilliseconds);
        var line = await ReadBoundedAsync(server, OverlayCommands.MaxLineLength, cts.Token).ConfigureAwait(false);

        // Identity from the token Windows captured for this connection (data has been read, so Windows allows it).
        var facts = BridgeClientAuthorization.CaptureClient(server.SafePipeHandle);
        var rejection = BridgeClientAuthorization.Evaluate(facts, self, _clientImageAllowed);
        string response;
        if (rejection != BridgeClientRejection.None)
        {
            Interlocked.Increment(ref _rejected);
            LastRejection = rejection.ToString();
            response = "ERR client rejected";
        }
        else
        {
            response = OverlayCommands.Handle(line, _snapshot, _token, _frames, _dashboard, _cancelDashboardBenchmark,
                _library, _observeSteamScene, _desktop, _workspace);
            if (response.StartsWith("OK benchmark-stop", StringComparison.OrdinalIgnoreCase))
            {
                _command?.Invoke("benchmark-stop");
            }
        }

        // The pipe has no buffer, so the write completes once the client has read the reply.
        var bytes = Encoding.UTF8.GetBytes(response + "\n");
        await server.WriteAsync(bytes, cts.Token).ConfigureAwait(false);
        await server.FlushAsync(cts.Token).ConfigureAwait(false);
    }

    /// <summary>One line of at most <paramref name="maxLength"/> bytes; null when longer.</summary>
    private static async Task<string?> ReadBoundedAsync(Stream stream, int maxLength, CancellationToken token)
    {
        var buffer = new byte[maxLength + 1];
        var one = new byte[1];
        var count = 0;
        while (count < buffer.Length)
        {
            if (await stream.ReadAsync(one, token).ConfigureAwait(false) == 0 || one[0] == '\n')
            {
                break;
            }

            buffer[count++] = one[0];
            if (count == buffer.Length && (one[0] != '\r'
                || await stream.ReadAsync(one, token).ConfigureAwait(false) != 0 && one[0] != '\n'))
                return null;
        }

        // Support one CR in CRLF while preserving malformed embedded CR for the command validator.
        if (count > 0 && buffer[count - 1] == '\r')
            count--;
        return Encoding.UTF8.GetString(buffer, 0, count);
    }

    /// <summary>NETWORK denied first, then the current user only.</summary>
    public static PipeSecurity CreatePipeSecurity()
    {
        var user = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("The current user has no SID. The overlay pipe was not created.");
        var security = new PipeSecurity();
        security.SetSecurityDescriptorSddlForm($"D:(D;;GA;;;NU)(A;;GA;;;{user.Value})");
        return security;
    }

    private static NamedPipeServerStream CreateServer(string pipeName)
    {
        // maxNumberOfServerInstances 1: .NET adds FILE_FLAG_FIRST_PIPE_INSTANCE, so this fails if the name is taken.
        var server = NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            0,
            0,
            CreatePipeSecurity());
        try
        {
            AllowMediumIntegrity(server);
        }
        catch
        {
            server.Dispose();
            throw;
        }

        return server;
    }

    private static void AllowMediumIntegrity(NamedPipeServerStream server)
    {
        var descriptor = new RawSecurityDescriptor(MediumIntegrityLabel);
        var bytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(bytes, 0);
        if (!SetKernelObjectSecurity(server.SafePipeHandle.DangerousGetHandle(), LabelSecurityInformation, bytes))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "The overlay pipe could not be labeled for a medium-integrity companion.");
        }
    }

    private const int LabelSecurityInformation = 0x00000010;

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetKernelObjectSecurity(IntPtr handle, int securityInformation, byte[] securityDescriptor);
}
