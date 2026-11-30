using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

public sealed class SettingsImportReview
{
    public IReadOnlyList<string> DisabledExperimental { get; init; } = [];
    public int HeadsetAdbCommands { get; init; }
    public int GlobalCliCommands { get; init; }
    public int GlobalAdbCommands { get; init; }
    public int ProfileCommands { get; init; }
    public int ProfilesWithLaunchArguments { get; init; }
    public int OverlayProcessesClosedOnConnect { get; init; }
    public bool TrustedHeadsetCheckOff { get; init; }

    /// <summary>Machine-local startup and elevation choices kept from this PC instead of the backup.</summary>
    public IReadOnlyList<string> KeptLocal { get; init; } = [];

    /// <summary>Values that were malformed, out of range, or too large and were reset or dropped.</summary>
    public IReadOnlyList<string> Corrected { get; init; } = [];

    /// <summary>Command lines and process names that will not run automatically until approved.</summary>
    public int QuarantinedItems =>
        HeadsetAdbCommands + GlobalCliCommands + GlobalAdbCommands + ProfileCommands + OverlayProcessesClosedOnConnect;

    public bool NeedsReview =>
        QuarantinedItems + ProfilesWithLaunchArguments > 0
        || TrustedHeadsetCheckOff;

    public string ToDisplayText()
    {
        var lines = new List<string>();
        if (DisabledExperimental.Count > 0)
        {
            lines.Add("Turned off because imported files are not trusted: " + string.Join(", ", DisabledExperimental) + ". Opt in again on the Headset page if you want them.");
        }

        if (QuarantinedItems > 0)
        {
            var parts = new List<string>();
            if (HeadsetAdbCommands > 0) parts.Add($"{HeadsetAdbCommands} headset ADB command line(s) (Headset page)");
            if (GlobalAdbCommands > 0) parts.Add($"{GlobalAdbCommands} global headset ADB line(s) (Game Settings)");
            if (GlobalCliCommands > 0) parts.Add($"{GlobalCliCommands} Debug Tool CLI line(s) (Game Settings)");
            if (ProfileCommands > 0) parts.Add($"{ProfileCommands} command line(s) in game profiles");
            if (OverlayProcessesClosedOnConnect > 0) parts.Add($"{OverlayProcessesClosedOnConnect} process name(s) closed on Link connect");
            lines.Add("Imported and disabled until you approve them (Advanced page → Review imported commands, or edit them yourself): "
                + string.Join("; ", parts) + ". Until then they do not run automatically.");
        }

        var notes = new List<string>();
        if (ProfilesWithLaunchArguments > 0) notes.Add($"{ProfilesWithLaunchArguments} profile(s) with launch arguments (used only when you launch that game)");
        if (TrustedHeadsetCheckOff) notes.Add("the trusted-headset check is off");
        if (notes.Count > 0)
        {
            lines.Add("Also check: " + string.Join("; ", notes) + ".");
        }

        if (KeptLocal.Count > 0)
        {
            lines.Add("Kept from this PC instead of the backup: " + string.Join(", ", KeptLocal) + ".");
        }

        if (Corrected.Count > 0)
        {
            lines.Add("Corrected while importing: " + string.Join("; ", Corrected) + ".");
        }

        return lines.Count == 0 ? "No experimental opt-ins or command lines were imported." : string.Join(Environment.NewLine, lines);
    }
}

/// <summary>Everything currently held back from automatic execution because it came from an import.</summary>
public sealed class ImportedCommandReview
{
    public IReadOnlyList<string> Lines { get; init; } = [];
    public int Count { get; init; }
    public bool Any => Count > 0;

