using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

internal sealed record LinkStartupApplyPreflightResult(
    bool CanApplyLinkSettings,
    bool ShouldSaveResolvedSettings,
    LinkSettings ResolvedSettings,
    string? Summary);

/// <summary>
/// Reads and writes Quest Link / Air Link overrides in the Meta RemoteHeadset registry hive.
/// Persistence verification is separate from runtime/headset verification (see docs/ODT-REGISTRY.md).
/// </summary>
public sealed class LinkSettingsService
{
    public const string RegistryPath = @"Software\Oculus\RemoteHeadset";

    // ODT registry mappings and verification scope are documented in docs/ODT-REGISTRY.md.
    private const string BitrateValue = "BitrateMbps";
    private const string EncodeWidthOdtValue = "EncodeWidth";
    private const string EncodeWidthRuntimeValue = "EncodeResolutionWidth";
    private const string HevcValue = "HEVC";
    private const string NumSlicesValue = "NumSlices";
    private const string SharpeningValue = "LinkSharpeningEnabled";
    private const string DistortionValue = "DistortionCurve";
    private const string DynamicBitrateValue = "DBR";
    private const string DynamicBitrateMaxValue = "DBRMax";
    private const string DynamicBitrateOffsetValue = "DBROffsetMbps";
    private const string MobileAswValue = "MobileASWMode";

    // Observed on Meta Horizon Link 210.0.0.99.541 (2026-11-29): the values an elevated ODT left
    // for H.264 and for sliced encoding On. See docs/investigations/2026-11-29-air-link-stability-workaround.md.
    internal const int ObservedHevcH264Value = 0;
    internal const int ObservedNumSlicesOnValue = 5;

    private readonly ILinkSettingsRegistry _registry;

    public LinkSettingsService() : this(new LinkSettingsRegistry()) { }

    public LinkSettingsService(ILinkSettingsRegistry registry) => _registry = registry;

    public LinkSettings? LastApplied { get; private set; }
    public LinkApplyResult? LastResult { get; private set; }

    internal LinkStartupApplyPreflightResult PreflightStartupLinkApply(LinkSettings saved)
    {
        try
        {
            var resolved = PreserveExternalHighBitratesForStartup(saved, ReadCurrent(), out var summary);
            return new LinkStartupApplyPreflightResult(
                CanApplyLinkSettings: true,
                ShouldSaveResolvedSettings: summary is not null,
                ResolvedSettings: resolved,
                Summary: summary);
        }
        catch (Exception ex)
        {
            return new LinkStartupApplyPreflightResult(
                CanApplyLinkSettings: false,
                ShouldSaveResolvedSettings: false,
                ResolvedSettings: saved,
                Summary: "Skipped startup Link apply because existing ODT Link bitrate/DBRMax could not be checked: "
                         + ex.Message
                         + ". This avoids overwriting an unknown high ODT value.");
        }
    }

    internal static LinkSettings PreserveExternalHighBitratesForStartup(
        LinkSettings saved,
        LinkSettings current,
        out string? summary)
    {
        summary = null;
        var preserveBitrate = ShouldPreserveExternalHighBitrate(saved.BitrateMbps, current.BitrateMbps);
        var preserveDynamicMax = ShouldPreserveExternalHighBitrate(saved.DynamicBitrateMax, current.DynamicBitrateMax);
        if (!preserveBitrate && !preserveDynamicMax)
        {
            return saved;
        }

        var merged = saved.Clone();
        var fields = new List<string>();
        if (preserveBitrate)
        {
            merged.BitrateMbps = current.BitrateMbps;
            fields.Add($"bitrate {current.BitrateMbps} Mbps");
        }

        if (preserveDynamicMax)
        {
            merged.DynamicBitrateMax = current.DynamicBitrateMax;
            fields.Add($"DBR max {current.DynamicBitrateMax} Mbps");
        }

        merged.PresetName = "Custom";
        summary = "Preserved existing ODT Link " + string.Join(" and ", fields)
                  + " instead of applying the older saved baseline.";
        return merged;
    }

    private static bool ShouldPreserveExternalHighBitrate(int saved, int current) =>
        current > LinkSettings.LegacyBitratePresetCeilingMbps
        && saved <= LinkSettings.LegacyBitratePresetCeilingMbps;

    public LinkSettings ReadCurrent()
    {
        using var key = _registry.Open(writable: false);
        return ReadCurrent(key);
    }

    /// <summary>Stored Link overrides and whether the registry key exists at all (read-only).</summary>
    public bool TryReadStored(out LinkSettings stored)
    {
        using var key = _registry.Open(writable: false);
        stored = ReadCurrent(key);
        return key is not null;
    }

