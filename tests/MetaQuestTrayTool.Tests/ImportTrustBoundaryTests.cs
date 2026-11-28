using System.Text.Json;
using System.Text.Json.Serialization;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// SEC-008 / SEC-003 / SEC-009: imported settings are untrusted input. These tests only call the parsing and
/// sanitizing helpers and temporary files; none of them reads or writes %AppData%\MetaQuestTrayTool.
/// </summary>
public class ImportTrustBoundaryTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void ImportedCommandsAreKeptButHeldBackFromEveryAutomaticPath()
    {
        var settings = new AppSettings();
        settings.Headset.CustomAdbCommands = ["setprop debug.oculus.textureWidth 2048"];
        settings.CustomCommands.CliCommands = ["server: asw.Off"];
        settings.CustomCommands.AdbCommands = ["input keyevent 3"];
        var profile = new GameProfile { Name = "Game" };
        profile.CustomCommands.CliCommands = ["server: pixelDensity 1.2"];
        profile.CustomCommands.AdbCommands = ["am force-stop com.example"];
        settings.Profiles.Add(profile);

        SettingsService.SanitizeImported(settings);

        Assert.Single(settings.Headset.CustomAdbCommands);
        Assert.True(settings.Headset.CustomAdbCommandsRequireReview);
        Assert.Empty(settings.CustomCommands.RunnableCli);
        Assert.Empty(settings.CustomCommands.RunnableAdb);
        Assert.Empty(profile.CustomCommands.RunnableCli);
        Assert.Empty(profile.CustomCommands.RunnableAdb);
        Assert.True(settings.CustomCommands.HasCommandsAwaitingReview);

        var held = SettingsService.DescribeImportedCommands(settings);
        Assert.Equal(5, held.Count);
        Assert.Contains(held.Lines, line => line.Contains("am force-stop com.example", StringComparison.Ordinal));

        SettingsService.ClearReviewFlags(settings);
        Assert.Equal(["input keyevent 3"], settings.CustomCommands.RunnableAdb);
        Assert.Equal(["am force-stop com.example"], profile.CustomCommands.RunnableAdb);
        Assert.False(settings.Headset.CustomAdbCommandsRequireReview);
        Assert.False(SettingsService.DescribeImportedCommands(settings).Any);
    }

    [Fact]
    public void OnlyOverlayNamesBeyondTheBuiltInListAreHeldBack()
    {
        var defaults = new AppSettings { CloseOverlaysOnLinkConnect = true };
        SettingsService.SanitizeImported(defaults);
        Assert.False(defaults.OverlayCloseRequiresReview);

        var added = new AppSettings { CloseOverlaysOnLinkConnect = true };
        added.OverlayCloseProcesses = [.. added.OverlayCloseProcesses, "chrome.exe"];
        SettingsService.SanitizeImported(added);
        Assert.True(added.OverlayCloseRequiresReview);
        Assert.Contains(SettingsService.DescribeImportedCommands(added).Lines, line => line.Trim() == "chrome");
    }

    [Fact]
    public void AnUnchangedEditorRoundTripKeepsTheHoldButARealEditReleasesIt()
    {
        var set = new CustomCommandSet { AdbCommands = ["# comment", "  input keyevent 3  ", "", "echo a\necho b"] };
        set.AdbCommands = SettingsService.NormalizeCommands(set.AdbCommands, "test");
        set.AdbRequiresReview = true;
        Assert.Equal(["input keyevent 3", "echo a", "echo b"], set.AdbCommands);

        // The editor shows ToAdbText and saves it back on any page change.
        set.SetAdbFromText(set.ToAdbText());
        Assert.True(set.AdbRequiresReview);

        set.SetAdbFromText(set.ToAdbText() + Environment.NewLine + "input keyevent 4");
        Assert.False(set.AdbRequiresReview);
        Assert.Equal(4, set.RunnableAdb.Count);
    }

    [Fact]
    public void NullListsAndNullEntriesBecomeEmptyInsteadOfThrowingLater()
    {
        var settings = SettingsService.ParseImport(
            "{\"Headset\":{\"CustomAdbCommands\":[null,\"ls\",\"\"]},"
            + "\"CustomCommands\":{\"CliCommands\":null,\"AdbCommands\":[null]},"
            + "\"OverlayCloseProcesses\":[null,\"rtss.exe\",\"RTSS\"],"
            + "\"ProfileIgnoreProcesses\":null,"
            + "\"Profiles\":[null,{\"Name\":\"x\",\"CustomCommands\":{\"AdbCommands\":null,\"CliCommands\":[null,\"server: asw.Off\"]}}]}");

        var review = SettingsService.SanitizeImported(settings);

        Assert.Equal(["ls"], settings.Headset.CustomAdbCommands);
        Assert.Empty(settings.CustomCommands.CliCommands);
        Assert.Empty(settings.CustomCommands.AdbCommands);
        Assert.Equal(["rtss"], settings.OverlayCloseProcesses);
        Assert.Empty(settings.ProfileIgnoreProcesses);
        var profile = Assert.Single(settings.Profiles);
        Assert.Empty(profile.CustomCommands.AdbCommands);
        Assert.Equal(["server: asw.Off"], profile.CustomCommands.CliCommands);
        Assert.Contains(review.Corrected, text => text.Contains("profile entr", StringComparison.Ordinal));
    }

    [Fact]
    public void ControlCharactersOverlongLinesAndExcessLinesAreDropped()
    {
        var lines = new List<string?> { "ok", "bad\u0007bell", new string('x', SettingsService.MaxCommandLineLength + 1) };
        lines.AddRange(Enumerable.Range(0, SettingsService.MaxCommandLinesPerList + 5).Select(i => "line " + i));
        var corrected = new List<string>();

        var normalized = SettingsService.NormalizeCommands(lines, "test lines", corrected);

        Assert.Equal(SettingsService.MaxCommandLinesPerList, normalized.Count);
        Assert.Equal("ok", normalized[0]);
        Assert.DoesNotContain(normalized, line => line.Contains('\u0007'));
        Assert.Single(corrected);
    }

    [Fact]
    public void UnknownNumericEnumValuesAreResetBeforeTheyReachTheApplyPath()
    {
        var settings = SettingsService.ParseImport("{\"Headset\":{\"CpuLevel\":9,\"GpuLevel\":2,\"RefreshRate\":77,\"Ffr\":40}}");

        var review = SettingsService.SanitizeImported(settings);

        Assert.Null(settings.Headset.CpuLevel);
        Assert.Equal(HeadsetPerformanceLevel.Level2, settings.Headset.GpuLevel);
        Assert.Equal(new HeadsetSettings().RefreshRate, settings.Headset.RefreshRate);
        Assert.Equal(new HeadsetSettings().Ffr, settings.Headset.Ffr);
        Assert.Equal(3, review.Corrected.Count(text => text.Contains("unknown value", StringComparison.Ordinal)));
        Assert.DoesNotContain(HeadsetSettingsService.PerformanceOverrides(settings.Headset), pair => pair.Key.EndsWith("cpuLevel", StringComparison.Ordinal));
    }

    [Fact]
    public void StartupAndElevationChoicesStayAsTheyAreOnThisPc()
    {
        var current = new AppSettings { StartWithWindows = false, StartWithWindowsAsAdministrator = false, AutomaticElevation = false };
        var imported = new AppSettings { StartWithWindows = true, StartWithWindowsAsAdministrator = true, AutomaticElevation = true };

        var review = SettingsService.SanitizeImported(imported, current);

        Assert.False(imported.StartWithWindows);
        Assert.False(imported.StartWithWindowsAsAdministrator);
        Assert.False(imported.AutomaticElevation);
        Assert.Equal(3, review.KeptLocal.Count);
        Assert.Contains("Kept from this PC", review.ToDisplayText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("192.168.1.20", 5555, "192.168.1.20", 5555)]
    [InlineData("quest.local", 5555, "quest.local", 5555)]
    [InlineData("10.0.0.2;reboot", 5555, null, 5555)]
    [InlineData("a b", 70000, null, 5555)]
    public void WirelessAdbTargetsMustBeAHostAndAPort(string host, int port, string? expectedHost, int expectedPort)
    {
        var settings = new AppSettings();
        settings.Headset.WirelessHost = host;
        settings.Headset.WirelessPort = port;

        SettingsService.SanitizeImported(settings);

        Assert.Equal(expectedHost, settings.Headset.WirelessHost);
        Assert.Equal(expectedPort == 5555 ? new HeadsetSettings().WirelessPort : expectedPort, settings.Headset.WirelessPort);
    }

    [Fact]
    public void ReviewFlagsSurviveASaveAndAnOlderBackupWithoutThemIsStillQuarantined()
    {
        var settings = new AppSettings();
        settings.CustomCommands.AdbCommands = ["input keyevent 3"];
        SettingsService.SanitizeImported(settings);
        var json = JsonSerializer.Serialize(settings, Options);
        var reloaded = JsonSerializer.Deserialize<AppSettings>(json, Options)!;
        Assert.True(reloaded.CustomCommands.AdbRequiresReview);
        Assert.Empty(reloaded.CustomCommands.RunnableAdb);

        // A backup written by v1.2.0-beta.1 has no review fields at all.
        var old = SettingsService.ParseImport("{\"App\":\"Meta Quest Tray Tool\",\"Version\":\"1.2.0-beta.1\",\"Settings\":{\"CustomCommands\":{\"AdbCommands\":[\"input keyevent 3\"]}}}");
        Assert.False(old.CustomCommands.AdbRequiresReview);
        SettingsService.SanitizeImported(old);
        Assert.True(old.CustomCommands.AdbRequiresReview);
    }

    // AUD-031: a bare settings.json used to import as defaults and wipe every profile.
    [Fact]
    public void ABareSettingsFileAndAnExportedBackupBothImportTheirOwnContent()
    {
        var bare = SettingsService.ParseImport("{\"ShowNotifications\":false,\"Profiles\":[{\"Name\":\"Half-Life: Alyx\",\"ProcessName\":\"hlvr\"}]}");
        Assert.False(bare.ShowNotifications);
        Assert.Equal("hlvr", Assert.Single(bare.Profiles).ProcessName);

        var wrapped = SettingsService.ParseImport("{\"App\":\"Meta Quest Tray Tool\",\"Version\":\"1.2.0\",\"settings\":{\"ShowNotifications\":false,\"Profiles\":[{\"Name\":\"A\"},{\"Name\":\"B\"}]}}");
        Assert.False(wrapped.ShowNotifications);
        Assert.Equal(2, wrapped.Profiles.Count);

        Assert.Throws<InvalidOperationException>(() => SettingsService.ParseImport("[1,2,3]"));
        Assert.Throws<InvalidOperationException>(() => SettingsService.ParseImport("{\"Settings\":\"not an object\"}"));
    }

    [Fact]
    public void MalformedAndOversizedFilesAreRefusedBeforeAnythingIsStored()
    {
        Assert.Throws<InvalidOperationException>(() => SettingsService.ParseImport("{\"Headset\": [1,2"));
        Assert.Throws<InvalidOperationException>(() => SettingsService.ParseImport("{\"Headset\":{\"CpuLevel\":\"Level99\"}}"));

        var path = Path.Combine(Path.GetTempPath(), "mqt-import-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            using (var stream = File.Create(path))
            {
                stream.SetLength(SettingsService.MaxImportBytes + 1);
            }

            var error = Assert.Throws<InvalidOperationException>(() => SettingsService.ReadImportFile(path));
            Assert.Contains("larger than", error.Message, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => SettingsService.ReadImportFile(path + ".missing"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("debug.oculus.gpuLevel", "4", true)]
    [InlineData("debug.oculus.capture.bitrate", "20000000", true)]
    [InlineData("debug.oculus.gpuLevel", "4 ;reboot", false)]
    [InlineData("debug.oculus.gpuLevel", "$(reboot)", false)]
    [InlineData("debug.oculus.gpuLevel", "`id`", false)]
    [InlineData("debug.oculus.gpuLevel", "'4'", false)]
    [InlineData("debug.oculus.gpuLevel", "4\nreboot", false)]
    [InlineData("debug.oculus.gpuLevel", "", false)]
    [InlineData("persist.sys.locale", "en", false)]
    [InlineData("ro.debuggable", "1", false)]
    [InlineData("debug.oculus.gpuLevel reboot", "4", false)]
    public void SetPropSendsOnlyDebugNamesAndPlainValues(string name, string value, bool allowed)
    {
        if (allowed)
        {
            AdbService.ValidateSetProp(name, value);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => AdbService.ValidateSetProp(name, value));
        }
    }

    [Theory]
    [InlineData("rtss", 7, 1, @"C:\Program Files (x86)\RivaTuner Statistics Server\RTSS.exe", true, "")]
    [InlineData("rtss", 7, 2, null, true, "")]
    [InlineData("rtss", 7, 1, null, true, "")]
    [InlineData("explorer", 7, 1, @"C:\Windows\explorer.exe", false, "protected name")]
    [InlineData("vrmonitor", 7, 1, null, false, "protected name")]
    [InlineData("helper", 7, 2, @"C:\Users\x\helper.exe", false, "another Windows session")]
    [InlineData("helper", 7, 1, @"C:\Windows\System32\helper.exe", false, "part of Windows")]
    [InlineData("helper", 7, 1, @"C:\Program Files\MetaQuestTrayTool\helper.exe", false, "part of this app")]
    [InlineData("helper", 42, 1, @"C:\Users\x\helper.exe", false, "this app")]
    public void OverlayCloseRequiresSessionAndPathOwnership(string name, int pid, int session, string? path, bool expected, string reason)
    {
        // Row 2 uses session 2 for the candidate and the current session, so the session matches.
        var current = session == 2 && name == "rtss" ? 2 : 1;
        var candidate = new ProcessCandidate(name, pid, session, path);

        var allowed = OverlayClosePolicy.MayClose(candidate, current, 42, @"C:\Windows", @"C:\Program Files\MetaQuestTrayTool\", out var why);

        Assert.Equal(expected, allowed);
        Assert.Equal(reason, why);
    }

    [Theory]
    [InlineData(1, @"C:\Steam\steamapps\common\SteamVR\bin\win64\vrserver.exe", 1, @"C:\Steam\steamapps\common\SteamVR", true)]
    [InlineData(1, @"C:\Tools\vrserver.exe", 1, @"C:\Steam\steamapps\common\SteamVR", false)]
    [InlineData(2, @"C:\Steam\steamapps\common\SteamVR\bin\win64\vrserver.exe", 1, @"C:\Steam\steamapps\common\SteamVR", false)]
    [InlineData(1, null, 1, @"C:\Steam\steamapps\common\SteamVR", true)]
    [InlineData(1, @"C:\Tools\vrserver.exe", 1, null, true)]
    [InlineData(1, @"C:\Steam\steamapps\common\SteamVRBeta\bin\vrserver.exe", 1, @"C:\Steam\steamapps\common\SteamVR", false)]
    public void SteamVrRestartStopsOnlyRuntimeProcessesInThisSession(int processSession, string? path, int currentSession, string? root, bool expected)
    {
        Assert.Equal(expected, DashToSteamVrService.IsSteamVrRuntimeProcess(processSession, path, currentSession, root));
    }
}
