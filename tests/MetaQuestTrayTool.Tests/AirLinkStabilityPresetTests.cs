using System.Text.Json;
using System.Text.Json.Serialization;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Diagnostics;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Air Link Stability (Workaround) global preset: catalog values, registry persistence and read-back,
/// zero-bitrate handling, the observed H.264 / sliced-encoding values, precedence, Steam Link isolation,
/// the OVRService restart guard, and settings serialization. Uses an in-memory registry only.
/// </summary>
public class AirLinkStabilityPresetTests
{
    // HKCU\Software\Oculus\RemoteHeadset as an elevated ODT left it on the 2026-11-29 test system
    // (owned values only; absent = not present).
    private static readonly Dictionary<string, int> ObservedKnownGoodRegistry = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EncodeWidth"] = 2912,
        ["EncodeResolutionWidth"] = 2912,
        ["HEVC"] = 0,
        ["NumSlices"] = 5,
        ["DistortionCurve"] = 0,
        ["DBR"] = 1,
        ["DBRMax"] = 150,
        ["LinkSharpeningEnabled"] = 2
    };

    private static readonly string[] OwnedValueNames =
    [
        "BitrateMbps", "EncodeWidth", "EncodeResolutionWidth", "HEVC", "NumSlices", "LinkSharpeningEnabled",
        "DistortionCurve", "DBR", "DBRMax", "DBROffsetMbps", "MobileASWMode"
    ];

    private static ProfilePreset Workaround =>
        ProfilePresetCatalog.Find(ProfilePresetCatalog.AirLinkStabilityId)
        ?? throw new InvalidOperationException("Workaround preset missing.");

    // ---- Availability and configuration values ----

    [Fact]
    public void WorkaroundIsAnOptionalGlobalPresetAfterTheExistingOnes()
    {
        var globals = ProfilePresetCatalog.GlobalPresets;
        Assert.Equal(
            new[]
            {
                "global-balanced", "global-performance", "global-quality", "global-sim", "global-competitive",
                ProfilePresetCatalog.AirLinkStabilityId
            },
            globals.Select(p => p.Id));
        Assert.Equal("Balanced", globals[0].Name);
        Assert.Equal("Air Link Stability (Workaround)", Workaround.Name);
        Assert.Equal(ProfilePresetKind.Global, Workaround.Kind);
        Assert.DoesNotContain(ProfilePresetCatalog.GamePresets, p => p.Id == ProfilePresetCatalog.AirLinkStabilityId);
        Assert.DoesNotContain(ProfilePresetCatalog.GameTemplates, p => p.Id == ProfilePresetCatalog.AirLinkStabilityId);
    }

    [Fact]
    public void WorkaroundCarriesTheTestedConfiguration()
    {
        var preset = Workaround;
        Assert.Equal(1.0, preset.Settings.SuperSampling);
        Assert.Equal(AswMode.Off, preset.Settings.AswMode);
        Assert.Equal(1.0, preset.Settings.FovMultiplierHorizontal);
        Assert.Equal(1.0, preset.Settings.FovMultiplierVertical);
        Assert.Equal(OpenXrRuntimeKind.Meta, preset.OpenXrRuntime);

        var link = preset.GlobalLink!;
        Assert.Equal(LinkCodecMode.H264Explicit, link.Codec);
        Assert.Equal(SlicedEncodingMode.Enabled, link.SlicedEncoding);
        Assert.Equal(2912, link.EncodeResolutionWidth);
        Assert.Equal(EncodeDynamicBitrateMode.Enabled, link.EncodeDynamicBitrate);
        Assert.Equal(150, link.DynamicBitrateMax);
        Assert.Equal(0, link.BitrateMbps);
        Assert.Equal(0, link.DynamicBitrateOffsetMbps);
        Assert.Equal(DistortionCurvature.Low, link.DistortionCurvature);
        Assert.Equal(LinkSharpeningMode.Normal, link.Sharpening);
        Assert.Equal(MobileAswMode.Default, link.MobileAsw);
        Assert.Equal(ProfilePresetCatalog.AirLinkStabilityName, link.PresetName);
    }

    [Fact]
    public void DescriptionAndTooltipDoNotPromiseAFix()
    {
        var preset = Workaround;
        Assert.Contains("shaking, juddering, stuttering, or unstable frame pacing", preset.Description);
        Assert.Contains("Results may vary", preset.Description);
        Assert.Contains("Quest 3 Air Link troubleshooting", preset.HoverText);
        Assert.Contains("eliminated the shaking on the tested system", preset.HoverText);
        Assert.Contains("results may vary", preset.HoverText);
        Assert.Contains("never selected automatically", preset.HoverText);
        foreach (var text in new[] { preset.Description, preset.HoverText })
        {
            Assert.DoesNotContain("guarantee", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("caused by", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void OnlyTheWorkaroundIsATroubleshootingPreset()
    {
        Assert.True(Workaround.IsTroubleshootingWorkaround);
        Assert.All(
            ProfilePresetCatalog.GlobalPresets.Where(p => p.Id != ProfilePresetCatalog.AirLinkStabilityId)
                .Concat(ProfilePresetCatalog.GamePresets)
                .Concat(ProfilePresetCatalog.GameTemplates),
            p => Assert.False(p.IsTroubleshootingWorkaround));
    }

    // ---- Application and persistence ----

    [Fact]
    public void ApplyingTheWorkaroundUpdatesSavedGlobalsOnly()
    {
        var settings = new AppSettings { ApplyLinkSettingsOnStart = false };
        settings.Profiles.Add(new GameProfile { Name = "DCS", ProcessName = "DCS", Link = new LinkProfileOverrides { BitrateMbps = 400 } });

        ProfilePresetCatalog.ApplyGlobalPreset(settings, Workaround);

        Assert.Equal(AswMode.Off, settings.DefaultGameSettings.AswMode);
        Assert.Equal(1.0, settings.DefaultGameSettings.SuperSampling);
        Assert.True(ProfilePresetCatalog.IsAirLinkStabilityLink(settings.LinkSettings));
        Assert.Equal(OpenXrRuntimeKind.Meta, settings.OpenXr.PreferredRuntime);
        Assert.False(settings.ApplyLinkSettingsOnStart);
        Assert.Equal(400, Assert.Single(settings.Profiles).Link.BitrateMbps);

        // The saved copy is independent of the catalog instance.
        settings.LinkSettings.DynamicBitrateMax = 999;
        Assert.Equal(150, Workaround.GlobalLink!.DynamicBitrateMax);
    }

    [Fact]
    public void WorkaroundReplacesTheBalancedRegistryStateWithTheObservedKnownGoodState()
    {
        var registry = new PresetRegistry();
        var service = new LinkSettingsService(registry);
        var balanced = ProfilePresetCatalog.Find("global-balanced")!.GlobalLink!;
        Assert.True(service.Apply(balanced, deleteUnsetOverrides: true).Succeeded);
        registry.Values["HEVC"] = 1;
        registry.Values["NumSlices"] = 1;
        registry.Values["DBROffsetMbps"] = 25;
        registry.Values["MobileASWMode"] = 1;
        registry.Values["inKpiReport"] = 0; // unrelated Meta value

        var result = service.Apply(Workaround.GlobalLink!, deleteUnsetOverrides: true);

        Assert.True(result.Succeeded, result.Summary);
        Assert.Empty(result.Mismatches);
        AssertOwnedRegistryEquals(ObservedKnownGoodRegistry, registry);
        Assert.Equal(0, registry.Values["inKpiReport"]);
        Assert.True(ProfilePresetCatalog.IsAirLinkStabilityLink(result.Current));
        Assert.Contains("ODT/runtime application is not verified", result.Summary);
    }

    [Fact]
    public void ReapplyingTheSavedWorkaroundAtStartupOrGameExitIsIdempotent()
    {
        var registry = new PresetRegistry();
        var service = new LinkSettingsService(registry);
        var settings = new AppSettings();
        ProfilePresetCatalog.ApplyGlobalPreset(settings, Workaround);

        Assert.True(service.Apply(settings.LinkSettings, deleteUnsetOverrides: true).Succeeded);
        var preflight = service.PreflightStartupLinkApply(settings.LinkSettings);
        Assert.True(preflight.CanApplyLinkSettings);
        Assert.False(preflight.ShouldSaveResolvedSettings);
        Assert.Same(settings.LinkSettings, preflight.ResolvedSettings);

        Assert.True(service.Apply(preflight.ResolvedSettings, deleteUnsetOverrides: true).Succeeded);
        AssertOwnedRegistryEquals(ObservedKnownGoodRegistry, registry);
    }

    [Fact]
    public void ObservedRegistryStateReadsBackAsTheWorkaround()
    {
        var registry = new PresetRegistry();
        foreach (var (name, value) in ObservedKnownGoodRegistry)
        {
            registry.Values[name] = value;
        }

        var current = new LinkSettingsService(registry).ReadCurrent();
        Assert.Equal(LinkCodecMode.H264Explicit, current.Codec);
        Assert.Equal(SlicedEncodingMode.Enabled, current.SlicedEncoding);
        Assert.True(ProfilePresetCatalog.IsAirLinkStabilityLink(current));
        Assert.Contains("codec H.264 (explicit HEVC=0)", current.Describe());
        Assert.Contains("sliced on (NumSlices=5)", current.Describe());
    }

    // ---- Zero encode bitrate override ----

    [Fact]
    public void ZeroBitrateIsAutomaticNot200()
    {
        Assert.Equal(0, Workaround.GlobalLink!.BitrateMbps);
        Assert.Equal(200, ProfilePresetCatalog.Find("global-balanced")!.GlobalLink!.BitrateMbps);

        var registry = new PresetRegistry();
        registry.Values["BitrateMbps"] = 200;
        var result = new LinkSettingsService(registry).Apply(Workaround.GlobalLink!, deleteUnsetOverrides: true);

        Assert.True(result.Succeeded);
        Assert.False(registry.Values.ContainsKey("BitrateMbps"));
        Assert.False(registry.Values.ContainsKey("DBROffsetMbps"));
        Assert.Equal(0, result.Current!.BitrateMbps);
        Assert.Contains("Bitrate default", result.Current.Describe());
    }

    [Fact]
    public void ZeroBitrateSurvivesSaveLoadAndStartupPreflight()
    {
        var settings = new AppSettings();
        ProfilePresetCatalog.ApplyGlobalPreset(settings, Workaround);

        var loaded = RoundTrip(settings);
        Assert.Equal(0, loaded.LinkSettings.BitrateMbps);
        Assert.Equal(0, loaded.LinkSettings.DynamicBitrateOffsetMbps);

        var resolved = LinkSettingsService.PreserveExternalHighBitratesForStartup(
            loaded.LinkSettings, new LinkSettings(), out var summary);
        Assert.Null(summary);
        Assert.Equal(0, resolved.BitrateMbps);
        Assert.Equal(150, resolved.DynamicBitrateMax);
    }

    [Fact]
    public void ProfileWithoutBitrateOverrideKeepsTheAutomaticGlobalBitrate()
    {
        var merged = new LinkProfileOverrides { Sharpening = LinkSharpeningMode.Quality }.Overlay(Workaround.GlobalLink!);
        Assert.Equal(0, merged.BitrateMbps);
    }

    // ---- H.264 and sliced encoding ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExplicitH264WritesTheObservedHevcZero(bool deleteUnsetOverrides)
    {
        var registry = new PresetRegistry();
        registry.Values["HEVC"] = 1;
        var result = new LinkSettingsService(registry).Apply(
            new LinkSettings { Codec = LinkCodecMode.H264Explicit }, deleteUnsetOverrides);

        Assert.True(result.Succeeded);
        Assert.Equal(0, registry.Values["HEVC"]);
        Assert.Equal(LinkCodecMode.H264Explicit, result.Current!.Codec);
    }

    [Fact]
    public void ExistingDeleteOnlyH264NeverWritesHevcZero()
    {
        var registry = new PresetRegistry();
        var service = new LinkSettingsService(registry);
        Assert.True(service.Apply(new LinkSettings { Codec = LinkCodecMode.H264Explicit }, true).Succeeded);

        var result = service.Apply(new LinkSettings { Codec = LinkCodecMode.H264 }, false);

        Assert.True(result.Succeeded);
        Assert.False(registry.Values.ContainsKey("HEVC"));
        Assert.Equal(LinkCodecMode.Default, result.Current!.Codec);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SlicedEncodingOnWritesTheObservedFiveSlices(bool deleteUnsetOverrides)
    {
        var registry = new PresetRegistry();
        registry.Values["NumSlices"] = 1;
        var result = new LinkSettingsService(registry).Apply(
            new LinkSettings { SlicedEncoding = SlicedEncodingMode.Enabled }, deleteUnsetOverrides);

        Assert.True(result.Succeeded);
        Assert.Equal(5, registry.Values["NumSlices"]);
        Assert.Equal(SlicedEncodingMode.Enabled, result.Current!.SlicedEncoding);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void UnobservedSliceCountsStayMetaControlled(int slices)
    {
        var registry = new PresetRegistry();
        registry.Values["NumSlices"] = slices;
        Assert.Equal(SlicedEncodingMode.Default, new LinkSettingsService(registry).ReadCurrent().SlicedEncoding);
    }

    [Fact]
    public void ExistingEnumNumbersAndLabelsStayDistinct()
    {
        Assert.Equal(0, (int)LinkCodecMode.Default);
        Assert.Equal(1, (int)LinkCodecMode.H264);
        Assert.Equal(2, (int)LinkCodecMode.Hevc);
        Assert.Equal(3, (int)LinkCodecMode.H264Explicit);
        Assert.Equal(0, (int)SlicedEncodingMode.Default);
        Assert.Equal(1, (int)SlicedEncodingMode.Disabled);
        Assert.Equal(2, (int)SlicedEncodingMode.Enabled);

        var codecLabels = Enum.GetValues<LinkCodecMode>().Select(LinkCodecModeLabels.Describe).ToList();
        Assert.Equal(codecLabels.Count, codecLabels.Distinct().Count());
        var sliceLabels = Enum.GetValues<SlicedEncodingMode>().Select(SlicedEncodingModeLabels.Describe).ToList();
        Assert.Equal(sliceLabels.Count, sliceLabels.Distinct().Count());
        Assert.Equal("On (NumSlices = 5)", SlicedEncodingModeLabels.Describe(SlicedEncodingMode.Enabled));
    }

    [Fact]
    public void PersistentOverrideReportNamesTheNewModesAndThePreset()
    {
        var findings = PersistentOverrideReport.LinkFindings(new PersistentOverrideInputs(
            LinkKeyPresent: true,
            StoredLink: Workaround.GlobalLink!.Clone(),
            OwnedHeadsetProperties: new Dictionary<string, string>(),
            JournalCorrupt: false,
            PreventDashLaunch: false,
            CoreChannel: null,
            OpenXr: "OpenXR: Meta"));

        Assert.Contains(findings, line => line.Contains("H.264 codec forced (HEVC=0)"));
        Assert.Contains(findings, line => line.Contains("NumSlices=5"));
        Assert.Contains(findings, line => line.Contains(ProfilePresetCatalog.AirLinkStabilityName));
    }

    // ---- Existing preset compatibility ----

    [Fact]
    public void ExistingGlobalPresetsAreUnchanged()
    {
        var expected = new (string Id, double Ss, AswMode Asw, int Mbps, LinkSharpeningMode Sharpen, int Encode)[]
        {
            ("global-balanced", 1.0, AswMode.Auto, 200, LinkSharpeningMode.Normal, 0),
            ("global-performance", 0, AswMode.Auto, 150, LinkSharpeningMode.Normal, 0),
            ("global-quality", 1.3, AswMode.Off, 350, LinkSharpeningMode.Quality, 3664),
            ("global-sim", 1.2, AswMode.Auto, 400, LinkSharpeningMode.Quality, 3664),
            ("global-competitive", 1.1, AswMode.Off, 250, LinkSharpeningMode.Normal, 0)
        };

        foreach (var (id, ss, asw, mbps, sharpen, encode) in expected)
        {
            var preset = ProfilePresetCatalog.Find(id)!;
            Assert.Equal(ss, preset.Settings.SuperSampling);
            Assert.Equal(asw, preset.Settings.AswMode);
            Assert.Equal(mbps, preset.GlobalLink!.BitrateMbps);
            Assert.Equal(sharpen, preset.GlobalLink.Sharpening);
            Assert.Equal(encode, preset.GlobalLink.EncodeResolutionWidth);
            Assert.Equal(LinkCodecMode.Default, preset.GlobalLink.Codec);
            Assert.Equal(SlicedEncodingMode.Default, preset.GlobalLink.SlicedEncoding);
            Assert.Equal(OpenXrRuntimeKind.Inherit, preset.OpenXrRuntime);
            Assert.False(ProfilePresetCatalog.IsAirLinkStabilityLink(preset.GlobalLink));
        }
    }

    [Fact]
    public void ChoosingBalancedAgainIsTheWayBack()
    {
        var registry = new PresetRegistry();
        var service = new LinkSettingsService(registry);
        Assert.True(service.Apply(Workaround.GlobalLink!, true).Succeeded);

        var result = service.Apply(ProfilePresetCatalog.Find("global-balanced")!.GlobalLink!, true);

        Assert.True(result.Succeeded);
        AssertOwnedRegistryEquals(new Dictionary<string, int> { ["BitrateMbps"] = 200, ["LinkSharpeningEnabled"] = 2 }, registry);
    }

    [Fact]
    public void GpuRecommendationIsNotSuggestedOverTheWorkaround()
    {
        var recommended = new LinkSettings { PresetName = "Balanced", BitrateMbps = 200, EncodeResolutionWidth = 2912 };
        var workaround = Workaround.GlobalLink!.Clone();

        Assert.Equal(PcvrReadyService.GpuPresetMatch.WorkaroundSelected,
            PcvrReadyService.EvaluateGpuPresetMatch(workaround, "Balanced", recommended));

        // Same values after a Quest Link page edit renamed it "Custom".
        workaround.PresetName = "Custom";
        Assert.Equal(PcvrReadyService.GpuPresetMatch.WorkaroundSelected,
            PcvrReadyService.EvaluateGpuPresetMatch(workaround, "Balanced", recommended));

        // Ordinary settings still get the suggestion; matching ones stay OK.
        Assert.Equal(PcvrReadyService.GpuPresetMatch.Suggest,
            PcvrReadyService.EvaluateGpuPresetMatch(new LinkSettings { BitrateMbps = 500 }, "Balanced", recommended));
        Assert.Equal(PcvrReadyService.GpuPresetMatch.Matches,
            PcvrReadyService.EvaluateGpuPresetMatch(recommended.Clone(), "Balanced", recommended));
    }

    [Fact]
    public void ChangingAWorkaroundValueMakesItCustom()
    {
        var edited = Workaround.GlobalLink!.Clone();
        edited.PresetName = "Custom";
        edited.DynamicBitrateMax = 200;
        Assert.False(ProfilePresetCatalog.IsAirLinkStabilityLink(edited));
        Assert.False(ProfilePresetCatalog.IsAirLinkStabilityLink(null));
    }

    // ---- Personal profile precedence ----

    [Fact]
    public void PersonalProfileOverridesStillWinOverTheWorkaroundGlobals()
    {
        var profile = new LinkProfileOverrides
        {
            BitrateMbps = 300,
            Sharpening = LinkSharpeningMode.Quality,
            EncodeResolutionWidth = 3664
        };

        var merged = profile.Overlay(Workaround.GlobalLink!);

        Assert.Equal(300, merged.BitrateMbps);
        Assert.Equal(LinkSharpeningMode.Quality, merged.Sharpening);
        Assert.Equal(3664, merged.EncodeResolutionWidth);
        Assert.Equal(LinkCodecMode.H264Explicit, merged.Codec);
        Assert.Equal(SlicedEncodingMode.Enabled, merged.SlicedEncoding);
        Assert.Equal(150, merged.DynamicBitrateMax);
    }

    [Fact]
    public void ActivePersonalProfileDefersTheGlobalRegistryWrite()
    {
        var calls = 0;
        var outcome = GlobalPresetApplier.ApplyLink(
            Workaround.GlobalLink, MetaSession(active: true), personalProfileActive: true, "DCS World",
            _ => { calls++; return new LinkApplyResult { Succeeded = true }; });

        Assert.Equal(GlobalPresetLinkStatus.DeferredProfileActive, outcome.Status);
        Assert.Equal(0, calls);
        Assert.Contains("DCS World", outcome.Summary);
        Assert.Contains("until its game exits", outcome.Summary);
    }

    // ---- Privilege and write failures ----

    [Fact]
    public void AccessDeniedIsReportedAsFailureNotSuccess()
    {
        var registry = new PresetRegistry { FailWrite = true };
        var service = new LinkSettingsService(registry);

        var outcome = GlobalPresetApplier.ApplyLink(
            Workaround.GlobalLink, MetaSession(active: false), false, null, link => service.Apply(link, true));

        Assert.Equal(GlobalPresetLinkStatus.Failed, outcome.Status);
        Assert.False(outcome.Verified);
        Assert.Contains("denied", outcome.Summary);
        Assert.Null(service.LastApplied);
    }

    [Fact]
    public void AnUnexpectedApplyExceptionIsReportedAsFailure()
    {
        var outcome = GlobalPresetApplier.ApplyLink(
            Workaround.GlobalLink, MetaSession(active: false), false, null,
            _ => throw new InvalidOperationException("boom"));

        Assert.Equal(GlobalPresetLinkStatus.Failed, outcome.Status);
        Assert.Contains("boom", outcome.Summary);
    }

    [Fact]
    public void RestartNeedsElevationButTheRegistryWriteDoesNot()
    {
        var assessment = GlobalPresetApplier.AssessRestart(RestartInputs(processElevated: false));
        Assert.Equal(OvrServiceRestartAvailability.BlockedNotElevated, assessment.Availability);
        Assert.Contains("Restart as Administrator", assessment.Message);
        Assert.Contains("do not need elevation", assessment.Message);
    }

    // ---- Read-back mismatches ----

    [Theory]
    [InlineData("HEVC", 1, "HEVC: requested DWORD 0, read back DWORD 1")]
    [InlineData("NumSlices", 1, "NumSlices: requested DWORD 5, read back DWORD 1")]
    [InlineData("DBRMax", 200, "DBRMax: requested DWORD 150, read back DWORD 200")]
    [InlineData("BitrateMbps", 200, "BitrateMbps: requested absent, read back DWORD 200")]
    public void ConcurrentRewriteFailsVerificationWithTheObservedValue(string name, int observed, string mismatch)
    {
        var registry = new PresetRegistry();
        registry.BeforeRead = () => registry.Values[name] = observed;

        var outcome = GlobalPresetApplier.ApplyLink(
            Workaround.GlobalLink, MetaSession(active: false), false, null,
            link => new LinkSettingsService(registry).Apply(link, true));

        Assert.Equal(GlobalPresetLinkStatus.Failed, outcome.Status);
        Assert.Contains(mismatch, outcome.Result!.Mismatches);
    }

    [Fact]
    public void FailedDeletionOfTheOldBitrateIsDetected()
    {
        var registry = new PresetRegistry { IgnoreDeletes = true };
        registry.Values["BitrateMbps"] = 200;

        var result = new LinkSettingsService(registry).Apply(Workaround.GlobalLink!, true);

        Assert.False(result.Succeeded);
        Assert.Contains("BitrateMbps: requested absent, read back DWORD 200", result.Mismatches);
    }

    [Fact]
    public void VerifyStoredConfirmsAndDetectsRevertsWithoutWriting()
    {
        var registry = new PresetRegistry();
        var service = new LinkSettingsService(registry);
        Assert.True(service.Apply(Workaround.GlobalLink!, true).Succeeded);
        var writes = registry.WritableOpens;

        var intact = service.VerifyStored(Workaround.GlobalLink!);
        Assert.True(intact.Succeeded, intact.Summary);

        // Simulate the previous Balanced values coming back after a restart.
        registry.Values["BitrateMbps"] = 200;
        registry.Values.Remove("HEVC");
        var reverted = service.VerifyStored(Workaround.GlobalLink!);

        Assert.False(reverted.Succeeded);
        Assert.Contains("BitrateMbps: requested absent, read back DWORD 200", reverted.Mismatches);
        Assert.Contains("HEVC: requested DWORD 0, read back absent", reverted.Mismatches);
        Assert.Contains("no longer matches", reverted.Summary);
        Assert.Equal(writes, registry.WritableOpens);
        Assert.Equal(200, registry.Values["BitrateMbps"]);
    }

    [Fact]
    public void VerifyStoredReportsAReadFailureInsteadOfThrowing()
    {
        var registry = new PresetRegistry { FailRead = true };
        var result = new LinkSettingsService(registry).VerifyStored(Workaround.GlobalLink!);
        Assert.False(result.Succeeded);
        Assert.Contains("Read denied", result.Summary);
    }

    // ---- OVRService restart safeguards ----

    [Theory]
    [InlineData(VrConnectionKind.MetaAirLink)]
    [InlineData(VrConnectionKind.MetaWiredLink)]
    [InlineData(VrConnectionKind.MetaLinkUnknownTransport)]
    [InlineData(VrConnectionKind.SteamLinkOrSteamVr)]
    [InlineData(VrConnectionKind.VirtualDesktop)]
    public void RestartIsNeverAllowedDuringALiveSession(VrConnectionKind kind)
    {
        var inputs = RestartInputs() with
        {
            Session = VrSessionCapabilities.From(new VrConnectionStatus { Kind = kind, SessionActive = true, Summary = "live" })
        };

        var assessment = GlobalPresetApplier.AssessRestart(inputs);

        Assert.Equal(OvrServiceRestartAvailability.BlockedActiveSession, assessment.Availability);
        Assert.False(assessment.Allowed);
        Assert.Contains("was not restarted", assessment.Message);
        Assert.Contains("reconnect Air Link", assessment.Message);
    }

    [Fact]
    public void ActiveSessionIsReportedEvenWhenTheTrayIsNotElevated()
    {
        var inputs = RestartInputs(processElevated: false) with { Session = MetaSession(active: true) };
        Assert.Equal(OvrServiceRestartAvailability.BlockedActiveSession, GlobalPresetApplier.AssessRestart(inputs).Availability);
    }

    [Fact]
    public void RestartIsAllowedOnlyWhenIdleElevatedAndNotBusy()
    {
        Assert.True(GlobalPresetApplier.AssessRestart(RestartInputs()).Allowed);
        Assert.Contains("is stopped and can be started",
            GlobalPresetApplier.AssessRestart(RestartInputs() with { ServiceRunning = false }).Message);

        Assert.Equal(OvrServiceRestartAvailability.Unavailable,
            GlobalPresetApplier.AssessRestart(RestartInputs() with { ServiceExists = false }).Availability);
        Assert.Equal(OvrServiceRestartAvailability.BlockedServiceBusy,
            GlobalPresetApplier.AssessRestart(RestartInputs() with { MutationInProgress = true }).Availability);
        var profile = GlobalPresetApplier.AssessRestart(RestartInputs() with
        {
            PersonalProfileActive = true,
            PersonalProfileName = "iRacing"
        });
        Assert.Equal(OvrServiceRestartAvailability.BlockedProfileActive, profile.Availability);
        Assert.Contains("iRacing", profile.Message);
    }

    [Theory]
    [InlineData("OVRService is now Running.", true, true)]
    [InlineData("OVRService is now Running.", false, false)]
    [InlineData("Access denied while changing OVRService. The tray must already be running as Administrator", true, false)]
    [InlineData("OVRService did not stop; restart cancelled. OVRService is now Running.", true, false)]
    [InlineData("OVRService restart skipped: another OVRService operation is still running.", true, false)]
    [InlineData("Could not change OVRService: the wait timed out.", true, false)]
    [InlineData("OVRService was not found.", false, false)]
    [InlineData("", true, false)]
    public void ARunningServiceAloneDoesNotCountAsARestart(string summary, bool runningAfterwards, bool expected)
    {
        Assert.Equal(expected, GlobalPresetApplier.RestartSucceeded(summary, runningAfterwards));
    }

    [Fact]
    public void PersistenceDescriptionSeparatesPersistentFromRuntimeSettings()
    {
        var text = GlobalPresetApplier.DescribePersistence(Workaround);
        Assert.Contains("Persistent — Meta Link registry", text);
        Assert.Contains("Runtime only — Oculus Debug Tool: SS 1.0, ASW Off, FOV 1.00/1.00", text);
        Assert.Contains("Lost when OVRService restarts", text);
        Assert.Contains("Persistent — OpenXR runtime preference: Meta / Oculus", text);
        Assert.Contains("reconnect Air Link", text);
        Assert.Contains("previous preset does not come back", text);
    }

    // ---- Steam Link and Virtual Desktop isolation ----

    [Theory]
    [InlineData(VrConnectionKind.SteamLinkOrSteamVr)]
    [InlineData(VrConnectionKind.VirtualDesktop)]
    public void NonMetaSessionsNeverReceiveTheEncodingSettings(VrConnectionKind kind)
    {
        var registry = new PresetRegistry();
        registry.Values["BitrateMbps"] = 200;
        var caps = VrSessionCapabilities.From(new VrConnectionStatus { Kind = kind, SessionActive = true, Summary = "live" });

        var outcome = GlobalPresetApplier.ApplyLink(
            Workaround.GlobalLink, caps, false, null, link => new LinkSettingsService(registry).Apply(link, true));

        Assert.Equal(GlobalPresetLinkStatus.SkippedNonMetaSession, outcome.Status);
        Assert.Equal(0, registry.WritableOpens);
        Assert.Equal(200, Assert.Single(registry.Values).Value);
        Assert.Contains("next Meta Link / Air Link session", outcome.Summary);
    }

    [Theory]
    [InlineData(VrConnectionKind.MetaAirLink, true)]
    [InlineData(VrConnectionKind.Idle, false)]
    [InlineData(VrConnectionKind.SteamLinkOrSteamVr, false)]
    public void MetaOrIdleSessionsGetTheVerifiedWrite(VrConnectionKind kind, bool active)
    {
        var registry = new PresetRegistry();
        var caps = VrSessionCapabilities.From(new VrConnectionStatus { Kind = kind, SessionActive = active, Summary = "test" });

        var outcome = GlobalPresetApplier.ApplyLink(
            Workaround.GlobalLink, caps, false, null, link => new LinkSettingsService(registry).Apply(link, true));

        Assert.Equal(GlobalPresetLinkStatus.Verified, outcome.Status);
        AssertOwnedRegistryEquals(ObservedKnownGoodRegistry, registry);
    }

    [Fact]
    public void PresetWithoutLinkSettingsWritesNothing()
    {
        var outcome = GlobalPresetApplier.ApplyLink(null, MetaSession(active: false), false, null,
            _ => throw new InvalidOperationException("must not be called"));
        Assert.Equal(GlobalPresetLinkStatus.NotIncluded, outcome.Status);
    }

    // ---- Serialization and migration ----

    [Fact]
    public void WorkaroundRoundTripsThroughTheSettingsLoader()
    {
        var settings = new AppSettings();
        ProfilePresetCatalog.ApplyGlobalPreset(settings, Workaround);
        var json = JsonSerializer.Serialize(settings, SettingsJson);
        Assert.Contains("\"Codec\": \"H264Explicit\"", json);
        Assert.Contains("\"SlicedEncoding\": \"Enabled\"", json);
        Assert.DoesNotContain("PreferHevc", json);
        Assert.DoesNotContain("DisableSlicedEncoding", json);

        var loaded = SettingsService.ParseImport(json);
        SettingsService.SanitizeImported(loaded);

        Assert.True(ProfilePresetCatalog.IsAirLinkStabilityLink(loaded.LinkSettings));
        Assert.Equal(AswMode.Off, loaded.DefaultGameSettings.AswMode);
        Assert.Equal(1.0, loaded.DefaultGameSettings.FovMultiplierVertical);
        Assert.Equal(OpenXrRuntimeKind.Meta, loaded.OpenXr.PreferredRuntime);
    }

    [Fact]
    public void OlderSettingsFilesLoadUnchangedAndNeverSelectTheWorkaround()
    {
        var loaded = SettingsService.ParseImport(
            """{"LinkSettings":{"PresetName":"Balanced","BitrateMbps":200,"Sharpening":"Normal","PreferHevc":false,"DisableSlicedEncoding":false}}""");

        Assert.Equal(LinkCodecMode.Default, loaded.LinkSettings.Codec);
        Assert.Equal(SlicedEncodingMode.Default, loaded.LinkSettings.SlicedEncoding);
        Assert.Equal(200, loaded.LinkSettings.BitrateMbps);
        Assert.False(ProfilePresetCatalog.IsAirLinkStabilityLink(loaded.LinkSettings));
        Assert.False(ProfilePresetCatalog.IsAirLinkStabilityLink(new AppSettings().LinkSettings));
    }

    [Fact]
    public void ExistingSavedCodecNamesKeepTheirMeaning()
    {
        var loaded = SettingsService.ParseImport(
            """{"LinkSettings":{"Codec":"H264","SlicedEncoding":"Disabled"}}""");
        Assert.Equal(LinkCodecMode.H264, loaded.LinkSettings.Codec);
        Assert.Equal(SlicedEncodingMode.Disabled, loaded.LinkSettings.SlicedEncoding);

        var numeric = SettingsService.ParseImport("""{"LinkSettings":{"Codec":3,"SlicedEncoding":2}}""");
        Assert.Equal(LinkCodecMode.H264Explicit, numeric.LinkSettings.Codec);
        Assert.Equal(SlicedEncodingMode.Enabled, numeric.LinkSettings.SlicedEncoding);
    }

    // ---- Helpers ----

    private static readonly JsonSerializerOptions SettingsJson = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static AppSettings RoundTrip(AppSettings settings) =>
        SettingsService.ParseImport(JsonSerializer.Serialize(settings, SettingsJson));

    private static VrSessionCapabilities MetaSession(bool active) =>
        VrSessionCapabilities.From(new VrConnectionStatus
        {
            Kind = active ? VrConnectionKind.MetaAirLink : VrConnectionKind.Idle,
            SessionActive = active,
            Summary = "test"
        });

    private static OvrServiceRestartInputs RestartInputs(bool processElevated = true) => new()
    {
        Session = MetaSession(active: false),
        ServiceExists = true,
        ServiceRunning = true,
        MutationInProgress = false,
        ProcessElevated = processElevated
    };

    private static void AssertOwnedRegistryEquals(IReadOnlyDictionary<string, int> expected, PresetRegistry registry)
    {
        foreach (var name in OwnedValueNames)
        {
            if (expected.TryGetValue(name, out var value))
            {
                Assert.True(registry.Values.TryGetValue(name, out var actual), $"{name} should be present");
                Assert.Equal(value, Assert.IsType<int>(actual));
            }
            else
            {
                Assert.False(registry.Values.ContainsKey(name), $"{name} should be absent");
            }
        }
    }

    private sealed class PresetRegistry : ILinkSettingsRegistry, ILinkSettingsRegistryKey
    {
        public Dictionary<string, object> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Action? BeforeRead { get; set; }
        public bool FailWrite { get; set; }
        public bool FailRead { get; set; }
        public bool IgnoreDeletes { get; set; }
        public int WritableOpens { get; private set; }

        public ILinkSettingsRegistryKey? Open(bool writable)
        {
            if (writable)
            {
                WritableOpens++;
                if (FailWrite) throw new UnauthorizedAccessException("Write denied");
            }
            else
            {
                if (FailRead) throw new UnauthorizedAccessException("Read denied");
                BeforeRead?.Invoke();
            }

            return this;
        }

        public object? GetValue(string name) => Values.GetValueOrDefault(name);
        public void SetValue(string name, int value) => Values[name] = value;
        public void DeleteValue(string name) { if (!IgnoreDeletes) Values.Remove(name); }
        public void Dispose() { }
    }
}