    private static LinkSettings ReadCurrent(ILinkSettingsRegistryKey? key)
    {
        if (key is null)
        {
            return new LinkSettings();
        }

        // ODT edits EncodeWidth only. An explicit zero must also beat a stale legacy alias.
        var encodeWidth = key.GetValue(EncodeWidthOdtValue) is int odtWidth
            ? odtWidth
            : ReadDword(key, EncodeWidthRuntimeValue);

        return new LinkSettings
        {
            BitrateMbps = ReadDword(key, BitrateValue),
            EncodeResolutionWidth = encodeWidth,
            Codec = ReadCodec(key),
            SlicedEncoding = ReadSlicedEncoding(key),
            DistortionCurvature = ReadDistortion(key),
            EncodeDynamicBitrate = ReadDynamicBitrate(key),
            DynamicBitrateMax = ReadDword(key, DynamicBitrateMaxValue),
            DynamicBitrateOffsetMbps = ReadDword(key, DynamicBitrateOffsetValue),
            MobileAsw = ReadMobileAsw(key),
            Sharpening = key.GetValue(SharpeningValue) switch
            {
                1 => LinkSharpeningMode.Disabled,
                2 => LinkSharpeningMode.Normal,
                3 => LinkSharpeningMode.Quality,
                _ => LinkSharpeningMode.Default
            }
        };
    }

    public LinkApplyResult Apply(LinkSettings settings, bool deleteUnsetOverrides = false)
    {
        try
        {
            using var key = new LinkRegistryWriteBatch(_registry.Open(writable: true)
                            ?? throw new InvalidOperationException($"Could not open HKCU\\{RegistryPath}."));

            WriteAll(key, settings, deleteUnsetOverrides);

            using var readBack = _registry.Open(writable: false);
            var mismatches = key.Verify(readBack);
            var current = ReadCurrent(readBack);
            var verified = mismatches.Count == 0;
            LastApplied = verified ? settings.Clone() : null;
            LastResult = new LinkApplyResult
            {
                Succeeded = verified,
                Written = settings.Clone(),
                Current = current,
                Mismatches = mismatches,
                Summary = verified
                    ? $"Verified Link registry overrides in HKCU\\{RegistryPath}: {current.Describe()}. "
                      + "ODT/runtime application is not verified by this read-back. Reopen ODT; reconnect Link or restart OVRService if needed."
                    : $"Link registry verification failed in HKCU\\{RegistryPath}: {string.Join("; ", mismatches)}. "
                      + "Some overrides may have changed; refresh before retrying."
            };
            SessionFlightRecorder.Mutation(
                "link-registry",
                verified ? "WRITE" : "WRITE-FAILED",
                $"bitrate={settings.BitrateMbps} dbr={settings.EncodeDynamicBitrate} dbrMax={settings.DynamicBitrateMax} "
                + $"encodeWidth={settings.EncodeResolutionWidth} codec={settings.Codec} sliced={settings.SlicedEncoding} "
                + $"verified={verified} current={current.Describe()}",
                nameof(LinkSettingsService));
            return LastResult;
        }
        catch (Exception ex)
        {
            LastApplied = null;
            // Do not repeat a failing registry read in the error handler.
            LastResult = new LinkApplyResult
            {
                Succeeded = false,
                Summary = $"Could not write/verify Link registry overrides in HKCU\\{RegistryPath}: {ex.Message}. Some overrides may have changed."
            };
            SessionFlightRecorder.Mutation(
                "link-registry",
                "WRITE-FAILED",
                LastResult.Summary,
                nameof(LinkSettingsService));
            return LastResult;
        }
    }

    /// <summary>
    /// Read-only check that the registry still holds what a global-defaults apply of
    /// <paramref name="expected"/> leaves behind (deleted overrides must be absent). Used after an
    /// OVRService restart to detect values that reverted. Writes nothing.
    /// </summary>
    public LinkApplyResult VerifyStored(LinkSettings expected)
    {
        try
        {
            using var plan = new LinkRegistryWriteBatch(new ExpectedStateKey());
            WriteAll(plan, expected, deleteUnsetOverrides: true);
            using var readBack = _registry.Open(writable: false);
            var mismatches = plan.Verify(readBack);
            var current = ReadCurrent(readBack);
            var verified = mismatches.Count == 0;
            return new LinkApplyResult
            {
                Succeeded = verified,
                Written = expected.Clone(),
                Current = current,
                Mismatches = mismatches,
                Summary = verified
                    ? $"Registry read-back still matches the saved Link settings in HKCU\\{RegistryPath}: {current.Describe()}."
                    : $"Registry read-back no longer matches the saved Link settings in HKCU\\{RegistryPath}: {string.Join("; ", mismatches)}."
            };
        }
        catch (Exception ex)
        {
            return new LinkApplyResult
            {
                Succeeded = false,
                Summary = $"Could not read Link registry overrides in HKCU\\{RegistryPath} to verify them: {ex.Message}."
            };
        }
    }

