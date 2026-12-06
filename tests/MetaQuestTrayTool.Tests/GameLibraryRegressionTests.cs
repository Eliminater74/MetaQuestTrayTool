using System.Text.RegularExpressions;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Views;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// December 2026 regression: the Steam &amp; Meta library ("Show Games") showed entries such as "appid_227300" with no
/// cover art. Steam itself wrote those placeholder names into appmanifest_*.acf files while its appinfo cache was
/// empty. These fixtures reproduce the owner's real manifest shapes and pin the original behavior: proper names,
/// local cover art, one shared inventory, provider-specific identities and correct PCVR classification.
/// </summary>
public sealed class GameLibraryRegressionTests : IDisposable
{
    private static readonly Regex Placeholder = new(@"^appid_\d+$", RegexOptions.IgnoreCase);
    private readonly string _root = Directory.CreateTempSubdirectory("mqt-library-regression-").FullName;

    [Theory]
    [InlineData("appid_227300", "227300", true)]
    [InlineData("APPID_250820", "250820", true)]
    [InlineData("", "1", true)]
    [InlineData("   ", "1", true)]
    [InlineData("227300", "227300", true)]
    [InlineData("appid_", "1", false)]
    [InlineData("appid_12a", "1", false)]
    [InlineData("Euro Truck Simulator 2", "227300", false)]
    [InlineData("Train Sim World® 6", "3656800", false)]
    public void SteamPlaceholderNamesAreRecognized(string name, string appId, bool placeholder)
    {
        Assert.Equal(placeholder, SteamAppMetadata.IsPlaceholderName(name, appId));
    }

    [Theory]
    [InlineData("227300", "appid_227300", "Euro Truck Simulator 2", null, "Euro Truck Simulator 2")]
    [InlineData("255710", "appid_255710", "Cities_Skylines", null, "Cities Skylines")]
    [InlineData("1692700", "appid_1692700", "SimplePlanes VR", "SimplePlanes VR", "SimplePlanes VR")]
    [InlineData("348250", "", "EarthVR", "Google Earth VR", "Google Earth VR")]
    [InlineData("284160", "BeamNG.drive", "BeamNG.drive", null, "BeamNG.drive")]
    [InlineData("99", "appid_99", "appid_99", null, "Steam app 99")]
    [InlineData("98", "appid_98", null, "appid_98", "Steam app 98")]
    public void SteamNamesPreferTheManifestThenSteamVrThenTheInstallFolder(
        string appId, string manifestName, string? installDir, string? steamVrName, string expected)
    {
        Assert.Equal(expected, SteamAppMetadata.ResolveName(appId, manifestName, installDir, steamVrName));
    }

    [Fact]
    public void UntrustedDisplayNamesAreCleanedAndBounded()
    {
        Assert.Equal("A B C", SteamAppMetadata.CleanDisplayName("  A\r\n\tB\u0000\u202EC  "));
        Assert.Null(SteamAppMetadata.CleanDisplayName("\u0000\u200B"));
        var longName = SteamAppMetadata.CleanDisplayName(new string('x', 5000));
        Assert.Equal(SteamAppMetadata.MaxNameLength, longName!.Length);
    }

    [Fact]
    public void OwnersSteamLibraryShapeShowsRealNamesAndNeverPlaceholders()
    {
        var games = ScanOwnerShapedLibrary();

        Assert.DoesNotContain(games, game => Placeholder.IsMatch(game.Name));
        Assert.Equal("Euro Truck Simulator 2", Name(games, "227300"));
        Assert.Equal("American Truck Simulator", Name(games, "270880"));
        Assert.Equal("SimplePlanes", Name(games, "397340"));
        Assert.Equal("Cities Skylines", Name(games, "255710"));
        Assert.Equal("SimplePlanes VR", Name(games, "1692700"));
        Assert.Equal("Google Earth VR", Name(games, "348250"));
        Assert.Equal("BeamNG.drive", Name(games, "284160"));
        Assert.Equal("OVR Advanced Settings", Name(games, "1009850"));
    }

