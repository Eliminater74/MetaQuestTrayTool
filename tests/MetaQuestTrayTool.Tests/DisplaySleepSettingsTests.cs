using System.Text.Json;
using System.Text.Json.Serialization;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>PCVR Display Management settings: defaults, persistence, v1.2.2 migration, import and wiring.</summary>
public class DisplaySleepSettingsTests
{
    private static readonly JsonSerializerOptions SettingsJson = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void DefaultsAreOffWithTheSuggestedValues()
    {
        var settings = new DisplaySleepSettings();
        Assert.False(settings.Enabled);
        Assert.Equal(30, settings.DelaySeconds);
        Assert.True(settings.ReturnToSleepAfterInactivity);
        Assert.Equal(120, settings.InactivitySeconds);
        Assert.True(settings.WakeWhenSessionEnds);
        Assert.True(settings.KeepComputerAwake);
        Assert.True(settings.MetaAirLink && settings.MetaWiredLink && settings.SteamLink);
        Assert.Equal(new[] { 0, 15, 30, 60, 120, 300, 600 }, DisplaySleepSettings.DelayChoicesSeconds);
    }

    [Fact]
    public void AV122SettingsFileWithoutTheSectionLoadsWithTheFeatureOff()
    {
        var loaded = SettingsService.ParseImport("""{"LinkSettings":{"BitrateMbps":200},"Power":{"AutoSwitchEnabled":true}}""");
        Assert.NotNull(loaded.DisplaySleep);
        Assert.False(loaded.DisplaySleep.Enabled);
        Assert.Equal(30, loaded.DisplaySleep.DelaySeconds);
    }

    [Fact]
    public void SettingsRoundTripThroughTheLoader()
    {
        var settings = new AppSettings();
        settings.DisplaySleep.Enabled = true;
        settings.DisplaySleep.DelaySeconds = 120;
        settings.DisplaySleep.SteamLink = false;
        settings.DisplaySleep.ReturnToSleepAfterInactivity = false;
        settings.DisplaySleep.InactivitySeconds = 600;
        settings.DisplaySleep.KeepComputerAwake = false;

        var loaded = SettingsService.ParseImport(JsonSerializer.Serialize(settings, SettingsJson)).DisplaySleep;

        Assert.True(loaded.Enabled);
        Assert.Equal(120, loaded.DelaySeconds);
        Assert.False(loaded.SteamLink);
        Assert.True(loaded.MetaAirLink);
        Assert.False(loaded.ReturnToSleepAfterInactivity);
        Assert.Equal(600, loaded.InactivitySeconds);
        Assert.False(loaded.KeepComputerAwake);
    }

    [Fact]
    public void TheSectionUsesOnlyNumbersAndBooleansSoOlderBuildsCanStillReadTheFile()
    {
        foreach (var property in typeof(DisplaySleepSettings).GetProperties())
        {
            Assert.True(property.PropertyType == typeof(bool) || property.PropertyType == typeof(int),
                $"{property.Name} is {property.PropertyType.Name}; an enum value unknown to an older build would break its settings load.");
        }
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(1, 0)]
    [InlineData(20, 15)]
    [InlineData(45, 30)]
    [InlineData(100000, 600)]
    public void HandEditedDelaysSnapToTheOfferedChoices(int raw, int expected)
    {
        var settings = new DisplaySleepSettings { DelaySeconds = raw };
        Assert.True(settings.Normalize());
        Assert.Equal(expected, settings.DelaySeconds);
    }

