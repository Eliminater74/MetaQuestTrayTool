using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Best-effort PCVR transport detection.
/// Meta exposes <c>isUsingAirLink</c> in <c>%LocalAppData%\Oculus\DeviceCache.json</c>
/// (confirmed against Oculus client device cache; not in RemoteHeadset registry).
/// Steam Link / Virtual Desktop are inferred from PC processes.
/// </summary>
public sealed class LinkConnectionProbeService
{
    private static readonly string DeviceCachePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Oculus", "DeviceCache.json");

    // Oculus / Meta USB vendor IDs commonly used by Quest / Rift hardware.
    private static readonly string[] OculusUsbVidPrefixes =
    [
        "VID_2833",
        "VID_2BEC"
    ];

    private readonly App _app;
    private readonly object _cacheLock = new();
    private VrConnectionStatus? _cachedProbe;
    private bool _cachedIncludeEnumHmd;
    private bool _cachedIncludeAudioLink;
    private long _cachedProbeTicks;
    private static readonly long ProbeCacheTicks = TimeSpan.FromSeconds(5).Ticks;

    private bool? _cachedUsbPresent;
    private long _cachedUsbTicks;
    private static readonly long UsbCacheTicks = TimeSpan.FromSeconds(5).Ticks;

    private readonly Dictionary<string, (bool Running, long Ticks)> _processCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly long ProcessCacheTicks = TimeSpan.FromSeconds(5).Ticks;

    public LinkConnectionProbeService(App app)
    {
        _app = app;
    }

    /// <summary>Drop cached probe results after sleep/resume so DeviceCache / audio are re-read.</summary>
    public void InvalidateCache()
    {
        lock (_cacheLock)
        {
            _cachedProbe = null;
            _cachedProbeTicks = 0;
            _cachedUsbPresent = null;
            _cachedUsbTicks = 0;
            _processCache.Clear();
        }
    }

    public VrConnectionStatus Probe(bool includeEnumHmd = true, bool includeAudioLink = true)
    {
        var now = DateTime.UtcNow.Ticks;
        lock (_cacheLock)
        {
            if (_cachedProbe is not null
                && _cachedIncludeEnumHmd == includeEnumHmd
                && _cachedIncludeAudioLink == includeAudioLink
                && now - _cachedProbeTicks < ProbeCacheTicks)
            {
                return _cachedProbe;
            }
        }

        var status = ProbeCore(includeEnumHmd, includeAudioLink);
        lock (_cacheLock)
        {
            _cachedProbe = status;
            _cachedIncludeEnumHmd = includeEnumHmd;
            _cachedIncludeAudioLink = includeAudioLink;
            _cachedProbeTicks = DateTime.UtcNow.Ticks;
        }

        return status;
    }

    /// <summary>Returns only a recent result of existing detection. Reading dashboard status must not start a probe.</summary>
    internal VrConnectionKind? RecentDashboardTransport()
    {
        lock (_cacheLock)
        {
            return _cachedProbe is { SessionActive: true } status
                && DateTime.UtcNow.Ticks - _cachedProbeTicks < ProbeCacheTicks ? status.Kind : null;
        }
    }