    [Fact]
    public void SteamRuntimeComponentsAreNotGames()
    {
        var games = ScanOwnerShapedLibrary();

        Assert.DoesNotContain(games, game => game.AppId is "250820" or "228980");
        Assert.True(SteamAppMetadata.IsRuntimeComponent(SteamVrInstallService.SteamVrAppId));
        Assert.False(SteamAppMetadata.IsRuntimeComponent("227300"));
    }

    [Fact]
    public void OnlyTitlesSteamConfirmedForSteamVrAreClassifiedAsPcvrGames()
    {
        var games = ScanOwnerShapedLibrary();
        var kinds = games.ToDictionary(game => game.AppId!, GameLibraryPresentation.Classify);

        Assert.Equal(LibraryTitleKind.SteamVrGame, kinds["1692700"]);
        Assert.Equal(LibraryTitleKind.SteamVrGame, kinds["348250"]);
        Assert.Equal(LibraryTitleKind.SteamVrTool, kinds["1009850"]);
        Assert.Equal(LibraryTitleKind.Unverified, kinds["284160"]); // desktop BeamNG.drive
        Assert.Equal(LibraryTitleKind.Unverified, kinds["227300"]); // not registered with SteamVR
        Assert.Equal(LibraryTitleKind.Unverified, kinds["457550"]); // video theater (vr/game_theater), not a game launch
        Assert.Equal(LibraryTitleKind.Unverified, kinds["99"]);     // unresolved name, no VR registration

        var headset = games.Where(GameLibraryPresentation.BelongsInHeadsetLibrary).Select(game => game.AppId!).Order().ToArray();
        Assert.Equal(new[] { "1692700", "348250" }, headset);
    }

    [Fact]
    public void HeadsetLibraryReadsTheSharedInventoryButOffersOnlyVrTitles()
    {
        var games = ScanOwnerShapedLibrary().Append(new LibraryGame { Name = "Meta Title", Platform = GamePlatform.Meta, AppId = "1234" })
            .Append(new LibraryGame { Name = "Third party", Platform = GamePlatform.Meta, CanonicalName = "x-y", IsThirdParty = true })
            .Append(new LibraryGame { Name = "My custom", Platform = GamePlatform.Custom, AppId = Guid.NewGuid().ToString("N") });
        var entries = games.Select(game => new PcvrLibraryEntry(Guid.NewGuid(), new(PcvrLaunchProviders.Key(game) ?? "custom:" + game.AppId, game), null)).ToArray();

        var headset = PcvrGameLibrary.HeadsetEntries(entries).Select(entry => entry.Game.Name).Order().ToArray();

        Assert.Equal(new[] { "Google Earth VR", "Meta Title", "My custom", "SimplePlanes VR" }, headset);
        Assert.All(PcvrGameLibrary.HeadsetEntries(entries), entry => Assert.Contains(entry, entries)); // same objects, no copy
    }

    [Fact]
    public void ProviderIdentitiesDoNotDependOnDisplayNamesSoFavoritesAndProfilesSurviveNameFixes()
    {
        var path = Path.Combine(_root, "pcvr-game-library.json");
        var profile = Guid.NewGuid();
        var placeholder = new LibraryGame { Name = "appid_227300", Platform = GamePlatform.Steam, AppId = "227300" };
        var state = new PcvrLibraryState(path, _ => { });
        state.Set(PcvrLaunchProviders.Key(placeholder)!, value => value with { Favorite = true, ProfileId = profile, Mode = PcvrGameProfileMode.Ask });

        var resolved = Assert.Single(ScanOwnerShapedLibrary(), game => game.AppId == "227300");
        var reloaded = new PcvrLibraryState(path, _ => { }).Get(PcvrLaunchProviders.Key(resolved)!);

        Assert.Equal("steam:227300", PcvrLaunchProviders.Key(resolved));
        Assert.True(reloaded.Favorite);
        Assert.Equal(profile, reloaded.ProfileId);
        Assert.Equal(PcvrGameProfileMode.Ask, reloaded.EffectiveMode);
    }

