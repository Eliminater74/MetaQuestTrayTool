using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Views;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Screenshot evidence for owner review, rendered by WPF from the shipped XAML and App.xaml styles (not mockups).
/// Without MQT_VISUAL_CAPTURE_DIR these only lay the windows out and check them; with it they also write PNGs.
/// <list type="bullet">
/// <item>MQT_VISUAL_SOURCE_ROOT: render another src/MetaQuestTrayTool tree (for example the previous commit's XAML).</item>
/// <item>MQT_VISUAL_CAPTURE_LABEL: file name prefix, "after" by default. "before…" renders 76e26e1's library the way its
/// code-behind filled it; "original…" renders the original Steam &amp; Meta library (0c55a6f, before d8446d5) with the
/// same fixture games at its own default size.</item>
/// <item>MQT_VISUAL_CAPTURE_LIBRARY=local: also render the library from this PC's installed Steam and Meta libraries
/// through the same inventory, name and local artwork code the window uses (read-only, no network).</item>
/// </list>
/// </summary>
[Collection(WpfTestCollection.Name)]
public sealed class VisualEvidenceCaptureTests : IDisposable
{
    private static readonly Regex ManifestName = new("\"name\"\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
    private readonly string _art = Directory.CreateTempSubdirectory("mqt-capture-art-").FullName;

    private static string Label => Environment.GetEnvironmentVariable("MQT_VISUAL_CAPTURE_LABEL") is { Length: > 0 } label ? label : "after";
    private static bool Before => Label.StartsWith("before", StringComparison.OrdinalIgnoreCase);
    private static bool Original => Label.StartsWith("original", StringComparison.OrdinalIgnoreCase);

    /// <summary>The row shape the original library window bound to (0c55a6f).</summary>
    public sealed record OriginalLibraryRow(string Name, string PlatformGlyph, string PlatformLabel, string? ProcessName, string? Artwork);

    [Fact]
    public void CaptureSidebarAtTopBottomAndAcrossWindowSizes()
    {
        if (Original)
            return; // the original-library reference covers the library window only
        ShippedXamlHost.RunSta(() =>
        {
            // Client heights for the default 980x820 window and the 700px minimum at 100 % scale (39px frame).
            foreach (var height in new[] { 781.0, 661.0, 720.0 })
            {
                var shell = ShippedXamlHost.Load(Path.Combine("Views", "MainShellWindow.xaml"));
                ((RadioButton)shell.Window.FindName("NavStatus")).IsChecked = true;
                ((TextBlock)shell.Window.FindName("AuthorText")).Text = "By Eliminater74";
                ((TextBlock)shell.Window.FindName("VersionText")).Text = "v1.3.0-experimental.1 · Private";
                shell.Layout(980, height);
                var viewer = ShippedXamlHost.Descendants<ScrollViewer>(shell.Host).First();
                if (shell.Window.FindName("NavScroller") is ScrollViewer nav)
                {
                    WholeRowScrolling.Update(nav);
                    shell.Settle();
                }

                var sidebar = new Rect(0, 0, 240, height);
                shell.Capture($"{Label}-sidebar-top-{height:0}", 1.5, sidebar);
                if (height == 781)
                    shell.Capture($"{Label}-main-window-{height:0}");

                // Scroll to the end the way a user does: wheel notches until the list stops moving.
                for (var notch = 0; notch < 40; notch++)
                {
                    var before = viewer.VerticalOffset;
                    MainShellNavigationTests.Wheel(shell, -120);
                    if (notch == 1)
                        shell.Capture($"{Label}-sidebar-middle-{height:0}", 1.5, sidebar);
                    if (Math.Abs(viewer.VerticalOffset - before) < 0.01)
                        break;
                }

                shell.Capture($"{Label}-sidebar-bottom-{height:0}", 1.5, sidebar);
                Assert.True(viewer.ScrollableHeight > 0, $"The sidebar does not scroll at {height}px.");
            }
        });
    }

    [Fact]
    public void CaptureSidebarWhileTheWindowIsResized()
    {
        if (Before || Original)
            return; // the resize sequence documents the corrected behavior only
        ShippedXamlHost.RunSta(() =>
        {
            var shell = MainShellNavigationTests.LoadShell(781);
            MainShellNavigationTests.ScrollThrough(shell, _ => { });
            foreach (var height in new[] { 781.0, 742.0, 700.0, 661.0, 900.0 })
            {
                shell.Layout(980, height);
                shell.Capture($"{Label}-resize-bottom-{height:0}", 1.5, new Rect(0, 0, 240, height));
                var viewer = shell.Find<ScrollViewer>("NavScroller");
                foreach (var entry in MainShellNavigationTests.NavEntries(shell).Where(entry => entry.Opacity > 0))
                {
                    var top = entry.TranslatePoint(new Point(), viewer).Y;
                    Assert.InRange(top, -WholeRowLayout.Tolerance, viewer.ViewportHeight);
                    Assert.True(top + entry.ActualHeight <= viewer.ViewportHeight + WholeRowLayout.Tolerance);
                }
            }
        });
    }

    [Fact]
    public void CaptureLibraryWithFixtureGames()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var rows = LibraryPickerWindow.InLibraryOrder(LibraryWindowLayoutTests.FixtureRows(_art), row => row.Game).ToArray();
            if (Original)
            {
                // 0c55a6f listed Steam then Meta games by name, with art from header.jpg or the exe icon and "Steam · process".
                var original = rows.Select(row => new OriginalLibraryRow(row.Name, row.PlatformGlyph, row.Game.PlatformLabel,
                    row.ProcessName ?? row.Game.ProcessName, row.ArtworkPath)).ToArray();
                var reference = LibraryWindowLayoutTests.LoadLibrary(rows, 780, 581, itemsSource: original);
                ((ComboBox)reference.Window.FindName("FilterBox")).ItemsSource = new[] { "All platforms", "Steam", "Meta" };
                ((ComboBox)reference.Window.FindName("FilterBox")).SelectedIndex = 0;
                reference.Settle();
                reference.Capture($"{Label}-library-fixture", 1.25);
                Assert.NotEmpty(ShippedXamlHost.Descendants<ListBoxItem>(reference.Host));
                return;
            }

            var games = Before ? rows.Select(row => new LibraryGame
            {
                // 76e26e1 showed Steam's raw manifest name and loaded art only for a selected row. On the owner's PC
                // (2026-12-06) Steam wrote appid_ placeholders for these fixtures' manifests; the others had names.
                Name = row.Game.AppId is "227300" or "255710" or "270880" ? "appid_" + row.Game.AppId : row.Game.Name,
                Platform = row.Game.Platform,
                AppId = row.Game.AppId
            }).OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray() : null;
            var window = LibraryWindowLayoutTests.LoadLibrary(rows, itemsSource: games);
            if (Before)
                ShowAsBefore(window, games!.Length);
            window.Capture($"{Label}-library-fixture", 1.25);
            Assert.NotEmpty(ShippedXamlHost.Descendants<ListBoxItem>(window.Host));
            if (Label != "after")
                return;

            // A selected desktop-only Steam game, with the details the window shows once Steam's client is verified.
            var list = window.Find<ListBox>("GameList");
            list.SelectedItem = rows.First(row => row.Game.AppId == "227300");
            window.Find<TextBlock>("GameDetails").Text = "Euro Truck Simulator 2 · Steam · Installed";
            window.Find<TextBlock>("CompatibilityText").Text = PcvrLaunchProviders.DesktopReadyDetail;
            window.Find<Button>("LaunchButton").IsEnabled = window.Find<Button>("AddButton").IsEnabled = true;
            window.Settle();
            window.Capture("after-library-desktop-game-selected", 1.25);
        });
    }

    [Fact]
    public void CaptureGameSettingsPage()
    {
        ShippedXamlHost.RunSta(() =>
        {
            // The page as the main window shows it beside the 220 px sidebar of the default 980 px window, tall enough
            // to show the hint and the automatic profile controls without scrolling.
            var page = ShippedXamlHost.Load(Path.Combine("Views", "Pages", "GameSettingsPage.xaml"));
            page.Host.Padding = new Thickness(24);
            page.Layout(760, 1500);
            page.Capture($"{Label}-game-settings", 1.25);
            Assert.NotNull(page.Find<CheckBox>("AutoApplyBox").Content);
        });
    }

    [Fact]
    public void CaptureRepresentativeTooltips()
    {
        ShippedXamlHost.RunSta(() =>
        {
            // Tooltips in the shipped ToolTip style as their popup shows them, short to longest: a VR Desktop range, the
            // sidebar footer's version, a sidebar page, Game Settings, the library and the Headset page's GPU-level note.
            var shipped = TooltipWrappingTests.ShippedStringTooltips();
            TooltipWrappingTests.ShippedTooltip Pick(string file, Func<TooltipWrappingTests.ShippedTooltip, bool> match) =>
                shipped.First(tooltip => tooltip.File.EndsWith(file, StringComparison.Ordinal) && match(tooltip));
            var picks = new (string Caption, string Text)[]
            {
                (Pick("VrDesktopPage.xaml", t => t.Element == "PlacementYawBox").Caption, Pick("VrDesktopPage.xaml", t => t.Element == "PlacementYawBox").Text),
                ("MainShellWindow · VersionText (private testing build)", TooltipWrappingTests.VersionTooltip),
                (Pick("MainShellWindow.xaml", t => t.Text.StartsWith("Live PCVR status board", StringComparison.Ordinal)).Caption,
                    Pick("MainShellWindow.xaml", t => t.Text.StartsWith("Live PCVR status board", StringComparison.Ordinal)).Text),
                (Pick("GameSettingsPage.xaml", t => t.Element == "AutoApplyBox").Caption, Pick("GameSettingsPage.xaml", t => t.Element == "AutoApplyBox").Text),
                (Pick("LibraryPickerWindow.xaml", t => t.Element == "LaunchButton").Caption, Pick("LibraryPickerWindow.xaml", t => t.Element == "LaunchButton").Text),
                (Pick("HeadsetPage.xaml", t => t.Element == "GpuBox").Caption, Pick("HeadsetPage.xaml", t => t.Element == "GpuBox").Text),
            };
            var resources = ShippedXamlHost.LoadAppResources();
            var tips = picks.Select(pick => (pick.Caption, TooltipWrappingTests.LayOut(pick.Text, resources))).ToList();
            Assert.All(tips, tip => Assert.True(tip.Item2.ActualWidth <= 400.5));
            if (ShippedXamlHost.CaptureDirectory is { } directory)
                TooltipWrappingTests.RenderSheet(tips, resources, Path.Combine(directory, $"{Label}-tooltips.png"));
        });
    }

    [Fact]
    public void CaptureLibraryFromThisPcWhenRequested()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("MQT_VISUAL_CAPTURE_LIBRARY"), "local", StringComparison.OrdinalIgnoreCase)
            || ShippedXamlHost.CaptureDirectory is null || Original)
            return;

        ShippedXamlHost.RunSta(() =>
        {
            var library = new GameLibraryService();
            var games = library.GetAllGames(includeArtwork: false)
                .Where(game => PcvrLaunchProviders.Key(game) is not null)
                .ToList();
            if (Before)
            {
                // What 76e26e1 listed: every manifest (runtime components included) under Steam's raw manifest name,
                // sorted by name, with artwork loaded only after a row was selected.
                var raw = RawSteamManifests(library.DetectSteamRoot()).Concat(games.Where(game => game.Platform != GamePlatform.Steam))
                    .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                var beforeRows = raw.Select(game => new LibraryRow(null, game)).ToArray();
                var before = LibraryWindowLayoutTests.LoadLibrary(beforeRows, itemsSource: raw);
                ShowAsBefore(before, raw.Length);
                before.Capture($"{Label}-library-this-pc", 1.25);
                return;
            }

            // The window's local pass: process names from a bounded folder walk and local cover art (no network).
            var steamRoot = library.DetectSteamRoot();
            var metaRoots = library.GetMetaStoreAssetRoots();
            var rows = LibraryPickerWindow.InLibraryOrder(games, game => game)
                .Select(game =>
                {
                    var process = string.IsNullOrWhiteSpace(game.ProcessName) && game.Platform == GamePlatform.Steam
                        ? SteamLibraryService.GuessProcessName(game.InstallPath) : null;
                    game.ArtworkPath ??= library.Artwork.ResolveLocal(game, steamRoot, metaRoots, process);
                    return new LibraryRow(null, game) { ProcessName = process };
                }).ToArray();
            var window = LibraryWindowLayoutTests.LoadLibrary(rows);
            window.Capture($"{Label}-library-this-pc", 1.25);
            File.WriteAllLines(Path.Combine(ShippedXamlHost.CaptureDirectory!, $"{Label}-library-this-pc.txt"),
                rows.Select(row => $"{row.Name} | {row.Detail} | art: {(row.ArtworkPath is null ? "none" : "local")}"));
        });
    }

    /// <summary>What 76e26e1's code-behind set on open: its filter labels, hidden Choose button and status line.</summary>
    private static void ShowAsBefore(ShippedXamlHost window, int count)
    {
        var filter = (ComboBox)window.Window.FindName("FilterBox");
        filter.ItemsSource = new[] { "All storefronts", "Steam", "Meta", "Custom" };
        filter.SelectedIndex = 0;
        ((Button)window.Window.FindName("AddButton")).Visibility = Visibility.Collapsed;
        ((TextBlock)window.Window.FindName("GameDetails")).Text = "Select a game";
        ((TextBlock)window.Window.FindName("StatusText")).Text = $"{count} game entries";
        window.Settle();
    }

    private static IEnumerable<LibraryGame> RawSteamManifests(string? root)
    {
        if (root is null)
            yield break;
        var libraries = new List<string> { root };
        var folders = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(folders))
            libraries.AddRange(Regex.Matches(File.ReadAllText(folders), "\"path\"\\s*\"([^\"]+)\"")
                .Select(match => match.Groups[1].Value.Replace(@"\\", @"\")));
        var seen = new HashSet<string>();
        foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps))
                continue;
            foreach (var manifest in Directory.GetFiles(steamApps, "appmanifest_*.acf"))
            {
                var id = Path.GetFileNameWithoutExtension(manifest)["appmanifest_".Length..];
                var name = ManifestName.Match(File.ReadAllText(manifest)).Groups[1].Value;
                if (seen.Add(id) && name.Length > 0)
                    yield return new LibraryGame { Name = name, Platform = GamePlatform.Steam, AppId = id };
            }
        }
    }

    public void Dispose() => Directory.Delete(_art, recursive: true);
}
