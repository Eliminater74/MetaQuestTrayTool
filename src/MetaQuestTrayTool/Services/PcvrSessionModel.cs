using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>How frames reach the headset. Separate from the rendering runtime (Meta Link can carry SteamVR).</summary>
public enum PcvrStreamingProvider
{
    None,
    MetaLink,
    SteamLink,
    VirtualDesktop,

    /// <summary>SteamVR runs without a Meta or Virtual Desktop stream and without Steam Link evidence: Steam Link
    /// before its audio endpoints appear, a native SteamVR headset, or SteamVR with no headset. Ambiguous.</summary>
    SteamVrUnconfirmed,
    Unknown
}

/// <summary>Which runtime renders: Meta (OVRService compositor) or SteamVR. Not the OpenXR registry value.</summary>
public enum PcvrRenderingRuntime
{
    None,
    Meta,
    SteamVr,
    Unknown
}

public enum PcvrTransport
{
    Unknown,
    Usb,
    Wireless
}

/// <summary>Provider families: a change inside a family refines the same session, a change across families is a handoff.</summary>
public enum PcvrProviderFamily
{
    None,
    Meta,
    Steam,
    VirtualDesktop,
    Unknown
}

/// <summary>One probe reduced to independent dimensions. Built from <see cref="VrConnectionStatus"/>.</summary>
public sealed record PcvrSessionState(
    bool Live,
    PcvrStreamingProvider Provider,
    PcvrRenderingRuntime Runtime,
    PcvrTransport Transport,
    VrConnectionKind Kind)
{
    public static readonly PcvrSessionState Idle =
        new(false, PcvrStreamingProvider.None, PcvrRenderingRuntime.None, PcvrTransport.Unknown, VrConnectionKind.Idle);

    public PcvrProviderFamily Family => FamilyOf(Provider);

    /// <param name="status">Probe result.</param>
    /// <param name="steamLinkEvidence">A Steam Streaming playback endpoint is the Windows default (Steam Link streams).</param>
    public static PcvrSessionState From(VrConnectionStatus status, bool steamLinkEvidence = false)
    {
        var live = LinkSessionWatchService.IsLivePcvrSession(status);
        if (!live)
        {
            return Idle with { Kind = status.Kind };
        }

        var provider = status.Kind switch
        {
            VrConnectionKind.MetaAirLink
                or VrConnectionKind.MetaWiredLink
                or VrConnectionKind.MetaLinkUnknownTransport => PcvrStreamingProvider.MetaLink,
            VrConnectionKind.VirtualDesktop => PcvrStreamingProvider.VirtualDesktop,
            VrConnectionKind.SteamLinkOrSteamVr => steamLinkEvidence
                ? PcvrStreamingProvider.SteamLink
                : PcvrStreamingProvider.SteamVrUnconfirmed,
            _ => PcvrStreamingProvider.Unknown
        };

        var runtime = status.SteamVrRunning
            ? PcvrRenderingRuntime.SteamVr
            : provider == PcvrStreamingProvider.MetaLink
                ? PcvrRenderingRuntime.Meta
                : PcvrRenderingRuntime.Unknown;

        // Meta's DeviceCache "isUsingAirLink" describes Meta Link only; for other providers it is stale metadata
        // (a charging cable does not make Steam Link wired).
        var transport = provider switch
        {
            PcvrStreamingProvider.MetaLink => status.Kind switch
            {
                VrConnectionKind.MetaAirLink => PcvrTransport.Wireless,
                VrConnectionKind.MetaWiredLink => PcvrTransport.Usb,
                _ => PcvrTransport.Unknown
            },
            PcvrStreamingProvider.SteamLink or PcvrStreamingProvider.VirtualDesktop => PcvrTransport.Wireless,
            _ => PcvrTransport.Unknown
        };

        return new PcvrSessionState(true, provider, runtime, transport, status.Kind);
    }

    public static PcvrProviderFamily FamilyOf(PcvrStreamingProvider provider) => provider switch
    {
        PcvrStreamingProvider.None => PcvrProviderFamily.None,
        PcvrStreamingProvider.MetaLink => PcvrProviderFamily.Meta,
        PcvrStreamingProvider.SteamLink or PcvrStreamingProvider.SteamVrUnconfirmed => PcvrProviderFamily.Steam,
        PcvrStreamingProvider.VirtualDesktop => PcvrProviderFamily.VirtualDesktop,
        _ => PcvrProviderFamily.Unknown
    };

    public string Describe() => Provider switch
    {
        PcvrStreamingProvider.MetaLink => Transport switch
        {
            PcvrTransport.Wireless => "Meta Air Link",
            PcvrTransport.Usb => "Meta wired Link",
            _ => "Meta Link"
        },
        PcvrStreamingProvider.SteamLink => "Steam Link",
        PcvrStreamingProvider.SteamVrUnconfirmed => "SteamVR (Steam Link not confirmed)",
        PcvrStreamingProvider.VirtualDesktop => "Virtual Desktop",
        PcvrStreamingProvider.None => "no PCVR session",
        _ => "unknown PCVR provider"
    };
}

