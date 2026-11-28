using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>Provider-aware audio routing and owned-role restoration (Phase 3, AUDIO-001 … AUDIO-004).</summary>
public class ProviderAudioPlannerTests
{
    private static AudioDeviceInfo Out(string id, string name, bool isDefault = false, bool comms = false) =>
        new() { Id = id, Name = name, Kind = AudioDeviceKind.Playback, IsDefaultMultimedia = isDefault, IsDefaultCommunications = comms };

    private static AudioDeviceInfo In(string id, string name, bool isDefault = false) =>
        new() { Id = id, Name = name, Kind = AudioDeviceKind.Recording, IsDefaultMultimedia = isDefault };

    private const string Speakers = "{speakers}";
    private const string UsbHeadset = "{usb-headset}";
    private const string Oculus = "{oculus-virtual}";
    private const string SteamSpeakers = "{steam-speakers}";
    private const string VdSpeakers = "{vd-speakers}";
    private const string DesktopMic = "{desktop-mic}";
    private const string SteamMic = "{steam-mic}";
    private const string VdMic = "{vd-mic}";

    private static List<AudioDeviceInfo> Playback(string defaultId = Speakers, bool steam = true, bool vd = false)
    {
        var list = new List<AudioDeviceInfo>
        {
            Out(Speakers, "Speakers (Realtek(R) Audio)", defaultId == Speakers),
            Out(UsbHeadset, "Headset Earphone (HyperX Cloud)", defaultId == UsbHeadset),
            Out(Oculus, "Headphones (Oculus Virtual Audio Device)", defaultId == Oculus)
        };
        if (steam)
        {
            list.Add(Out(SteamSpeakers, "Speakers (Steam Streaming Speakers)", defaultId == SteamSpeakers));
        }

        if (vd)
        {
            list.Add(Out(VdSpeakers, "Speakers (Virtual Desktop Audio)", defaultId == VdSpeakers));
        }

        return list;
    }

    private static List<AudioDeviceInfo> Recording(bool steam = true, bool vd = false)
    {
        var list = new List<AudioDeviceInfo> { In(DesktopMic, "Microphone (Realtek(R) Audio)", isDefault: true) };
        if (steam)
        {
            list.Add(In(SteamMic, "Microphone (Steam Streaming Microphone)"));
        }

        if (vd)
        {
            list.Add(In(VdMic, "Microphone (Virtual Desktop Audio)"));
        }

        return list;
    }

    [Fact]
    public void MetaLink_UsesMetaHeadsetAudio()
    {
        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.MetaLink, new AudioSwitchSettings(), Playback(steam: false), Recording(steam: false));

