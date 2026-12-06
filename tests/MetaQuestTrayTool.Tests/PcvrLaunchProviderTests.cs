using System.IO;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

public sealed class PcvrLaunchProviderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("purefusion-pcvr-provider-").FullName;

    [Theory]
    [InlineData("VR", "OpenVr", "-- \"steam://launch/42/VR\"")]
    [InlineData("openxr", "OpenXr", "-- \"steam://launch/42/openxr\"")]
    public void SteamDispatchesTheProviderModeThroughTheFixedClient(string mode, string expected, string arguments)
    {
        var game = SteamGame($"steam://launch/42/{mode}");
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);

        Assert.Equal(expected, game.SteamVrMode?.ToString());
        Assert.Null(game.Artwork);
        Assert.Equal("steam:42", PcvrLaunchProviders.Key(game));
        Assert.True(providers.Check(game, steamSceneAvailable: true).Available);
        Assert.Empty(dispatched);

        providers.Dispatch(game, steamSceneAvailable: true);

        Assert.Equal((Path.Combine(_root, "steam.exe"), arguments), Assert.Single(dispatched));
    }

    [Theory]
    [InlineData("steam://launch/42/VR/-other", "", "steam")]
    [InlineData("steam://launch/42/openvroverlay", "", "steam")]
    [InlineData("steam://launch/43/VR", "", "steam")]
    [InlineData("https://other.invalid/launch/42/VR", "", "steam")]
    [InlineData("steam://launch/42/VR", ", \"mime_types\": [\"vr/game_theater\"]", "steam")]
    [InlineData("steam://launch/42/VR", ", \"is_dashboard_overlay\": true", "steam")]
    [InlineData("steam://launch/42/VR", "", "builtin")]
    public void SteamDoesNotIdentifyUnverifiedVrSceneLaunches(string url, string extra, string source)
    {
        var game = SteamGame(url, extra, source);
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);

        Assert.Null(game.SteamVrMode);
        Assert.False(providers.Check(game, steamSceneAvailable: true).Available);
        Assert.Throws<InvalidOperationException>(() => providers.Dispatch(game, steamSceneAvailable: true));
        Assert.Empty(dispatched);
    }

    [Fact]
    public void SteamConfirmsRuntimeAndEitherAnExactProcessOrAFreshDashboardScene()
    {
        var game = SteamGame("steam://launch/42/VR");
        var dispatched = new List<(string File, string Arguments)>();
        Assert.Null(Providers(dispatched).Identity(game));
        Assert.False(Providers(dispatched).Check(game).Available);
        Assert.False(Providers(dispatched, runtimeIssue: "SteamVR runtime missing")
            .Check(game, steamSceneAvailable: true).Available);
        Assert.Empty(dispatched);
    }

    [Fact]
    public void SteamRevalidatesInstallationBeforeDispatch()
    {
        var game = SteamGame("steam://launch/42/VR");
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);
        Assert.True(providers.Check(game, steamSceneAvailable: true).Available);

        File.Delete(Path.Combine(_root, "steamapps", "appmanifest_42.acf"));

        Assert.Throws<InvalidOperationException>(() => providers.Dispatch(game, steamSceneAvailable: true));
        Assert.Empty(dispatched);
    }

    [Fact]
    public void SteamRevalidatesVrModeBeforeDispatch()
    {
        var game = SteamGame("steam://launch/42/VR");
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);
        Assert.True(providers.Check(game, steamSceneAvailable: true).Available);

        SteamGame("steam://launch/42/openxr");

        Assert.Throws<InvalidOperationException>(() => providers.Dispatch(game, steamSceneAvailable: true));
        Assert.Empty(dispatched);
    }

    [Fact]
    public void AConflictFoundAtDispatchBlocksTheSteamClientStart()
    {
        var game = SteamGame("steam://launch/42/VR");
        var dispatched = new List<(string File, string Arguments)>();
        var provider = Providers(dispatched);
        Assert.Throws<InvalidOperationException>(() => provider.Dispatch(game, steamSceneAvailable: true,
            beforeStart: () => throw new InvalidOperationException("A game started during preparation.")));
        Assert.Empty(dispatched);
    }

    [Fact]
    public void SteamExactExecutableCanEstablishOpenVrIdentityWithoutASceneSource()
    {
        var executable = Path.Combine(_root, "steamapps", "common", "SyntheticVR", "bin", "vrGame.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllText(executable, "synthetic");
        var game = SteamGame("steam://launch/42/VR", ", \"binary_path_windows\": \"bin/vrGame.exe\"");
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);

        Assert.Equal(new PcvrGameIdentity("vrGame", executable), providers.Identity(game));
        Assert.True(providers.Check(game).Available);
        providers.Dispatch(game);
        Assert.Single(dispatched);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("042")]
    [InlineData("4294967296")]
    [InlineData("42 -other")]
    [InlineData("42/VR")]
    [InlineData("٤٢")]
    public void SteamRejectsAnythingExceptCanonicalNonzeroSteamAppIds(string appId)
    {
        var game = new LibraryGame { Name = "Synthetic", Platform = GamePlatform.Steam, AppId = appId };

        Assert.Null(PcvrLaunchProviders.Key(game));
        Assert.False(Providers([]).Check(game, steamSceneAvailable: true).Available);
    }

    [Fact]
    public void SteamRejectsUnelevatedLaunchWhenAnExistingClientCannotBeVerified()
    {
        var game = SteamGame("steam://launch/42/VR");
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched, steamPeerVerified: false);

        Assert.False(providers.Check(game, steamSceneAvailable: true).Available);
        Assert.Throws<InvalidOperationException>(() => providers.Dispatch(game, steamSceneAvailable: true));
        Assert.Empty(dispatched);
    }

    [Fact]
    public void SteamFailsClosedWhenThereIsNoTrustedClientOrUnelevatedStartFails()
    {
        var game = SteamGame("steam://launch/42/VR");
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched, trustedClient: false);
        Assert.False(providers.Check(game, steamSceneAvailable: true).Available);
        Assert.Throws<InvalidOperationException>(() => providers.Dispatch(game, steamSceneAvailable: true));
        Assert.Empty(dispatched);

        providers = Providers(dispatched, userLaunchSucceeds: false);
        Assert.Throws<InvalidOperationException>(() => providers.Dispatch(game, steamSceneAvailable: true));
        Assert.Single(dispatched);
    }

    [Fact]
    public void DesktopSteamGamesStartThroughSteamsRunRequestOnTheVerifiedUnelevatedClient()
    {
        var game = SteamGame(url: null);
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);

        Assert.Null(game.SteamVrMode);
        Assert.True(PcvrLaunchProviders.IsDesktopSteamTitle(game));
        Assert.Equal("steam:42", PcvrLaunchProviders.Key(game));
        Assert.Null(providers.Identity(game));
        // A desktop game never becomes a VR game session.
        Assert.False(providers.Check(game, steamSceneAvailable: true).Available);
        Assert.Throws<InvalidOperationException>(() => providers.Dispatch(game, steamSceneAvailable: true));
        var capability = providers.CheckDesktop(game);
        Assert.True(capability.Available);
        Assert.True(capability.Desktop);
        Assert.Equal(PcvrLaunchProviders.DesktopReadyDetail, capability.Detail);
        Assert.Empty(dispatched);

        providers.DispatchDesktop(game);

        Assert.Equal((Path.Combine(_root, "steam.exe"), "-- \"steam://run/42\""), Assert.Single(dispatched));
    }

    [Theory]
    [InlineData("VR")]
    [InlineData("openxr")]
    public void SteamVrTitlesNeverUseTheDesktopRunRequest(string mode)
    {
        var game = SteamGame($"steam://launch/42/{mode}");
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);

        Assert.False(PcvrLaunchProviders.IsDesktopSteamTitle(game));
        Assert.False(providers.CheckDesktop(game).Available);
        Assert.Throws<InvalidOperationException>(() => providers.DispatchDesktop(game));
        Assert.Empty(dispatched);
    }

    [Fact]
    public void DesktopLaunchRefusesATitleSteamNowListsForVrOrNoLongerHasInstalled()
    {
        var game = SteamGame(url: null);
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);
        Assert.True(providers.CheckDesktop(game).Available);

        SteamGame("steam://launch/42/VR");
        var changed = Assert.Throws<InvalidOperationException>(() => providers.DispatchDesktop(game));
        Assert.Contains("Refresh the library", changed.Message);

        SteamGame(url: null);
        File.Delete(Path.Combine(_root, "steamapps", "appmanifest_42.acf"));
        Assert.False(providers.CheckDesktop(game).Available);
        Assert.Throws<InvalidOperationException>(() => providers.DispatchDesktop(game));
        Assert.Empty(dispatched);
    }

    [Fact]
    public void DesktopLaunchFailsClosedLikeTheVrLaunch()
    {
        var game = SteamGame(url: null);
        var dispatched = new List<(string File, string Arguments)>();

        foreach (var providers in new[] { Providers(dispatched, steamPeerVerified: false), Providers(dispatched, trustedClient: false) })
        {
            Assert.False(providers.CheckDesktop(game).Available);
            Assert.Throws<InvalidOperationException>(() => providers.DispatchDesktop(game));
        }
        Assert.Throws<InvalidOperationException>(() => Providers(dispatched).DispatchDesktop(game,
            beforeStart: () => throw new InvalidOperationException("A conflict was found before dispatch.")));
        Assert.Empty(dispatched);

        Assert.Throws<InvalidOperationException>(() => Providers(dispatched, userLaunchSucceeds: false).DispatchDesktop(game));
        Assert.Single(dispatched);
    }

    [Theory]
    [InlineData(GamePlatform.Steam, "250820")]
    [InlineData(GamePlatform.Steam, "042")]
    [InlineData(GamePlatform.Steam, "42 -other")]
    [InlineData(GamePlatform.Steam, null)]
    [InlineData(GamePlatform.Meta, "42")]
    [InlineData(GamePlatform.Custom, "42")]
    public void OnlyCanonicalSteamGamesOtherThanSteamVrAreDesktopSteamTitles(GamePlatform platform, string? appId)
    {
        var game = new LibraryGame { Name = "Synthetic", Platform = platform, AppId = appId };
        var dispatched = new List<(string File, string Arguments)>();

        Assert.False(PcvrLaunchProviders.IsDesktopSteamTitle(game));
        Assert.False(Providers(dispatched).CheckDesktop(game).Available);
        Assert.Throws<InvalidOperationException>(() => Providers(dispatched).DispatchDesktop(game));
        Assert.Empty(dispatched);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("42 -other")]
    [InlineData("42\" -applaunch 7")]
    [InlineData("42/VR")]
    public void SteamRunRequestAcceptsOnlyCanonicalAppIds(string appId)
    {
        SteamGame(url: null);
        var dispatched = new List<(string File, string Arguments)>();
        var client = new SteamClientLaunch(File.OpenRead, _ => true, (file, arguments, _) =>
        {
            dispatched.Add((file, arguments));
            return null;
        });

        Assert.Throws<InvalidOperationException>(() => client.DispatchRun(_root, appId));
        Assert.Empty(dispatched);
        Assert.Equal("steam://run/42", SteamClientLaunch.RunUri("42"));
    }

    [Fact]
    public void MetaPreservesExactContainedExecutableForObservationWithoutLaunchingIt()
    {
        var executable = Path.Combine(_root, "Software", "studio-title", "bin", "game.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllText(executable, "synthetic");
        var game = MetaGame("bin/game.exe");
        var dispatched = new List<(string File, string Arguments)>();
        var providers = Providers(dispatched);

        Assert.Equal("meta:12345678", PcvrLaunchProviders.Key(game));
        Assert.Equal(new PcvrGameIdentity("game", executable), providers.Identity(game));
        Assert.False(providers.Check(game).Available);
        Assert.Contains("Meta Horizon Link", providers.Check(game).Detail);
        Assert.Throws<InvalidOperationException>(() => providers.Dispatch(game));
        Assert.Empty(dispatched);
    }

    [Theory]
    [InlineData("../other.exe")]
    [InlineData("bin/../other.exe")]
    [InlineData("C:/Windows/notepad.exe")]
    [InlineData("bin/game.exe:stream")]
    [InlineData("bin/game.exe --argument")]
    public void MetaDoesNotObserveAnExecutableFromUntrustedLaunchText(string launchFile)
    {
        var game = MetaGame(launchFile);

        Assert.Null(Providers([]).Identity(game));
    }

    [Fact]
    public void MetaThirdPartyShortcutDoesNotEstablishAnOwnedMetaGameIdentity()
    {
        var executable = Path.Combine(_root, "Software", "studio-title", "game.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllText(executable, "synthetic");
        var game = MetaGame("game.exe", ", \"thirdParty\": true");
        var providers = Providers([]);

        Assert.Equal("meta:package:studio-title", PcvrLaunchProviders.Key(game));
        Assert.Null(providers.Identity(game));
    }

    /// <param name="url">The title's SteamVR launch URL, or null for a desktop-only game Steam does not list for VR.</param>
    private LibraryGame SteamGame(string? url, string extra = "", string source = "steam")
    {
        Directory.CreateDirectory(Path.Combine(_root, "config"));
        Directory.CreateDirectory(Path.Combine(_root, "steamapps", "common", "SyntheticVR"));
        File.WriteAllText(Path.Combine(_root, "steam.exe"), "synthetic");
        var application = url is null ? string.Empty
            : $$"""{ "app_key": "steam.app.42", "launch_type": "url", "url": "{{url}}"{{extra}} }""";
        File.WriteAllText(Path.Combine(_root, "config", "steamapps.vrmanifest"), $$"""
            { "source": "{{source}}", "applications": [ {{application}} ] }
            """);
        File.WriteAllText(Path.Combine(_root, "steamapps", "appmanifest_42.acf"), """
            "AppState"
            {
                "appid"          "42"
                "name"           "Synthetic VR"
                "StateFlags"     "4"
                "installdir"     "SyntheticVR"
            }
            """);
        return Assert.Single(new SteamLibraryService().GetInstalledGames(_root, includeArtwork: false));
    }

    private LibraryGame MetaGame(string launchFile, string extra = "")
    {
        Directory.CreateDirectory(Path.Combine(_root, "Manifests"));
        File.WriteAllText(Path.Combine(_root, "Manifests", "studio-title.json"), $$"""
            { "packageType": "APP", "appId": "12345678", "canonicalName": "studio-title", "launchFile": "{{launchFile}}"{{extra}} }
            """);
        return Assert.Single(new MetaLibraryService().GetInstalledGames([_root], includeArtwork: false));
    }

    private PcvrLaunchProviders Providers(List<(string File, string Arguments)> dispatched,
        string? runtimeIssue = null, bool steamPeerVerified = true, bool trustedClient = true,
        bool userLaunchSucceeds = true) => new(() => _root, _ => runtimeIssue,
        new SteamClientLaunch(
            executable => trustedClient ? File.OpenRead(executable) : null,
            _ => steamPeerVerified,
            (executable, arguments, _) =>
            {
                dispatched.Add((executable, arguments));
                return userLaunchSucceeds ? null : "No verified user token";
            }));

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