    [Fact]
    public void TheSameSteamAppInTwoLibrariesIsListedOnceAtItsInstalledLocation()
    {
        var games = ScanOwnerShapedLibrary();

        var duplicate = Assert.Single(games, game => game.AppId == "397340");
        Assert.Equal(Path.Combine(_root, "LibB", "steamapps", "common", "SimplePlanes"), duplicate.InstallPath);
        Assert.Equal(games.Count, games.Select(game => PcvrLaunchProviders.Key(game)).Distinct().Count());
    }

    [Fact]
    public void RowsShowTheOriginalStorefrontAndProcessLineWithAVerifiedVrLabel()
    {
        var games = ScanOwnerShapedLibrary();

        Assert.Equal("Steam · amtrucks", GameLibraryPresentation.Detail(Single(games, "270880"), "amtrucks"));
        Assert.Equal("Steam", GameLibraryPresentation.Detail(Single(games, "270880")));
        Assert.Equal("Steam · SimplePlanesVR · SteamVR", GameLibraryPresentation.Detail(Single(games, "1692700")));
        Assert.Equal("Steam · SteamVR overlay", GameLibraryPresentation.Detail(Single(games, "1009850")));
        Assert.Equal("Steam", GameLibraryPresentation.Detail(Single(games, "457550")));
        Assert.Equal("Meta", GameLibraryPresentation.Detail(new LibraryGame { Name = "M", Platform = GamePlatform.Meta }));
        Assert.Equal($"{games.Count} Steam · 0 Meta", GameLibraryPresentation.Summary(games));
    }

