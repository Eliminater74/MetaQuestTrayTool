using System.Diagnostics;
using System.IO.Pipes;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Elevated tray client for <see cref="SessionHelperHost"/>. Starts any user-facing
/// program (SteamVR, Steam games, Horizon Link, Debug Tool, browsers, folders) as the
/// logged-on user. Steam-family launches skip the helper when <c>steam.exe</c> is already
/// elevated so SteamVR matches that Steam instance.
/// </summary>
/// <summary>What happened to one request sent to the session helper.</summary>
public enum HelperSendOutcome
{
    /// <summary>The helper answered OK.</summary>
    Ok,

    /// <summary>The request never reached the helper (no connection, write failed). Nothing was started.</summary>
    NotDelivered,

    /// <summary>The helper answered ERR. Nothing was started by the helper.</summary>
    RejectedByHelper,

    /// <summary>The request was delivered but no answer came in time. The helper may be starting the program now.</summary>
    Unconfirmed
}

public readonly record struct HelperSendResult(HelperSendOutcome Outcome, string Detail);

/// <summary>
/// Result of starting a program as the logged-on user. <see cref="Warning"/> is a fixed, notification-safe phrase
/// (no raw helper text, which could contain words like "failed" and turn a successful start into an error toast);
/// <see cref="Detail"/> is the full diagnostic text for the log.
/// </summary>
public readonly record struct HelperLaunchResult(bool Started, bool Confirmed, bool UsedFallback, string? Warning, string Detail)
{
    public string Describe() => Started
        ? Warning is null ? Detail : $"{Detail} Warning: {Warning}."
        : Detail;
}

public static class SessionHelperClient
{
    /// <summary>Connect wait. The helper re-arms its pipe between requests; 800 ms (before Phase 4) was too tight.</summary>
    private static readonly TimeSpan PipeConnectTimeout = TimeSpan.FromSeconds(2);

    /// <summary>PING / PID / QUIT answer immediately.</summary>
    private static readonly TimeSpan PipeReplyTimeout = TimeSpan.FromSeconds(1);

    /// <summary>A launch answers after ShellExecute / CreateProcess returns, which can take seconds while Steam starts.</summary>
    internal static readonly TimeSpan LaunchReplyTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Total wait for a freshly started helper to answer PING.</summary>
    private static readonly TimeSpan HelperStartupBudget = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Whether a direct (non-helper) launch may follow a helper result without risking a second copy of the program:
    /// only when the helper provably did not start it. After <see cref="HelperSendOutcome.Unconfirmed"/> it may be
    /// starting right now.
    /// </summary>
    internal static bool FallbackIsSafe(HelperSendOutcome outcome) =>
        outcome is HelperSendOutcome.NotDelivered or HelperSendOutcome.RejectedByHelper;

    /// <summary>Notification-safe wording for a helper problem (see <see cref="HelperLaunchResult"/>).</summary>
    internal static string WarningFor(HelperSendOutcome outcome) => outcome switch
    {
        HelperSendOutcome.NotDelivered => "the session helper did not accept the request in time, so the Explorer-token start was used",
        HelperSendOutcome.RejectedByHelper => "the session helper refused the request, so the Explorer-token start was used",
        HelperSendOutcome.Unconfirmed => $"the session helper did not confirm the start within {LaunchReplyTimeout.TotalSeconds:0} s; it may still be starting it, so no second start was made",
        _ => string.Empty
    };

    public static bool IsSteamRunningElevated() =>
        UnelevatedProcessLauncher.TryGetNamedProcessElevated("steam", out var elevated) && elevated;

    /// <summary>
    /// Use the helper when the tray is elevated, except SteamVR / steam:// when Steam
    /// itself is already running as Administrator.
    /// </summary>
    public static bool ShouldUseHelper(bool steamFamily)
    {
        if (!UnelevatedProcessLauncher.IsCurrentProcessElevated())
        {
            return false;
        }

        return !(steamFamily && IsSteamRunningElevated());
    }

    public static bool TryPing(out string detail) => TrySend("PING", out detail);