public enum PcvrSessionTransition
{
    None,

    /// <summary>A new session (new generation).</summary>
    Started,

    /// <summary>Same session; only transport, Meta DeviceCache fields, or a provider refinement changed.</summary>
    MetadataChanged,

    /// <summary>Same session; the rendering runtime changed (SteamVR started or exited over Meta Link).</summary>
    RuntimeChanged,

    /// <summary>A different provider family was seen once; waiting for confirmation (stale evidence guard).</summary>
    ProviderChangePending,

    /// <summary>Handoff to a different provider family without an idle gap (new generation).</summary>
    ProviderChanged,

    /// <summary>The live session was not seen on this poll; waiting for confirmation.</summary>
    EndPending,

    /// <summary>The session ended.</summary>
    Ended
}

public sealed record PcvrSessionUpdate(
    PcvrSessionTransition Transition,
    PcvrSessionState Current,
    PcvrSessionState? Previous,
    long Generation,
    int PendingPolls);

/// <summary>
/// Turns a stream of probes into session events. A session has a generation number; only <see cref="PcvrSessionTransition.Started"/>
/// and <see cref="PcvrSessionTransition.ProviderChanged"/> create a new generation. Metadata changes inside a live
/// session (the November 26 "fingerprint changed while live": Meta DeviceCache fields flipping during Steam Link)
/// are reported as <see cref="PcvrSessionTransition.MetadataChanged"/>, never as a new connection. Not thread-safe:
/// one poller owns it.
/// </summary>
public sealed class PcvrSessionTracker
{
    public const int EndConfirmPollsRequired = 2;
    public const int ProviderChangeConfirmPollsRequired = 2;

    private int _endPolls;
    private int _providerPolls;

    public long Generation { get; private set; }

    /// <summary>The live session, or null.</summary>
    public PcvrSessionState? Active { get; private set; }

    /// <summary>Re-baseline without events (post-sleep quiet window).</summary>
    public void Rebaseline(PcvrSessionState state)
    {
        _endPolls = 0;
        _providerPolls = 0;
        if (!state.Live)
        {
            Active = null;
            return;
        }

        if (Active is null || Active.Family != state.Family)
        {
            Generation++;
        }

        Active = state;
    }

    public PcvrSessionUpdate Observe(PcvrSessionState state)
    {
        var previous = Active;
        if (!state.Live)
        {
            _providerPolls = 0;
            if (previous is null)
            {
                _endPolls = 0;
                return new(PcvrSessionTransition.None, state, null, Generation, 0);
            }

            _endPolls++;
            if (_endPolls < EndConfirmPollsRequired)
            {
                return new(PcvrSessionTransition.EndPending, state, previous, Generation, _endPolls);
            }

            _endPolls = 0;
            Active = null;
            return new(PcvrSessionTransition.Ended, state, previous, Generation, 0);
        }

        _endPolls = 0;
        if (previous is null)
        {
            _providerPolls = 0;
            Generation++;
            Active = state;
            return new(PcvrSessionTransition.Started, state, null, Generation, 0);
        }

        if (state.Family != previous.Family)
        {
            _providerPolls++;
            if (_providerPolls < ProviderChangeConfirmPollsRequired)
            {
                return new(PcvrSessionTransition.ProviderChangePending, state, previous, Generation, _providerPolls);
            }

            _providerPolls = 0;
            Generation++;
            Active = state;
            return new(PcvrSessionTransition.ProviderChanged, state, previous, Generation, 0);
        }

        _providerPolls = 0;
        if (state == previous)
        {
            return new(PcvrSessionTransition.None, state, previous, Generation, 0);
        }

        Active = state;
        return new(
            state.Runtime != previous.Runtime ? PcvrSessionTransition.RuntimeChanged : PcvrSessionTransition.MetadataChanged,
            state,
            previous,
            Generation,
            0);
    }
}