    [Fact]
    public void ProcessNamesComeFromTheShallowestGameExecutableWithinABoundedWalk()
    {
        // American Truck Simulator and Euro Truck Simulator 2 keep their executable in bin\win_x64; the original
        // library showed "Steam · amtrucks" for them.
        var install = Path.Combine(_root, "Game");
        Directory.CreateDirectory(Path.Combine(install, "base"));
        Directory.CreateDirectory(Path.Combine(install, "bin", "win_x64"));
        File.WriteAllText(Path.Combine(install, "bin", "win_x64", "amtrucks.exe"), "x");
        Assert.Equal("amtrucks", SteamLibraryService.GuessProcessName(install));

        File.WriteAllText(Path.Combine(install, "UnityCrashHandler64.exe"), "x");
        File.WriteAllText(Path.Combine(install, "Launcher.exe"), "x");
        Assert.Equal("Launcher", SteamLibraryService.GuessProcessName(install));

        // Deeper than the bound is not walked.
        var deep = Path.Combine(_root, "Deep");
        var folder = deep;
        for (var level = 0; level <= SteamLibraryService.ProcessSearchDepth; level++)
            folder = Path.Combine(folder, "level" + level);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "TooDeep.exe"), "x");
        Assert.Null(SteamLibraryService.GuessProcessName(deep));
    }

    [Fact]
    public void ProcessSearchStopsAfterABoundedNumberOfFolders()
    {
        var install = Path.Combine(_root, "Wide");
        for (var index = 0; index < SteamLibraryService.ProcessSearchDirectories; index++)
            Directory.CreateDirectory(Path.Combine(install, $"pack{index:D4}"));
        Directory.CreateDirectory(Path.Combine(install, "zzz"));
        File.WriteAllText(Path.Combine(install, "zzz", "Late.exe"), "x");
        Assert.Null(SteamLibraryService.GuessProcessName(install));
    }

    [Theory]
    [InlineData("crashpad_handler")] // Google Earth VR on the owner's PC: "Steam · crashpad_handler" before this fix
    [InlineData("UnityCrashHandler64")]
    [InlineData("CrashReportClient")]
    [InlineData("unins000")]
    [InlineData("vc_redist.x64")]
    [InlineData("UEPrereqSetup_x64")]
    [InlineData("DXSETUP")]
    public void HelperExecutablesAreNeverOfferedAsTheGameProcess(string helper)
    {
        var install = Path.Combine(_root, "Helpers-" + helper);
        Directory.CreateDirectory(Path.Combine(install, "Engine"));
        File.WriteAllText(Path.Combine(install, helper + ".exe"), "x");
        Assert.Null(SteamLibraryService.GuessProcessName(install));

        File.WriteAllText(Path.Combine(install, "Engine", helper + ".exe"), "x");
        File.WriteAllText(Path.Combine(install, "Engine", "Earth.exe"), "x");
        Assert.Equal("Earth", SteamLibraryService.GuessProcessName(install));
        Assert.True(SteamLibraryService.IsGameExecutableName("SimplePlanesVR"));
    }

    [Fact]
    public void LocalCoverArtIsResolvedForSteamTitlesWithPlaceholderManifestNames()
    {
        var games = ScanOwnerShapedLibrary();
        var cache = Path.Combine(_root, "Steam", "appcache", "librarycache");
        Directory.CreateDirectory(Path.Combine(cache, "227300"));
        Directory.CreateDirectory(Path.Combine(cache, "255710"));
        // Euro Truck Simulator 2 on the owner's PC has library_header.jpg but no header.jpg.
        File.WriteAllBytes(Path.Combine(cache, "227300", "library_hero_blur.jpg"), new byte[4096]);
        File.WriteAllBytes(Path.Combine(cache, "227300", "library_header.jpg"), new byte[4096]);
        File.WriteAllBytes(Path.Combine(cache, "227300", "library_600x900.jpg"), new byte[4096]);
        File.WriteAllBytes(Path.Combine(cache, "255710", "header.jpg"), new byte[4096]);
        File.WriteAllBytes(Path.Combine(cache, "255710", "library_header.jpg"), new byte[4096]);
        var artwork = new LibraryArtworkService();
        var steamRoot = Path.Combine(_root, "Steam");

        Assert.Equal(Path.Combine(cache, "227300", "library_header.jpg"), artwork.ResolveLocal(Single(games, "227300"), steamRoot, []));
        Assert.Equal(Path.Combine(cache, "255710", "header.jpg"), artwork.ResolveLocal(Single(games, "255710"), steamRoot, []));
        Assert.Null(artwork.ResolveLocal(Single(games, "99"), steamRoot, []));
    }

    [Fact]
    public void MetaCoverArtComesFromStoreAssets()
    {
        var assets = Path.Combine(_root, "Oculus", "Software", "StoreAssets", "studio-title_assets");
        Directory.CreateDirectory(assets);
        File.WriteAllBytes(Path.Combine(assets, "cover_landscape_image.jpg"), new byte[4096]);
        var game = new LibraryGame { Name = "Studio Title", Platform = GamePlatform.Meta, AppId = "12345678", CanonicalName = "studio-title" };

        Assert.Equal(Path.Combine(assets, "cover_landscape_image.jpg"),
            new LibraryArtworkService().ResolveLocal(game, null, [Path.GetDirectoryName(assets)!]));
    }

    [Fact]
    public void NoTrayTextPointsToTheRemovedPcvrGameLibraryEntry()
    {
        // The PCVR Game Library sidebar entry was merged into the Steam & Meta library; messages must name a window
        // the user can find.
        var source = ShippedXamlHost.RepoSource();
        var offenders = Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                           && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(file => File.ReadAllText(file).Contains("PCVR Game Library", StringComparison.OrdinalIgnoreCase))
            .Select(file => Path.GetRelativePath(source, file))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void LibraryRowsForwardArtworkChangesAndReleaseTheSharedGameWhenDetached()
    {
        var game = new LibraryGame { Name = "Euro Truck Simulator 2", Platform = GamePlatform.Steam, AppId = "227300" };
        var row = new LibraryRow(null, game) { ProcessName = "eurotrucks2", IsFavorite = true };
        var changes = new List<string?>();
        row.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        game.ArtworkPath = @"C:\art\227300.jpg";
        Assert.Equal(@"C:\art\227300.jpg", row.ArtworkPath);
        Assert.Contains(nameof(LibraryRow.ArtworkPath), changes);
        Assert.Equal("Steam · eurotrucks2", row.Detail);
        Assert.Equal("  ★", row.FavoriteMark);

        row.Detach();
        changes.Clear();
        game.ArtworkPath = @"C:\art\other.jpg";
        Assert.Empty(changes);
    }

    private static LibraryGame Single(IReadOnlyList<LibraryGame> games, string appId) =>
        Assert.Single(games, game => game.AppId == appId);

    private static string Name(IReadOnlyList<LibraryGame> games, string appId) => Single(games, appId).Name;

    /// <summary>Three Steam libraries shaped like the owner's PC, with Steam's appid_N placeholders.</summary>
    private IReadOnlyList<LibraryGame> ScanOwnerShapedLibrary()
    {
        var steam = Path.Combine(_root, "Steam");
        var libA = Path.Combine(_root, "LibA");
        var libB = Path.Combine(_root, "LibB");
        Directory.CreateDirectory(Path.Combine(steam, "config"));
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(steam, "steamapps")).FullName, "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
                "0" { "path" "{{steam.Replace(@"\", @"\\")}}" }
                "1" { "path" "{{libA.Replace(@"\", @"\\")}}" }
                "2" { "path" "{{libB.Replace(@"\", @"\\")}}" }
            }
            """);
        File.WriteAllText(Path.Combine(steam, "config", "steamapps.vrmanifest"), """
            { "source": "steam", "applications": [
              { "app_key": "steam.app.1692700", "launch_type": "url", "url": "steam://launch/1692700/VR",
                "binary_path_windows": "SimplePlanesVR.exe", "strings": { "en_us": { "name": "SimplePlanes VR" } } },
              { "app_key": "steam.app.348250", "launch_type": "url", "url": "steam://launch/348250/VR",
                "strings": { "en_us": { "name": "Google Earth VR" } } },
              { "app_key": "steam.app.457550", "launch_type": "url", "url": "steam://launch/457550/VR",
                "mime_types": ["vr/game_theater"], "strings": { "en_us": { "name": "Bigscreen Beta" } } },
              { "app_key": "steam.overlay.1009850", "launch_type": "url", "url": "steam://launch/1009850/openvroverlay",
                "is_dashboard_overlay": true, "strings": { "en_us": { "name": "OVR Advanced Settings" } } }
            ] }
            """);

        Manifest(steam, "250820", "appid_250820", "SteamVR");
        Manifest(steam, "228980", "Steamworks Common Redistributables", "Steamworks Shared");
        Manifest(libA, "227300", "appid_227300", "Euro Truck Simulator 2");
        Manifest(libA, "270880", "appid_270880", "American Truck Simulator");
        Manifest(libA, "397340", "appid_397340", "SimplePlanes", installed: false);
        Manifest(libB, "397340", "appid_397340", "SimplePlanes");
        Manifest(libB, "255710", "appid_255710", "Cities_Skylines");
        Manifest(libB, "1692700", "appid_1692700", "SimplePlanes VR", executable: "SimplePlanesVR.exe");
        Manifest(libB, "348250", "", "EarthVR");
        Manifest(libB, "457550", "Bigscreen Beta", "Bigscreen");
        Manifest(libB, "1009850", "OVR Advanced Settings", "OVR_AdvancedSettings");
        Manifest(libB, "284160", "BeamNG.drive", "BeamNG.drive");
        Manifest(libB, "99", "appid_99", "appid_99");
        return new SteamLibraryService().GetInstalledGames(steam, includeArtwork: false);
    }

    private static void Manifest(string library, string appId, string name, string installDir, bool installed = true,
        string? executable = null)
    {
        var steamApps = Directory.CreateDirectory(Path.Combine(library, "steamapps")).FullName;
        if (installed)
        {
            var folder = Directory.CreateDirectory(Path.Combine(steamApps, "common", installDir)).FullName;
            if (executable is not null)
                File.WriteAllText(Path.Combine(folder, executable), "fixture");
        }

        File.WriteAllText(Path.Combine(steamApps, $"appmanifest_{appId}.acf"), $$"""
            "AppState"
            {
                "appid"          "{{appId}}"
                "name"           "{{name}}"
                "StateFlags"     "4"
                "installdir"     "{{installDir}}"
            }
            """);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