    private VrConnectionStatus ProbeCore(bool includeEnumHmd, bool includeAudioLink)
    {
        // Live Meta Link must beat leftover SteamVR / Virtual Desktop desktop processes.
        // Otherwise a resident streamer/service process can hide the active Link session and
        // route Quest Link controls through the non-Meta skip path.
        var steamVr = (IsProcessRunning("vrserver")
                       && (IsProcessRunning("vrcompositor") || IsProcessRunning("vrdashboard")))
                      || (IsProcessRunning("vrmonitor") && IsProcessRunning("vrcompositor"));
        var virtualDesktop = IsProcessRunning("VirtualDesktop.Streamer")
                             || IsProcessRunning("VirtualDesktop.Server")
                             || IsProcessRunning("VirtualDesktop.Service");
        var usb = IsOculusUsbPresent();
        var metaHmd = includeEnumHmd && MetaHmdReported();
        var cache = ReadHeadsetCache();
        var audioLink = false;
        if (includeAudioLink)
        {
            try
            {
                audioLink = _app.Audio.IsLinkAudioSessionActive(_app.Settings.Current.Audio);
            }
            catch
            {
                // audio probe optional
            }
        }

        // Healthy Meta Link wins only with a strong live signal. Meta often auto-connects when
        // the headset wakes on Wi‑Fi (DeviceCache connected/primary) without launching Link —
        // weak cache, EnumHmd and audio-only signals must not hide an active Steam Link / SteamVR
        // or Virtual Desktop session.
        // EnumHmd / Link-audio alone are also weak while SteamVR or VD is up (same headset
        // endpoint after audio auto-switch).
        // RemoteDesktopCompanion is NOT used here — it often stays running while the Quest is
        // off on the charger and would fake an Air Link session on Status.
        var strongMeta = LooksLikeStrongMetaSession(cache, metaHmd, audioLink, steamVr, virtualDesktop);
        var cacheMeta = LooksLikeActiveMetaSession(cache, metaHmd, audioLink, steamVr, virtualDesktop);

        if (strongMeta)
        {
            var streaming = LooksLikeStreamingMetaLink(cache, audioLink, usb, steamVr, metaHmd);
            return ClassifyMetaSession(
                cache, usb, metaHmd, steamVr, virtualDesktop, sessionActive: true, metaLinkStreaming: streaming);
        }

        if (virtualDesktop)
        {
            return new VrConnectionStatus
            {
                Kind = VrConnectionKind.VirtualDesktop,
                Summary = "Virtual Desktop (wireless)",
                Detail = "Streamer/server process detected",
                SessionActive = true,
                UsbHeadsetPresent = usb,
                MetaHmdReported = metaHmd,
                SteamVrRunning = steamVr,
                VirtualDesktopRunning = true,
                IsUsingAirLink = cache?.IsUsingAirLink,
                HeadsetSerial = cache?.SerialNumber,
                DeviceCacheConnectionState = cache?.ConnectionState
            };
        }

        if (steamVr)
        {
            var staleMeta = cache is not null
                            && (string.Equals(cache.OperationalState, "inoperable", StringComparison.OrdinalIgnoreCase)
                                || IsConnectedState(cache.ConnectionState, cache.RdConnectionState)
                                || string.Equals(cache.PrimaryState, "primary", StringComparison.OrdinalIgnoreCase));
            return new VrConnectionStatus
            {
                Kind = VrConnectionKind.SteamLinkOrSteamVr,
                Summary = "SteamVR session (Steam Link / SteamVR)",
                Detail = staleMeta
                    ? "SteamVR running — Meta DeviceCache is idle/inoperable (Steam Link app, or leftover SteamVR)"
                    : "vrserver running without an active Meta Link session",
                SessionActive = true,
                UsbHeadsetPresent = usb,
                MetaHmdReported = metaHmd,
                SteamVrRunning = true,
                VirtualDesktopRunning = virtualDesktop,
                IsUsingAirLink = cache?.IsUsingAirLink,
                HeadsetSerial = cache?.SerialNumber,
                DeviceCacheConnectionState = cache?.ConnectionState
            };
        }

        // No Steam/VD — DeviceCache-only Meta (including auto-connect / broken) is fine to show.
        if (cacheMeta)
        {
            var streaming = LooksLikeStreamingMetaLink(cache, audioLink, usb, steamVr, metaHmd);
            return ClassifyMetaSession(
                cache, usb, metaHmd, steamVr, virtualDesktop, sessionActive: true, metaLinkStreaming: streaming);
        }

        var brokenMeta = TryDescribeBrokenMetaSession(cache, usb, metaHmd, steamVr, virtualDesktop);
        if (brokenMeta is not null)
        {
            return brokenMeta;
        }

        // Meta leaves isUsingAirLink sticky after you quit Link / power off the headset.
        // Never present that as a live session — Kind=Idle with an optional "last used" note.
        if (cache?.IsUsingAirLink is bool lastAir)
        {
            var last = lastAir ? "Air Link" : "wired Link";
            return new VrConnectionStatus
            {
                Kind = VrConnectionKind.Idle,
                Summary = "Not connected",
                Detail =
                    $"No active Meta / Steam / VD session. DeviceCache still remembers last transport as {last}"
                    + (string.IsNullOrWhiteSpace(cache.SerialNumber) ? "" : $" ({cache.SerialNumber})")
                    + $"; connectionState={cache.ConnectionState ?? "—"}.",
                SessionActive = false,
                IsUsingAirLink = lastAir,
                HeadsetSerial = cache.SerialNumber,
                DeviceCacheConnectionState = cache.ConnectionState,
                UsbHeadsetPresent = usb,
                MetaHmdReported = metaHmd,
                SteamVrRunning = steamVr,
                VirtualDesktopRunning = virtualDesktop
            };
        }

        if (usb)
        {
            return new VrConnectionStatus
            {
                Kind = VrConnectionKind.Unknown,
                Summary = "Oculus/Meta USB device present (no Link session)",
                Detail = "Headset may be charging or in ADB-only mode",
                SessionActive = false,
                UsbHeadsetPresent = true,
                MetaHmdReported = metaHmd,
                SteamVrRunning = steamVr,
                VirtualDesktopRunning = virtualDesktop,
                HeadsetSerial = cache?.SerialNumber,
                DeviceCacheConnectionState = cache?.ConnectionState
            };
        }

        return new VrConnectionStatus
        {
            Kind = VrConnectionKind.Idle,
            Summary = "No PCVR Link session detected",
            Detail = File.Exists(DeviceCachePath)
                ? "Meta DeviceCache present but idle"
                : "Meta DeviceCache.json not found",
            SessionActive = false,
            UsbHeadsetPresent = false,
            MetaHmdReported = metaHmd,
            SteamVrRunning = steamVr,
            VirtualDesktopRunning = virtualDesktop,
            HeadsetSerial = cache?.SerialNumber,
            DeviceCacheConnectionState = cache?.ConnectionState,
            IsUsingAirLink = cache?.IsUsingAirLink
        };
    }

