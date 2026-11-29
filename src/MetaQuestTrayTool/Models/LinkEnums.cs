namespace MetaQuestTrayTool.Models;

public enum DistortionCurvature
{
    Default,
    Low,
    High
}

public enum EncodeDynamicBitrateMode
{
    Default,
    Disabled,
    Enabled
}

public enum LinkSharpeningMode
{
    Default,
    Disabled,
    Normal,
    Quality
}

public enum MobileAswMode
{
    Default,
    Disabled,
    Enabled
}

/// <summary>
/// Meta Link codec override. Evidence: HEVC=1 displays H.265; deleting HEVC displays Default
/// (issue #4, 2026-09-08). HEVC=0 is the value an elevated ODT left after H.264 was selected
/// (Meta Horizon Link 210.0.0.99.541, 2026-11-29; see docs/investigations/2026-11-29-air-link-stability-workaround.md).
/// New members are appended so saved names and numbers of the older members never change.
/// </summary>
public enum LinkCodecMode
{
    /// <summary>Leave the HEVC value alone unless applying global defaults, which delete it.</summary>
    Default = 0,

    /// <summary>
    /// Remove the HEVC override (ODT then shows Default; Meta picks the codec). Kept exactly
    /// as before for existing users; it never writes HEVC=0. See <see cref="H264Explicit"/>.
    /// </summary>
    H264 = 1,

    /// <summary>Write the observed HEVC=1 override (H.265).</summary>
    Hevc = 2,

    /// <summary>
    /// Write HEVC=0, the value an elevated ODT left after H.264 was selected on the
    /// 2026-11-29 test system. Unlike <see cref="H264"/>, it does not leave the codec to Meta.
    /// </summary>
    H264Explicit = 3
}

/// <summary>
/// Sliced-encoding override. NumSlices=1 displayed Off and deletion displayed Default (issue #4).
/// NumSlices=5 is the value an elevated ODT left after sliced encoding was set On
/// (Meta Horizon Link 210.0.0.99.541, 2026-11-29). Other slice counts are not written.
/// </summary>
public enum SlicedEncodingMode
{
    /// <summary>Leave NumSlices alone unless applying global defaults, which delete it.</summary>
    Default = 0,

    /// <summary>Write NumSlices=1, observed to display Off in ODT.</summary>
    Disabled = 1,

    /// <summary>Write NumSlices=5, the value ODT left for On on the 2026-11-29 test system.</summary>
    Enabled = 2
}

public static class LinkCodecModeLabels
{
    public const string Tooltip =
        "Select the Meta Link encoder preference. H.265 / HEVC writes HEVC=1. \"H.264 (explicit)\" writes HEVC=0, the value Oculus Debug Tool left when H.264 was selected on a tested Meta Horizon Link 210 install. \"H.264 (remove HEVC override)\" deletes HEVC, which ODT shows as Default, so Meta chooses the codec.";

    public static string Describe(LinkCodecMode mode) => mode switch
    {
        LinkCodecMode.H264 => "H.264 (remove HEVC override)",
        LinkCodecMode.H264Explicit => "H.264 (explicit, HEVC = 0)",
        LinkCodecMode.Hevc => "H.265 / HEVC",
        _ => "Default / Meta controlled"
    };
}

public static class SlicedEncodingModeLabels
{
    public const string Tooltip =
        "Default leaves sliced encoding to Meta and removes NumSlices only when applying defaults. Disabled writes NumSlices=1, which ODT displayed as Off. On writes NumSlices=5, the value Oculus Debug Tool left when sliced encoding was set On on a tested Meta Horizon Link 210 install. Other slice counts are never written.";

    public static string Describe(SlicedEncodingMode mode) => mode switch
    {
        SlicedEncodingMode.Disabled => "Disabled (NumSlices = 1)",
        SlicedEncodingMode.Enabled => "On (NumSlices = 5)",
        _ => "Default / Meta controlled"
    };
}
