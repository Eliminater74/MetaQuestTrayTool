using System.IO;
using Microsoft.Win32;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>A switch's result and whether HKLM was written at all (false when refused or not found).</summary>
public sealed record OpenXrSetOutcome(ProfileStepResult Step, bool Wrote);

/// <summary>A candidate manifest and where its path came from.</summary>
public readonly record struct RuntimeCandidate(string Path, RuntimeManifestSource Source);

/// <summary>
/// The runtime chosen for one registry view: the first candidate the policy did not refuse, plus every inspection made
/// (so a refusal can explain itself).
/// </summary>
public sealed record RuntimeResolution(RuntimeManifestInspection? Chosen, IReadOnlyList<RuntimeManifestInspection> Inspected)
{
    public bool Found => Chosen is not null;

    /// <summary>The reason nothing could be registered (the first refusal, or "not found").</summary>
    public string RefusalSummary => Inspected.FirstOrDefault(i => i.Verdict == RuntimeTrustVerdict.Refused)?.Describe()
                                    ?? "no runtime manifest was found";
}

/// <summary>
/// Switches the Windows OpenXR active runtime between Meta / Oculus and SteamVR.
/// Writes HKLM\SOFTWARE\Khronos\OpenXR\1\ActiveRuntime through explicit 64-bit and 32-bit registry views.
/// Every write — from any page, menu, hot key, voice command, automation, profile, recovery or the privileged bridge —
/// goes through <see cref="SetResult(OpenXrRuntimeKind)"/>, which registers only manifests that pass
/// <see cref="OpenXrRuntimeTrustPolicy"/>, checked immediately before writing (SEC-011).
/// </summary>
public sealed class OpenXrRuntimeService
{
    public const string RegistryPath = @"SOFTWARE\Khronos\OpenXR\1";
    public const string WowRegistryPath = @"SOFTWARE\WOW6432Node\Khronos\OpenXR\1";
    public const string ValueName = "ActiveRuntime";

    /// <summary>Availability for status displays is cached briefly; writes never use the cache.</summary>
    internal static readonly TimeSpan AvailabilityCacheLifetime = TimeSpan.FromSeconds(10);

    private readonly IOpenXrRuntimeEnvironment _environment;
    private readonly Func<DateTime> _utcNow;
    private readonly object _cacheSync = new();
    private readonly Dictionary<OpenXrRuntimeKind, (DateTime At, RuntimeResolution Resolution)> _availability = new();
    private string? _capturedBeforeProfile;

    public OpenXrRuntimeService()
        : this(new WindowsOpenXrRuntimeEnvironment())
    {
    }

