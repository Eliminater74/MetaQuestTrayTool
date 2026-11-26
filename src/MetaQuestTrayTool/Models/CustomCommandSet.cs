using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Models;

/// <summary>User-owned extra commands run after built-in CLI / ADB applies.</summary>
public sealed class CustomCommandSet
{
    private List<string> _cliCommands = [];
    private List<string> _adbCommands = [];

    public List<string> CliCommands
    {
        get => _cliCommands;
        set => _cliCommands = value ?? [];
    }

    public List<string> AdbCommands
    {
        get => _adbCommands;
        set => _adbCommands = value ?? [];
    }

    /// <summary>
    /// Set when these CLI lines came from an imported backup. They are not run automatically until the user
    /// approves them or edits them (an edit is user-authored content).
    /// </summary>
    public bool CliRequiresReview { get; set; }

    /// <summary>Same as <see cref="CliRequiresReview"/> for the ADB lines.</summary>
    public bool AdbRequiresReview { get; set; }

    public bool HasAny => CliCommands.Count > 0 || AdbCommands.Count > 0;

    /// <summary>The CLI lines that may run automatically now (empty while an import is under review).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> RunnableCli => CliRequiresReview ? [] : CliCommands;

    /// <summary>The ADB lines that may run automatically now (empty while an import is under review).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> RunnableAdb => AdbRequiresReview ? [] : AdbCommands;

    [JsonIgnore]
    public bool HasCommandsAwaitingReview =>
        (CliRequiresReview && CliCommands.Count > 0) || (AdbRequiresReview && AdbCommands.Count > 0);

    public string ToCliText() => string.Join(Environment.NewLine, CliCommands);
    public string ToAdbText() => string.Join(Environment.NewLine, AdbCommands);

    /// <summary>Replaces the CLI lines from an editor. A real change counts as the user's own content.</summary>
    public void SetCliFromText(string? text)
    {
        var parsed = ParseLines(text);
        if (!parsed.SequenceEqual(CliCommands, StringComparer.Ordinal))
        {
            CliCommands = parsed;
            CliRequiresReview = false;
        }
    }

    /// <summary>Replaces the ADB lines from an editor. A real change counts as the user's own content.</summary>
    public void SetAdbFromText(string? text)
    {
        var parsed = ParseLines(text);
        if (!parsed.SequenceEqual(AdbCommands, StringComparer.Ordinal))
        {
            AdbCommands = parsed;
            AdbRequiresReview = false;
        }
    }

    public CustomCommandSet Clone() => new()
    {
        CliCommands = [.. CliCommands],
        AdbCommands = [.. AdbCommands],
        CliRequiresReview = CliRequiresReview,
        AdbRequiresReview = AdbRequiresReview
    };

    public static List<string> ParseLines(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToList();
    }
}