    public string DescribeRegistryStatus()
    {
        try
        {
            using var key = _registry.Open(writable: false);
            return key is null
                ? $"Registry key HKCU\\{RegistryPath} was not found yet."
                : $"Stored Link registry overrides: {ReadCurrent(key).Describe()}. Runtime state is not queried.";
        }
        catch (Exception ex)
        {
            return $"Could not read Link registry overrides: {ex.Message}";
        }
    }

    private static void WriteAll(ILinkSettingsRegistryKey key, LinkSettings settings, bool deleteUnsetOverrides)
    {
        WriteOrClear(key, BitrateValue, settings.BitrateMbps, deleteUnsetOverrides);
        WriteEncodeWidth(key, settings.EncodeResolutionWidth, deleteUnsetOverrides);

        WriteCodec(key, settings.Codec, deleteUnsetOverrides);
        WriteSlicedEncoding(key, settings.SlicedEncoding, deleteUnsetOverrides);
        WriteDistortion(key, settings.DistortionCurvature, deleteUnsetOverrides);
        WriteDynamicBitrate(key, settings.EncodeDynamicBitrate, deleteUnsetOverrides);
        WriteOrClear(key, DynamicBitrateMaxValue, settings.DynamicBitrateMax, deleteUnsetOverrides);
        WriteOrClear(key, DynamicBitrateOffsetValue, settings.DynamicBitrateOffsetMbps, deleteUnsetOverrides, allowNegative: true);
        WriteMobileAsw(key, settings.MobileAsw, deleteUnsetOverrides);
        WriteSharpening(key, settings.Sharpening, deleteUnsetOverrides);
    }

    private static LinkCodecMode ReadCodec(ILinkSettingsRegistryKey key)
    {
        // An absent value cannot be told apart from the delete-only H.264 choice; report Default.
        // Absence must be checked first because ReadDword reports a missing value as 0.
        if (key.GetValue(HevcValue) is not (int or long))
        {
            return LinkCodecMode.Default;
        }

        return ReadDword(key, HevcValue) switch
        {
            1 => LinkCodecMode.Hevc,
            ObservedHevcH264Value => LinkCodecMode.H264Explicit,
            _ => LinkCodecMode.Default
        };
    }

    private static SlicedEncodingMode ReadSlicedEncoding(ILinkSettingsRegistryKey key) => ReadDword(key, NumSlicesValue) switch
    {
        1 => SlicedEncodingMode.Disabled,
        ObservedNumSlicesOnValue => SlicedEncodingMode.Enabled,
        // Other slice counts were not observed; leave them as Meta controlled.
        _ => SlicedEncodingMode.Default
    };

    private static DistortionCurvature ReadDistortion(ILinkSettingsRegistryKey key)
    {
        if (key.GetValue(DistortionValue) is not int value)
        {
            return DistortionCurvature.Default;
        }

        return value switch
        {
            0 => DistortionCurvature.Low,
            1 => DistortionCurvature.High,
            _ => DistortionCurvature.Default
        };
    }

    private static EncodeDynamicBitrateMode ReadDynamicBitrate(ILinkSettingsRegistryKey key)
    {
        if (key.GetValue(DynamicBitrateValue) is not int value)
        {
            return EncodeDynamicBitrateMode.Default;
        }

        return value switch
        {
            0 => EncodeDynamicBitrateMode.Disabled,
            1 => EncodeDynamicBitrateMode.Enabled,
            _ => EncodeDynamicBitrateMode.Default
        };
    }

    private static MobileAswMode ReadMobileAsw(ILinkSettingsRegistryKey key)
    {
        if (key.GetValue(MobileAswValue) is not int value)
        {
            return MobileAswMode.Default;
        }

        return value switch
        {
            0 => MobileAswMode.Disabled,
            1 => MobileAswMode.Enabled,
            _ => MobileAswMode.Default
        };
    }