    public static string EnsureRunning()
    {
        var clock = Stopwatch.StartNew();
        if (TryPing(out _))
        {
            return "Session helper already running (normal user).";
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
        {
            return "Could not start session helper — missing process path.";
        }

        var drop = UnelevatedProcessLauncher.IsCurrentProcessElevated();
        var helperArguments = SessionHelperHost.BuildArgumentsForParent(Environment.ProcessId);
        var started = drop
            ? UnelevatedProcessLauncher.TryStartHiddenUnelevated(
                exe,
                helperArguments,
                Path.GetDirectoryName(exe),
                out var startDetail)
            : UnelevatedProcessLauncher.TryStart(
                exe,
                helperArguments,
                Path.GetDirectoryName(exe),
                dropElevation: false,
                out startDetail);
        if (!started)
        {
            return "Could not start session helper: " + startDetail;
        }

        string ping;
        do
        {
            Thread.Sleep(200);
            if (TryPing(out ping))
            {
                return $"Started session helper in {clock.Elapsed.TotalSeconds:0.0}s (normal user, {startDetail}).";
            }
        }
        while (clock.Elapsed < HelperStartupBudget);

        return $"Session helper started but did not answer within {HelperStartupBudget.TotalSeconds:0}s ({startDetail} / {ping}).";
    }

    public static bool TryLaunchSteamVr(out string detail) =>
        TryLaunchUri("steam://run/250820", out detail);

    /// <summary>Starts SteamVR (steam://run/250820) as the logged-on user with a structured result.</summary>
    public static HelperLaunchResult LaunchSteamVr() =>
        Launch(
            steamFamily: true,
            helperCommand: "URI64\t" + Encode("steam://run/250820"),
            fileName: "steam://run/250820",
            arguments: null,
            workingDirectory: null);

    public static bool TryLaunchUri(string uri, out string detail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        var result = Launch(
            LooksLikeSteamFamily(uri: uri),
            helperCommand: "URI64\t" + Encode(uri),
            fileName: uri,
            arguments: null,
            workingDirectory: null);
        detail = result.Describe();
        return result.Started;
    }

    public static bool TryLaunchExe(
        string path,
        string? arguments,
        string? workingDirectory,
        out string detail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var result = Launch(
            LooksLikeSteamFamily(exePath: path),
            helperCommand: "EXE64\t"
                           + Encode(path) + "\t"
                           + Encode(arguments) + "\t"
                           + Encode(workingDirectory),
            fileName: path,
            arguments: arguments,
            workingDirectory: workingDirectory);
        detail = result.Describe();
        return result.Started;
    }

    public static void RequestQuit()
    {
        var pids = GetKnownHelperProcessIds();

        TrySend("QUIT", out _);
        if (pids.Count == 0)
        {
            return;
        }

        foreach (var pid in pids)
        {
            if (WaitForHelperExit(pid, TimeSpan.FromSeconds(3)))
            {
                continue;
            }

            // The helper may be stuck while the tray is exiting. Only terminate a
            // helper PID that either identified itself over the protected pipe, was
            // recorded by helper startup, or is a same-exe child of this tray process.
            TryTerminateHelper(pid);
        }
    }

    public static string RepairKnownHelpers()
    {
        var pids = GetKnownHelperProcessIds();
        var sentQuit = TrySend("QUIT", out var quitDetail);
        if (pids.Count == 0)
        {
            TryDeleteStaleHelperState(Array.Empty<int>());
            return sentQuit
                ? "Session helper accepted quit, but no helper PID was available to verify."
                : "No trusted session helper process was found. Pipe detail: " + quitDetail;
        }

        var results = new List<string>
        {
            sentQuit
                ? "Sent quit request to session helper."
                : "Could not send helper quit request: " + quitDetail
        };

        foreach (var pid in pids.Order())
        {
            if (WaitForHelperExit(pid, TimeSpan.FromSeconds(3)))
            {
                results.Add($"Helper PID {pid} exited.");
                continue;
            }

            results.Add(TryTerminateHelper(pid)
                ? $"Helper PID {pid} was still running and was terminated."
                : $"Helper PID {pid} did not exit and could not be terminated safely.");
        }

        TryDeleteStaleHelperState(pids);
        return string.Join(Environment.NewLine, results);
    }

    public static string DescribeHelperDiagnostics()
    {
        var lines = new List<string>
        {
            $"Current process PID: {Environment.ProcessId}",
            $"Current exe: {Environment.ProcessPath ?? "unknown"}"
        };

        if (TryGetHelperProcessId(out var pipePid))
        {
            lines.Add($"Helper pipe PID: {pipePid}");
        }
        else
        {
            lines.Add("Helper pipe PID: not responding");
        }

        if (SessionHelperHost.TryReadHelperState(out var state))
        {
            var trusted = IsTrustedRecordedHelperState(
                state,
                Environment.ProcessId,
                Environment.ProcessPath,
                IsProcessRunning);
            lines.Add(
                $"Recorded helper: pid={state.ProcessId}; parent={state.ParentProcessId}; "
                + $"running={IsProcessRunning(state.ProcessId)}; trusted={trusted}");
            lines.Add($"Recorded helper exe: {state.ExecutablePath ?? "unknown"}");
        }
        else
        {
            lines.Add("Recorded helper: none");
        }

        var children = GetSameExeChildProcessIds().Order().ToArray();
        lines.Add(children.Length == 0
            ? "Same-exe child helpers: none"
            : $"Same-exe child helpers: {string.Join(", ", children)}");
        return string.Join(Environment.NewLine, lines);
    }

    private static HelperLaunchResult Launch(
        bool steamFamily,
        string helperCommand,
        string fileName,
        string? arguments,
        string? workingDirectory)
    {
        if (!ShouldUseHelper(steamFamily))
        {
            var skipped = steamFamily && IsSteamRunningElevated()
                ? "helper skipped — Steam is already elevated"
                : "started in this process";
            var drop = false;
            var ok = fileName.Contains("://", StringComparison.Ordinal)
                ? UnelevatedProcessLauncher.TryStartUri(fileName, drop, out var launched)
                : UnelevatedProcessLauncher.TryStart(fileName, arguments, workingDirectory, drop, out launched);
            return new HelperLaunchResult(ok, ok, UsedFallback: false, Warning: null, ok ? skipped + " (" + launched + ")" : launched);
        }

        var helper = EnsureRunning();
        var sent = Send(helperCommand, LaunchReplyTimeout);
        if (sent.Outcome == HelperSendOutcome.Ok)
        {
            return new HelperLaunchResult(true, true, false, null, "as the normal user via the session helper. " + helper + " " + sent.Detail);
        }

        if (!FallbackIsSafe(sent.Outcome))
        {
            // Delivered but unconfirmed: a second start path could launch the program twice.
            return new HelperLaunchResult(true, false, false, WarningFor(sent.Outcome), "start requested from the session helper. " + helper + " " + sent.Detail);
        }

        var dropFallback = UnelevatedProcessLauncher.IsCurrentProcessElevated();
        var fallbackOk = fileName.Contains("://", StringComparison.Ordinal)
            ? UnelevatedProcessLauncher.TryStartUri(fileName, dropFallback, out var fallback)
            : UnelevatedProcessLauncher.TryStart(fileName, arguments, workingDirectory, dropFallback, out fallback);
        return fallbackOk
            ? new HelperLaunchResult(true, true, true, WarningFor(sent.Outcome),
                $"as the normal user via the Explorer token ({fallback}). Session helper: {sent.Detail} ({helper})")
            : new HelperLaunchResult(false, false, true, null,
                $"session helper: {sent.Detail} ({helper}); direct start: {fallback}");
    }

    internal static bool LooksLikeSteamFamily(string? uri = null, string? exePath = null)
    {
        if (!string.IsNullOrWhiteSpace(uri)
            && uri.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        var name = Path.GetFileName(exePath);
        return name.Equals("vrstartup.exe", StringComparison.OrdinalIgnoreCase)
               || name.Equals("steamtours.exe", StringComparison.OrdinalIgnoreCase)
               || name.Equals("vrserver.exe", StringComparison.OrdinalIgnoreCase)
               || name.Equals("vrmonitor.exe", StringComparison.OrdinalIgnoreCase)
               || name.Equals("vrdashboard.exe", StringComparison.OrdinalIgnoreCase)
               || name.Equals("steam.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TrySend(string command, out string detail)
    {
        var result = Send(command, PipeReplyTimeout);
        detail = result.Detail;
        return result.Outcome == HelperSendOutcome.Ok;
    }

    private static HelperSendResult Send(string command, TimeSpan replyTimeout) =>
        Send(SessionHelperHost.PipeName, command, PipeConnectTimeout, replyTimeout);

    /// <summary>
    /// One request/reply exchange, bounded by <paramref name="connectTimeout"/> and <paramref name="replyTimeout"/>.
    /// Two defects made this wait forever, and tray exit calls it on the UI thread:
    /// both ends wrote a UTF-8 BOM to the unbuffered pipe as soon as their writers were created, so each waited for the
    /// other to read (a deadlock on every exchange with a running helper); and the pipe was opened synchronously, where
    /// .NET runs ReadAsync as a blocking ReadFile that a cancellation token cannot interrupt. The pipe is now opened for
    /// overlapped I/O, writers emit no BOM and flush explicitly, and every write and read is cancelled at its limit.
    /// </summary>
    internal static HelperSendResult Send(string pipeName, string command, TimeSpan connectTimeout, TimeSpan replyTimeout)
    {
        NamedPipeClientStream client;
        try
        {
            // SEC-010 hardening: the elevated tray is the client here. Identification level means whatever answers on
            // this pipe name (the helper, or a process squatting the name) can learn who connected but can never act
            // with the tray's elevated token. The helper never impersonates, so nothing else changes.
            client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        }
        catch (Exception ex)
        {
            return new HelperSendResult(HelperSendOutcome.NotDelivered, "session helper pipe unavailable: " + ex.Message);
        }

        using (client)
        {
            try
            {
                client.Connect((int)connectTimeout.TotalMilliseconds);
            }
            catch (TimeoutException)
            {
                return new HelperSendResult(HelperSendOutcome.NotDelivered,
                    $"no connection to the session helper within {connectTimeout.TotalSeconds:0}s (not running, starting, or busy)");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return new HelperSendResult(HelperSendOutcome.NotDelivered, "session helper connection refused: " + ex.Message);
            }

            try
            {
                // BOM-free, not AutoFlush and not disposed (see SessionHelperHost.PipeEncoding): the helper pipe is
                // unbuffered, so an implicit write at construction or disposal would wait for the helper without a limit.
                var writer = new StreamWriter(client, SessionHelperHost.PipeEncoding, leaveOpen: true);
                using var reader = new StreamReader(client, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                try
                {
                    using var writeCts = new CancellationTokenSource(replyTimeout);
                    writer.WriteLineAsync(command.AsMemory(), writeCts.Token).GetAwaiter().GetResult();
                    writer.FlushAsync(writeCts.Token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    return new HelperSendResult(HelperSendOutcome.NotDelivered,
                        $"the session helper did not accept the request within {replyTimeout.TotalSeconds:0}s");
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    return new HelperSendResult(HelperSendOutcome.NotDelivered, "request could not be written to the session helper: " + ex.Message);
                }

                var response = ReadLineWithTimeout(reader, replyTimeout, out var readDetail);
                if (string.IsNullOrWhiteSpace(response))
                {
                    return new HelperSendResult(HelperSendOutcome.Unconfirmed, readDetail);
                }

                return response.StartsWith("OK", StringComparison.OrdinalIgnoreCase)
                    ? new HelperSendResult(HelperSendOutcome.Ok, response[2..].Trim())
                    : new HelperSendResult(HelperSendOutcome.RejectedByHelper, response);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                return new HelperSendResult(HelperSendOutcome.Unconfirmed, "session helper connection closed before it answered: " + ex.Message);
            }
        }
    }

    private static string? ReadLineWithTimeout(StreamReader reader, TimeSpan timeout, out string detail)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            detail = "empty helper reply";
            return reader.ReadLineAsync(cts.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            detail = $"no answer from the session helper within {timeout.TotalSeconds:0}s";
            return null;
        }
        catch (TimeoutException)
        {
            detail = $"no answer from the session helper within {timeout.TotalSeconds:0}s";
            return null;
        }
    }

    private static bool TryGetHelperProcessId(out int pid)
    {
        pid = 0;
        return TrySend("PID", out var detail)
            && int.TryParse(detail, out pid)
            && pid > 0
            && pid != Environment.ProcessId;
    }

    private static HashSet<int> GetKnownHelperProcessIds()
    {
        var pids = new HashSet<int>();
        if (TryGetHelperProcessId(out var pipePid))
        {
            pids.Add(pipePid);
        }

        if (TryGetRecordedHelperProcessId(out var recordedPid))
        {
            pids.Add(recordedPid);
        }

        foreach (var childPid in GetSameExeChildProcessIds())
        {
            pids.Add(childPid);
        }

        return pids;
    }

    private static bool TryGetRecordedHelperProcessId(out int pid)
    {
        pid = 0;
        if (!SessionHelperHost.TryReadHelperState(out var state)
            || !IsTrustedRecordedHelperState(
                state,
                Environment.ProcessId,
                Environment.ProcessPath,
                IsProcessRunning))
        {
            return false;
        }

        pid = state.ProcessId;
        return true;
    }

    internal static bool IsTrustedRecordedHelperState(
        SessionHelperHost.HelperState state,
        int currentPid,
        string? currentProcessPath,
        Func<int, bool> isProcessRunning)
    {
        if (state.ProcessId <= 0
            || state.ProcessId == currentPid
            || string.IsNullOrWhiteSpace(state.ExecutablePath)
            || string.IsNullOrWhiteSpace(currentProcessPath))
        {
            return false;
        }

        try
        {
            if (!string.Equals(
                    Path.GetFullPath(state.ExecutablePath),
                    Path.GetFullPath(currentProcessPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        return state.ParentProcessId == currentPid
               || (state.ParentProcessId > 0 && !isProcessRunning(state.ParentProcessId));
    }

    private static bool IsProcessRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static bool WaitForHelperExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!IsOwnedHelper(process))
            {
                return true;
            }

            return process.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryTerminateHelper(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!IsOwnedHelper(process) || process.HasExited)
            {
                return false;
            }

            process.Kill(entireProcessTree: false);
            process.WaitForExit(3000);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            // The helper may have exited between the PID query and cleanup.
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteStaleHelperState(IReadOnlyCollection<int> candidatePids)
    {
        try
        {
            if (!SessionHelperHost.TryReadHelperState(out var state))
            {
                return;
            }

            var candidateMatch = candidatePids.Count == 0 || candidatePids.Contains(state.ProcessId);
            if (candidateMatch && !IsProcessRunning(state.ProcessId))
            {
                File.Delete(SessionHelperHost.HelperStateFile);
            }
        }
        catch
        {
            // Best effort diagnostic cleanup.
        }
    }

    private static bool IsOwnedHelper(Process process)
    {
        if (process.Id == Environment.ProcessId
            || string.IsNullOrWhiteSpace(Environment.ProcessPath))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(process.MainModule?.FileName ?? string.Empty),
                Path.GetFullPath(Environment.ProcessPath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<int> GetSameExeChildProcessIds()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            yield break;
        }

        var processName = Path.GetFileNameWithoutExtension(exePath);
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(processName);
        }
        catch
        {
            yield break;
        }

        try
        {
            foreach (var process in processes)
            {
                if (process.Id == Environment.ProcessId)
                {
                    continue;
                }

                if (TryGetParentProcessId(process.Id, out var parentPid)
                    && parentPid == Environment.ProcessId
                    && IsOwnedHelper(process))
                {
                    yield return process.Id;
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    private static bool TryGetParentProcessId(int pid, out int parentPid)
    {
        parentPid = 0;
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapprocess, 0);
        if (snapshot == InvalidHandleValue)
        {
            return false;
        }

        try
        {
            var entry = new ProcessEntry32
            {
                dwSize = (uint)Marshal.SizeOf<ProcessEntry32>()
            };
            if (!Process32First(snapshot, ref entry))
            {
                return false;
            }

            do
            {
                if (entry.th32ProcessID != pid)
                {
                    continue;
                }

                parentPid = (int)entry.th32ParentProcessID;
                return parentPid > 0;
            }
            while (Process32Next(snapshot, ref entry));

            return false;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    private static string Encode(string? value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));

    private const uint Th32csSnapprocess = 0x00000002;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
