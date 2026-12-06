using System.IO;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Personal profiles of every storefront apply when their game process runs, as in v1.2.2 and v1.3.0-experimental.1.
/// <c>d8446d5</c> had limited automatic application to custom profiles and paused it whenever the PCVR library observed
/// a game. Personal profiles and PCVR game-session profiles own different settings, so neither can overwrite or
/// restore what the other applied.
/// </summary>
public sealed class PersonalProfileOwnershipTests
{
    private static readonly string Root = RepositoryRoot();

    [Theory]
    [InlineData(GamePlatform.Steam, "hlvr.exe", "hlvr")]
    [InlineData(GamePlatform.Meta, "BeatSaber", "beatsaber")]
    [InlineData(GamePlatform.Custom, "FlightSimulator2024.exe", "FlightSimulator2024")]
    public void SteamMetaAndCustomPersonalProfilesApplyWhenTheirProcessRuns(GamePlatform platform, string configured, string running)
    {
        var profile = new GameProfile { Name = "Game", Platform = platform, ProcessName = configured };

        var match = ProcessWatcherService.FindRunningProfile([profile], Running(running), _ => false);

        Assert.NotNull(match);
        Assert.Same(profile, match.Value.Profile);
        Assert.Equal(ProfileService.NormalizeProcessName(configured), match.Value.ProcessName);
    }

    [Fact]
    public void IgnoredStoppedAndBlankProcessesNeverMatchAndTheFirstMatchWins()
    {
        var blank = new GameProfile { Name = "Blank", Platform = GamePlatform.Steam, ProcessName = " " };
        var stopped = new GameProfile { Name = "Stopped", Platform = GamePlatform.Steam, ProcessName = "other" };
        var ignored = new GameProfile { Name = "Ignored", Platform = GamePlatform.Meta, ProcessName = "Discord" };
        var first = new GameProfile { Name = "First", Platform = GamePlatform.Steam, ProcessName = "game.exe" };
        var second = new GameProfile { Name = "Second", Platform = GamePlatform.Custom, ProcessName = "game" };
        var running = Running("discord", "game");

        var match = ProcessWatcherService.FindRunningProfile([blank, stopped, ignored, first, second], running,
            name => name.Equals("discord", StringComparison.OrdinalIgnoreCase));

        Assert.Same(first, match?.Profile);
        Assert.Null(ProcessWatcherService.FindRunningProfile([blank, stopped, ignored], running,
            name => name.Equals("discord", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void GameSessionsAndStorefrontsNoLongerGateAutomaticPersonalProfiles()
    {
        var watcher = Normalized(Read("src", "MetaQuestTrayTool", "Services", "ProcessWatcherService.cs"));
        var poll = Body(watcher, "    private void Poll()");
        foreach (var gate in new[] { "ShouldUseLegacyProfile", "GamePlatform", "library.Active", "HasPendingRecovery" })
            Assert.DoesNotContain(gate, poll);
        Assert.Contains("FindRunningProfile(profiles, running, IsIgnored)", poll);
        Assert.DoesNotContain("ShouldUseLegacyProfile", Read("src", "MetaQuestTrayTool", "Services", "PcvrGameLibrary.cs"));
    }

    [Fact]
    public void PersonalProfilesAndGameSessionProfilesNeverWriteOrRestoreTheSameSetting()
    {
        var app = Normalized(Read("src", "MetaQuestTrayTool", "App.xaml.cs"));
        var watcher = Normalized(Read("src", "MetaQuestTrayTool", "Services", "ProcessWatcherService.cs"));
        var personal = new[]
        {
            Body(app, "    public ProfileApplyResult ApplyProfile(GameProfile profile)"),
            Body(app, "    public string RestoreGlobalDefaults()"),
            Body(watcher, "    private void ApplyProfile(GameProfile profile, string processName)"),
            Body(watcher, "    private void RestoreDefaults(string processName)")
        };
        // Personal profiles never write the Windows power plan, which game sessions own.
        foreach (var body in personal)
        {
            Assert.DoesNotContain("Power", body);
            Assert.DoesNotContain("GameSessions", body);
        }

        // Game-session profiles write and restore only the Windows power plan.
        var transaction = Read("src", "MetaQuestTrayTool", "Services", "PcvrGameProfileTransaction.cs");
        foreach (var personalSetting in new[] { "DebugTool", "Link.", "OpenXr", "PcvrProfiles", "Adb", "ApplyProfile", "RestoreGlobalDefaults", "PriorityClass" })
            Assert.DoesNotContain(personalSetting, transaction);
        Assert.Contains("ChangeActivePlan", transaction);
    }

    [Fact]
    public void TheAutomaticProfileControlsKeepTheirPublishedNames()
    {
        var page = Read("src", "MetaQuestTrayTool", "Views", "Pages", "GameSettingsPage.xaml");
        Assert.Contains("Content=\"Auto-apply profiles\"", page);
        Assert.Contains("When a matching game process starts, apply its personal profile; restore globals when it exits.", page);
        Assert.Contains("turn on Auto-apply profiles for per-game overrides", page);
        Assert.Contains("new ToolStripMenuItem(\"Auto-apply when a game launches\")", Read("src", "MetaQuestTrayTool", "Tray", "TrayIconHost.cs"));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "src", "MetaQuestTrayTool"), "*.*", SearchOption.AllDirectories)
                     .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".xaml", StringComparison.Ordinal))
                     .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
            Assert.DoesNotContain("custom process profiles", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<string> Running(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    private static string Normalized(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The text of a member declared at class level (four-space indent) up to its closing brace.</summary>
    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{signature.Trim()}' was not found.");
        var end = source.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        Assert.True(end > start, $"The end of '{signature.Trim()}' was not found.");
        return source[start..end];
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts]));

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
