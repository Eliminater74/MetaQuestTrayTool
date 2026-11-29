using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// The selected update channel in settings.json: Stable for new installs and for every settings.json written by
/// v1.2.2 and earlier, persisted across restarts, tolerant of anything malformed (one bad value must not make the
/// whole file unreadable), and kept from this PC when a backup is imported.
/// </summary>
public class UpdateChannelSettingsTests
{
    [Fact]
    public void NewSettingsDefaultToStable()
    {
        var settings = new AppSettings();
        Assert.Equal("Stable", settings.Tray.UpdateChannel);
        Assert.Equal(ReleaseChannel.Stable, settings.Tray.SelectedUpdateChannel);
    }

    [Fact]
    public void ASettingsFileFromV122MigratesToStable()
    {
        // Shape of a v1.2.2 settings.json Tray section: no UpdateChannel property.
        const string json = """
            {
              "StartWithWindows": true,
              "Tray": {
                "StartMinimized": true,
                "CheckForUpdatesOnStart": true,
                "AutoUpdateCheckInterval": "Weekly",
                "LastUpdateCheckUtc": "2026-11-29T18:00:00+00:00",
                "Theme": "Dark"
              },
              "Profiles": []
            }
            """;
        var settings = SettingsService.DeserializeSettings(json)!;
        Assert.Equal(ReleaseChannel.Stable, settings.Tray.SelectedUpdateChannel);
        Assert.Null(settings.Tray.NormalizeUpdateChannel()); // nothing to report: Stable by default
        Assert.Equal(AppTheme.Dark, settings.Tray.Theme);
        Assert.True(settings.StartWithWindows);
    }

    [Fact]
    public void AMissingTraySectionStillMeansStable()
    {
        var settings = SettingsService.DeserializeSettings("""{ "StartWithWindows": false, "Profiles": [] }""")!;
        Assert.Equal(ReleaseChannel.Stable, settings.Tray.SelectedUpdateChannel);
    }

    [Theory]
    [InlineData("\"Nightly\"", "Nightly")]
    [InlineData("\"\"", "")]
    [InlineData("null", "(missing)")]
    [InlineData("7", "7")]
    [InlineData("1", "1")]
    [InlineData("true", "true")]
    [InlineData("{ \"Channel\": \"Beta\" }", "(missing)")]
    [InlineData("[\"Beta\"]", "(missing)")]
    public void MalformedChannelValuesDoNotBreakTheFileAndBecomeStable(string value, string reported)
    {
        var json = $$"""
            {
              "ShowNotifications": false,
              "Tray": { "UpdateChannel": {{value}}, "Theme": "Light", "MinimizeOnClose": false },
              "Profiles": []
            }
            """;
        var settings = SettingsService.DeserializeSettings(json)!;

        // The rest of the file was read normally.
        Assert.False(settings.ShowNotifications);
        Assert.Equal(AppTheme.Light, settings.Tray.Theme);
        Assert.False(settings.Tray.MinimizeOnClose);

        Assert.Equal(ReleaseChannel.Stable, settings.Tray.SelectedUpdateChannel);
        Assert.Equal(reported, settings.Tray.NormalizeUpdateChannel());
        Assert.Equal("Stable", settings.Tray.UpdateChannel);
    }

    [Theory]
    [InlineData(ReleaseChannel.Stable)]
    [InlineData(ReleaseChannel.Beta)]
    [InlineData(ReleaseChannel.Experimental)]
    public void TheSelectedChannelSurvivesARestart(ReleaseChannel channel)
    {
        var settings = new AppSettings();
        settings.Tray.SelectedUpdateChannel = channel;
        var json = SettingsService.SerializeSettings(settings);
        Assert.Contains($"\"UpdateChannel\": \"{channel}\"", json);

        var reloaded = SettingsService.DeserializeSettings(json)!;
        Assert.Equal(channel, reloaded.Tray.SelectedUpdateChannel);
        Assert.Null(reloaded.Tray.NormalizeUpdateChannel());
    }

    [Theory]
    [InlineData("beta", ReleaseChannel.Beta)]
    [InlineData(" EXPERIMENTAL ", ReleaseChannel.Experimental)]
    public void HandEditedNamesAreReadAndRewrittenCanonically(string stored, ReleaseChannel channel)
    {
        var tray = new TrayToolSettings { UpdateChannel = stored };
        Assert.Equal(channel, tray.SelectedUpdateChannel);
        Assert.Null(tray.NormalizeUpdateChannel());
        Assert.Equal(channel.ToString(), tray.UpdateChannel);
    }

    [Fact]
    public void SettingAnUndefinedChannelStoresStable()
    {
        var tray = new TrayToolSettings { SelectedUpdateChannel = (ReleaseChannel)42 };
        Assert.Equal("Stable", tray.UpdateChannel);
    }

