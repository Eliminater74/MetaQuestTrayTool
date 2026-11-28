using System.Globalization;
using System.IO;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

public sealed record HeadsetScreenshotResult(
    string FilePath,
    string Model,
    string Transport,
    long Bytes)
{
    public string Summary => $"Saved {Model} screenshot ({Transport}, {FormatBytes(Bytes)}) to {FilePath}.";

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024 * 1024)
        {
            return (bytes / 1024d / 1024d).ToString("0.0 MB", CultureInfo.InvariantCulture);
        }

        if (bytes >= 1024)
        {
            return (bytes / 1024d).ToString("0.0 KB", CultureInfo.InvariantCulture);
        }

        return bytes.ToString(CultureInfo.InvariantCulture) + " bytes";
    }
}

public sealed record HeadsetRecordingDownloadResult(
    string FilePath,
    string RemotePath,
    long Bytes)
{
    public string Summary => $"Downloaded latest headset recording ({FormatBytes(Bytes)}) to {FilePath}. Source: {RemotePath}.";

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024 * 1024)
        {
            return (bytes / 1024d / 1024d).ToString("0.0 MB", CultureInfo.InvariantCulture);
        }

        if (bytes >= 1024)
        {
            return (bytes / 1024d).ToString("0.0 KB", CultureInfo.InvariantCulture);
        }

        return bytes.ToString(CultureInfo.InvariantCulture) + " bytes";
    }
}

internal sealed record HeadsetRecordingCandidate(
    long ModifiedUnixSeconds,
    long Bytes,
    string RemotePath);

/// <summary>
/// Who asked for a headset apply. Only an explicit request (the Headset page or the tray's
/// "Apply to headset now") may write a CPU/GPU override again after the thermal watch removed one.
/// Automatic paths (apply when the headset connects, game profiles) respect the reapply block.
/// </summary>
public enum HeadsetApplyOrigin
{
    Explicit,
    Automatic
}

public sealed class HeadsetSettingsService
{
    private static readonly string[] RecordingDirectories =
    [
        "/sdcard/Oculus/VideoShots",
        "/sdcard/Movies",
        "/sdcard/Movies/Oculus",
        "/sdcard/DCIM/Oculus"
    ];

    private readonly AdbService _adb;

    public HeadsetSettingsService(AdbService adb)
    {
        _adb = adb;
    }

    public IPerformanceOverrideSession? PerformanceSession { get; set; }

    public HeadsetIdentity ReadIdentity(HeadsetSettings settings)
    {
        ForgetInvalidTrust(settings);
        return _adb.ReadIdentity(settings.TrustedSerial);
    }

    public string TrustCurrentHeadset(HeadsetSettings settings)
    {
        var identity = ReadIdentity(settings);
        if (identity.IsIgnored)
        {
            throw new InvalidOperationException(identity.IgnoreReason
                ?? "That ADB device is not a VR headset. Phones, tablets, and emulators cannot be trusted.");
        }

        if (!identity.IsReady || !identity.IsVrHeadset || string.IsNullOrWhiteSpace(identity.Serial))
        {
            throw new InvalidOperationException(
                $"Connect a VR headset ({VrHeadsetClassifier.AllowedHeadsetList}) with USB debugging authorized first.");
        }

        settings.TrustedSerial = identity.Serial;
        settings.TrustedModel = identity.Model;
        settings.RequireTrustedHeadset = true;
        return $"Trusted VR headset {identity.Model ?? "headset"} ({identity.Serial}). Commands will not run on phones, tablets, emulators, or any other device.";
    }

    internal static IReadOnlyDictionary<string, string> FoveationOverrides(HeadsetSettings settings)
    {
        var mode = settings.EffectiveFoveationMode;
        if (!Enum.IsDefined(mode)) throw new InvalidOperationException("Unknown foveation mode.");
        if (mode == HeadsetFoveationMode.AppDefault) return new Dictionary<string, string>();
        if (mode == HeadsetFoveationMode.Dynamic)
            return new Dictionary<string, string> { ["debug.oculus.foveation.dynamic"] = "1" };
        var level = settings.Ffr == HeadsetFfrLevel.DeviceDefault ? 0 : (int)settings.Ffr - 1;
        if (level is < 0 or > 4) throw new InvalidOperationException("Unknown fixed foveation level.");
        return new Dictionary<string, string>
        {
            ["debug.oculus.foveation.dynamic"] = "0",
            ["debug.oculus.foveation.level"] = level.ToString(CultureInfo.InvariantCulture)
        };
    }

    internal static IReadOnlyDictionary<string, string> PerformanceOverrides(HeadsetSettings settings)
    {
        var result = new Dictionary<string, string>();
        foreach (var (name, level) in new[] { ("cpuLevel", settings.EffectiveCpuLevel), ("gpuLevel", settings.EffectiveGpuLevel) })
        {
            if (!Enum.IsDefined(level)) throw new InvalidOperationException("CPU/GPU levels must be App Default or 0-4.");
            if (level != HeadsetPerformanceLevel.AppDefault)
                result["debug.oculus." + name] = ((int)level).ToString(CultureInfo.InvariantCulture);
        }
        return result;
    }

    internal static IReadOnlyDictionary<string, string> PerformanceOverridesForApply(
        HeadsetSettings settings,
        ExperimentalGpuDecision decision)
    {
        var result = new Dictionary<string, string>(PerformanceOverrides(settings));
        if (decision.ApplyLevel7)
        {
            result[ExperimentalGpuPolicy.PropertyName] = ExperimentalGpuPolicy.MaximumLevel.ToString(CultureInfo.InvariantCulture);
        }

        return result;
    }