    [Fact]
    public void ImportCorrectsOutOfRangeValuesAndSaysSo()
    {
        var settings = SettingsService.ParseImport("""{"DisplaySleep":{"Enabled":true,"DelaySeconds":7,"InactivitySeconds":5}}""");
        var review = SettingsService.SanitizeImported(settings);

        Assert.Equal(0, settings.DisplaySleep.DelaySeconds);
        Assert.Equal(60, settings.DisplaySleep.InactivitySeconds);
        Assert.Contains(review.Corrected, line => line.Contains("DisplaySleep", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0, "Immediately")]
    [InlineData(15, "15 seconds")]
    [InlineData(60, "1 minute")]
    [InlineData(120, "2 minutes")]
    [InlineData(600, "10 minutes")]
    public void ChoicesHaveReadableLabels(int seconds, string label)
    {
        Assert.Equal(label, DisplaySleepSettings.DescribeSeconds(seconds));
    }

    [Fact]
    public void SupportSummaryNamesTheSetting()
    {
        var summary = SupportBundleService.BuildSettingsSummary(new AppSettings());
        Assert.Contains("Automatic monitor sleep during PCVR: False", summary);
    }

    // ---- Wiring: one session source, existing lifecycle hooks, bounded exit ----

    [Fact]
    public void ConfirmedSessionsAndSessionEndsComeFromTheExistingWatcher()
    {
        var watcher = Source("Services", "LinkSessionWatchService.cs");
        var connect = Body(watcher, "private void RunConnectActions(");
        Assert.Contains("_app.MonitorSleep?.NotifySessionConfirmed(update.Current, update.Generation);", connect);
        var ended = Body(watcher, "private void LogSessionEnded(");
        Assert.Contains("_app.MonitorSleep?.NotifySessionEnded(ended);", ended);

        // Unconfirmed SteamVR never reaches the monitor-sleep service.
        var unconfirmedBranch = watcher[watcher.IndexOf("case PcvrSessionEffect.Unconfirmed:", StringComparison.Ordinal)..];
        unconfirmedBranch = unconfirmedBranch[..unconfirmedBranch.IndexOf("return;", StringComparison.Ordinal)];
        Assert.DoesNotContain("NotifySessionConfirmed", unconfirmedBranch);
    }

    [Fact]
    public void SuspendAndResumeComeFromTheExistingPowerWatcher()
    {
        var power = Source("Services", "PowerWatchService.cs");
        Assert.Contains("_app.MonitorSleep?.NotifySystemSuspending()", power);
        Assert.Contains("_app.MonitorSleep?.NotifySystemResumed()", power);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            string.Join("\n", Directory.GetFiles(Path.Combine(RepositoryRoot(), "src", "MetaQuestTrayTool"), "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Select(File.ReadAllText)),
            @"SystemEvents\.PowerModeChanged \+="));
    }

    [Fact]
    public void ExitRestoresDisplayManagementInsideAWatchdogStep()
    {
        var app = Source("App.xaml.cs");
        var onExit = app[app.IndexOf("protected override void OnExit", StringComparison.Ordinal)..];
        var step = onExit.IndexOf("watchdog.Step(\"restore display management\"", StringComparison.Ordinal);
        Assert.True(step >= 0);
        Assert.True(onExit.IndexOf("_monitorSleep.Shutdown()", StringComparison.Ordinal) > step);
    }

    [Fact]
    public void TheWindowsLayerUsesOnlyNonBlockingCallsAndNoInputHooksOrInjection()
    {
        var platform = Source("Services", "DisplaySleep", "WindowsMonitorSleepPlatform.cs");
        Assert.Contains("PostMessage(", platform);
        Assert.Contains("GUID_CONSOLE_DISPLAY_STATE", platform);
        Assert.Contains("PowerRequestSystemRequired", platform);
        foreach (var forbidden in new[]
                 {
                     "SendMessage(", "HWND_BROADCAST", "SetWindowsHookEx", "SendInput", "keybd_event", "mouse_event",
                     "ES_CONTINUOUS", "PowerRequestDisplayRequired", "ChangeDisplaySettings", "SetDisplayConfig",
                     "PowerWriteACValueIndex", "LockWorkStation"
                 })
        {
            Assert.DoesNotContain(forbidden, platform);
        }
    }

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([RepositoryRoot(), "src", "MetaQuestTrayTool", .. parts]));

    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var next = source.IndexOf("\n    private ", start + signature.Length, StringComparison.Ordinal);
        return next < 0 ? source[start..] : source[start..next];
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