    [Fact]
    public void ExportedBackupsCarryTheChannelAndOlderBuildsIgnoreIt()
    {
        var settings = new AppSettings();
        settings.Tray.SelectedUpdateChannel = ReleaseChannel.Beta;
        var backup = System.Text.Json.JsonSerializer.Serialize(new SettingsBackupFile { Version = "1.3.0-beta.1", BuildChannel = "Beta", Settings = settings });
        var parsed = SettingsService.ParseImport(backup);
        Assert.Equal(ReleaseChannel.Beta, parsed.Tray.SelectedUpdateChannel);
        Assert.Contains("\"BuildChannel\":\"Beta\"", backup);
    }

    [Theory]
    [InlineData(ReleaseChannel.Stable, ReleaseChannel.Experimental)]
    [InlineData(ReleaseChannel.Stable, ReleaseChannel.Beta)]
    [InlineData(ReleaseChannel.Beta, ReleaseChannel.Stable)]
    [InlineData(ReleaseChannel.Experimental, ReleaseChannel.Stable)]
    public void ImportingABackupKeepsThisPcsChannel(ReleaseChannel local, ReleaseChannel inBackup)
    {
        var current = new AppSettings();
        current.Tray.SelectedUpdateChannel = local;
        var imported = new AppSettings();
        imported.Tray.SelectedUpdateChannel = inBackup;

        var review = SettingsService.SanitizeImported(imported, current);

        Assert.Equal(local, imported.Tray.SelectedUpdateChannel);
        Assert.Contains(review.KeptLocal, item => item.StartsWith("update channel", StringComparison.Ordinal)
                                                  && item.Contains(ReleaseChannels.DisplayName(inBackup), StringComparison.Ordinal));
    }

    [Fact]
    public void ImportingTheSameChannelReportsNothing()
    {
        var current = new AppSettings();
        current.Tray.SelectedUpdateChannel = ReleaseChannel.Beta;
        var imported = new AppSettings();
        imported.Tray.SelectedUpdateChannel = ReleaseChannel.Beta;
        var review = SettingsService.SanitizeImported(imported, current);
        Assert.DoesNotContain(review.KeptLocal, item => item.StartsWith("update channel", StringComparison.Ordinal));
    }

    [Fact]
    public void AnImportedUnknownChannelIsCorrectedToStable()
    {
        var imported = new AppSettings();
        imported.Tray.UpdateChannel = "Canary";
        var review = SettingsService.SanitizeImported(imported);
        Assert.Equal(ReleaseChannel.Stable, imported.Tray.SelectedUpdateChannel);
        Assert.Contains(review.Corrected, item => item.Contains("Canary", StringComparison.Ordinal));

        // With this PC's settings present, the local choice wins and nothing unknown is stored.
        var withLocal = new AppSettings();
        withLocal.Tray.UpdateChannel = "Canary";
        SettingsService.SanitizeImported(withLocal, new AppSettings());
        Assert.Equal("Stable", withLocal.Tray.UpdateChannel);
    }

    [Fact]
    public void AnImportedFileWithoutATraySectionIsHandled()
    {
        var imported = SettingsService.ParseImport("""{ "Tray": null, "Profiles": [] }""");
        var review = SettingsService.SanitizeImported(imported, new AppSettings());
        Assert.Equal(ReleaseChannel.Stable, imported.Tray.SelectedUpdateChannel);
        Assert.NotNull(review);
    }

    [Fact]
    public void PreUpdateBackupsKeepOnlyTheNewestFive()
    {
        var folder = Path.Combine(TestIsolation.DataDirectory, "prune-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            for (var i = 0; i < 8; i++)
            {
                var file = Path.Combine(folder, $"settings-before-1.3.0-beta.{i + 1}-2026112{i}.json");
                File.WriteAllText(file, "{}");
                File.SetLastWriteTimeUtc(file, new DateTime(2026, 11, 20 + i, 0, 0, 0, DateTimeKind.Utc));
            }

            File.WriteAllText(Path.Combine(folder, "unrelated.json"), "{}");
            SettingsService.PruneBackups(folder, SettingsService.PreUpdateBackupsKept);

            var left = Directory.GetFiles(folder).Select(Path.GetFileName).Order().ToList();
            Assert.Equal(6, left.Count);
            Assert.Contains("unrelated.json", left);
            Assert.DoesNotContain(left, name => name!.Contains("beta.1-", StringComparison.Ordinal) || name.Contains("beta.2-", StringComparison.Ordinal) || name.Contains("beta.3-", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TheSupportSummaryShowsTheSelectedChannel()
    {
        var settings = new AppSettings();
        settings.Tray.SelectedUpdateChannel = ReleaseChannel.Experimental;
        var summary = SupportBundleService.BuildSettingsSummary(settings);
        Assert.Contains("Update channel: Experimental", summary);
        Assert.Contains("Check for updates on start: True", summary);
    }
}
