using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Streaming provider vs rendering runtime vs transport, and session transitions (Phase 3, PRV-005, SES-001, SES-002).
/// Serials are fake.
/// </summary>
public class PcvrSessionModelTests
{
    private const string FakeSerial = "TESTSERIAL0001";

    private static VrConnectionStatus Status(
        VrConnectionKind kind,
        bool active = true,
        bool metaStreaming = false,
        bool steamVr = false,
        bool vd = false,
        bool? air = null,
        bool usb = false,
        string? cacheState = null,
        string summary = "test") =>
        new()
        {
            Kind = kind,
            Summary = summary,
            SessionActive = active,
            MetaLinkStreaming = metaStreaming,
            SteamVrRunning = steamVr,
            VirtualDesktopRunning = vd,
            IsUsingAirLink = air,
            UsbHeadsetPresent = usb,
            HeadsetSerial = FakeSerial,
            DeviceCacheConnectionState = cacheState
        };

    public static TheoryData<string, VrConnectionStatus, bool, bool, PcvrStreamingProvider, PcvrRenderingRuntime, PcvrTransport> Cases => new()
    {
        { "Meta wired Link", Status(VrConnectionKind.MetaWiredLink, metaStreaming: true, air: false, usb: true), false, true, PcvrStreamingProvider.MetaLink, PcvrRenderingRuntime.Meta, PcvrTransport.Usb },
        { "Meta Air Link", Status(VrConnectionKind.MetaAirLink, metaStreaming: true, air: true), false, true, PcvrStreamingProvider.MetaLink, PcvrRenderingRuntime.Meta, PcvrTransport.Wireless },
        { "Steam Link", Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true, air: true), true, true, PcvrStreamingProvider.SteamLink, PcvrRenderingRuntime.SteamVr, PcvrTransport.Wireless },
        { "SteamVR over Meta wired Link", Status(VrConnectionKind.MetaWiredLink, metaStreaming: true, steamVr: true, air: false, usb: true), false, true, PcvrStreamingProvider.MetaLink, PcvrRenderingRuntime.SteamVr, PcvrTransport.Usb },
        { "SteamVR over Meta Air Link", Status(VrConnectionKind.MetaAirLink, metaStreaming: true, steamVr: true, air: true), false, true, PcvrStreamingProvider.MetaLink, PcvrRenderingRuntime.SteamVr, PcvrTransport.Wireless },
        { "Virtual Desktop with SteamVR", Status(VrConnectionKind.VirtualDesktop, steamVr: true, vd: true), false, true, PcvrStreamingProvider.VirtualDesktop, PcvrRenderingRuntime.SteamVr, PcvrTransport.Wireless },
        { "Virtual Desktop, runtime not known", Status(VrConnectionKind.VirtualDesktop, vd: true), false, true, PcvrStreamingProvider.VirtualDesktop, PcvrRenderingRuntime.Unknown, PcvrTransport.Wireless },
        { "Rift on the Meta runtime", Status(VrConnectionKind.MetaWiredLink, metaStreaming: true, usb: true), false, true, PcvrStreamingProvider.MetaLink, PcvrRenderingRuntime.Meta, PcvrTransport.Usb },
        { "SteamVR without Steam Link evidence (no headset, native headset)", Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true), false, true, PcvrStreamingProvider.SteamVrUnconfirmed, PcvrRenderingRuntime.SteamVr, PcvrTransport.Unknown },
        { "Steam Link while the headset charges on USB", Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true, air: false, usb: true, cacheState: "connected"), true, true, PcvrStreamingProvider.SteamLink, PcvrRenderingRuntime.SteamVr, PcvrTransport.Wireless },
        { "Meta DeviceCache connected without a stream", Status(VrConnectionKind.MetaAirLink, metaStreaming: false, air: true, cacheState: "connected"), false, false, PcvrStreamingProvider.None, PcvrRenderingRuntime.None, PcvrTransport.Unknown },
        { "ADB / charging cable without PCVR", Status(VrConnectionKind.Unknown, active: false, usb: true), false, false, PcvrStreamingProvider.None, PcvrRenderingRuntime.None, PcvrTransport.Unknown },
        { "Meta Link with unclear transport", Status(VrConnectionKind.MetaLinkUnknownTransport, metaStreaming: true), false, true, PcvrStreamingProvider.MetaLink, PcvrRenderingRuntime.Meta, PcvrTransport.Unknown },
        { "Idle", Status(VrConnectionKind.Idle, active: false), false, false, PcvrStreamingProvider.None, PcvrRenderingRuntime.None, PcvrTransport.Unknown }
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Classification_KeepsProviderRuntimeAndTransportApart(
        string name,
        VrConnectionStatus status,
        bool steamLinkEvidence,
        bool live,
        PcvrStreamingProvider provider,
        PcvrRenderingRuntime runtime,
        PcvrTransport transport)
    {
        var state = PcvrSessionState.From(status, steamLinkEvidence);

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.Equal(live, state.Live);
        Assert.Equal(provider, state.Provider);
        Assert.Equal(runtime, state.Runtime);
        Assert.Equal(transport, state.Transport);
    }

    private static PcvrSessionState SteamLink(bool? air = true, string? cacheState = null) =>
        PcvrSessionState.From(Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true, air: air, cacheState: cacheState), steamLinkEvidence: true);

    private static PcvrSessionState AirLink(bool steamVr = false) =>
        PcvrSessionState.From(Status(VrConnectionKind.MetaAirLink, metaStreaming: true, steamVr: steamVr, air: true));

    [Fact]
    public void November26_FingerprintChangeDuringSteamLink_IsNotANewConnection()
    {
        // 18:16:31: Meta DeviceCache fields flipped (isUsingAirLink true -> false, connection state changed) while
        // Steam Link stayed live. The released build saw a new fingerprint and announced a second connection.
        var before = Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true, air: true, cacheState: "disconnected");
        var after = Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true, air: false, cacheState: "connected");
        Assert.NotEqual(LinkSessionWatchService.BuildFingerprint(before), LinkSessionWatchService.BuildFingerprint(after));

        var tracker = new PcvrSessionTracker();
        var started = tracker.Observe(PcvrSessionState.From(before, steamLinkEvidence: true));
        var changed = tracker.Observe(PcvrSessionState.From(after, steamLinkEvidence: true));

        Assert.Equal(PcvrSessionTransition.Started, started.Transition);
        Assert.Equal(PcvrSessionTransition.None, changed.Transition);
        Assert.Equal(1, tracker.Generation);
    }

    [Fact]
    public void DuplicateObservations_ProduceNoEvents()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(AirLink());

        Assert.Equal(PcvrSessionTransition.None, tracker.Observe(AirLink()).Transition);
        Assert.Equal(PcvrSessionTransition.None, tracker.Observe(AirLink()).Transition);
        Assert.Equal(1, tracker.Generation);
    }

    [Fact]
    public void SteamLinkConfirmedLater_IsAMetadataRefinement()
    {
        var tracker = new PcvrSessionTracker();
        var unconfirmed = PcvrSessionState.From(Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true));
        tracker.Observe(unconfirmed);

        var update = tracker.Observe(SteamLink());

        Assert.Equal(PcvrSessionTransition.MetadataChanged, update.Transition);
        Assert.Equal(PcvrStreamingProvider.SteamLink, tracker.Active?.Provider);
        Assert.Equal(1, update.Generation);
    }

    [Fact]
    public void SteamVrStartingOverMetaLink_IsARuntimeChange()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(AirLink());

        var update = tracker.Observe(AirLink(steamVr: true));

        Assert.Equal(PcvrSessionTransition.RuntimeChanged, update.Transition);
        Assert.Equal(PcvrRenderingRuntime.Meta, update.Previous?.Runtime);
        Assert.Equal(PcvrRenderingRuntime.SteamVr, update.Current.Runtime);
        Assert.Equal(1, update.Generation);
    }

    [Fact]
    public void SteamLinkToAirLinkHandoff_IsConfirmedOverTwoPollsAndGetsANewGeneration()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(SteamLink());

        var pending = tracker.Observe(AirLink());
        var changed = tracker.Observe(AirLink());

        Assert.Equal(PcvrSessionTransition.ProviderChangePending, pending.Transition);
        Assert.Equal(PcvrSessionTransition.ProviderChanged, changed.Transition);
        Assert.Equal(PcvrStreamingProvider.SteamLink, changed.Previous?.Provider);
        Assert.Equal(2, changed.Generation);
    }

    [Fact]
    public void AirLinkToSteamLinkHandoff_AlsoWorks()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(AirLink());
        tracker.Observe(SteamLink());

        var changed = tracker.Observe(SteamLink());

        Assert.Equal(PcvrSessionTransition.ProviderChanged, changed.Transition);
        Assert.Equal(PcvrProviderFamily.Meta, changed.Previous?.Family);
        Assert.Equal(PcvrProviderFamily.Steam, changed.Current.Family);
    }

    [Fact]
    public void OnePollProviderBlip_IsIgnored()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(AirLink(steamVr: true));

        // DeviceCache misses one poll: the probe falls back to "SteamVR session" for one reading.
        var blip = tracker.Observe(PcvrSessionState.From(Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true)));
        var back = tracker.Observe(AirLink(steamVr: true));

        Assert.Equal(PcvrSessionTransition.ProviderChangePending, blip.Transition);
        Assert.Equal(PcvrSessionTransition.None, back.Transition);
        Assert.Equal(1, tracker.Generation);
        Assert.Equal(PcvrStreamingProvider.MetaLink, tracker.Active?.Provider);
    }

    [Fact]
    public void SessionEnd_NeedsTwoPolls()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(SteamLink());

        var pending = tracker.Observe(PcvrSessionState.Idle);
        var ended = tracker.Observe(PcvrSessionState.Idle);
        var after = tracker.Observe(PcvrSessionState.Idle);

        Assert.Equal(PcvrSessionTransition.EndPending, pending.Transition);
        Assert.Equal(PcvrSessionTransition.Ended, ended.Transition);
        Assert.Equal(PcvrStreamingProvider.SteamLink, ended.Previous?.Provider);
        Assert.Equal(PcvrSessionTransition.None, after.Transition);
        Assert.Null(tracker.Active);
    }

    [Fact]
    public void RapidReconnect_WithinTheEndWindow_KeepsTheSession()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(AirLink());

        tracker.Observe(PcvrSessionState.Idle);
        var back = tracker.Observe(AirLink());

        Assert.Equal(PcvrSessionTransition.None, back.Transition);
        Assert.Equal(1, tracker.Generation);
    }

    [Fact]
    public void ReconnectAfterAnEnd_IsANewGeneration()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(AirLink());
        tracker.Observe(PcvrSessionState.Idle);
        tracker.Observe(PcvrSessionState.Idle);

        var again = tracker.Observe(AirLink());

        Assert.Equal(PcvrSessionTransition.Started, again.Transition);
        Assert.Equal(2, again.Generation);
    }

    [Fact]
    public void Rebaseline_AfterSleep_EmitsNothingAndKeepsTheGenerationForTheSameProvider()
    {
        var tracker = new PcvrSessionTracker();
        tracker.Observe(AirLink());

        tracker.Rebaseline(AirLink());
        var next = tracker.Observe(AirLink());

        Assert.Equal(PcvrSessionTransition.None, next.Transition);
        Assert.Equal(1, tracker.Generation);
        tracker.Rebaseline(PcvrSessionState.Idle);
        Assert.Null(tracker.Active);
    }

    [Fact]
    public void SessionAnnouncementLedger_AnnouncesEachGenerationOnce()
    {
        var ledger = new SessionAnnouncementLedger();

        Assert.True(ledger.TryClaimConnect(1));
        Assert.False(ledger.TryClaimConnect(1));
        Assert.True(ledger.TryClaimConnect(2));
        // A delayed event for an older generation arrives after the newer one: not announced.
        Assert.False(ledger.TryClaimConnect(1));
        Assert.True(ledger.TryClaimDisconnect(2));
        Assert.False(ledger.TryClaimDisconnect(2));
        // Callers without a generation (test voice, legacy paths) are never suppressed.
        Assert.True(ledger.TryClaimConnect(0));
        Assert.True(ledger.TryClaimConnect(0));
    }

    [Fact]
    public void Describe_NamesTheProviderNotTheRuntime()
    {
        Assert.Equal("Meta Air Link", AirLink(steamVr: true).Describe());
        Assert.Equal("Steam Link", SteamLink().Describe());
        Assert.Equal("no PCVR session", PcvrSessionState.Idle.Describe());
    }

    private static PcvrSessionState SteamVrOnly() =>
        PcvrSessionState.From(Status(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true));

    /// <summary>Drives tracker + effect mapping the way LinkSessionWatchService does, keeping the confirmed generation.</summary>
    private static List<PcvrSessionEffect> Drive(params PcvrSessionState[] states)
    {
        var tracker = new PcvrSessionTracker();
        long confirmed = 0;
        var effects = new List<PcvrSessionEffect>();
        foreach (var state in states)
        {
            var update = tracker.Observe(state);
            var effect = PcvrSessionEffects.For(update, confirmed);
            if (effect is PcvrSessionEffect.Connect or PcvrSessionEffect.Confirmed or PcvrSessionEffect.Handoff)
            {
                confirmed = update.Generation;
            }

            effects.Add(effect);
        }

        return effects;
    }

    /// <summary>Phase 4, scenario D: SteamVR on Windows with no headset stream never runs connect or disconnect actions.</summary>
    [Fact]
    public void SteamVrWithoutEvidence_IsUnconfirmedAndEndsQuietly()
    {
        var effects = Drive(SteamVrOnly(), SteamVrOnly(), PcvrSessionState.Idle, PcvrSessionState.Idle);

        Assert.Equal(
            [PcvrSessionEffect.Unconfirmed, PcvrSessionEffect.None, PcvrSessionEffect.Trace, PcvrSessionEffect.QuietEnd],
            effects);
    }

    [Fact]
    public void SteamLinkConfirmedLate_RunsTheConnectActionsOnce()
    {
        var effects = Drive(SteamVrOnly(), SteamLink(), SteamLink(), SteamLink(air: false), PcvrSessionState.Idle, PcvrSessionState.Idle);

        Assert.Equal(PcvrSessionEffect.Unconfirmed, effects[0]);
        Assert.Equal(PcvrSessionEffect.Confirmed, effects[1]);
        Assert.Equal(1, effects.Count(effect => effect is PcvrSessionEffect.Connect or PcvrSessionEffect.Confirmed));
        Assert.Equal(PcvrSessionEffect.End, effects[^1]);
    }

    /// <summary>Air Link drops while SteamVR stays running: the Meta session ends; SteamVR alone is not a new connection.</summary>
    [Fact]
    public void AirLinkEndingIntoSteamVrOnly_EndsTheMetaSession()
    {
        var effects = Drive(AirLink(steamVr: true), SteamVrOnly(), SteamVrOnly(), PcvrSessionState.Idle, PcvrSessionState.Idle);

        Assert.Equal(PcvrSessionEffect.Connect, effects[0]);
        Assert.Equal(PcvrSessionEffect.Trace, effects[1]);
        Assert.Equal(PcvrSessionEffect.PreviousEndedNowUnconfirmed, effects[2]);
        Assert.Equal(PcvrSessionEffect.QuietEnd, effects[^1]);
    }

    [Fact]
    public void ConfirmedHandoffs_AreHandoffsAndUnconfirmedToMetaIsAConnect()
    {
        Assert.Equal(PcvrSessionEffect.Handoff, Drive(SteamLink(), AirLink(), AirLink())[2]);
        Assert.Equal(PcvrSessionEffect.Connect, Drive(SteamVrOnly(), AirLink(), AirLink())[2]);
    }

    [Fact]
    public void RuntimeChangesAndDropSuspicion_OnlyActOnConfirmedSessions()
    {
        var confirmed = Drive(AirLink(), AirLink(steamVr: true), PcvrSessionState.Idle);
        var unconfirmed = Drive(SteamVrOnly(), PcvrSessionState.Idle);

        Assert.Equal(PcvrSessionEffect.RuntimeChange, confirmed[1]);
        Assert.Equal(PcvrSessionEffect.EndPending, confirmed[2]);
        Assert.Equal(PcvrSessionEffect.Trace, unconfirmed[1]);
    }
}