    private static void WriteEncodeWidth(ILinkSettingsRegistryKey key, int width, bool deleteWhenZero)
    {
        if (width > 0)
        {
            key.SetValue(EncodeWidthOdtValue, width);
            key.SetValue(EncodeWidthRuntimeValue, width);
            return;
        }

        if (deleteWhenZero)
        {
            key.DeleteValue(EncodeWidthOdtValue);
            key.DeleteValue(EncodeWidthRuntimeValue);
        }
        else
        {
            WriteOrClear(key, EncodeWidthOdtValue, 0, deleteWhenZero: false);
            WriteOrClear(key, EncodeWidthRuntimeValue, 0, deleteWhenZero: false);
        }
    }

    private static void WriteCodec(ILinkSettingsRegistryKey key, LinkCodecMode codec, bool deleteWhenDefault)
    {
        switch (codec)
        {
            case LinkCodecMode.Hevc:
                key.SetValue(HevcValue, 1);
                break;
            case LinkCodecMode.H264:
                // Deletion is the observed way ODT returns to Default. This mode never writes HEVC=0,
                // so users who already chose it keep exactly the writes they had.
                key.DeleteValue(HevcValue);
                break;
            case LinkCodecMode.H264Explicit:
                key.SetValue(HevcValue, ObservedHevcH264Value);
                break;
            default:
                if (deleteWhenDefault)
                {
                    key.DeleteValue(HevcValue);
                }

                break;
        }
    }

    private static void WriteSlicedEncoding(ILinkSettingsRegistryKey key, SlicedEncodingMode mode, bool deleteWhenDefault)
    {
        switch (mode)
        {
            case SlicedEncodingMode.Disabled:
                key.SetValue(NumSlicesValue, 1);
                break;
            case SlicedEncodingMode.Enabled:
                key.SetValue(NumSlicesValue, ObservedNumSlicesOnValue);
                break;
            default:
                if (deleteWhenDefault)
                {
                    key.DeleteValue(NumSlicesValue);
                }

                break;
        }
    }

    private static void WriteDistortion(ILinkSettingsRegistryKey key, DistortionCurvature curvature, bool deleteWhenDefault)
    {
        switch (curvature)
        {
            case DistortionCurvature.Low:
                key.SetValue(DistortionValue, 0);
                break;
            case DistortionCurvature.High:
                key.SetValue(DistortionValue, 1);
                break;
            default:
                if (deleteWhenDefault)
                {
                    key.DeleteValue(DistortionValue);
                }

                break;
        }
    }

    private static void WriteDynamicBitrate(ILinkSettingsRegistryKey key, EncodeDynamicBitrateMode mode, bool deleteWhenDefault)
    {
        switch (mode)
        {
            case EncodeDynamicBitrateMode.Disabled:
                key.SetValue(DynamicBitrateValue, 0);
                break;
            case EncodeDynamicBitrateMode.Enabled:
                key.SetValue(DynamicBitrateValue, 1);
                break;
            default:
                if (deleteWhenDefault)
                {
                    key.DeleteValue(DynamicBitrateValue);
                }

                break;
        }
    }

    private static void WriteMobileAsw(ILinkSettingsRegistryKey key, MobileAswMode mode, bool deleteWhenDefault)
    {
        switch (mode)
        {
            case MobileAswMode.Disabled:
                key.SetValue(MobileAswValue, 0);
                break;
            case MobileAswMode.Enabled:
                key.SetValue(MobileAswValue, 1);
                break;
            default:
                if (deleteWhenDefault)
                {
                    key.DeleteValue(MobileAswValue);
                }

                break;
        }
    }

    private static void WriteSharpening(ILinkSettingsRegistryKey key, LinkSharpeningMode sharpening, bool deleteWhenDefault)
    {
        switch (sharpening)
        {
            case LinkSharpeningMode.Disabled:
                key.SetValue(SharpeningValue, 1);
                break;
            case LinkSharpeningMode.Normal:
                key.SetValue(SharpeningValue, 2);
                break;
            case LinkSharpeningMode.Quality:
                key.SetValue(SharpeningValue, 3);
                break;
            default:
                if (deleteWhenDefault)
                {
                    key.DeleteValue(SharpeningValue);
                }

                break;
        }
    }

    private static int ReadDword(ILinkSettingsRegistryKey key, string name)
    {
        return key.GetValue(name) switch
        {
            int value => value,
            long value => (int)value,
            _ => 0
        };
    }

    private static void WriteOrClear(ILinkSettingsRegistryKey key, string name, int value, bool deleteWhenZero, bool allowNegative = false)
    {
        if (value > 0 || allowNegative && value < 0)
        {
            key.SetValue(name, value);
            return;
        }

        if (deleteWhenZero)
        {
            key.DeleteValue(name);
        }
        else if (key.GetValue(name) is not null)
        {
            key.SetValue(name, 0);
        }
    }
}
