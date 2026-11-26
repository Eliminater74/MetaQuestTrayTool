using System.Text.Json;
using System.Text.Json.Serialization;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Settings import treats the file as untrusted. These tests do not call SettingsService.Import,
/// which writes to the real %AppData% settings file.
/// </summary>
public class SettingsImportReviewTests
{
    [Fact]
    public void ImportTurnsOffExperimentalHeadsetOptIns()
    {
        var settings = new AppSettings();
        settings.Headset.ExperimentalGpuMaximumEnabled = true;
        settings.Headset.ExperimentalRefreshEnabled = true;
        settings.Headset.ExperimentalRefreshHz = 207;
        settings.Profiles.Add(new GameProfile
        {
            Name = "Shared profile",
            Pcvr = new PcvrProfilePreferences { ExperimentalGpuMaximum = true, ExperimentalRefreshHz = 144, PreferredProvider = "MetaLink" }
        });

        var review = SettingsService.SanitizeImported(settings);

        Assert.False(settings.Headset.ExperimentalGpuMaximumEnabled);
        Assert.False(settings.Headset.ExperimentalRefreshEnabled);
        Assert.Null(settings.Headset.ExperimentalRefreshHz);
        Assert.Null(settings.Profiles[0].Pcvr!.ExperimentalGpuMaximum);
        Assert.Null(settings.Profiles[0].Pcvr!.ExperimentalRefreshHz);
        Assert.Equal("MetaLink", settings.Profiles[0].Pcvr!.PreferredProvider);
        Assert.Equal(3, review.DisabledExperimental.Count);
        Assert.Contains("GPU level 7", review.ToDisplayText(), StringComparison.Ordinal);
    }

    [Fact]
    public void ImportCountsContentThatCanRunCommandsWithoutRemovingIt()
    {
        var settings = new AppSettings();
        settings.Headset.CustomAdbCommands = ["pm list packages", "setprop debug.oculus.textureWidth 2048"];
        settings.Headset.RequireTrustedHeadset = false;
        settings.CustomCommands.CliCommands.Add("server: asw.Off");
        settings.CustomCommands.AdbCommands.Add("input keyevent 3");
        settings.CloseOverlaysOnLinkConnect = true;
        settings.OverlayCloseProcesses = ["SomeOverlay", "OtherOverlay"];
        var profile = new GameProfile { Name = "Game", LaunchArguments = "-vr" };
        profile.CustomCommands.AdbCommands.Add("am force-stop com.example");
        settings.Profiles.Add(profile);

        var review = SettingsService.SanitizeImported(settings);

        Assert.True(review.NeedsReview);
        Assert.Equal(2, review.HeadsetAdbCommands);
        Assert.Equal(1, review.GlobalCliCommands);
        Assert.Equal(1, review.GlobalAdbCommands);
        Assert.Equal(1, review.ProfileCommands);
        Assert.Equal(1, review.ProfilesWithLaunchArguments);
        Assert.Equal(2, review.OverlayProcessesClosedOnConnect);
        Assert.True(review.TrustedHeadsetCheckOff);
        Assert.Equal(2, settings.Headset.CustomAdbCommands.Count);
        var text = review.ToDisplayText();
        // SEC-008: imported content is kept but held back from automatic execution until approved.
        Assert.Contains("disabled until you approve them", text, StringComparison.Ordinal);
        Assert.Contains("trusted-headset check is off", text, StringComparison.Ordinal);
        Assert.True(settings.Headset.CustomAdbCommandsRequireReview);
        Assert.True(settings.CustomCommands.CliRequiresReview);
        Assert.True(settings.CustomCommands.AdbRequiresReview);
        Assert.True(profile.CustomCommands.AdbRequiresReview);
        Assert.False(profile.CustomCommands.CliRequiresReview);
        Assert.True(settings.OverlayCloseRequiresReview);
        Assert.Empty(settings.CustomCommands.RunnableAdb);
        Assert.Empty(profile.CustomCommands.RunnableAdb);
    }

    [Fact]
    public void ACleanImportNeedsNoReview()
    {
        var settings = new AppSettings();
        settings.CloseOverlaysOnLinkConnect = false;

        var review = SettingsService.SanitizeImported(settings);

        Assert.False(review.NeedsReview);
        Assert.Empty(review.DisabledExperimental);
        Assert.Equal("No experimental opt-ins or command lines were imported.", review.ToDisplayText());
    }

    [Fact]
    public void ABackupWithNullSectionsDoesNotThrow()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };
        var settings = JsonSerializer.Deserialize<AppSettings>(
            "{\"Headset\":{\"ExperimentalGpuMaximumEnabled\":true,\"CustomAdbCommands\":null},\"Profiles\":[null,{\"Name\":\"x\",\"Pcvr\":null}],\"CustomCommands\":null}",
            options)!;

        var review = SettingsService.SanitizeImported(settings);

        Assert.False(settings.Headset.ExperimentalGpuMaximumEnabled);
        Assert.Equal(0, review.HeadsetAdbCommands);
        Assert.Single(review.DisabledExperimental);
        Assert.Single(settings.Profiles);
        Assert.All(settings.Profiles, profile => Assert.NotNull(profile));
    }
}
