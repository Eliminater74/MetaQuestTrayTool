using System.Text;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Diagnostics;

/// <summary>Inputs for <see cref="PersistentOverrideReport"/>, all read without changing anything.</summary>
/// <param name="LinkKeyPresent">HKCU\Software\Oculus\RemoteHeadset exists.</param>
/// <param name="StoredLink">Values currently stored there (what Meta Link / Air Link read every session).</param>
/// <param name="OwnedHeadsetProperties">debug.* properties the tray wrote and still tracks (recovery journal).</param>
/// <param name="JournalCorrupt">The recovery journal exists but cannot be read.</param>
/// <param name="PreventDashLaunch">PreventDashLaunch registry value is set.</param>
/// <param name="CoreChannel">Meta CoreChannel registry value, if set.</param>
/// <param name="OpenXr">Active OpenXR runtime description.</param>
public sealed record PersistentOverrideInputs(
    bool LinkKeyPresent,
    LinkSettings StoredLink,
    IReadOnlyDictionary<string, string> OwnedHeadsetProperties,
    bool JournalCorrupt,
    bool PreventDashLaunch,
    string? CoreChannel,
    string OpenXr);

/// <summary>
/// Phase 4 (PERSIST-001): what the tray can leave in effect after it closes, and how each item can show up in the
/// headset. Written for "shaky visuals even with the tray closed": it lists stored state and its possible effect, and
/// says plainly that it does not prove a cause. Read-only; included in support bundles.
/// </summary>
public static class PersistentOverrideReport
{
    public static string Build(PersistentOverrideInputs inputs)
    {
        var text = new StringBuilder();
        text.AppendLine("Persistent overrides (still in effect with the tray closed)");
        text.AppendLine("This lists what the tray can leave behind and how it can show in the headset. It does not prove a cause:");
        text.AppendLine("unstable or shaky images with the tray closed can also come from Wi-Fi interference, encoder or GPU load,");
        text.AppendLine("SteamVR Motion Smoothing, Steam Link's own settings, or the headset's own settings.");
        text.AppendLine();

        text.AppendLine("Meta Link / Air Link encoder (HKCU\\Software\\Oculus\\RemoteHeadset; read by every Meta Link session, not by Steam Link):");
        var link = LinkFindings(inputs);
        foreach (var line in link)
        {
            text.AppendLine("  - " + line);
        }

        text.AppendLine();
        text.AppendLine("Headset debug properties this tray wrote and still tracks (they last until the headset reboots and affect every");
        text.AppendLine("streaming app, Steam Link included):");
        foreach (var line in HeadsetFindings(inputs))
        {
            text.AppendLine("  - " + line);
        }

        text.AppendLine();
        text.AppendLine("Runtime selection:");
        text.AppendLine($"  - PreventDashLaunch: {(inputs.PreventDashLaunch ? "set (Meta Dash is blocked; SteamVR is expected over Meta Link)" : "not set")}");
        text.AppendLine($"  - CoreChannel: {(string.IsNullOrWhiteSpace(inputs.CoreChannel) ? "not set" : inputs.CoreChannel)}");
        text.AppendLine($"  - {inputs.OpenXr}");
        text.AppendLine();
        text.AppendLine("Not persistent: Oculus Debug Tool settings (supersampling, ASW, FOV, mip options) last only until OVRService restarts.");
        text.AppendLine("Custom ADB commands you added run as written and are not tracked here.");
        return text.ToString().TrimEnd();
    }

    internal static IReadOnlyList<string> LinkFindings(PersistentOverrideInputs inputs)
    {
        if (!inputs.LinkKeyPresent)
        {
            return ["No Link registry key: Meta uses its own defaults."];
        }

        var s = inputs.StoredLink;
        var lines = new List<string>();
        if (s.BitrateMbps > 0)
        {
            lines.Add($"Fixed bitrate {s.BitrateMbps} Mbps. On Air Link a bitrate above what the Wi-Fi link sustains shows as stutter, "
                      + "blocky frames or judder. Quest Link page: set Bitrate to Default to remove it.");
        }

        if (s.EncodeDynamicBitrate == EncodeDynamicBitrateMode.Disabled)
        {
            lines.Add("Dynamic bitrate disabled: the encoder cannot back off when Wi-Fi quality drops.");
        }

        if (s.EncodeResolutionWidth > 0)
        {
            lines.Add($"Encode width {s.EncodeResolutionWidth}. Higher widths raise encoder and headset decoder load; dropped frames show as judder.");
        }

        if (s.MobileAsw != MobileAswMode.Default)
        {
            lines.Add($"Mobile ASW forced ({s.MobileAsw}). ASW warping can look like wobble around edges and hands when the frame rate drops.");
        }

        if (s.SlicedEncoding == SlicedEncodingMode.Disabled)
        {
            lines.Add("Sliced encoding off (NumSlices=1): higher latency.");
        }
        else if (s.SlicedEncoding == SlicedEncodingMode.Enabled)
        {
            lines.Add("Sliced encoding on (NumSlices=5), the value Oculus Debug Tool wrote for On on a tested install.");
        }

        if (s.Codec == LinkCodecMode.Hevc)
        {
            lines.Add("HEVC codec forced.");
        }
        else if (s.Codec == LinkCodecMode.H264Explicit)
        {
            lines.Add("H.264 codec forced (HEVC=0).");
        }

        if (ProfilePresetCatalog.IsAirLinkStabilityLink(s))
        {
            lines.Add($"These match the {ProfilePresetCatalog.AirLinkStabilityName} preset (optional troubleshooting configuration).");
        }

        if (s.DistortionCurvature != DistortionCurvature.Default || s.Sharpening != LinkSharpeningMode.Default)
        {
            lines.Add($"Distortion curve {s.DistortionCurvature}, sharpening {s.Sharpening}: change how the image looks, not its stability.");
        }

        if (lines.Count == 0)
        {
            lines.Add("No encoder overrides stored (Meta defaults).");
        }

        return lines;
    }

    internal static IReadOnlyList<string> HeadsetFindings(PersistentOverrideInputs inputs)
    {
        if (inputs.JournalCorrupt)
        {
            return ["The recovery journal exists but cannot be read; reboot the headset to clear every debug property."];
        }

        if (inputs.OwnedHeadsetProperties.Count == 0)
        {
            return ["None tracked."];
        }

        var lines = new List<string>();
        foreach (var (name, value) in inputs.OwnedHeadsetProperties.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            lines.Add($"{name} = {value}{Effect(name)}");
        }

        lines.Add("Headset page → Reset live ADB overrides restores them; a headset reboot also clears them.");
        return lines;
    }

    private static string Effect(string name)
    {
        if (name.Contains("refreshRate", StringComparison.OrdinalIgnoreCase))
        {
            return " — a panel rate different from the streaming app's frame rate causes judder.";
        }

        if (name.Contains("cpuLevel", StringComparison.OrdinalIgnoreCase) || name.Contains("gpuLevel", StringComparison.OrdinalIgnoreCase))
        {
            return " — a pinned level overrides Horizon OS's own scaling; a low level can cause dropped frames.";
        }

        if (name.Contains("foveation", StringComparison.OrdinalIgnoreCase))
        {
            return " — changes peripheral sharpness.";
        }

        if (name.Contains("texture", StringComparison.OrdinalIgnoreCase))
        {
            return " — changes the headset's render resolution and decode/compositor load.";
        }

        return string.Empty;
    }
}