    public VrSessionCapabilities GetCapabilities() =>
        VrSessionCapabilities.From(Probe(includeEnumHmd: false));

    /// <summary>
    /// Live Meta Link stream signals that should beat SteamVR/VD process detection
    /// (e.g. Meta Link + SteamVR OpenXR). DeviceCache auto-connect, EnumHmd, and Link-audio alone
    /// are not enough while SteamVR or Virtual Desktop is running — audio switcher often routes
    /// the Quest as Windows default under Steam Link too.
    /// </summary>
    internal static bool LooksLikeStrongMetaSession(
        HeadsetCacheEntry? cache,
        bool metaHmd,
        bool audioLink,
        bool steamVrRunning,
        bool virtualDesktopRunning = false)
    {
        var competingRuntime = steamVrRunning || virtualDesktopRunning;

        // Real Air Link / wired Link stream — even if leftover SteamVR or Virtual Desktop
        // desktop components are still on the PC. Steam Link / VD stale cache is typically
        // inoperable/disconnected, not operable+connected.
        if (LooksLikeLiveMetaLinkStream(cache))
        {
            return true;
        }

        // Link audio alone only wins when no competing SteamVR / VD session is up.
        if (audioLink && !competingRuntime)
        {
            return true;
        }

        if (cache is not null
            && !string.Equals(cache.OperationalState, "inoperable", StringComparison.OrdinalIgnoreCase)
            && LooksConnected(cache.RdConnectionState))
        {
            return true;
        }

        // EnumHmd without a competing runtime: treat as Meta. With SteamVR/VD: ignore ghosts.
        if (metaHmd && !competingRuntime)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Stricter than <see cref="LooksLikeStrongMetaSession"/> — excludes operable/primary DeviceCache
    /// ghosts and EnumHmd-only (OVRService sees the HMD while Quest is on Wi‑Fi but Link is not streaming).
    /// Air Link: operable + (audio, connectionState, or EnumHmd+primary).
    /// Do not require audio alone — PreventDashLaunch never switches audio until streaming is true.
    /// While leftover SteamVR is running, still treat operable+connected DeviceCache as Meta Link
    /// (PreventDash over Air Link). Steam Link usually leaves DeviceCache inoperable.
    /// </summary>
    private static bool LooksLikeStreamingMetaLink(
        HeadsetCacheEntry? cache,
        bool audioLink,
        bool usbPresent,
        bool steamVrRunning,
        bool metaHmd = false)
    {
        if (cache is not null
            && string.Equals(cache.OperationalState, "inoperable", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (steamVrRunning)
        {
            // Leftover SteamVR must not hide a live Air Link / Quest Link stream.
            return LooksLikeLiveMetaLinkStream(cache)
                   || (cache is not null && LooksConnected(cache.RdConnectionState));
        }

        // Remote desktop stream — strongest Meta signal besides Link audio.
        if (cache is not null && LooksConnected(cache.RdConnectionState))
        {
            return true;
        }

        if (cache?.IsUsingAirLink == true && cache is not null)
        {
            if (!string.Equals(cache.OperationalState, "operable", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Real Air Link often keeps rdConnectionState=disconnected. Prefer connectionState /
            // audio / EnumHmd+primary — not audio-only (chicken-egg with the audio switcher).
            if (audioLink || LooksConnected(cache.ConnectionState))
            {
                return true;
            }

            var powered = string.Equals(cache.PowerState, "active", StringComparison.OrdinalIgnoreCase);
            var primary = string.Equals(cache.PrimaryState, "primary", StringComparison.OrdinalIgnoreCase);
            return metaHmd && powered && primary;
        }

        if (cache?.IsUsingAirLink == false
            && cache is not null
            && LooksConnected(cache.ConnectionState))
        {
            // Wired Link: USB present and/or live audio/rd (covers connect before audio switches).
            return usbPresent || audioLink || LooksConnected(cache.RdConnectionState) || metaHmd;
        }

        // Transport unknown — audio or EnumHmd paired with a connected DeviceCache line.
        if ((audioLink || metaHmd) && CacheShowsConnectedLine(cache))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// DeviceCache says Meta Link is actually streaming — not Wi‑Fi auto-connect / charging ghosts.
    /// Steam Link usually leaves operationalState=inoperable while vrserver runs.
    /// </summary>
    private static bool LooksLikeLiveMetaLinkStream(HeadsetCacheEntry? cache)
    {
        if (cache is null)
        {
            return false;
        }

        if (string.Equals(cache.OperationalState, "inoperable", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var line = LooksConnected(cache.ConnectionState) || LooksConnected(cache.RdConnectionState);
        if (!line)
        {
            return false;
        }

        if (cache.IsUsingAirLink == true)
        {
            return string.Equals(cache.OperationalState, "operable", StringComparison.OrdinalIgnoreCase)
                   || LooksConnected(cache.RdConnectionState);
        }

        return string.Equals(cache.OperationalState, "operable", StringComparison.OrdinalIgnoreCase)
               || LooksConnected(cache.RdConnectionState);
    }

    private static bool CacheShowsConnectedLine(HeadsetCacheEntry? cache)
    {
        if (cache is null)
        {
            return false;
        }

        return LooksConnected(cache.ConnectionState) || LooksConnected(cache.RdConnectionState);
    }

    private static bool LooksLikeActiveMetaSession(
        HeadsetCacheEntry? cache,
        bool metaHmd,
        bool audioLink,
        bool steamVrRunning = false,
        bool virtualDesktopRunning = false)
    {
        if (LooksLikeStrongMetaSession(cache, metaHmd, audioLink, steamVrRunning, virtualDesktopRunning))
        {
            return true;
        }

        if (cache is null)
        {
            return false;
        }

        // "connected" + inoperable is a failed / half Link session — do not treat as healthy.
        if (string.Equals(cache.OperationalState, "inoperable", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (IsConnectedState(cache.ConnectionState, cache.RdConnectionState))
        {
            return true;
        }

        // Air Link can lag connectionState while truly streaming — require primary (not alternate)
        // plus operable/active. "alternate" + sticky isUsingAirLink is common while charging / off.
        var operable = string.Equals(cache.OperationalState, "operable", StringComparison.OrdinalIgnoreCase);
        var powered = string.Equals(cache.PowerState, "active", StringComparison.OrdinalIgnoreCase);
        var primary = string.Equals(cache.PrimaryState, "primary", StringComparison.OrdinalIgnoreCase);
        if (operable && powered && primary)
        {
            return true;
        }

        return false;
    }

    private VrConnectionStatus? TryDescribeBrokenMetaSession(
        HeadsetCacheEntry? cache,
        bool usb,
        bool metaHmd,
        bool steamVr,
        bool virtualDesktop)
    {
        if (cache is null)
        {
            return null;
        }

        var inoperable = string.Equals(cache.OperationalState, "inoperable", StringComparison.OrdinalIgnoreCase);
        var connectedish = IsConnectedState(cache.ConnectionState, cache.RdConnectionState)
                           || string.Equals(cache.PrimaryState, "primary", StringComparison.OrdinalIgnoreCase);
        if (!inoperable || !connectedish)
        {
            return null;
        }

        var air = cache.IsUsingAirLink == true;
        return new VrConnectionStatus
        {
            Kind = air ? VrConnectionKind.MetaAirLink : VrConnectionKind.MetaWiredLink,
            Summary = air
                ? "Meta Air Link — auto-connect / not streaming"
                : "Meta wired Link — auto-connect / not streaming",
            Detail =
                $"DeviceCache connectionState={cache.ConnectionState}; operationalState=inoperable; "
                + $"rdConnectionState={cache.RdConnectionState}. "
                + "Normal when the headset is on Wi‑Fi without opening Link (or after a failed Link init).",
            SessionActive = false,
            IsUsingAirLink = cache.IsUsingAirLink,
            HeadsetSerial = cache.SerialNumber,
            DeviceCacheConnectionState = cache.ConnectionState,
            UsbHeadsetPresent = usb,
            MetaHmdReported = metaHmd,
            SteamVrRunning = steamVr,
            VirtualDesktopRunning = virtualDesktop
        };
    }

    private VrConnectionStatus ClassifyMetaSession(
        HeadsetCacheEntry? cache,
        bool usb,
        bool metaHmd,
        bool steamVr,
        bool virtualDesktop,
        bool sessionActive,
        bool metaLinkStreaming)
    {
        // Meta's own flag — primary signal for Air vs wired.
        if (cache?.IsUsingAirLink == true)
        {
            return new VrConnectionStatus
            {
                Kind = VrConnectionKind.MetaAirLink,
                Summary = "Meta Air Link",
                Detail = BuildMetaDetail(cache, usb, "wireless Air Link (isUsingAirLink=true)"),
                SessionActive = sessionActive,
                MetaLinkStreaming = metaLinkStreaming,
                IsUsingAirLink = true,
                HeadsetSerial = cache.SerialNumber,
                DeviceCacheConnectionState = cache.ConnectionState,
                UsbHeadsetPresent = usb,
                MetaHmdReported = metaHmd,
                SteamVrRunning = steamVr,
                VirtualDesktopRunning = virtualDesktop
            };
        }

        if (cache?.IsUsingAirLink == false)
        {
            return new VrConnectionStatus
            {
                Kind = VrConnectionKind.MetaWiredLink,
                Summary = "Meta wired Link",
                Detail = BuildMetaDetail(cache, usb, "wired Link (isUsingAirLink=false)"),
                SessionActive = sessionActive,
                MetaLinkStreaming = metaLinkStreaming,
                IsUsingAirLink = false,
                HeadsetSerial = cache.SerialNumber,
                DeviceCacheConnectionState = cache.ConnectionState,
                UsbHeadsetPresent = usb,
                MetaHmdReported = metaHmd,
                SteamVrRunning = steamVr,
                VirtualDesktopRunning = virtualDesktop
            };
        }

        // Cache missing the flag — fall back to USB presence.
        if (usb)
        {
            return new VrConnectionStatus
            {
                Kind = VrConnectionKind.MetaWiredLink,
                Summary = "Meta wired Link (USB heuristic)",
                Detail = "Meta HMD session + Oculus USB device; DeviceCache isUsingAirLink unavailable",
                SessionActive = sessionActive,
                MetaLinkStreaming = metaLinkStreaming,
                UsbHeadsetPresent = true,
                MetaHmdReported = metaHmd,
                SteamVrRunning = steamVr,
                VirtualDesktopRunning = virtualDesktop,
                HeadsetSerial = cache?.SerialNumber,
                DeviceCacheConnectionState = cache?.ConnectionState
            };
        }

        return new VrConnectionStatus
        {
            Kind = VrConnectionKind.MetaLinkUnknownTransport,
            Summary = "Meta Link (transport unknown)",
            Detail = "Meta HMD session active but DeviceCache isUsingAirLink unavailable and no Oculus USB VID",
            SessionActive = sessionActive,
            MetaLinkStreaming = metaLinkStreaming,
            UsbHeadsetPresent = false,
            MetaHmdReported = metaHmd,
            SteamVrRunning = steamVr,
            VirtualDesktopRunning = virtualDesktop,
            HeadsetSerial = cache?.SerialNumber,
            DeviceCacheConnectionState = cache?.ConnectionState
        };
    }

    private static string BuildMetaDetail(HeadsetCacheEntry cache, bool usb, string primary)
    {
        var parts = new List<string>
        {
            primary,
            $"connectionState={cache.ConnectionState ?? "—"}",
            $"rdConnectionState={cache.RdConnectionState ?? "—"}",
            $"operationalState={cache.OperationalState ?? "—"}",
            $"primary={cache.PrimaryState ?? "—"}",
            $"power={cache.PowerState ?? "—"}",
            usb
                ? "Oculus USB VID present (often charge/ADB cable — does not mean wired Link)"
                : "no Oculus USB VID"
        };
        if (!string.IsNullOrWhiteSpace(cache.SerialNumber))
        {
            parts.Add($"serial={cache.SerialNumber}");
        }

        return string.Join("; ", parts);
    }

    private bool MetaHmdReported()
    {
        try
        {
            if (!_app.DebugTool.IsAvailable)
            {
                return false;
            }

            return _app.DebugTool.EnumerateHeadsets().Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private bool IsProcessRunning(string name)
    {
        var now = DateTime.UtcNow.Ticks;
        lock (_cacheLock)
        {
            if (_processCache.TryGetValue(name, out var cached) && now - cached.Ticks < ProcessCacheTicks)
            {
                return cached.Running;
            }
        }

        bool running;
        try
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                running = processes.Length > 0;
            }
            finally
            {
                foreach (var process in processes)
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            running = false;
        }

        lock (_cacheLock)
        {
            _processCache[name] = (running, DateTime.UtcNow.Ticks);
        }

        return running;
    }

    private static bool IsConnectedState(string? connectionState, string? rdConnectionState)
    {
        return LooksConnected(connectionState) || LooksConnected(rdConnectionState);
    }

    private static bool LooksConnected(string? state)
    {
        return string.Equals(state?.Trim(), "connected", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsOculusUsbPresent()
    {
        var now = DateTime.UtcNow.Ticks;
        lock (_cacheLock)
        {
            if (_cachedUsbPresent is not null && now - _cachedUsbTicks < UsbCacheTicks)
            {
                return _cachedUsbPresent.Value;
            }
        }

        var present = IsOculusUsbPresentCore();
        lock (_cacheLock)
        {
            _cachedUsbPresent = present;
            _cachedUsbTicks = DateTime.UtcNow.Ticks;
        }

        return present;
    }

    private static bool IsOculusUsbPresentCore()
    {
        try
        {
            using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            if (usb is null)
            {
                return false;
            }

            foreach (var vid in usb.GetSubKeyNames())
            {
                if (!OculusUsbVidPrefixes.Any(prefix =>
                        vid.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                using var vidKey = usb.OpenSubKey(vid);
                if (vidKey is null)
                {
                    continue;
                }

                foreach (var instance in vidKey.GetSubKeyNames())
                {
                    using var inst = vidKey.OpenSubKey(instance);
                    if (inst is null)
                    {
                        continue;
                    }

                    var configFlags = inst.GetValue("ConfigFlags") as int? ?? 0;
                    if ((configFlags & 0x2) != 0)
                    {
                        continue;
                    }

                    return true;
                }
            }
        }
        catch
        {
            // Registry may be restricted on some systems.
        }

        return false;
    }

    private static HeadsetCacheEntry? ReadHeadsetCache()
    {
        try
        {
            if (!File.Exists(DeviceCachePath))
            {
                return null;
            }

            // Share with the Meta client — exclusive OpenRead can fail while DeviceCache is updating.
            using var stream = new FileStream(
                DeviceCachePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);
            var entry = ParseHeadsetCache(doc.RootElement);
            SensitiveIdentifiers.RegisterHeadsetSerial(entry?.SerialNumber);
            return entry;
        }
        catch
        {
            return null;
        }
    }

    internal static HeadsetCacheEntry? ParseHeadsetCache(JsonElement root)
    {
        if (!root.TryGetProperty("devices", out var devices)
            || devices.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        HeadsetCacheEntry? best = null;
        var bestEvidence = -1;
        foreach (var device in devices.EnumerateArray())
        {
            if (!device.TryGetProperty("type", out var typeEl)
                || !string.Equals(typeEl.GetString(), "headset", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var entry = new HeadsetCacheEntry
            {
                SerialNumber = GetString(device, "serialNumber") ?? GetString(device, "id"),
                ConnectionState = GetString(device, "connectionState"),
                RdConnectionState = GetString(device, "rdConnectionState"),
                IsUsingAirLink = GetBool(device, "isUsingAirLink"),
                LastSeenAt = GetInt64(device, "lastSeenAt") ?? 0,
                SupportsOculusLink = GetBool(device, "supportsOculusLink"),
                PowerState = GetString(device, "powerState"),
                OperationalState = GetString(device, "operationalState"),
                PrimaryState = GetString(device, "primaryState")
            };

            // Select by the same evidence used by the transport classifier first.
            // A newer idle/weak entry must not hide a live Link headset and make
            // SteamVR over Link fall through to the non-Meta write guard.
            var evidence = LooksLikeLiveMetaLinkStream(entry) ? 2
                : LooksLikeActiveMetaSession(entry, metaHmd: false, audioLink: false) ? 1 : 0;
            if (best is null || evidence > bestEvidence
                || (evidence == bestEvidence && entry.LastSeenAt > best.LastSeenAt))
            {
                best = entry;
                bestEvidence = evidence;
            }
        }

        return best;
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static bool? GetBool(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p))
        {
            return null;
        }

        return p.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static long? GetInt64(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p))
        {
            return null;
        }

        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var n))
        {
            return n;
        }

        return null;
    }

    internal sealed class HeadsetCacheEntry
    {
        public string? SerialNumber { get; init; }
        public string? ConnectionState { get; init; }
        public string? RdConnectionState { get; init; }
        public bool? IsUsingAirLink { get; init; }
        public long LastSeenAt { get; init; }
        public bool? SupportsOculusLink { get; init; }
        public string? PowerState { get; init; }
        public string? OperationalState { get; init; }
        public string? PrimaryState { get; init; }
    }
}