    internal OpenXrRuntimeService(IOpenXrRuntimeEnvironment environment, Func<DateTime>? utcNow = null)
    {
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public OpenXrRuntimeKind? ReadActiveKind() => ReadActiveKind(RegistryView.Registry64);

    internal OpenXrRuntimeKind? ReadActiveKind(RegistryView view)
    {
        var path = ReadActivePath(view);
        return path is null ? null : Classify(path);
    }

    public string? ReadActivePath() => ReadActivePath(RegistryView.Registry64);

    internal string? ReadActivePath(RegistryView view) => _environment.ReadActiveRuntime(view);

    public string Describe() => DescribeViews(ReadRuntimeView(RegistryView.Registry64), ReadRuntimeView(RegistryView.Registry32));

    internal OpenXrRuntimeViewState ReadRuntimeView(RegistryView view)
    {
        var path = ReadActivePath(view);
        return new OpenXrRuntimeViewState(ViewLabel(view), path is null ? null : Classify(path), path);
    }

    internal static string DescribeViews(OpenXrRuntimeViewState x64, OpenXrRuntimeViewState x86)
    {
        if (string.IsNullOrWhiteSpace(x64.Path) && string.IsNullOrWhiteSpace(x86.Path))
        {
            return "OpenXR: no ActiveRuntime is set.";
        }

        if (!string.IsNullOrWhiteSpace(x64.Path)
            && string.Equals(x64.Path, x86.Path, StringComparison.OrdinalIgnoreCase))
        {
            return $"OpenXR: {Label(x64.Kind)} ({x64.Path})";
        }

        return $"OpenXR: {DescribeView(x64)}; {DescribeView(x86)}";
    }

    /// <summary>Whether <paramref name="kind"/> has a 64-bit manifest the trust policy would register (cached briefly).</summary>
    public bool IsAvailable(OpenXrRuntimeKind kind) => CachedResolution(kind).Found;

    /// <summary>One line per runtime for diagnostics: which manifest would be registered, with any warning or refusal.</summary>
    public string DescribeTrust()
    {
        static string Line(OpenXrRuntimeKind kind, RuntimeResolution resolution) => resolution.Chosen is { } chosen
            ? $"{Label(kind)}: {chosen.Describe()}"
            : $"{Label(kind)}: not registrable — {resolution.RefusalSummary}";

        return Line(OpenXrRuntimeKind.Meta, CachedResolution(OpenXrRuntimeKind.Meta))
               + Environment.NewLine
               + Line(OpenXrRuntimeKind.SteamVr, CachedResolution(OpenXrRuntimeKind.SteamVr));
    }

    public string Set(OpenXrRuntimeKind kind) => SetResult(kind).Summary;

    /// <summary>
    /// Whether an automatic (not user-requested) change of the system OpenXR runtime is safe now (Phase 4, OXR-005).
    /// With no live PCVR session any change is allowed. During a live session only a change to the runtime that is
    /// actually rendering is allowed (SteamVR for Steam Link or SteamVR over Meta Link, Meta for the Meta runtime):
    /// switching away would send OpenXR games started later in the session to a runtime that is not driving the
    /// headset. Virtual Desktop and unknown runtimes are left alone. Explicit user actions do not use this check.
    /// </summary>
    internal static bool AutomaticSwitchAllowed(PcvrSessionState session, OpenXrRuntimeKind target, out string reason)
    {
        if (!session.Live)
        {
            reason = string.Empty;
            return true;
        }

        var matches = (session.Runtime, target) switch
        {
            (PcvrRenderingRuntime.SteamVr, OpenXrRuntimeKind.SteamVr) => true,
            (PcvrRenderingRuntime.Meta, OpenXrRuntimeKind.Meta) => session.Provider == PcvrStreamingProvider.MetaLink,
            _ => false
        };
        reason = matches
            ? string.Empty
            : $"OpenXR left unchanged: {session.Describe()} is live with the {session.Runtime} runtime; switching to "
              + $"{Label(target)} now would affect OpenXR games started in this session. It applies when the session ends.";
        return matches;
    }

    /// <summary>
    /// Registers <paramref name="kind"/> as the active runtime. The manifest for each view is chosen and inspected by
    /// <see cref="OpenXrRuntimeTrustPolicy"/> right here, immediately before the write; a refused manifest is never
    /// written, and nothing is written when the 64-bit view has no acceptable manifest.
    /// </summary>
    public ProfileStepResult SetResult(OpenXrRuntimeKind kind) => SetWithOutcome(kind).Step;

    /// <summary><see cref="SetResult(OpenXrRuntimeKind)"/>, also saying whether anything was written.</summary>
    public OpenXrSetOutcome SetWithOutcome(OpenXrRuntimeKind kind)
    {
        if (kind is OpenXrRuntimeKind.Inherit)
        {
            return new(new("OpenXR", ProfileStepStatus.Skipped, "OpenXR inherit - no registry change."), false);
        }

        var resolution64 = Resolve(kind, RegistryView.Registry64);
        if (resolution64.Chosen is not { } chosen64)
        {
            var refused = resolution64.Inspected.Any(i => i.Verdict == RuntimeTrustVerdict.Refused);
            SessionFlightRecorder.Mutation("openxr", "ActiveRuntime.Refused", $"kind={kind} {resolution64.RefusalSummary}", nameof(OpenXrRuntimeService));
            return new(new("OpenXR", ProfileStepStatus.Failed, refused
                ? $"OpenXR was not changed: the {Label(kind)} runtime did not pass the tray's safety checks — {resolution64.RefusalSummary} {RemedyFor(kind)}"
                : kind == OpenXrRuntimeKind.SteamVr
                    ? "SteamVR OpenXR JSON was not found. Install SteamVR."
                    : "Meta OpenXR JSON was not found. Install the Meta Quest / Oculus PC software."), false);
        }

        var resolution32 = Resolve(kind, RegistryView.Registry32);
        var json32 = resolution32.Chosen?.ManifestPath;
        var write = WriteActiveRuntimes(chosen64.ManifestPath, json32);
        SessionFlightRecorder.Mutation(
            "openxr",
            "ActiveRuntime",
            $"kind={kind} succeeded={write.Succeeded} verdict={chosen64.Verdict} {write.Summary}",
            nameof(OpenXrRuntimeService));
        var active64 = ReadRuntimeView(RegistryView.Registry64);
        var active32 = ReadRuntimeView(RegistryView.Registry32);
        var view32Matches = json32 is null
            ? string.IsNullOrWhiteSpace(active32.Path)
            : active32.Kind == kind;
        var warning = chosen64.Verdict == RuntimeTrustVerdict.TrustedWithWarning
            ? $" Note: {chosen64.Describe()}"
            : string.Empty;
        if (active64.Kind == kind && view32Matches && write.Succeeded)
        {
            return new(new(
                "OpenXR",
                ProfileStepStatus.Succeeded,
                $"OpenXR runtime set to {Label(kind)}. Restart the game / SteamVR / Link session to pick it up. {write.Summary}{warning}"), true);
        }

        return new(new(
            "OpenXR",
            ProfileStepStatus.Failed,
            $"Tried to set OpenXR to {Label(kind)}. Live values: {DescribeView(active64)}; {DescribeView(active32)}. {write.Summary}"), write.Succeeded);
    }

    public void CaptureBeforeProfile()
    {
        _capturedBeforeProfile ??= ReadActivePath();
    }

    /// <summary>
    /// Restores the runtime that was active before a profile changed it. Only the captured runtime's kind is kept;
    /// the manifest is chosen again through the trust policy, so a path captured from the registry is never written
    /// back as-is.
    /// </summary>
    public string RestoreAfterProfile(OpenXrRuntimeKind globalPreferred)
    {
        if (!string.IsNullOrWhiteSpace(_capturedBeforeProfile))
        {
            var captured = Classify(_capturedBeforeProfile);
            _capturedBeforeProfile = null;
            if (captured is OpenXrRuntimeKind.Meta or OpenXrRuntimeKind.SteamVr)
            {
                return Set(captured);
            }
        }

        if (globalPreferred is OpenXrRuntimeKind.Meta or OpenXrRuntimeKind.SteamVr)
        {
            return Set(globalPreferred);
        }

        return "OpenXR left unchanged.";
    }

    public static string Label(OpenXrRuntimeKind? kind) => kind switch
    {
        OpenXrRuntimeKind.Meta => "Meta / Oculus",
        OpenXrRuntimeKind.SteamVr => "SteamVR",
        OpenXrRuntimeKind.Inherit => "Inherit",
        _ => "Unknown"
    };

    private static OpenXrRuntimeKind Classify(string path)
    {
        if (path.Contains("steamxr", StringComparison.OrdinalIgnoreCase)
            || path.Contains("SteamVR", StringComparison.OrdinalIgnoreCase))
        {
            return OpenXrRuntimeKind.SteamVr;
        }

        if (path.Contains("oculus_openxr", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Oculus\", StringComparison.OrdinalIgnoreCase)
            || path.Contains("Meta", StringComparison.OrdinalIgnoreCase))
        {
            return OpenXrRuntimeKind.Meta;
        }

        return OpenXrRuntimeKind.Inherit;
    }

    private RuntimeResolution CachedResolution(OpenXrRuntimeKind kind)
    {
        var now = _utcNow();
        lock (_cacheSync)
        {
            if (_availability.TryGetValue(kind, out var cached) && now - cached.At < AvailabilityCacheLifetime)
            {
                return cached.Resolution;
            }
        }

        var resolution = Resolve(kind, RegistryView.Registry64);
        lock (_cacheSync)
        {
            _availability[kind] = (now, resolution);
        }

        return resolution;
    }

    /// <summary>Inspects every existing candidate in order and picks the first that is not refused.</summary>
    internal RuntimeResolution Resolve(OpenXrRuntimeKind kind, RegistryView view)
    {
        var inspected = new List<RuntimeManifestInspection>();
        foreach (var candidate in EnumerateCandidates(kind, view))
        {
            if (!_environment.FileExists(candidate.Path))
            {
                continue;
            }

            var inspection = OpenXrRuntimeTrustPolicy.Inspect(candidate.Path, candidate.Source, _environment);
            inspected.Add(inspection);
            if (inspection.Verdict != RuntimeTrustVerdict.Refused)
            {
                return new RuntimeResolution(inspection, inspected);
            }
        }

        return new RuntimeResolution(null, inspected);
    }

    /// <summary>
    /// Candidates in order of trust. A path that appears in several sources keeps its most trusted one. HKLM
    /// AvailableRuntimes counts as administrator-registered only when the Khronos keys are administrator-only; vendor
    /// default paths must be protected to be used; Steam's
    /// <c>InstallPath</c> key and HKCU <c>SteamPath</c> are user-configured unless the key's ACL proves otherwise
    /// (Steam grants BUILTIN\Users Full Control on its HKLM key on common installs).
    /// </summary>
    internal IReadOnlyList<RuntimeCandidate> EnumerateCandidates(OpenXrRuntimeKind kind, RegistryView view)
    {
        var candidates = new List<RuntimeCandidate>();
        void Add(string? path, RuntimeManifestSource source)
        {
            if (string.IsNullOrWhiteSpace(path)
                || candidates.Any(c => string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            candidates.Add(new RuntimeCandidate(path, source));
        }

        var keySecurity = _environment.AvailableRuntimesKeySecurity(view);
        var registeredSource = keySecurity.Count > 0 && keySecurity.All(OpenXrRuntimeTrustPolicy.IsKeyProtected)
            ? RuntimeManifestSource.AdministratorRegistered
            : RuntimeManifestSource.UserConfigured;

        // The current ActiveRuntime is deliberately not a candidate: an earlier tray build (before SEC-011) could have
        // been led to write a user-planted path there, and re-using it would approve that path again.

        foreach (var registered in _environment.ReadAvailableRuntimes(view))
        {
            if (Classify(registered) != kind
                || (view == RegistryView.Registry64 && IsLikely32BitRuntimeJson(registered))
                || (view == RegistryView.Registry32 && IsLikely64BitRuntimeJson(registered)))
            {
                continue;
            }

            Add(registered, registeredSource);
        }

        var programFiles = _environment.ProgramFiles;
        var programFilesX86 = _environment.ProgramFilesX86;
        if (kind == OpenXrRuntimeKind.Meta)
        {
            var file = view == RegistryView.Registry64 ? "oculus_openxr_64.json" : "oculus_openxr_32.json";
            Add(Path.Combine(programFiles, "Meta Horizon", "Support", "oculus-runtime", file), RuntimeManifestSource.VendorDefault);
            Add(Path.Combine(programFiles, "Oculus", "Support", "oculus-runtime", file), RuntimeManifestSource.VendorDefault);
        }
        else if (kind == OpenXrRuntimeKind.SteamVr && view == RegistryView.Registry64)
        {
            const string relative = @"steamapps\common\SteamVR\steamxr_win64.json";
            Add(Path.Combine(programFilesX86, "Steam", relative), RuntimeManifestSource.VendorDefault);
            var (installPath, steamKeySecurity) = _environment.ReadSteamInstallPath();
            if (!string.IsNullOrWhiteSpace(installPath))
            {
                Add(Path.Combine(installPath, relative),
                    OpenXrRuntimeTrustPolicy.IsKeyProtected(steamKeySecurity) ? RuntimeManifestSource.AdministratorRegistered : RuntimeManifestSource.UserConfigured);
            }

            var userPath = _environment.ReadSteamUserPath();
            if (!string.IsNullOrWhiteSpace(userPath))
            {
                Add(Path.Combine(userPath, relative), RuntimeManifestSource.UserConfigured);
            }
        }

        return candidates;
    }

    private static string RemedyFor(OpenXrRuntimeKind kind) => kind == OpenXrRuntimeKind.SteamVr
        ? "Let SteamVR register itself (SteamVR → Settings → OpenXR → Set SteamVR as OpenXR Runtime), then try again; the tray registers an unprotected runtime only when an administrator registered it."
        : "Repair or reinstall the Meta Quest Link PC software so its runtime is registered by its installer.";

    private (bool Succeeded, string Summary) WriteActiveRuntimes(string json64, string? json32)
    {
        try
        {
            _environment.WriteActiveRuntime(RegistryView.Registry64, json64);
            if (!string.IsNullOrWhiteSpace(json32))
            {
                _environment.WriteActiveRuntime(RegistryView.Registry32, json32);
                return (true, "Wrote 64-bit and 32-bit HKLM OpenXR ActiveRuntime values.");
            }

            _environment.ClearActiveRuntime(RegistryView.Registry32);
            return (true, "Wrote 64-bit HKLM OpenXR ActiveRuntime and cleared stale 32-bit ActiveRuntime because no matching 32-bit runtime JSON passed the checks.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (false, "Cannot change OpenXR without Administrator rights. The tray must already be elevated "
                   + "(automatic at logon) — Windows will not show a UAC prompt while the headset is on.");
        }
        catch (Exception ex)
        {
            return (false, $"Could not write OpenXR ActiveRuntime: {ex.Message}");
        }
    }

    private static string DescribeView(OpenXrRuntimeViewState view) => string.IsNullOrWhiteSpace(view.Path)
        ? $"{view.Name}: not set"
        : $"{view.Name}: {Label(view.Kind)} ({view.Path})";

    private static string ViewLabel(RegistryView view) => view == RegistryView.Registry32 ? "32-bit" : "64-bit";

    private static bool IsLikely32BitRuntimeJson(string path) =>
        path.Contains("openxr_32", StringComparison.OrdinalIgnoreCase)
        || path.Contains("win32", StringComparison.OrdinalIgnoreCase);

    private static bool IsLikely64BitRuntimeJson(string path) =>
        path.Contains("openxr_64", StringComparison.OrdinalIgnoreCase)
        || path.Contains("win64", StringComparison.OrdinalIgnoreCase);
}

internal readonly record struct OpenXrRuntimeViewState(
    string Name,
    OpenXrRuntimeKind? Kind,
    string? Path);