    public string ToDisplayText() => Any
        ? string.Join(Environment.NewLine, Lines)
        : "No imported commands are waiting for review.";
}

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ProfileStore _profileStore = new();
    private readonly object _saveLock = new();
    private readonly object _debounceLock = new();
    private System.Threading.Timer? _debouncedSaveTimer;
    private int _savingDebounced;
    private static readonly TimeSpan DefaultSaveDebounce = TimeSpan.FromMilliseconds(750);

    public AppSettings Current { get; private set; } = new();

    /// <summary>True when settings.json could not be used as-is (defaults or a backup were used).</summary>
    public bool UsedFallbackSettings { get; private set; }

    /// <summary>True when the loaded settings came from settings.json.bak or .bak2.</summary>
    public bool RestoredFromBackup { get; private set; }

    /// <summary>True when this load cleared a saved exclusive non-headset ADB disconnect.</summary>
    public bool RetiredExclusiveWirelessSweep { get; private set; }

    /// <summary>
    /// The stored update channel text when the last load had to replace it with Stable because it was not Stable,
    /// Beta or Experimental (an explicit null reads as "(missing)"); null when it was valid. A settings.json from
    /// v1.2.2 or earlier has no UpdateChannel property at all and simply gets the Stable default.
    /// </summary>
    public string? UnrecognizedUpdateChannel { get; private set; }

    public void Load()
    {
        lock (_saveLock)
        {
            AppPaths.EnsureAppDataDirectory();
            List<GameProfile>? legacyProfiles = null;
            UsedFallbackSettings = false;
            RestoredFromBackup = false;

            var primary = AppPaths.SettingsFile;
            var bak = primary + ".bak";
            var bak2 = primary + ".bak2";

            var primaryOk = TryLoadSettingsFile(primary, out var primarySettings, out var primaryLen, ref legacyProfiles);
            var bakOk = TryLoadSettingsFile(bak, out var bakSettings, out var bakLen, ref legacyProfiles);
            var bak2Ok = TryLoadSettingsFile(bak2, out var bak2Settings, out var bak2Len, ref legacyProfiles);

            if (primaryOk &&
                !IsTruncatedRelativeTo(primaryLen, bakLen) &&
                !IsTruncatedRelativeTo(primaryLen, bak2Len))
            {
                Current = primarySettings!;
            }
            else if (TryPickBackup(
                         primaryOk,
                         primaryLen,
                         bakOk,
                         bakSettings,
                         bakLen,
                         bak2Ok,
                         bak2Settings,
                         bak2Len,
                         out var recovered,
                         out var recoveredPath))
            {
                Current = recovered!;
                RestoredFromBackup = true;
                UsedFallbackSettings = true;
                QuarantineFile(primary);
                // Persist recovered settings so the next start uses a healthy primary file.
            }
            else if (primaryOk)
            {
                // Parsed but looked truncated and no usable backup — keep what we have.
                Current = primarySettings!;
                UsedFallbackSettings = true;
            }
            else if (File.Exists(primary))
            {
                UsedFallbackSettings = true;
                QuarantineFile(primary);
                Current = new AppSettings();
            }
            // else: first run — Current stays as new AppSettings()

            var storedProfiles = _profileStore.Load();
            if (_profileStore.RestoredFromBackup)
            {
                UsedFallbackSettings = true;
                RestoredFromBackup = true;
            }

            if (storedProfiles.Count > 0)
            {
                Current.Profiles = storedProfiles;
            }
            else if (legacyProfiles is { Count: > 0 })
            {
                Current.Profiles = legacyProfiles;
            }

            EnsureGlobalDefaults();
            // Always allow saves after load — never leave the user stuck with checkboxes that do not persist.
            SaveUnlocked();
        }
    }

    public void Save()
    {
        if (Volatile.Read(ref _savingDebounced) == 0)
        {
            CancelDebouncedSave();
        }

        lock (_saveLock)
        {
            SaveUnlocked();
        }
    }

    public void SaveSoon(TimeSpan? delay = null)
    {
        lock (_debounceLock)
        {
            _debouncedSaveTimer ??= new System.Threading.Timer(_ =>
            {
                Interlocked.Exchange(ref _savingDebounced, 1);
                try
                {
                    Save();
                }
                finally
                {
                    Interlocked.Exchange(ref _savingDebounced, 0);
                }
            });

            _debouncedSaveTimer.Change(delay ?? DefaultSaveDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    public void FlushPendingSave() => Save();

    public void ResetKeepingProfiles()
    {
        lock (_saveLock)
        {
            var profiles = Current.Profiles.ToList();
            Current = new AppSettings { Profiles = profiles };
            UsedFallbackSettings = false;
            RestoredFromBackup = false;
            EnsureGlobalDefaults();
            SaveUnlocked();
        }
    }

    public void Export(string path)
    {
        lock (_saveLock)
        {
            var backup = new SettingsBackupFile
            {
                App = AppInfo.ProductName,
                Version = AppInfo.Version,
                BuildChannel = Updates.InstalledBuild.Current.ChannelName,
                ExportedAt = DateTimeOffset.Now,
                Settings = Current
            };
            var json = JsonSerializer.Serialize(backup, JsonOptions);
            File.WriteAllText(path, json);
        }
    }

    internal const int PreUpdateBackupsKept = 5;

    /// <summary>
    /// Writes a settings and profiles backup (the same format as Export) to %AppData%\MetaQuestTrayTool\update-backups
    /// before Setup runs, so a later build's migration can be undone with Import, and keeps the newest
    /// <see cref="PreUpdateBackupsKept"/>. The rotating settings.json.bak files do not cover this: they turn over
    /// within a few saves of the new build.
    /// </summary>
    public string ExportPreUpdateBackup(string targetVersion)
    {
        Directory.CreateDirectory(AppPaths.UpdateBackupsDirectory);
        var safeTarget = new string((targetVersion ?? "unknown").Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-').Take(48).ToArray());
        var name = $"settings-before-{safeTarget}-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        var path = Path.Combine(AppPaths.UpdateBackupsDirectory, name);
        FlushPendingSave();
        Export(path);
        PruneBackups(AppPaths.UpdateBackupsDirectory, PreUpdateBackupsKept);
        return path;
    }

    internal static void PruneBackups(string directory, int keep)
    {
        var files = new DirectoryInfo(directory)
            .EnumerateFiles("settings-before-*.json")
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Skip(Math.Max(keep, 1))
            .ToList();
        foreach (var file in files)
        {
            try
            {
                file.Delete();
            }
            catch
            {
                // an old backup that cannot be removed is harmless
            }
        }
    }

    /// <summary>The exact serialization written to settings.json.</summary>
    internal static string SerializeSettings(AppSettings settings) => JsonSerializer.Serialize(settings, JsonOptions);

    /// <summary>The exact deserialization used when settings.json is loaded at start.</summary>
    internal static AppSettings? DeserializeSettings(string json) => JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);

    /// <summary>Backups are a few hundred KB at most; anything far larger is not a settings file.</summary>
    internal const long MaxImportBytes = 5 * 1024 * 1024;
    internal const int MaxCommandLinesPerList = 200;
    internal const int MaxCommandLineLength = 2000;
    internal const int MaxProfiles = 1000;

    /// <summary>
    /// Replaces settings and profiles with a backup file. The file is treated as untrusted: experimental
    /// headset opt-ins are turned off, imported command lines and the overlay close list are kept but held
    /// back from automatic execution until the user approves them, machine-local startup and elevation choices
    /// stay as they are on this PC, and malformed values are corrected. Nothing here runs a command.
    /// </summary>
    public SettingsImportReview Import(string path)
    {
        var settings = ReadImportFile(path);
        AppSettings current;
        lock (_saveLock)
        {
            current = Current;
        }

        var review = SanitizeImported(settings, current);
        lock (_saveLock)
        {
            Current = settings;
            EnsureGlobalDefaults();
            UsedFallbackSettings = false;
            RestoredFromBackup = false;
            _profileStore.Save(Current.Profiles);
            SaveUnlocked();
        }

        return review;
    }

    /// <summary>Reads and parses a backup without touching the stored settings (size limit, JSON errors).</summary>
    internal static AppSettings ReadImportFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new InvalidOperationException("The backup file was not found.");
        }

        if (info.Length > MaxImportBytes)
        {
            throw new InvalidOperationException($"The backup file is larger than {MaxImportBytes / 1024 / 1024} MB, so it is not a settings backup. Nothing was imported.");
        }

        return ParseImport(File.ReadAllText(path));
    }

    /// <summary>
    /// A backup written by Export wraps the settings in a "Settings" object; a copied settings.json is the bare
    /// object. The wrapper is detected by that property. Before, the file was first deserialized as the wrapper,
    /// whose Settings property defaults to a new object, so a bare settings.json imported defaults and wiped
    /// every profile (AUD-031).
    /// </summary>
    internal static AppSettings ParseImport(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 64
            });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("The backup file does not contain a settings object. Nothing was imported.");
            }

            var source = root;
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, nameof(SettingsBackupFile.Settings), StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind != JsonValueKind.Object)
                    {
                        throw new InvalidOperationException("The backup file's Settings entry is not an object. Nothing was imported.");
                    }

                    source = property.Value;
                    break;
                }
            }

            return source.Deserialize<AppSettings>(JsonOptions)
                ?? throw new InvalidOperationException("The backup file could not be read.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("The backup file is not valid settings JSON (" + ex.Message + "). Nothing was imported.", ex);
        }
    }

    /// <summary>Every command line or process name held back from automatic execution, for the review dialog.</summary>
    public ImportedCommandReview DescribeImportedCommands()
    {
        lock (_saveLock)
        {
            return DescribeImportedCommands(Current);
        }
    }

    internal static ImportedCommandReview DescribeImportedCommands(AppSettings settings)
    {
        var lines = new List<string>();
        var count = 0;
        void Section(string title, IReadOnlyList<string> items)
        {
            if (items.Count == 0)
            {
                return;
            }

            lines.Add(title + ":");
            lines.AddRange(items.Select(item => "    " + item));
            count += items.Count;
        }

        if (settings.Headset.CustomAdbCommandsRequireReview)
        {
            Section("Headset ADB lines (Headset page, sent when the headset connects)", settings.Headset.CustomAdbCommands);
        }

        if (settings.CustomCommands.AdbRequiresReview)
        {
            Section("Global headset ADB lines (Game Settings)", settings.CustomCommands.AdbCommands);
        }

        if (settings.CustomCommands.CliRequiresReview)
        {
            Section("Global Oculus Debug Tool CLI lines (Game Settings)", settings.CustomCommands.CliCommands);
        }

        foreach (var profile in settings.Profiles.Where(profile => profile is not null))
        {
            var name = string.IsNullOrWhiteSpace(profile.Name) ? profile.ProcessName : profile.Name;
            if (profile.CustomCommands.CliRequiresReview)
            {
                Section("Profile '" + name + "' Debug Tool CLI lines (run when the game starts)", profile.CustomCommands.CliCommands);
            }

            if (profile.CustomCommands.AdbRequiresReview)
            {
                Section("Profile '" + name + "' headset ADB lines (run when the game starts)", profile.CustomCommands.AdbCommands);
            }
        }

        if (settings.OverlayCloseRequiresReview && settings.CloseOverlaysOnLinkConnect)
        {
            Section("Processes closed when a Link session connects", settings.OverlayCloseProcesses);
        }

        return new ImportedCommandReview { Lines = lines, Count = count };
    }

    /// <summary>User approval from the review dialog: imported commands may run automatically from now on.</summary>
    public void ApproveImportedCommands()
    {
        lock (_saveLock)
        {
            ClearReviewFlags(Current);
        }

        Save();
    }

    internal static void ClearReviewFlags(AppSettings settings)
    {
        settings.Headset.CustomAdbCommandsRequireReview = false;
        settings.CustomCommands.CliRequiresReview = false;
        settings.CustomCommands.AdbRequiresReview = false;
        settings.OverlayCloseRequiresReview = false;
        foreach (var profile in settings.Profiles.Where(profile => profile is not null))
        {
            profile.CustomCommands.CliRequiresReview = false;
            profile.CustomCommands.AdbRequiresReview = false;
        }
    }

    /// <summary>
    /// Makes imported settings safe to store. Experimental headset opt-ins are turned off; command lines and the
    /// overlay close list are normalized and marked for review so they cannot run automatically; machine-local
    /// startup and elevation choices are taken from <paramref name="current"/> when given; malformed or
    /// out-of-range values are reset. Nothing here runs a command.
    /// </summary>
    internal static SettingsImportReview SanitizeImported(AppSettings settings, AppSettings? current = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var disabled = new List<string>();
        var corrected = new List<string>();
        var keptLocal = new List<string>();
        settings.Tray ??= new TrayToolSettings();
        var headset = settings.Headset ??= new HeadsetSettings();
        if (headset.ExperimentalGpuMaximumEnabled)
        {
            headset.ExperimentalGpuMaximumEnabled = false;
            disabled.Add("Quest 3 experimental GPU level 7");
        }

        if (headset.ExperimentalRefreshEnabled || headset.ExperimentalRefreshHz is not null)
        {
            headset.ExperimentalRefreshEnabled = false;
            headset.ExperimentalRefreshHz = null;
            disabled.Add("experimental 144/207 Hz refresh");
        }

        ResetUndefinedEnums(headset, new HeadsetSettings(), "Headset", corrected);

        settings.DisplaySleep ??= new DisplaySleepSettings();
        if (settings.DisplaySleep.Normalize())
        {
            corrected.Add("DisplaySleep delay or inactivity time was not one of the offered choices and was adjusted");
        }

        headset.CustomAdbCommands = NormalizeCommands(headset.CustomAdbCommands, "headset ADB lines", corrected);
        headset.CustomAdbCommandsRequireReview = headset.CustomAdbCommands.Count > 0;

        settings.CustomCommands ??= new CustomCommandSet();
        QuarantineCommandSet(settings.CustomCommands, "global", corrected);

        if (!string.IsNullOrWhiteSpace(headset.WirelessHost)
            && (headset.WirelessHost.Length > 253 || headset.WirelessHost.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch) || ch is ';' or '&' or '|' or '"' or '\'')))
        {
            headset.WirelessHost = null;
            corrected.Add("wireless ADB host was not a host name or address");
        }

        if (headset.WirelessPort is < 1 or > 65535)
        {
            headset.WirelessPort = new HeadsetSettings().WirelessPort;
            corrected.Add("wireless ADB port was out of range");
        }

        var profiles = settings.Profiles ??= [];
        var removedProfiles = profiles.RemoveAll(profile => profile is null);
        if (profiles.Count > MaxProfiles)
        {
            removedProfiles += profiles.Count - MaxProfiles;
            profiles.RemoveRange(MaxProfiles, profiles.Count - MaxProfiles);
        }

        if (removedProfiles > 0)
        {
            corrected.Add($"{removedProfiles} empty or excess profile entr{(removedProfiles == 1 ? "y" : "ies")} dropped");
        }

        var profileOptIns = 0;
        var profileCommands = 0;
        var launchArguments = 0;
        foreach (var profile in profiles)
        {
            if (profile.Pcvr is { } pcvr && (pcvr.ExperimentalGpuMaximum is not null || pcvr.ExperimentalRefreshHz is not null))
            {
                pcvr.ExperimentalGpuMaximum = null;
                pcvr.ExperimentalRefreshHz = null;
                profileOptIns++;
            }

            profile.CustomCommands ??= new CustomCommandSet();
            QuarantineCommandSet(profile.CustomCommands, "profile '" + profile.Name + "'", corrected);
            profileCommands += profile.CustomCommands.CliCommands.Count + profile.CustomCommands.AdbCommands.Count;
            if (!string.IsNullOrWhiteSpace(profile.LaunchArguments))
            {
                launchArguments++;
            }
        }

        if (profileOptIns > 0)
        {
            disabled.Add($"experimental headset preferences in {profileOptIns} game profile(s)");
        }

        settings.ProfileIgnoreProcesses = NormalizeProcessNames(settings.ProfileIgnoreProcesses);
        settings.OverlayCloseProcesses = NormalizeProcessNames(settings.OverlayCloseProcesses);
        // Names from the built-in list are not new to this PC; only an added name needs review.
        var builtIn = NormalizeProcessNames(new AppSettings().OverlayCloseProcesses);
        settings.OverlayCloseRequiresReview = settings.OverlayCloseProcesses.Except(builtIn, StringComparer.OrdinalIgnoreCase).Any();

        if (current is not null)
        {
            if (settings.StartWithWindows != current.StartWithWindows)
            {
                settings.StartWithWindows = current.StartWithWindows;
                keptLocal.Add("start with Windows");
            }

            if (settings.StartWithWindowsAsAdministrator != current.StartWithWindowsAsAdministrator)
            {
                settings.StartWithWindowsAsAdministrator = current.StartWithWindowsAsAdministrator;
                keptLocal.Add("start as administrator");
            }

            if (settings.AutomaticElevation != current.AutomaticElevation)
            {
                settings.AutomaticElevation = current.AutomaticElevation;
                keptLocal.Add("automatic elevation");
            }

            // The update channel is a per-PC choice and a prerelease opt-in needs the confirmation on the Tray Tool
            // page, so a backup can neither opt this PC into Beta / Experimental nor silently move it off them.
            var localChannel = (current.Tray ?? new TrayToolSettings()).SelectedUpdateChannel;
            if (!string.Equals(settings.Tray.UpdateChannel, localChannel.ToString(), StringComparison.Ordinal))
            {
                if (ReleaseChannels.TryParse(settings.Tray.UpdateChannel, out var imported) && imported != localChannel)
                {
                    keptLocal.Add($"update channel ({ReleaseChannels.DisplayName(localChannel)}; the backup had {ReleaseChannels.DisplayName(imported)})");
                }

                settings.Tray.SelectedUpdateChannel = localChannel;
            }

            settings.Tray.InstalledChannelOfferShownFor = current.Tray?.InstalledChannelOfferShownFor;

            // SEC-010: who may talk to the elevated tray is a per-PC security choice, never taken from a backup.
            var localBridge = current.Bridge ?? new PrivilegedBridgeSettings();
            if (settings.Bridge.Enabled != localBridge.Enabled || settings.Bridge.AllowChanges != localBridge.AllowChanges)
            {
                keptLocal.Add("unelevated control (privileged bridge)");
            }

            settings.Bridge = new PrivilegedBridgeSettings { Enabled = localBridge.Enabled, AllowChanges = localBridge.AllowChanges };
        }
        else
        {
            if (settings.Tray.NormalizeUpdateChannel() is { } unknownChannel)
            {
                corrected.Add($"Tray.UpdateChannel '{Shorten(unknownChannel)}' is not Stable, Beta or Experimental and was reset to Stable");
            }

            // No local settings to keep: an imported file still cannot opt this PC into bridge changes.
            if (settings.Bridge.AllowChanges)
            {
                settings.Bridge.AllowChanges = false;
                disabled.Add("changes from unelevated clients (privileged bridge)");
            }
        }

        return new SettingsImportReview
        {
            DisabledExperimental = disabled,
            HeadsetAdbCommands = headset.CustomAdbCommands.Count,
            GlobalCliCommands = settings.CustomCommands.CliCommands.Count,
            GlobalAdbCommands = settings.CustomCommands.AdbCommands.Count,
            ProfileCommands = profileCommands,
            ProfilesWithLaunchArguments = launchArguments,
            OverlayProcessesClosedOnConnect = settings.CloseOverlaysOnLinkConnect ? settings.OverlayCloseProcesses.Count : 0,
            TrustedHeadsetCheckOff = !headset.RequireTrustedHeadset,
            KeptLocal = keptLocal,
            Corrected = corrected
        };
    }

    private static string Shorten(string text) =>
        new string(text.Where(ch => !char.IsControl(ch)).Take(40).ToArray());

    private static void QuarantineCommandSet(CustomCommandSet set, string label, List<string> corrected)
    {
        set.CliCommands = NormalizeCommands(set.CliCommands, label + " CLI lines", corrected);
        set.AdbCommands = NormalizeCommands(set.AdbCommands, label + " ADB lines", corrected);
        set.CliRequiresReview = set.CliCommands.Count > 0;
        set.AdbRequiresReview = set.AdbCommands.Count > 0;
    }

    /// <summary>
    /// Stores imported lines in the exact form the editors produce, so what the review shows is what would run:
    /// null entries are dropped, an entry with embedded line breaks becomes separate lines, comments and blank
    /// lines are removed, control characters are refused, and the list and line length are capped.
    /// </summary>
    internal static List<string> NormalizeCommands(IEnumerable<string?>? lines, string label, List<string>? corrected = null)
    {
        var joined = string.Join("\n", (lines ?? []).Where(line => line is not null));
        var parsed = CustomCommandSet.ParseLines(joined);
        var result = new List<string>();
        var dropped = 0;
        foreach (var line in parsed)
        {
            if (line.Length > MaxCommandLineLength || line.Any(ch => char.IsControl(ch) && ch != '\t'))
            {
                dropped++;
                continue;
            }

            if (result.Count >= MaxCommandLinesPerList)
            {
                dropped++;
                continue;
            }

            result.Add(line);
        }

        if (dropped > 0)
        {
            corrected?.Add($"{dropped} {label} dropped (control characters, longer than {MaxCommandLineLength} characters, or more than {MaxCommandLinesPerList} lines)");
        }

        return result;
    }

    /// <summary>The same normalization the Game Settings overlay editor applies.</summary>
    internal static List<string> NormalizeProcessNames(IEnumerable<string?>? names) =>
        (names ?? [])
            .Where(name => name is not null)
            .Select(name => ProfileService.NormalizeProcessName(name!))
            .Where(name => name.Length is > 0 and <= 260 && !name.Any(char.IsControl))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxCommandLinesPerList)
            .ToList();

    /// <summary>
    /// A numeric value outside an enum (for example "GpuLevel": 9) deserializes without error. It is reset to
    /// the default of a new settings object so the apply path never sees it.
    /// </summary>
    private static void ResetUndefinedEnums(object target, object defaults, string section, List<string> corrected)
    {
        foreach (var property in target.GetType().GetProperties().Where(property => property.CanRead && property.CanWrite))
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (!type.IsEnum)
            {
                continue;
            }

            var value = property.GetValue(target);
            if (value is null || Enum.IsDefined(type, value))
            {
                continue;
            }

            property.SetValue(target, property.GetValue(defaults));
            corrected.Add($"{section}.{property.Name} had an unknown value and was reset");
        }
    }
    private void SaveUnlocked()
    {
        AppPaths.EnsureAppDataDirectory();
        _profileStore.Save(Current.Profiles);

        Current.LastSavedUtc = DateTimeOffset.UtcNow;
        var json = SerializeSettings(Current);
        var path = AppPaths.SettingsFile;
        RotateBackups(path, path + ".bak", path + ".bak2");
        WriteDurable(path, json);
    }

    private void CancelDebouncedSave()
    {
        lock (_debounceLock)
        {
            _debouncedSaveTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private static bool TryPickBackup(
        bool primaryOk,
        long primaryLen,
        bool bakOk,
        AppSettings? bakSettings,
        long bakLen,
        bool bak2Ok,
        AppSettings? bak2Settings,
        long bak2Len,
        out AppSettings? recovered,
        out string recoveredPath)
    {
        recovered = null;
        recoveredPath = "";

        var preferBackup = !primaryOk ||
                           IsTruncatedRelativeTo(primaryLen, bakLen) ||
                           IsTruncatedRelativeTo(primaryLen, bak2Len);
        if (!preferBackup)
        {
            return false;
        }

        if (bakOk && bak2Ok)
        {
            if (bakLen >= bak2Len)
            {
                recovered = bakSettings;
                recoveredPath = "settings.json.bak";
                return true;
            }

            recovered = bak2Settings;
            recoveredPath = "settings.json.bak2";
            return true;
        }

        if (bakOk)
        {
            recovered = bakSettings;
            recoveredPath = "settings.json.bak";
            return true;
        }

        if (bak2Ok)
        {
            recovered = bak2Settings;
            recoveredPath = "settings.json.bak2";
            return true;
        }

        return false;
    }

    private static bool IsTruncatedRelativeTo(long fileLen, long otherLen) =>
        otherLen >= 500 && fileLen < Math.Max(80, otherLen / 2);

    private static bool TryLoadSettingsFile(
        string path,
        out AppSettings? settings,
        out long length,
        ref List<GameProfile>? legacyProfiles)
    {
        settings = null;
        length = 0;
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            length = new FileInfo(path).Length;
            if (length < 20)
            {
                return false;
            }

            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json) || json.Trim() is "{" or "{}")
            {
                return false;
            }

            legacyProfiles ??= TryReadLegacyProfiles(json);
            settings = DeserializeSettings(json);
            return settings is not null;
        }
        catch
        {
            return false;
        }
    }

    private static List<GameProfile>? TryReadLegacyProfiles(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("Profiles", out var profilesElement) &&
                !doc.RootElement.TryGetProperty("profiles", out profilesElement))
            {
                return null;
            }

            return JsonSerializer.Deserialize<List<GameProfile>>(profilesElement.GetRawText(), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static void RotateBackups(string path, string bak, string bak2)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            var len = new FileInfo(path).Length;
            if (len < 20)
            {
                return;
            }

            if (File.Exists(bak))
            {
                var bakLen = new FileInfo(bak).Length;
                if (bakLen >= 500 && len < bakLen / 2)
                {
                    // Keep the healthier backup; do not promote a truncated primary over it.
                    return;
                }

                File.Copy(bak, bak2, overwrite: true);
            }

            File.Copy(path, bak, overwrite: true);
        }
        catch
        {
            // backup is best-effort
        }
    }

    /// <summary>Write then flush to disk so a power cut cannot leave a half-written JSON file.</summary>
    internal static void WriteDurable(string path, string contents)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";

        using (var fs = new FileStream(
                   tmp,
                   FileMode.Create,
                   FileAccess.Write,
                   FileShare.None,
                   bufferSize: 4096,
                   FileOptions.WriteThrough))
        using (var writer = new StreamWriter(fs))
        {
            writer.Write(contents);
            writer.Flush();
            fs.Flush(flushToDisk: true);
        }

        if (File.Exists(path))
        {
            File.Replace(tmp, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tmp, path);
        }
    }

    private static void QuarantineFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            var dest = path + ".corrupt-" + stamp;
            var suffix = 1;
            while (File.Exists(dest))
            {
                dest = path + ".corrupt-" + stamp + "-" + suffix++;
            }

            File.Move(path, dest);
        }
        catch
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
                // ignore
            }
        }
    }

    private void EnsureGlobalDefaults()
    {
        Current.Tray ??= new TrayToolSettings();
        // settings.json from v1.2.2 and earlier has no channel (Stable); an unknown value also becomes Stable.
        UnrecognizedUpdateChannel = Current.Tray.NormalizeUpdateChannel();
        Current.Voice ??= new VoiceSettings();
        Current.Service ??= new ServiceStartupSettings();
        Current.DefaultGameSettings ??= new GameSettings();
        Current.LinkSettings ??= new LinkSettings();
        Current.OpenXr ??= new OpenXrSettings();
        Current.DashToSteamVr ??= new DashToSteamVrSettings();
        Current.HotKeys ??= new HotKeySettings();
        Current.HeadsetAnnouncer ??= new HeadsetAnnouncerSettings();
        Current.Audio ??= new AudioSwitchSettings { AutoSwitchEnabled = true };
        Current.Power ??= new PowerSettings();
        Current.DisplaySleep ??= new DisplaySleepSettings();
        Current.DisplaySleep.Normalize();
        Current.Headset ??= new HeadsetSettings();
        RetiredExclusiveWirelessSweep = HeadsetSettings.RetireExclusiveWirelessSweep(Current.Headset);
        Current.CustomCommands ??= new CustomCommandSet();
        Current.Profiles ??= [];
        Current.ProfileIgnoreProcesses ??= [];
        Current.OverlayCloseProcesses ??= [];
        foreach (var profile in Current.Profiles)
        {
            profile.Name ??= string.Empty;
            profile.ProcessName ??= string.Empty;
            profile.Settings ??= new GameSettings();
            profile.Link ??= new LinkProfileOverrides();
            profile.CustomCommands ??= new CustomCommandSet();
            profile.ExperimentalMsfsVrHotkey ??= "Ctrl+Tab";
        }
        Current.HeadsetAnnouncer.VoiceName ??= "";
        if (Current.HotKeys.Bindings.Count == 0)
        {
            Current.HotKeys.Bindings = HotKeySettings.CreateDefaultBindings();
        }
        else
        {
            if (Current.HotKeys.Bindings.All(binding => binding.Action != HotKeyAction.OpenMetaLink))
            {
                Current.HotKeys.Bindings.Add(new HotKeyBinding
                {
                    Id = 0,
                    Action = HotKeyAction.OpenMetaLink,
                    Modifiers = HotKeyModifiers.Control,
                    Key = "NumPad9"
                });
            }

            if (Current.HotKeys.Bindings.All(binding => binding.Action != HotKeyAction.DashToSteamVr))
            {
                Current.HotKeys.Bindings.Add(new HotKeyBinding
                {
                    Id = 0,
                    Action = HotKeyAction.DashToSteamVr,
                    Modifiers = HotKeyModifiers.Control,
                    Key = "NumPad0"
                });
            }

            if (Current.HotKeys.Bindings.All(binding => binding.Action != HotKeyAction.StartSteamVr))
            {
                Current.HotKeys.Bindings.Add(new HotKeyBinding
                {
                    Id = 0,
                    Action = HotKeyAction.StartSteamVr,
                    Modifiers = HotKeyModifiers.Control | HotKeyModifiers.Shift,
                    Key = "NumPad0"
                });
            }

            AddMissingDefaultHotKey(
                Current.HotKeys,
                HotKeyAction.TakeScreenshot,
                HotKeyModifiers.Control | HotKeyModifiers.Shift,
                "NumPad8");

            if (Current.HotKeys.Bindings.All(binding => binding.Action != HotKeyAction.TakeHeadsetScreenshot))
            {
                Current.HotKeys.Bindings.Add(new HotKeyBinding
                {
                    Id = 0,
                    Action = HotKeyAction.TakeHeadsetScreenshot,
                    Modifiers = HotKeyModifiers.Control | HotKeyModifiers.Shift,
                    Key = "NumPad9"
                });
            }

            Current.HotKeys.EnsureBindingIds();
        }

        if (Current.Tray.EnableHotKeys && !Current.HotKeys.Enabled)
        {
            Current.HotKeys.Enabled = true;
        }
        else if (Current.HotKeys.Enabled)
        {
            Current.Tray.EnableHotKeys = true;
        }
    }

    private static void AddMissingDefaultHotKey(
        HotKeySettings hotKeys,
        HotKeyAction action,
        HotKeyModifiers modifiers,
        string key)
    {
        if (hotKeys.Bindings.Any(binding => binding.Action == action))
        {
            return;
        }

        var candidate = new HotKeyBinding
        {
            Id = 0,
            Action = action,
            Modifiers = modifiers,
            Key = key
        };
        if (hotKeys.Bindings.Any(binding => HotKeyChordHelper.SameChord(binding, candidate)))
        {
            candidate.Modifiers = HotKeyModifiers.None;
            candidate.Key = "None";
        }

        hotKeys.Bindings.Add(candidate);
    }
}