    internal static IReadOnlyDictionary<string, string> ExperimentalOverrides(HeadsetSettings settings, string? model)
    {
        var result = new Dictionary<string, string>();
        AddExperimentalBool(
            result,
            settings.LocalDimming,
            "debug.oculus.localDimming",
            "Local dimming is only exposed for Quest Pro.",
            HeadsetCapabilities.SupportsLocalDimming(model));
        AddExperimentalBool(
            result,
            settings.SubsampledFoveation,
            "debug.oculus.foveation.subsampled",
            null,
            supported: true);
        return result;
    }

    internal static IReadOnlyDictionary<string, string> DocumentedDefaultOverrides(string? model)
    {
        var result = new Dictionary<string, string>
        {
            ["debug.oculus.capture.width"] = "1024",
            ["debug.oculus.capture.height"] = "1024",
            ["debug.oculus.capture.bitrate"] = "5000000",
            ["debug.oculus.fullRateCapture"] = "0",
            ["debug.oculus.enableVideoCapture"] = "0"
        };

        if (TryDefaultTextureSize(model, out var width, out var height))
        {
            result["debug.oculus.textureWidth"] = width.ToString(CultureInfo.InvariantCulture);
            result["debug.oculus.textureHeight"] = height.ToString(CultureInfo.InvariantCulture);
            result["debug.oculus.refreshRate"] = "72";
        }

        return result;
    }

    public string SetRecording(HeadsetSettings settings, bool enabled)
    {
        var quest = RequireReadyHeadset(settings);
        _adb.SetProp(quest.Serial, "debug.oculus.enableVideoCapture", enabled ? "1" : "0");
        var value = _adb.GetProp(quest.Serial, "debug.oculus.enableVideoCapture");
        if (value != (enabled ? "1" : "0"))
            throw new InvalidOperationException("Recording request could not be verified. Check capture status inside the headset.");
        return enabled
            ? "Start recording requested and property verified. Confirm capture inside the headset; recordings stay on the headset."
            : "Stop recording requested and property verified. Check the headset for the saved recording.";
    }

    public string StopAndDownloadLatestRecording(HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        IReadOnlyList<HeadsetRecordingCandidate> ReadRecordings() =>
            ParseRecordingListing(_adb.Shell(quest.Serial, BuildRecordingListingCommand()));
        var beforeStop = ReadRecordings();
        var stop = SetRecording(settings, enabled: false);
        var recording = WaitForFinalizedRecording(beforeStop, ReadRecordings, Thread.Sleep);
        var download = DownloadRecording(quest.Serial, quest.Model, recording);
        return stop + Environment.NewLine + download.Summary;
    }

    internal static HeadsetRecordingCandidate WaitForFinalizedRecording(
        IReadOnlyList<HeadsetRecordingCandidate> beforeStop,
        Func<IReadOnlyList<HeadsetRecordingCandidate>> read,
        Action<TimeSpan> delay)
    {
        HeadsetRecordingCandidate? previous = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            delay(TimeSpan.FromSeconds(1));
            var newest = read().OrderByDescending(item => item.ModifiedUnixSeconds)
                .ThenByDescending(item => item.Bytes).FirstOrDefault();
            if (newest is { Bytes: > 1024, ModifiedUnixSeconds: > 0 }
                && !beforeStop.Contains(newest) && newest == previous)
                return newest;
            previous = newest;
        }