/// <summary>What the Link session watcher does for one tracker update (Phase 4, SES-003).</summary>
public enum PcvrSessionEffect
{
    None,

    /// <summary>Trace only.</summary>
    Trace,

    /// <summary>A confirmed session started: connect actions (ADB session, overlay close, announcement).</summary>
    Connect,

    /// <summary>Confirmed session handed off to another confirmed provider without a gap.</summary>
    Handoff,

    /// <summary>SteamVR runs without Steam Link, Meta Link or Virtual Desktop evidence: no connect actions yet.</summary>
    Unconfirmed,

    /// <summary>A confirmed session ended into SteamVR-only (for example Air Link dropped and SteamVR stayed).</summary>
    PreviousEndedNowUnconfirmed,

    /// <summary>An unconfirmed SteamVR session became Steam Link: run the deferred connect actions once.</summary>
    Confirmed,

    RuntimeChange,
    EndPending,

    /// <summary>A confirmed session ended: disconnect actions.</summary>
    End,

    /// <summary>A session that was never confirmed ended: log only (no toast, announcement or audio restore).</summary>
    QuietEnd
}

/// <summary>
/// Maps tracker updates to watcher effects (Phase 4, SES-003). SteamVR running on Windows proves nothing about a headset
/// (scenario D); until Steam Link, Meta Link or Virtual Desktop evidence exists, the tray does not start automatic headset
/// ADB, close overlays, announce a connection or report a session end for it.
/// </summary>
public static class PcvrSessionEffects
{
    public static PcvrSessionEffect For(PcvrSessionUpdate update, long confirmedGeneration)
    {
        var unconfirmed = update.Current.Provider == PcvrStreamingProvider.SteamVrUnconfirmed;
        var currentConfirmed = confirmedGeneration == update.Generation;
        switch (update.Transition)
        {
            case PcvrSessionTransition.Started:
                return unconfirmed ? PcvrSessionEffect.Unconfirmed : PcvrSessionEffect.Connect;
            case PcvrSessionTransition.ProviderChanged:
            {
                var previousConfirmed = confirmedGeneration == update.Generation - 1;
                if (unconfirmed)
                {
                    return previousConfirmed ? PcvrSessionEffect.PreviousEndedNowUnconfirmed : PcvrSessionEffect.Unconfirmed;
                }

                return previousConfirmed ? PcvrSessionEffect.Handoff : PcvrSessionEffect.Connect;
            }

            case PcvrSessionTransition.MetadataChanged:
                return !currentConfirmed
                       && update.Previous?.Provider == PcvrStreamingProvider.SteamVrUnconfirmed
                       && !unconfirmed
                    ? PcvrSessionEffect.Confirmed
                    : PcvrSessionEffect.Trace;
            case PcvrSessionTransition.ProviderChangePending:
                return PcvrSessionEffect.Trace;
            case PcvrSessionTransition.RuntimeChanged:
                return currentConfirmed ? PcvrSessionEffect.RuntimeChange : PcvrSessionEffect.Trace;
            case PcvrSessionTransition.EndPending:
                return currentConfirmed ? PcvrSessionEffect.EndPending : PcvrSessionEffect.Trace;
            case PcvrSessionTransition.Ended:
                return currentConfirmed ? PcvrSessionEffect.End : PcvrSessionEffect.QuietEnd;
            default:
                return PcvrSessionEffect.None;
        }
    }
}

/// <summary>Announces each session generation's connect and disconnect at most once (semantic dedupe, no timers).</summary>
public sealed class SessionAnnouncementLedger
{
    private long _connected = -1;
    private long _disconnected = -1;

    public bool TryClaimConnect(long generation)
    {
        if (generation <= 0)
        {
            return true;
        }

        if (generation <= _connected)
        {
            return false;
        }

        _connected = generation;
        return true;
    }

    public bool TryClaimDisconnect(long generation)
    {
        if (generation <= 0)
        {
            return true;
        }

        if (generation <= _disconnected)
        {
            return false;
        }

        _disconnected = generation;
        return true;
    }
}
