using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Services;

public enum HeadsetFamily
{
    Unknown,
    Quest1,
    Quest2,
    QuestPro,
    Quest3,
    Quest3S
}

public enum CapabilityState
{
    Verified,
    DocumentedModel,
    Experimental,
    Unsupported,
    Unknown,
    TemporarilyUnavailable
}

/// <summary>
/// Classifies a Meta Quest from its model string and, when available, its device codename
/// (<c>ro.product.device</c>). Quest 3S is matched before Quest 3 so experimental Quest 3-only behavior cannot
/// leak through the shared "Quest 3" substring. A model that does not name a Quest is Unknown, so a phone called
/// "A3S" or a "Conquest" tablet is never treated as a Quest. When the model and codename disagree the result is
/// Unknown, because a capability must not be granted on contradictory identity.
/// </summary>
public static class HeadsetFamilyClassifier
{
    private static readonly Regex QuestThreeS = new(@"\bQuest\s*3\s*S\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex QuestWord = new(@"\bQuest\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static HeadsetFamily Classify(string? model)
    {
        var name = Normalize(model);
        if (name.Length == 0 || !QuestWord.IsMatch(name))
        {
            return HeadsetFamily.Unknown;
        }

        if (QuestThreeS.IsMatch(name))
        {
            return HeadsetFamily.Quest3S;
        }

        if (name.Contains("Quest Pro", StringComparison.OrdinalIgnoreCase))
        {
            return HeadsetFamily.QuestPro;
        }

        if (Regex.IsMatch(name, @"\bQuest\s*3\b", RegexOptions.IgnoreCase))
        {
            return HeadsetFamily.Quest3;
        }

        if (Regex.IsMatch(name, @"\bQuest\s*2\b", RegexOptions.IgnoreCase))
        {
            return HeadsetFamily.Quest2;
        }

        if (name.Equals("Quest", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Oculus Quest", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Meta Quest", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(name, @"\bQuest\s*1\b", RegexOptions.IgnoreCase))
        {
            return HeadsetFamily.Quest1;
        }

        return HeadsetFamily.Unknown;
    }

    /// <summary>
    /// Device codenames reported by Quest firmware: monterey (Quest), hollywood (Quest 2), seacliff (Quest Pro),
    /// eureka (Quest 3), panther (Quest 3S). "panther" is also a Pixel 7 codename, so it is used only together
    /// with a Quest model string, never alone.
    /// </summary>
    public static HeadsetFamily ClassifyCodename(string? codename) => (codename ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "monterey" => HeadsetFamily.Quest1,
        "hollywood" => HeadsetFamily.Quest2,
        "seacliff" => HeadsetFamily.QuestPro,
        "eureka" => HeadsetFamily.Quest3,
        "panther" => HeadsetFamily.Quest3S,
        _ => HeadsetFamily.Unknown
    };

    public static HeadsetFamily Classify(string? model, string? codename)
    {
        var fromModel = Classify(model);
        var fromCodename = ClassifyCodename(codename);
        if (fromCodename == HeadsetFamily.Quest3S && fromModel == HeadsetFamily.Unknown)
        {
            // A bare "panther" is a Pixel 7 as well.
            return HeadsetFamily.Unknown;
        }

        if (fromModel == HeadsetFamily.Unknown)
        {
            return fromCodename;
        }

        if (fromCodename == HeadsetFamily.Unknown || fromCodename == fromModel)
        {
            return fromModel;
        }

        return HeadsetFamily.Unknown;
    }

    public static bool IsMetaQuest(HeadsetFamily family) => family != HeadsetFamily.Unknown;

    public static string Normalize(string? model) => (model ?? string.Empty).Replace('_', ' ').Trim();
}