        throw new TimeoutException("The just-stopped recording has not appeared or stabilized yet. Wait for capture to finish in the headset, then use Download latest recording.");
    }

    public HeadsetRecordingDownloadResult DownloadLatestRecording(HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        var listing = _adb.Shell(quest.Serial, BuildRecordingListingCommand());
        var recording = ParseRecordingListing(listing)
            .OrderByDescending(item => item.ModifiedUnixSeconds)
            .ThenByDescending(item => item.Bytes)
            .FirstOrDefault()
            ?? throw new InvalidOperationException(
                "No headset recordings were found. Stop recording in the headset first, then retry. Checked: "
                + string.Join(", ", RecordingDirectories) + ".");

        return DownloadRecording(quest.Serial, quest.Model, recording);
    }

    private HeadsetRecordingDownloadResult DownloadRecording(string serial, string? model, HeadsetRecordingCandidate recording)
    {
        var outputPath = CreateRecordingPath(DateTimeOffset.Now, model, recording.RemotePath);
        _adb.PullFile(serial, recording.RemotePath, outputPath);
        var file = new FileInfo(outputPath);
        if (!file.Exists || file.Length <= 1024)
        {
            TryDelete(outputPath);
            throw new InvalidOperationException("Downloaded recording was missing or too small to be a valid video.");
        }

        return new HeadsetRecordingDownloadResult(outputPath, recording.RemotePath, file.Length);
    }

    private readonly object _hardwareGate = new();
    private HeadsetHardwareSample? _lastHardware;
    private string? _lastHardwareSerial;

    /// <summary>
    /// TEL-004: one bounded, read-only adb command (see <see cref="HeadsetHardwareTelemetry.Command"/>). The previous
    /// sample of the same headset and firmware is kept only to turn /proc/stat counters into utilization.
    /// </summary>
    public HeadsetHardwareSample ReadHardwareSample(HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        var output = _adb.Shell(quest.Serial, HeadsetHardwareTelemetry.Command);
        lock (_hardwareGate)
        {
            var previous = string.Equals(_lastHardwareSerial, quest.Serial, StringComparison.Ordinal) ? _lastHardware : null;
            var sample = HeadsetHardwareTelemetry.Parse(output, DateTimeOffset.UtcNow, previous);
            if (previous is not null && !string.Equals(previous.Fingerprint, sample.Fingerprint, StringComparison.Ordinal))
            {
                // Firmware changed between samples: counters are not comparable.
                sample = HeadsetHardwareTelemetry.Parse(output, sample.SampledUtc, previous: null);
            }

            _lastHardware = sample;
            _lastHardwareSerial = quest.Serial;
            return sample;
        }
    }

    /// <summary>NET-001 headset side: one bounded, read-only command; no scan is started.</summary>
    public Diagnostics.HeadsetWifiInfo ReadHeadsetWifi(HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        return Diagnostics.NetworkDiagnostics.ParseHeadsetWifi(_adb.Shell(quest.Serial, Diagnostics.NetworkDiagnostics.HeadsetWifiCommand));
    }

    public string CapturePerformanceSample(HeadsetSettings settings, TimeSpan duration) =>
        CapturePerformanceSampleModel(settings, duration).ToDisplayText();

    public HeadsetPerformanceSample CapturePerformanceSampleModel(HeadsetSettings settings, TimeSpan duration)
    {
        var quest = RequireReadyHeadset(settings);
        var output = _adb.LogcatForDuration(quest.Serial, duration);
        return HeadsetPerformanceSample.Parse(output, duration);
    }

    public string Apply(
        HeadsetSettings settings,
        IReadOnlyList<string>? extraAdb = null,
        HeadsetApplyOrigin origin = HeadsetApplyOrigin.Explicit)
    {
        var quest = RequireReadyHeadset(settings);
        if (!HeadsetCapabilities.RefreshRates(quest.Model).Contains(settings.RefreshRate))
            throw new InvalidOperationException("The saved refresh rate is not supported by this headset model. Choose a supported rate or Device default.");
        var gpuDecision = ResolveExperimentalGpu(settings, quest, origin);
        var refreshDecision = ExperimentalRefreshPolicy.Evaluate(
            settings.ExperimentalRefreshEnabled,
            quest.Model,
            settings.ExperimentalRefreshHz,
            settings.RefreshRate != HeadsetRefreshRate.DeviceDefault);
        if (refreshDecision.Refusal is not null)
        {
            throw new InvalidOperationException(refreshDecision.Refusal);
        }

        var pins = new Dictionary<string, string>(PerformanceOverridesForApply(settings, gpuDecision));
        var warnings = new List<string>();
        if (pins.Count > 0 && !HeadsetFamilyClassifier.IsMetaQuest(HeadsetFamilyClassifier.Classify(quest.Model)))
        {
            // CAP-003: CPU/GPU pins are Meta Quest debug properties. Another VR headset accepted for generic ADB
            // tools (or a model string this app does not recognize) gets no pin and no thermal watch.
            pins.Clear();
            warnings.Add($"CPU/GPU levels were not written: '{quest.Model ?? "unknown model"}' is not a recognized Meta Quest.");
        }

        var foveation = FoveationOverrides(settings);
        var experimental = ExperimentalOverrides(settings, quest.Model);

        var applied = new List<string>();

        // Every CPU/GPU pin, standard or experimental, goes through one snapshot and one thermal watch.
        // When no pin is requested and none is owned, nothing below talks to the headset.
        var coordinator = CreateCoordinator();
        var ownsPins = coordinator.OwnedPins(quest.Serial).Count > 0;
        if (pins.Count > 0 || ownsPins || origin == HeadsetApplyOrigin.Explicit)
        {
            var needsIdentity = pins.Count > 0 || ownsPins;
            var pinResult = coordinator.Apply(new PerformancePinRequest
            {
                Serial = quest.Serial,
                Model = quest.Model,
                Fingerprint = needsIdentity ? TryFingerprint(quest.Serial) : null,
                BootId = needsIdentity ? TryBootId(quest.Serial) : null,
                Pins = pins,
                Origin = origin,
                ReplaceOwnedSet = true
            });
            applied.AddRange(pinResult.Lines);
            if (!string.IsNullOrWhiteSpace(pinResult.Warning))
            {
                warnings.Add(pinResult.Warning);
            }
        }

        if (TryTextureSize(settings.TextureSize, out var width, out var height))
        {
            applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.textureWidth", width.ToString()));
            applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.textureHeight", height.ToString()));
        }

        if (refreshDecision.Apply && refreshDecision.Hz is int experimentalHz)
        {
            var transactions = new AdbPropertyTransactionService(new AdbHeadsetPropertyStore(_adb), AppPaths.PropertyRecoveryFile);
            string? fingerprint = null;
            try
            {
                fingerprint = _adb.GetProp(quest.Serial, "ro.build.fingerprint");
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
            {
                fingerprint = null;
            }

            if (string.IsNullOrWhiteSpace(fingerprint))
            {
                throw new InvalidOperationException("Firmware fingerprint was not read. The experimental refresh rate was not written.");
            }

            var transaction = transactions.Apply(quest.Serial, quest.Model, fingerprint, new Dictionary<string, string>
            {
                [ExperimentalRefreshPolicy.RefreshProperty] = experimentalHz.ToString(CultureInfo.InvariantCulture)
            }, bootId: TryBootId(quest.Serial));
            if (transaction.Status != PropertyTransactionStatus.Verified)
            {
                throw new InvalidOperationException(transaction.ToDisplayText());
            }

            string? displayDump = null;
            try
            {
                displayDump = _adb.Shell(quest.Serial, "dumpsys display");
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
            {
                displayDump = null;
            }

            var verification = ExperimentalRefreshPolicy.Interpret(
                experimentalHz,
                experimentalHz.ToString(CultureInfo.InvariantCulture),
                displayDump);
            if (verification.Panel == PanelEvidence.Differs)
            {
                // Restore only the refresh property. A GPU level 7 override in the same snapshot is owned by the thermal watch.
                var restored = transactions.Restore(quest.Serial, fingerprint, [ExperimentalRefreshPolicy.RefreshProperty], bootId: TryBootId(quest.Serial));
                throw new InvalidOperationException(verification.Summary + Environment.NewLine + restored.ToDisplayText());
            }

            applied.Add(verification.Summary.Replace(Environment.NewLine, " ", StringComparison.Ordinal));
        }
        else
        {
            // No experimental rate is requested now. Release one this app wrote earlier before any
            // standard rate is written, so the snapshot does not go stale and turn into a conflict.
            var released = ReleaseOwnedExperimentalRefresh(quest.Serial);
            if (released is not null)
            {
                applied.Add(released);
            }

            var refresh = settings.RefreshRate switch
            {
                HeadsetRefreshRate.Hz60 => 60,
                HeadsetRefreshRate.Hz72 => 72,
                HeadsetRefreshRate.Hz80 => 80,
                HeadsetRefreshRate.Hz90 => 90,
                HeadsetRefreshRate.Hz120 => 120,
                _ => (int?)null
            };
            if (refresh is not null)
            {
                applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.refreshRate", refresh.Value.ToString()));
            }
        }

        foreach (var (name, value) in foveation)
            applied.Add(_adb.SetProp(quest.Serial, name, value));

        foreach (var (name, value) in experimental)
            applied.Add(_adb.SetProp(quest.Serial, name, value));

        switch (settings.ChromaticAberration)
        {
            case HeadsetChromaMode.On:
                applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.forceChroma", "1"));
                break;
            case HeadsetChromaMode.Off:
                applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.forceChroma", "0"));
                break;
        }

        if (TryCaptureSize(settings.CaptureSize, out var capW, out var capH))
        {
            applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.capture.width", capW.ToString()));
            applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.capture.height", capH.ToString()));
        }

        var fps = settings.CaptureFps switch
        {
            HeadsetCaptureFps.Fps24 => 24,
            HeadsetCaptureFps.Fps30 => 30,
            HeadsetCaptureFps.Fps60 => 60,
            _ => (int?)null
        };
        if (fps is not null)
        {
            applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.capture.fps", fps.Value.ToString()));
        }

        var bitrate = settings.CaptureBitrate switch
        {
            HeadsetCaptureBitrate.Mbps5 => 5_000_000,
            HeadsetCaptureBitrate.Mbps10 => 10_000_000,
            HeadsetCaptureBitrate.Mbps15 => 15_000_000,
            HeadsetCaptureBitrate.Mbps20 => 20_000_000,
            HeadsetCaptureBitrate.Mbps30 => 30_000_000,
            HeadsetCaptureBitrate.Mbps40 => 40_000_000,
            _ => (int?)null
        };
        if (bitrate is not null)
        {
            applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.capture.bitrate", bitrate.Value.ToString()));
        }

        applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.fullRateCapture", settings.FullRateCapture ? "1" : "0"));
        if (settings.StereoCapture)
        {
            applied.Add(_adb.SetProp(quest.Serial, "debug.oculus.capture.eye", "1"));
        }

        // Imported headset ADB lines wait for the user's approval (SEC-008). Lines passed in explicitly are the caller's own.
        var extras = extraAdb ?? (settings.CustomAdbCommandsRequireReview ? [] : settings.CustomAdbCommands);
        if (extraAdb is null && settings.CustomAdbCommandsRequireReview && settings.CustomAdbCommands.Count > 0)
        {
            warnings.Add($"{settings.CustomAdbCommands.Count} imported custom ADB line(s) were not sent. Review them on the Advanced page (Review imported commands) or edit them on the Headset page.");
        }

        foreach (var line in extras)
        {
            if (line is null)
            {
                continue;
            }

            var shell = line.Trim();
            if (shell.Length == 0 || shell.StartsWith('#'))
            {
                continue;
            }

            if (shell.StartsWith("adb ", StringComparison.OrdinalIgnoreCase))
            {
                var idx = shell.IndexOf("shell ", StringComparison.OrdinalIgnoreCase);
                shell = idx >= 0 ? shell[(idx + 6)..].Trim() : shell[4..].Trim();
            }

            if (shell.Length > 0)
            {
                _adb.Shell(quest.Serial, shell);
                applied.Add(shell);
            }
        }

        var label = quest.Model ?? quest.Serial;
        var summary = applied.Count == 0
            ? $"Headset {label} connected — all headset overrides are Device/App default (nothing to push)."
            : $"Applied {applied.Count} headset ADB command(s) on {label}.";
        foreach (var warning in warnings)
        {
            summary += Environment.NewLine + warning;
        }

        if (!string.IsNullOrWhiteSpace(gpuDecision.Warning))
        {
            summary += Environment.NewLine + gpuDecision.Warning;
        }

        if (!string.IsNullOrWhiteSpace(refreshDecision.Warning))
        {
            summary += Environment.NewLine + refreshDecision.Warning;
        }

        return summary;
    }

    /// <summary>
    /// Headset debug properties this tray wrote and still tracks in its recovery journal (read-only; no ADB call).
    /// </summary>
    public (IReadOnlyDictionary<string, string> Applied, bool Corrupt) ReadOwnedProperties()
    {
        if (!File.Exists(AppPaths.PropertyRecoveryFile))
        {
            return (new Dictionary<string, string>(), false);
        }

        var transactions = new AdbPropertyTransactionService(new AdbHeadsetPropertyStore(_adb), AppPaths.PropertyRecoveryFile);
        if (transactions.IsRecoveryCorrupt())
        {
            return (new Dictionary<string, string>(), true);
        }

        var serial = transactions.StoredSerial();
        return string.IsNullOrWhiteSpace(serial)
            ? (new Dictionary<string, string>(), false)
            : (transactions.TrackedAppliedValues(serial), false);
    }

    private string? ReleaseOwnedExperimentalRefresh(string serial)
    {
        if (!File.Exists(AppPaths.PropertyRecoveryFile))
        {
            return null;
        }

        var transactions = new AdbPropertyTransactionService(new AdbHeadsetPropertyStore(_adb), AppPaths.PropertyRecoveryFile);
        if (!transactions.TracksProperty(serial, ExperimentalRefreshPolicy.RefreshProperty))
        {
            return null;
        }

        string? fingerprint;
        try
        {
            fingerprint = _adb.GetProp(serial, "ro.build.fingerprint");
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
        {
            fingerprint = null;
        }

        var restored = transactions.Restore(serial, fingerprint, [ExperimentalRefreshPolicy.RefreshProperty], TryBootId(serial));
        return "Experimental refresh is not requested; restoring the rate this app wrote earlier. " + restored.Summary;
    }

    /// <summary>
    /// The reapply block applies to every automatic path. Before this check only game profiles consulted it,
    /// so "Apply when headset connects" wrote GPU level 7 again after the thermal watch had removed it, and
    /// the apply-time gate checks only battery temperature, not the Android thermal status that tripped.
    /// </summary>
    internal static bool MayWriteThermalOverride(HeadsetApplyOrigin origin, IPerformanceOverrideSession? session) =>
        origin == HeadsetApplyOrigin.Explicit || session?.AutomaticReapplyBlocked != true;

    internal const string AutomaticReapplyBlockedWarning =
        "GPU level 7 was not reapplied automatically: its thermal watch ended or thermal protection removed it. Apply it from the Headset page if you still want it.";

    private ExperimentalGpuDecision ResolveExperimentalGpu(HeadsetSettings settings, AdbDevice quest, HeadsetApplyOrigin origin)
    {
        if (!settings.ExperimentalGpuMaximumEnabled)
        {
            return ExperimentalGpuPolicy.Evaluate(false, quest.Model, null);
        }

        if (!MayWriteThermalOverride(origin, PerformanceSession))
        {
            return new ExperimentalGpuDecision { Warning = AutomaticReapplyBlockedWarning };
        }

        double? temperature = null;
        try
        {
            temperature = HeadsetCapabilityDiscovery.ParseTemperature(_adb.Shell(quest.Serial, "dumpsys battery"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
        {
            temperature = null;
        }

        var decision = ExperimentalGpuPolicy.Evaluate(true, quest.Model, temperature);
        if (decision.Refusal is not null)
        {
            throw new InvalidOperationException(decision.Refusal);
        }

        return decision;
    }

    internal static IHeadsetPropertyStore CreatePropertyStore(AdbService adb) => new AdbHeadsetPropertyStore(adb);

    /// <summary>One coordinator per call; state lives in the recovery file and the guard, not here.</summary>
    public PerformanceOverrideCoordinator CreateCoordinator() =>
        new(new AdbHeadsetPropertyStore(_adb), AppPaths.PropertyRecoveryFile, PerformanceSession, ReadThermal);

    /// <summary>Marker printed between the two dumps of <see cref="ThermalSampleCommand"/>.</summary>
    internal const string ThermalSampleMarker = "__MQTT_THERMALSERVICE__";

    /// <summary>
    /// One adb process per sample instead of two. The command always exits 0 so a missing thermal service does
    /// not hide the battery reading; a missing battery reading is still treated as unsafe by the policy.
    /// </summary>
    internal const string ThermalSampleCommand =
        "dumpsys battery; echo " + ThermalSampleMarker + "; dumpsys thermalservice 2>/dev/null; true";

    /// <summary>Battery temperature and Android thermal status for the thermal watch and the pre-apply check.</summary>
    public ThermalReading ReadThermal(string serial)
    {
        try
        {
            return ParseThermalSample(_adb.Shell(serial, ThermalSampleCommand), DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
        {
            return ThermalReading.Unreachable(DateTimeOffset.UtcNow, ex.GetType().Name);
        }
    }

    internal static ThermalReading ParseThermalSample(string? output, DateTimeOffset sampledUtc)
    {
        var text = output ?? string.Empty;
        var split = text.IndexOf(ThermalSampleMarker, StringComparison.Ordinal);
        var battery = split < 0 ? text : text[..split];
        var thermal = split < 0 ? null : text[(split + ThermalSampleMarker.Length)..].Trim();
        var celsius = HeadsetCapabilityDiscovery.ParseTemperature(battery);
        return new ThermalReading
        {
            HeadsetReachable = true,
            // Outside -20..90 C the battery service is not reporting a real temperature; treat it as missing.
            BatteryCelsius = celsius is double c && c is >= -20 and <= 90 ? c : null,
            ThermalStatusText = string.IsNullOrWhiteSpace(thermal) ? null : thermal,
            SampledUtc = sampledUtc
        };
    }

    private string? TryFingerprint(string serial)
    {
        try
        {
            var value = _adb.GetProp(serial, "ro.build.fingerprint");
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
        {
            return null;
        }
    }

    private static string? TryBootId(string serial, AdbService adb)
    {
        try
        {
            var text = adb.Shell(serial, "cat /proc/sys/kernel/random/boot_id");
            var line = text.Trim().Split('\r', '\n')[0].Trim();
            if (line.Length is < 1 or > 64 || line.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch == '-')))
            {
                return null;
            }

            return line;
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
        {
            return null;
        }
    }

    private string? TryBootId(string serial) => TryBootId(serial, _adb);

    public string? ReadBootId(string serial) => TryBootId(serial);

    private sealed class AdbHeadsetPropertyStore : IHeadsetPropertyStore
    {
        private readonly AdbService _adb;
        public AdbHeadsetPropertyStore(AdbService adb) => _adb = adb;
        public string? Read(string serial, string name) => _adb.GetProp(serial, name);
        public void Write(string serial, string name, string value) => _adb.SetProp(serial, name, value);
        public void Clear(string serial, string name) => _adb.ClearProp(serial, name);
    }

    /// <summary>
    /// GPU-008: first restores everything this app's snapshot tracks for this headset (so no stale snapshot entry
    /// is left behind and the thermal watch records the restore), then clears the CPU/GPU pins with Meta's
    /// documented empty value, then writes the remaining documented defaults.
    /// </summary>
    public string ResetDocumentedOverrides(HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        var lines = new List<string>();
        var transactions = new AdbPropertyTransactionService(new AdbHeadsetPropertyStore(_adb), AppPaths.PropertyRecoveryFile);
        if (string.Equals(transactions.StoredSerial(), quest.Serial, StringComparison.Ordinal))
        {
            PerformanceSession?.StopWithoutRestore("Reset live ADB overrides is restoring the properties this app tracks.");
            var restored = transactions.Restore(quest.Serial, TryFingerprint(quest.Serial), onlyNames: null, TryBootId(quest.Serial));
            PerformanceSession?.NoteRestoreResult(quest.Serial, restored);
            lines.Add(restored.Summary);
        }

        var pinsCleared = 0;
        foreach (var pin in PerformancePins.Properties)
        {
            string? current;
            try
            {
                current = _adb.GetProp(quest.Serial, pin);
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
            {
                lines.Add(pin + ": not read (" + ex.GetType().Name + "); not cleared.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(current))
            {
                continue;
            }

            _adb.ClearProp(quest.Serial, pin);
            var after = _adb.GetProp(quest.Serial, pin);
            lines.Add(string.IsNullOrWhiteSpace(after)
                ? pin + ": cleared (was " + current + "); readback is empty."
                : pin + ": clear did not read back empty ('" + after + "'). Reboot the headset to clear it.");
            pinsCleared++;
        }

        var defaults = DocumentedDefaultOverrides(quest.Model);
        foreach (var (name, value) in defaults)
            _adb.SetProp(quest.Serial, name, value);

        var label = quest.Model ?? quest.Serial;
        lines.Insert(0, $"Reset {defaults.Count} documented ADB override(s) on {label} and cleared {pinsCleared} CPU/GPU pin(s). Recording was stopped. "
            + "The empty-value clear for CPU/GPU levels is Meta-documented but not yet confirmed on a headset by this project; if a level does not read back empty, reboot the headset. "
            + "Reboot to clear foveation, chromatic aberration, local dimming, subsampled foveation, and custom properties with no proven safe default.");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// User-confirmed escape hatch for a snapshot left by a different headset (sold, replaced, or a second unit
    /// that is not connected). Without it every CPU/GPU pin on this headset would be refused indefinitely.
    /// </summary>
    public string SetAsideForeignSnapshot(HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        var transactions = new AdbPropertyTransactionService(new AdbHeadsetPropertyStore(_adb), AppPaths.PropertyRecoveryFile);
        var stored = transactions.StoredSerial();
        if (stored is null && !transactions.IsRecoveryCorrupt())
        {
            return "No stored CPU/GPU snapshot was found. Nothing was changed.";
        }

        var result = transactions.SetAsideForeignSnapshot(quest.Serial);
        if (result.Status == PropertyTransactionStatus.Restored)
        {
            PerformanceSession?.ForgetForeignOwnership(quest.Serial, "The user set aside the snapshot of a different headset. Its pending restoration was dropped.");
        }

        return result.ToDisplayText();
    }

    public string SetProximitySensor(bool enabled, HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        var action = enabled
            ? "com.oculus.vrpowermanager.prox_open"
            : "com.oculus.vrpowermanager.prox_close";
        _adb.Shell(quest.Serial, $"am broadcast -a {action}");
        return enabled
            ? "Proximity sensor enabled (headset can sleep when removed)."
            : "Proximity sensor disabled (headset stays awake).";
    }

    public string SetGuardianPaused(bool paused, HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        _adb.SetProp(quest.Serial, "debug.oculus.guardian_pause", paused ? "1" : "0");
        return paused ? "Guardian paused." : "Guardian enabled.";
    }

    public string SendText(string text, HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        return _adb.SendText(quest.Serial, text);
    }

    public HeadsetScreenshotResult CaptureScreenshot(HeadsetSettings settings)
    {
        var quest = RequireReadyHeadset(settings);
        var model = quest.Model ?? _adb.GetProp(quest.Serial, "ro.product.model") ?? "Quest";
        var outputPath = CreateScreenshotPath(DateTimeOffset.Now, model);
        _adb.CapturePngScreenshot(quest.Serial, outputPath);
        var transport = AdbService.LooksLikeWirelessSerial(quest.Serial) ? "wireless" : "USB";
        return new HeadsetScreenshotResult(
            outputPath,
            model,
            transport,
            new FileInfo(outputPath).Length);
    }

    private void ForgetInvalidTrust(HeadsetSettings settings)
    {
        var model = settings.TrustedModel ?? string.Empty;
        if (VrHeadsetClassifier.LooksLikeNonHeadsetSerial(settings.TrustedSerial)
            || model.Contains("sdk_google", StringComparison.OrdinalIgnoreCase)
            || model.Contains("emulator", StringComparison.OrdinalIgnoreCase))
        {
            settings.TrustedSerial = null;
            settings.TrustedModel = null;
        }
    }

    private AdbDevice RequireReadyHeadset(HeadsetSettings settings)
    {
        ForgetInvalidTrust(settings);
        var identity = ReadIdentity(settings);
        if (!identity.IsVrHeadset || !identity.IsReady || string.IsNullOrWhiteSpace(identity.AdbSerial))
            throw new InvalidOperationException("Connect a recognized VR headset and authorize USB debugging first.");
        if (settings.RequireTrustedHeadset)
        {
            if (string.IsNullOrWhiteSpace(settings.TrustedSerial))
            {
                // Trust exactly the identity selected above, never a second enumeration.
                settings.TrustedSerial = identity.Serial;
                settings.TrustedModel = identity.Model;
            }
            else if (!identity.IsTrusted)
                throw new InvalidOperationException("Blocked untrusted headset. Connect the trusted headset or explicitly trust this device.");
        }
        var quest = new AdbDevice { Serial = identity.AdbSerial, State = "device", Model = identity.Model };
        return quest;
    }

    private static string CreateScreenshotPath(DateTimeOffset capturedAt, string? model)
    {
        Directory.CreateDirectory(AppPaths.ScreenshotsDirectory);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var fileName = BuildScreenshotFileName(
                capturedAt,
                model,
                attempt == 0 ? null : attempt + 1);
            var path = Path.Combine(AppPaths.ScreenshotsDirectory, fileName);
            if (!File.Exists(path))
            {
                return path;
            }
        }

        return Path.Combine(
            AppPaths.ScreenshotsDirectory,
            BuildScreenshotFileName(capturedAt, model, duplicateIndex: null)
                .Replace(".png", "-" + Guid.NewGuid().ToString("N")[..8] + ".png", StringComparison.Ordinal));
    }

    internal static string BuildScreenshotFileName(
        DateTimeOffset capturedAt,
        string? model,
        int? duplicateIndex = null)
    {
        var timestamp = capturedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var suffix = duplicateIndex is null ? string.Empty : "-" + duplicateIndex.Value.ToString(CultureInfo.InvariantCulture);
        return $"QuestScreenshot-{timestamp}-{SanitizeFileToken(model)}{suffix}.png";
    }

    private static string CreateRecordingPath(DateTimeOffset capturedAt, string? model, string remotePath)
    {
        Directory.CreateDirectory(AppPaths.CapturesDirectory);
        var extension = Path.GetExtension(remotePath.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = ".mp4";
        }

        var sourceName = Path.GetFileNameWithoutExtension(remotePath.Replace('\\', '/'));
        var sourceToken = SanitizeFileToken(sourceName);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var fileName = BuildRecordingFileName(capturedAt, model, sourceToken, extension, attempt == 0 ? null : attempt + 1);
            var path = Path.Combine(AppPaths.CapturesDirectory, fileName);
            if (!File.Exists(path))
            {
                return path;
            }
        }

        return Path.Combine(
            AppPaths.CapturesDirectory,
            BuildRecordingFileName(capturedAt, model, sourceToken, extension, duplicateIndex: null)
                .Replace(extension, "-" + Guid.NewGuid().ToString("N")[..8] + extension, StringComparison.OrdinalIgnoreCase));
    }

    internal static string BuildRecordingFileName(
        DateTimeOffset capturedAt,
        string? model,
        string? sourceName,
        string extension,
        int? duplicateIndex = null)
    {
        var timestamp = capturedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var suffix = duplicateIndex is null ? string.Empty : "-" + duplicateIndex.Value.ToString(CultureInfo.InvariantCulture);
        var source = SanitizeFileToken(sourceName);
        extension = string.IsNullOrWhiteSpace(extension) ? ".mp4" : extension.Trim();
        if (!extension.StartsWith(".", StringComparison.Ordinal))
        {
            extension = "." + extension;
        }

        return $"QuestRecording-{timestamp}-{SanitizeFileToken(model)}-{source}{suffix}{extension}";
    }

    internal static IReadOnlyList<HeadsetRecordingCandidate> ParseRecordingListing(string listing)
    {
        var result = new List<HeadsetRecordingCandidate>();
        foreach (var raw in (listing ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split('\t', 3);
            if (parts.Length != 3)
            {
                continue;
            }

            if (!long.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var modified))
            {
                modified = 0;
            }

            if (!long.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes))
            {
                bytes = 0;
            }

            var remotePath = parts[2].Trim();
            if (remotePath.Length == 0
                || !(remotePath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
                     || remotePath.EndsWith(".mov", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            result.Add(new HeadsetRecordingCandidate(modified, bytes, remotePath));
        }

        return result;
    }

    private static string BuildRecordingListingCommand()
    {
        var dirs = string.Join(" ", RecordingDirectories.Select(QuoteShellSingle));
        return "for d in " + dirs + "; do "
               + "if [ -d \"$d\" ]; then "
               + "for f in \"$d\"/*.mp4 \"$d\"/*.MP4 \"$d\"/*.mov \"$d\"/*.MOV; do "
               + "[ -f \"$f\" ] || continue; "
               + "m=$(stat -c %Y \"$f\" 2>/dev/null || echo 0); "
               + "s=$(stat -c %s \"$f\" 2>/dev/null || echo 0); "
               + "printf '%s\\t%s\\t%s\\n' \"$m\" \"$s\" \"$f\"; "
               + "done; "
               + "fi; "
               + "done";
    }

    private static string SanitizeFileToken(string? value)
    {
        var token = string.IsNullOrWhiteSpace(value) ? "Quest" : value.Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var chars = token
            .Select(ch => invalid.Contains(ch) || char.IsWhiteSpace(ch) ? '-' : ch)
            .ToArray();
        var clean = new string(chars);
        while (clean.Contains("--", StringComparison.Ordinal))
        {
            clean = clean.Replace("--", "-", StringComparison.Ordinal);
        }

        clean = clean.Trim('-');
        if (clean.Length == 0)
        {
            return "Quest";
        }

        return clean.Length <= 40 ? clean : clean[..40].Trim('-');
    }

    private static string QuoteShellSingle(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best-effort cleanup
        }
    }

    private static bool TryTextureSize(HeadsetTexturePreset preset, out int width, out int height)
    {
        (width, height) = preset switch
        {
            HeadsetTexturePreset.Quest1 => (1216, 1344),
            HeadsetTexturePreset.Quest2 => (1440, 1584),
            HeadsetTexturePreset.Quest3 => (1680, 1760),
            HeadsetTexturePreset.Square512 => (512, 512),
            HeadsetTexturePreset.Square768 => (768, 768),
            HeadsetTexturePreset.Square1024 => (1024, 1024),
            HeadsetTexturePreset.Square1280 => (1280, 1280),
            HeadsetTexturePreset.Square1536 => (1536, 1536),
            HeadsetTexturePreset.Square2048 => (2048, 2048),
            HeadsetTexturePreset.Square2560 => (2560, 2560),
            HeadsetTexturePreset.Square3072 => (3072, 3072),
            _ => (0, 0)
        };
        return width > 0;
    }

    private static bool TryDefaultTextureSize(string? model, out int width, out int height)
    {
        var name = (model ?? "").Replace('_', ' ').Trim();
        (width, height) = name switch
        {
            var m when m.Contains("Quest Pro", StringComparison.OrdinalIgnoreCase) => (1440, 1584),
            var m when m.Contains("Quest 3", StringComparison.OrdinalIgnoreCase) => (1680, 1760),
            var m when m.Contains("Quest 2", StringComparison.OrdinalIgnoreCase) => (1440, 1584),
            var m when m.Equals("Quest", StringComparison.OrdinalIgnoreCase)
                || m.Equals("Oculus Quest", StringComparison.OrdinalIgnoreCase)
                || m.Equals("Meta Quest", StringComparison.OrdinalIgnoreCase)
                || m.Contains("Quest 1", StringComparison.OrdinalIgnoreCase) => (1216, 1344),
            _ => (0, 0)
        };
        return width > 0;
    }

    private static void AddExperimentalBool(
        IDictionary<string, string> result,
        HeadsetExperimentalOverride value,
        string property,
        string? unsupportedMessage,
        bool supported)
    {
        if (!Enum.IsDefined(value)) throw new InvalidOperationException("Unknown experimental headset override.");
        if (value == HeadsetExperimentalOverride.AppDefault) return;
        if (!supported) throw new InvalidOperationException(unsupportedMessage ?? "This experimental headset override is not supported by the connected model.");
        result[property] = value == HeadsetExperimentalOverride.ForceOn ? "1" : "0";
    }

    public PropertyTransactionResult ApplyTrustedExperimentalGpu(string serial, string? model, string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            throw new InvalidOperationException("Headset serial was not confirmed. GPU level 7 was not written.");
        }

        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            throw new InvalidOperationException("Firmware fingerprint was not read. GPU level 7 was not written.");
        }

        // A game profile only adds its level 7; a CPU pin from the Headset page stays owned and watched.
        var result = CreateCoordinator().Apply(new PerformancePinRequest
        {
            Serial = serial,
            Model = model,
            Fingerprint = fingerprint,
            BootId = TryBootId(serial),
            Pins = new Dictionary<string, string>
            {
                [ExperimentalGpuPolicy.PropertyName] = ExperimentalGpuPolicy.MaximumLevel.ToString(CultureInfo.InvariantCulture)
            },
            Origin = HeadsetApplyOrigin.Automatic,
            ReplaceOwnedSet = false
        });
        return result.Transaction ?? new PropertyTransactionResult
        {
            Status = PropertyTransactionStatus.Failed,
            Summary = result.Warning ?? "GPU level 7 was not written."
        };
    }

    public PropertyTransactionResult RestoreTrustedExperimentalGpu(string serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            throw new InvalidOperationException("Headset serial was not confirmed. The profile GPU override was not restored.");
        }

        return CreateCoordinator().Release(serial, TryFingerprint(serial), TryBootId(serial), [ExperimentalGpuPolicy.PropertyName]);
    }

    private static bool TryCaptureSize(HeadsetCaptureSize size, out int width, out int height)
    {
        (width, height) = size switch
        {
            HeadsetCaptureSize.Size640x480 => (640, 480),
            HeadsetCaptureSize.Size1280x720 => (1280, 720),
            HeadsetCaptureSize.Size1920x1080 => (1920, 1080),
            HeadsetCaptureSize.Size1024x1024 => (1024, 1024),
            HeadsetCaptureSize.Size1600x1600 => (1600, 1600),
            _ => (0, 0)
        };
        return width > 0;
    }
}
