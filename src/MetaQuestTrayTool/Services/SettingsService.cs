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

    public bool NeedsReview =>
        HeadsetAdbCommands + GlobalCliCommands + GlobalAdbCommands + ProfileCommands + ProfilesWithLaunchArguments + OverlayProcessesClosedOnConnect > 0
        || TrustedHeadsetCheckOff;

    public string ToDisplayText()
    {
        var lines = new List<string>();
        if (DisabledExperimental.Count > 0)
        {
            lines.Add("Turned off because imported files are not trusted: " + string.Join(", ", DisabledExperimental) + ". Opt in again on the Headset page if you want them.");
        }

        if (NeedsReview)
        {
            var parts = new List<string>();
            if (HeadsetAdbCommands > 0) parts.Add($"{HeadsetAdbCommands} headset ADB command line(s) (Headset page)");
            if (GlobalAdbCommands > 0) parts.Add($"{GlobalAdbCommands} global headset ADB line(s) (Game Settings)");
            if (GlobalCliCommands > 0) parts.Add($"{GlobalCliCommands} Debug Tool CLI line(s) (Game Settings)");
            if (ProfileCommands > 0) parts.Add($"{ProfileCommands} command line(s) in game profiles");
            if (ProfilesWithLaunchArguments > 0) parts.Add($"{ProfilesWithLaunchArguments} profile(s) with launch arguments");
            if (OverlayProcessesClosedOnConnect > 0) parts.Add($"{OverlayProcessesClosedOnConnect} process name(s) closed on Link connect");
            if (TrustedHeadsetCheckOff) parts.Add("the trusted-headset check is off");
            lines.Add("Review before your next headset or game session: " + string.Join("; ", parts) + ". These run or apply automatically.");
        }

        return lines.Count == 0 ? "No experimental opt-ins or command lines were imported." : string.Join(Environment.NewLine, lines);
    }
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
                ExportedAt = DateTimeOffset.Now,
                Settings = Current
            };
            var json = JsonSerializer.Serialize(backup, JsonOptions);
            File.WriteAllText(path, json);
        }
    }

    /// <summary>
    /// Replaces settings and profiles with a backup file. The file is treated as untrusted: experimental
    /// headset opt-ins are turned off, and the returned review lists imported content that can run commands
    /// or close processes so the user can check it before a headset or game session uses it.
    /// </summary>
    public SettingsImportReview Import(string path)
    {
        var json = File.ReadAllText(path);
        AppSettings? settings = null;
        try
        {
            var backup = JsonSerializer.Deserialize<SettingsBackupFile>(json, JsonOptions);
            if (backup?.Settings is not null)
            {
                settings = backup.Settings;
            }
        }
        catch
        {
            // fall through to raw settings.json
        }

        settings ??= JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        if (settings is null)
        {
            throw new InvalidOperationException("The backup file could not be read.");
        }

        var review = SanitizeImported(settings);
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

    /// <summary>
    /// Turns off experimental headset opt-ins in imported settings and counts imported content that can
    /// execute. Nothing here runs a command.
    /// </summary>
    internal static SettingsImportReview SanitizeImported(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var disabled = new List<string>();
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

        var profiles = settings.Profiles ??= [];
        profiles.RemoveAll(profile => profile is null);
        var profileOptIns = 0;
        var profileCommands = 0;
        var launchArguments = 0;
        foreach (var profile in profiles)
        {
            if (profile is null)
            {
                continue;
            }

            if (profile.Pcvr is { } pcvr && (pcvr.ExperimentalGpuMaximum is not null || pcvr.ExperimentalRefreshHz is not null))
            {
                pcvr.ExperimentalGpuMaximum = null;
                pcvr.ExperimentalRefreshHz = null;
                profileOptIns++;
            }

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

        return new SettingsImportReview
        {
            DisabledExperimental = disabled,
            HeadsetAdbCommands = headset.CustomAdbCommands.Count,
            GlobalCliCommands = settings.CustomCommands.CliCommands.Count,
            GlobalAdbCommands = settings.CustomCommands.AdbCommands.Count,
            ProfileCommands = profileCommands,
            ProfilesWithLaunchArguments = launchArguments,
            OverlayProcessesClosedOnConnect = settings.CloseOverlaysOnLinkConnect ? settings.OverlayCloseProcesses?.Count ?? 0 : 0,
            TrustedHeadsetCheckOff = !headset.RequireTrustedHeadset
        };
    }

    private void SaveUnlocked()
    {
        AppPaths.EnsureAppDataDirectory();
        _profileStore.Save(Current.Profiles);

        Current.LastSavedUtc = DateTimeOffset.UtcNow;
        var json = JsonSerializer.Serialize(Current, JsonOptions);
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
            settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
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