        Assert.Equal(Oculus, plan.Targets.Playback);
        Assert.Null(plan.Targets.Recording);
        Assert.Equal(Oculus, plan.Targets.CommunicationsPlayback);
    }

    [Fact]
    public void SteamLink_UsesSteamStreamingEndpoints()
    {
        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamLink, new AudioSwitchSettings(), Playback(SteamSpeakers), Recording());

        Assert.Equal(SteamSpeakers, plan.Targets.Playback);
        Assert.Equal(SteamMic, plan.Targets.Recording);
        Assert.Equal(SteamSpeakers, plan.Targets.CommunicationsPlayback);
        Assert.Equal(SteamMic, plan.Targets.CommunicationsRecording);
    }

    [Fact]
    public void November26_SteamLinkWithOculusConfiguredAsVrDevice_UsesSteamStreamingInstead()
    {
        var settings = new AudioSwitchSettings { VrPlaybackDeviceId = Oculus };

        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamLink, settings, Playback(SteamSpeakers), Recording());

        Assert.Equal(SteamSpeakers, plan.Targets.Playback);
        Assert.Contains(plan.Notes, note => note.Contains("Meta Link audio", StringComparison.Ordinal));
    }

    [Fact]
    public void SteamVrWithSteamStreamingAsTheDefault_IsTreatedAsSteamLink()
    {
        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamVrUnconfirmed, new AudioSwitchSettings(), Playback(SteamSpeakers), Recording());

        Assert.Equal(PcvrStreamingProvider.SteamLink, plan.Provider);
        Assert.Equal(SteamSpeakers, plan.Targets.Playback);
    }

    /// <summary>
    /// Steam keeps its Steam Streaming endpoints installed between sessions. A native SteamVR headset session (no
    /// Steam Link) with those endpoints merely present must not be routed to them.
    /// </summary>
    [Fact]
    public void SteamStreamingEndpointsMerelyPresent_AreNotSteamLinkEvidence()
    {
        var unconfirmed = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamVrUnconfirmed, new AudioSwitchSettings(), Playback(), Recording());
        var steamLinkNotDefault = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamLink, new AudioSwitchSettings(), Playback(), Recording());

        Assert.Equal(PcvrStreamingProvider.SteamVrUnconfirmed, unconfirmed.Provider);
        Assert.True(unconfirmed.LeavesDefaultsAlone);
        Assert.True(steamLinkNotDefault.LeavesDefaultsAlone);
        Assert.False(AudioEndpointClassifier.SteamLinkOwnsDefaultPlayback(Playback()));
        Assert.True(AudioEndpointClassifier.SteamLinkOwnsDefaultPlayback(Playback(SteamSpeakers)));
    }

    [Theory]
    [InlineData(PcvrStreamingProvider.SteamVrUnconfirmed)]
    [InlineData(PcvrStreamingProvider.Unknown)]
    public void AmbiguousProvider_LeavesWindowsDefaultsAlone(PcvrStreamingProvider provider)
    {
        var plan = ProviderAudioPlanner.Plan(provider, new AudioSwitchSettings(), Playback(steam: false), Recording(steam: false));

        Assert.True(plan.LeavesDefaultsAlone);
        Assert.Contains(plan.Notes, note => note.Contains("confirmed", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(PcvrStreamingProvider.MetaLink)]
    [InlineData(PcvrStreamingProvider.SteamLink)]
    [InlineData(PcvrStreamingProvider.VirtualDesktop)]
    [InlineData(PcvrStreamingProvider.Unknown)]
    public void ExplicitUsbHeadset_IsTheUsersOverrideForEveryProvider(PcvrStreamingProvider provider)
    {
        var settings = new AudioSwitchSettings { VrPlaybackDeviceId = UsbHeadset };

        var plan = ProviderAudioPlanner.Plan(provider, settings, Playback(vd: true), Recording(vd: true));

        Assert.Equal(UsbHeadset, plan.Targets.Playback);
    }

    /// <summary>Phase 4, scenario D: SteamVR on Windows without a headset stream switches no audio, configured or not.</summary>
    [Fact]
    public void SteamVrWithoutAConfirmedStream_LeavesAudioAloneEvenWithConfiguredDevices()
    {
        var settings = new AudioSwitchSettings { VrPlaybackDeviceId = UsbHeadset, VrRecordingDeviceId = DesktopMic };

        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamVrUnconfirmed, settings, Playback(steam: false), Recording(steam: false));

        Assert.True(plan.LeavesDefaultsAlone);
        Assert.Contains(plan.Notes, note => note.Contains("without a confirmed headset stream", StringComparison.Ordinal));
    }

    [Fact]
    public void AmbiguousProvider_IgnoresAnotherProvidersExplicitEndpoint()
    {
        var settings = new AudioSwitchSettings { VrPlaybackDeviceId = Oculus };

        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamVrUnconfirmed, settings, Playback(steam: false), Recording(steam: false));

        Assert.True(plan.LeavesDefaultsAlone);
    }

    [Fact]
    public void MissingExplicitDevice_IsReportedNotReplaced()
    {
        var settings = new AudioSwitchSettings { VrPlaybackDeviceId = "{unplugged}" };

        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.MetaLink, settings, Playback(), Recording());

        Assert.Null(plan.Targets.Playback);
        Assert.Contains(plan.Notes, note => note.Contains("not active yet", StringComparison.Ordinal));
    }

    [Fact]
    public void VirtualDesktop_UsesItsEndpointsOrLeavesDefaultsAlone()
    {
        var with = ProviderAudioPlanner.Plan(PcvrStreamingProvider.VirtualDesktop, new AudioSwitchSettings(), Playback(vd: true), Recording(vd: true));
        var without = ProviderAudioPlanner.Plan(PcvrStreamingProvider.VirtualDesktop, new AudioSwitchSettings(), Playback(steam: false), Recording(steam: false));

        Assert.Equal(VdSpeakers, with.Targets.Playback);
        Assert.Equal(VdMic, with.Targets.Recording);
        Assert.True(without.LeavesDefaultsAlone);
        Assert.Contains(without.Notes, note => note.Contains("No Virtual Desktop audio endpoint", StringComparison.Ordinal));
    }

    [Fact]
    public void SeparateCommunicationsEndpoints_ArePreserved()
    {
        var settings = new AudioSwitchSettings
        {
            VrCommunicationsPlaybackDeviceId = UsbHeadset,
            VrCommunicationsRecordingDeviceId = DesktopMic
        };

        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamLink, settings, Playback(SteamSpeakers), Recording());

        Assert.Equal(SteamSpeakers, plan.Targets.Playback);
        Assert.Equal(UsbHeadset, plan.Targets.CommunicationsPlayback);
        Assert.Equal(DesktopMic, plan.Targets.CommunicationsRecording);
    }

    [Fact]
    public void CommunicationsRoleOff_LeavesCommunicationsAlone()
    {
        var settings = new AudioSwitchSettings { AlsoSetCommunicationsRole = false };

        var plan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamLink, settings, Playback(SteamSpeakers), Recording());

        Assert.Equal(SteamSpeakers, plan.Targets.Playback);

        Assert.Null(plan.Targets.CommunicationsPlayback);
        Assert.Null(plan.Targets.CommunicationsRecording);
    }

    private static readonly AudioRoleIds Fallback = new(Speakers, DesktopMic, Speakers, DesktopMic);

    [Fact]
    public void Restore_PutsBackOnlyRolesTheTrayOwns()
    {
        var owned = new AudioRoleIds(Oculus, null, Oculus, null);
        var current = new AudioRoleIds(Oculus, SteamMic, Oculus, SteamMic);

        var steps = ProviderAudioPlanner.PlanRestore(owned, current, Fallback, _ => true);

        Assert.Equal(Speakers, steps[0].TargetId);
        Assert.Null(steps[1].TargetId);
        Assert.Equal("not changed by the tray", steps[1].SkipReason);
        Assert.Equal(Speakers, steps[2].TargetId);
    }

    [Fact]
    public void Restore_LeavesARoleTheUserChangedDuringTheSession()
    {
        var owned = new AudioRoleIds(Oculus, null, null, null);
        var current = new AudioRoleIds(UsbHeadset, DesktopMic, UsbHeadset, DesktopMic);

        var step = ProviderAudioPlanner.PlanRestore(owned, current, Fallback, _ => true)[0];

        Assert.Null(step.TargetId);
        Assert.Contains("changed during the session", step.SkipReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Restore_DoesNotInventAFallback()
    {
        var owned = new AudioRoleIds(Oculus, null, null, null);
        var current = new AudioRoleIds(Oculus, null, null, null);

        var noFallback = ProviderAudioPlanner.PlanRestore(owned, current, AudioRoleIds.None, _ => true)[0];
        var unplugged = ProviderAudioPlanner.PlanRestore(owned, current, Fallback, id => id != Speakers)[0];

        Assert.Contains("no desktop fallback", noFallback.SkipReason, StringComparison.Ordinal);
        Assert.Contains("not connected", unplugged.SkipReason, StringComparison.Ordinal);
    }

    /// <summary>
    /// November 26 audio, replayed: Steam Link had already made Steam Streaming the default when the tray saw the
    /// session. The released build stored Steam Streaming as the desktop fallback, switched to Oculus Virtual Audio,
    /// and later "restored" Steam Streaming. Now: the Steam Streaming endpoint is never a fallback, Steam Link keeps
    /// its endpoint (nothing owned), Air Link switches to Oculus (owned), and the end restores the real desktop device.
    /// </summary>
    [Fact]
    public void November26_AudioSequence_KeepsTheDesktopFallbackAndRoutesEachProvider()
    {
        Assert.True(AudioEndpointClassifier.IsSessionEndpoint("Speakers (Steam Streaming Speakers)"));
        Assert.True(AudioEndpointClassifier.IsSessionEndpoint("Microphone (Steam Streaming Microphone)"));

        var steamPlan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.SteamLink, new AudioSwitchSettings(), Playback(SteamSpeakers), Recording());
        var steamOwned = OwnedAfterApply(steamPlan, new AudioRoleIds(SteamSpeakers, SteamMic, SteamSpeakers, SteamMic));
        Assert.Equal(SteamSpeakers, steamPlan.Targets.Playback);
        Assert.False(steamOwned.Any);

        var airPlan = ProviderAudioPlanner.Plan(PcvrStreamingProvider.MetaLink, new AudioSwitchSettings(), Playback(steam: false), Recording(steam: false));
        var airOwned = OwnedAfterApply(airPlan, new AudioRoleIds(Speakers, DesktopMic, Speakers, DesktopMic));
        Assert.Equal(Oculus, airOwned.Playback);

        var restore = ProviderAudioPlanner.PlanRestore(
            airOwned,
            new AudioRoleIds(Oculus, DesktopMic, Oculus, DesktopMic),
            Fallback,
            _ => true);
        Assert.Equal(Speakers, restore[0].TargetId);
        Assert.DoesNotContain(restore, step => step.TargetId == SteamSpeakers);
    }

    /// <summary>Mirrors AudioDeviceService.ApplyVrRoute: a role is owned only when its target differs from the current default.</summary>
    private static AudioRoleIds OwnedAfterApply(AudioRoutePlan plan, AudioRoleIds current)
    {
        static string? Own(string? target, string? now) =>
            target is not null && !string.Equals(target, now, StringComparison.OrdinalIgnoreCase) ? target : null;

        return new AudioRoleIds(
            Own(plan.Targets.Playback, current.Playback),
            Own(plan.Targets.Recording, current.Recording),
            Own(plan.Targets.CommunicationsPlayback, current.CommunicationsPlayback),
            Own(plan.Targets.CommunicationsRecording, current.CommunicationsRecording));
    }

    [Fact]
    public void Merge_KeepsEarlierOwnershipForRolesNotSetAgain()
    {
        var first = new AudioRoleIds(Oculus, null, Oculus, null);
        var second = new AudioRoleIds(null, SteamMic, null, SteamMic);

        var merged = first.Merge(second);

        Assert.Equal(new AudioRoleIds(Oculus, SteamMic, Oculus, SteamMic), merged);
    }

    [Theory]
    [InlineData("Speakers (Steam Streaming Speakers)", AudioEndpointFamily.SteamStreaming)]
    [InlineData("Microphone (Steam Streaming Microphone)", AudioEndpointFamily.SteamStreaming)]
    [InlineData("Lautsprecher (Steam Streaming Speakers)", AudioEndpointFamily.SteamStreaming)]
    [InlineData("Headphones (Oculus Virtual Audio Device)", AudioEndpointFamily.MetaHeadset)]
    [InlineData("Headphones (Rift Audio)", AudioEndpointFamily.MetaHeadset)]
    [InlineData("Speakers (Virtual Desktop Audio)", AudioEndpointFamily.VirtualDesktop)]
    [InlineData("VIVE Pro Multimedia Audio", AudioEndpointFamily.OtherVrHeadset)]
    [InlineData("Speakers (Realtek(R) Audio)", AudioEndpointFamily.Desktop)]
    [InlineData("Headset Earphone (HyperX Cloud)", AudioEndpointFamily.Desktop)]
    [InlineData("CABLE Input (VB-Audio Virtual Cable)", AudioEndpointFamily.Desktop)]
    [InlineData("", AudioEndpointFamily.Desktop)]
    public void EndpointClassifier_UsesProductNamesNotLocalizedPrefixes(string name, AudioEndpointFamily family)
    {
        Assert.Equal(family, AudioEndpointClassifier.Classify(name));
        Assert.Equal(family != AudioEndpointFamily.Desktop, AudioEndpointClassifier.IsSessionEndpoint(name));
    }
}
