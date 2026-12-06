using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Views;
using Image = System.Windows.Controls.Image;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// The Steam &amp; Meta library window rendered from the shipped LibraryPickerWindow.xaml with fixture games and fixture
/// cover art. Pins the original graphical "Show Games" presentation the owner relied on: title, search and platform
/// filter, cover art beside every game name, the "Steam · process" line, the storefront count and the
/// Launch / Add selected / Cancel buttons, with the shared library's favorites and profile controls beneath the list.
/// </summary>
[Collection(WpfTestCollection.Name)]
public sealed class LibraryWindowLayoutTests : IDisposable
{
    private static readonly Regex Placeholder = new(@"\bappid_\d+\b", RegexOptions.IgnoreCase);
    private readonly string _art = Directory.CreateTempSubdirectory("mqt-library-art-").FullName;

    [Fact]
    public void ProfileBoxSaysItListsSavedProfilesAndWhereTheBuiltInPresetsAre()
    {
        ShippedXamlHost.RunSta(() =>
        {
            // The owner expected the editor's built-in presets in this list (2026-12-06); it lists saved personal profiles.
            var window = LoadLibrary(FixtureRows(_art));
            var box = window.Find<ComboBox>("ProfileBox");
            var text = Assert.IsType<TextBlock>(box.ToolTip);
            Assert.True(ToolTipService.GetShowOnDisabled(box), "The explanation must show before a game is selected.");
            foreach (var phrase in new[] { "saved personal profiles", "View & edit profiles", "Built-in presets", "Add selected", "power plan", "Auto-apply profiles" })
                Assert.Contains(phrase, text.Text);

            // A ToolTip only renders inside its own popup window, so lay the text out in the chrome of the shipped ToolTip
            // style (App.xaml: at most 400 px wide, padding, border, font): every line wraps and nothing is clipped.
            box.ToolTip = null;
            var resources = ShippedXamlHost.LoadAppResources();
            var style = (Style)resources[typeof(ToolTip)];
            object Setting(DependencyProperty property) => style.Setters.OfType<Setter>().Single(setter => setter.Property == property).Value;
            text.FontSize = (double)Setting(Control.FontSizeProperty);
            text.FontWeight = (FontWeight)Setting(Control.FontWeightProperty);
            text.SetResourceReference(TextBlock.ForegroundProperty, "AppTooltipForegroundBrush");
            var chrome = new Border
            {
                MaxWidth = (double)Setting(FrameworkElement.MaxWidthProperty),
                Padding = (Thickness)Setting(Control.PaddingProperty),
                BorderThickness = (Thickness)Setting(Control.BorderThicknessProperty),
                CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = text
            };
            chrome.SetResourceReference(Border.BackgroundProperty, "AppTooltipBackgroundBrush");
            chrome.SetResourceReference(Border.BorderBrushProperty, "AppTooltipBorderBrush");
            var host = new Border { Child = chrome, Padding = new Thickness(12), UseLayoutRounding = true };
            host.Resources.MergedDictionaries.Add(resources);
            host.SetResourceReference(Border.BackgroundProperty, "AppBackgroundBrush");
            host.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, new FontFamily("Segoe UI"));
            host.Measure(new Size(1000, 1000));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();
            Assert.Equal(400, chrome.MaxWidth);
            Assert.True(chrome.ActualWidth <= 400.5, $"The tooltip is {chrome.ActualWidth}px wide.");
            Assert.True(text.ActualHeight > 3 * text.FontSize * 1.2, "The explanation did not wrap.");
            Assert.True(text.DesiredSize.Width <= text.ActualWidth + 0.5, "The explanation is clipped.");
            if (ShippedXamlHost.CaptureDirectory is { } directory)
                ShippedXamlHost.Render(host, Path.Combine(directory, "after-library-profile-tooltip.png"), 1.25);
        });
    }

    [Fact]
    public void OriginalLibraryPresentationIsRestored()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var window = LoadLibrary(FixtureRows(_art));

            Assert.Equal("Steam & Meta library", window.Window.Title);
            var texts = ShippedXamlHost.Descendants<TextBlock>(window.Host).Select(text => text.Text).ToList();
            Assert.Contains("Steam & Meta library", texts);
            Assert.False(string.IsNullOrWhiteSpace(window.Find<TextBlock>("HintText").Text));
            window.Find<TextBox>("SearchBox");
            window.Find<ComboBox>("FilterBox");
            window.Find<ComboBox>("SortBox");
            var buttons = ShippedXamlHost.Descendants<Button>(window.Host)
                .Where(button => button.Visibility == Visibility.Visible).Select(button => button.Content as string).ToList();
            Assert.Contains("Refresh", buttons);
            var actions = (StackPanel)window.Find<Button>("LaunchButton").Parent;
            var bottom = actions.Children.OfType<Button>().Where(button => button.Visibility == Visibility.Visible)
                .Select(button => button.Content as string).ToArray();
            Assert.Equal(new[] { "Launch", "Add selected", "Cancel" }, bottom);
            Assert.Same(window.Host.FindResource("AccentButtonStyle"), window.Find<Button>("LaunchButton").Style);
            Assert.Equal("6 Steam · 2 Meta", window.Find<TextBlock>("StatusText").Text);
        });
    }

    [Fact]
    public void EveryRowShowsCoverArtAProperNameAndTheStorefrontLine()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var rows = FixtureRows(_art);
            var window = LoadLibrary(rows);
            var list = window.Find<ListBox>("GameList");
            var items = ShippedXamlHost.Descendants<ListBoxItem>(list).ToList();
            Assert.True(items.Count >= 6, $"Only {items.Count} rows were realized.");

            foreach (var item in items)
            {
                var row = Assert.IsType<LibraryRow>(item.DataContext);
                var image = Assert.Single(ShippedXamlHost.Descendants<Image>(item));
                Assert.NotNull(image.Source); // cover art, not the "S" / "M" placeholder
                var frame = (Border)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(image));
                Assert.Equal(88, frame.ActualWidth, 1);
                Assert.Equal(42, frame.ActualHeight, 1);
                Assert.Equal(new CornerRadius(6), frame.CornerRadius);

                var lines = ShippedXamlHost.Descendants<TextBlock>(item).Where(text => Text(text).Length > 1).ToList();
                var name = lines.First(text => text.FontWeight == FontWeights.SemiBold);
                Assert.Equal(row.Name + row.FavoriteMark, Text(name));
                var detail = lines.Single(text => text.FontSize == 12);
                Assert.Equal(row.Detail, Text(detail));
                Assert.StartsWith(row.Game.PlatformLabel, Text(detail), StringComparison.Ordinal);
            }

            Assert.DoesNotContain(ShippedXamlHost.Descendants<TextBlock>(window.Host), text => Placeholder.IsMatch(Text(text)));
            var favorite = items.Select(item => (LibraryRow)item.DataContext).Single(row => row.IsFavorite);
            Assert.EndsWith("★", favorite.Name + favorite.FavoriteMark, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(720, 581)]
    [InlineData(820, 681)]
    [InlineData(820, 761)]
    [InlineData(1100, 900)]
    public void LibraryLaysOutWithoutOverlapAtSupportedSizes(double width, double height)
    {
        ShippedXamlHost.RunSta(() =>
        {
            var window = LoadLibrary(FixtureRows(_art), width, height);
            var list = window.Find<ListBox>("GameList");
            var panel = window.Find<Border>("SelectionPanel");
            Assert.True(list.ActualHeight >= 120, $"The game list is only {list.ActualHeight}px tall at {width}x{height}.");
            var listBottom = list.TranslatePoint(new Point(0, list.ActualHeight), window.Host).Y;
            var panelTop = panel.TranslatePoint(new Point(), window.Host).Y;
            Assert.True(listBottom <= panelTop, "The list overlaps the selected-game panel.");
            foreach (var button in ShippedXamlHost.Descendants<Button>(window.Host).Where(button => button.IsVisible))
            {
                var right = button.TranslatePoint(new Point(button.ActualWidth, 0), window.Host).X;
                Assert.True(right <= width + 0.5, $"'{button.Content}' is clipped at {width}px.");
            }
        });
    }

    [Fact]
    public void DefaultWindowShowsAsManyWholeGamesAsTheOriginalLibrary()
    {
        ShippedXamlHost.RunSta(() =>
        {
            // The original window (0c55a6f, 780x620) showed six whole games; the selection panel must not cost rows.
            var window = LoadLibrary(FixtureRows(_art));
            var list = window.Find<ListBox>("GameList");
            // The list scrolls by item, so measure against the presenter's height in pixels.
            var viewport = ShippedXamlHost.Descendants<ScrollContentPresenter>(list).First();
            var whole = ShippedXamlHost.Descendants<ListBoxItem>(list).Count(item =>
            {
                var top = item.TranslatePoint(new Point(), viewport).Y;
                return top >= -0.5 && top + item.ActualHeight <= viewport.ActualHeight + 0.5;
            });
            Assert.True(whole >= 6, $"Only {whole} whole games are visible at the default size.");
        });
    }

    private static string Text(TextBlock block) => block.Inlines.Count > 0
        ? string.Concat(block.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text))
        : block.Text;

    internal static ShippedXamlHost LoadLibrary(IReadOnlyList<LibraryRow> rows, double width = 820, double height = 761,
        string? sourceRoot = null, System.Collections.IEnumerable? itemsSource = null)
    {
        var window = ShippedXamlHost.Load(Path.Combine("Views", "LibraryPickerWindow.xaml"), sourceRoot);
        var filter = (ComboBox)window.Window.FindName("FilterBox");
        filter.ItemsSource = new[] { "All platforms", "Steam", "Meta", "Custom" };
        filter.SelectedIndex = 0;
        if (window.Window.FindName("SortBox") is ComboBox sort)
        {
            sort.ItemsSource = new[] { "Name", "Recently played", "Favorites only" };
            sort.SelectedIndex = 0;
        }

        ((ListBox)window.Window.FindName("GameList")).ItemsSource = itemsSource ?? rows;
        ((TextBlock)window.Window.FindName("StatusText")).Text = GameLibraryPresentation.Summary(rows.Select(row => row.Game));
        window.Layout(width, height);
        return window;
    }

    /// <summary>Fixture games shaped like the owner's library, each with generated fixture cover art.</summary>
    internal static IReadOnlyList<LibraryRow> FixtureRows(string artDirectory)
    {
        (string Name, GamePlatform Platform, string Id, string? Process, Color Color, bool Vr)[] games =
        [
            ("American Truck Simulator", GamePlatform.Steam, "270880", "amtrucks", Color.FromRgb(0x2B, 0x4C, 0x7E), false),
            ("Euro Truck Simulator 2", GamePlatform.Steam, "227300", "eurotrucks2", Color.FromRgb(0x1F, 0x6F, 0x43), false),
            ("Google Earth VR", GamePlatform.Steam, "348250", null, Color.FromRgb(0x1D, 0x5F, 0x9E), true),
            ("SimplePlanes VR", GamePlatform.Steam, "1692700", "SimplePlanesVR", Color.FromRgb(0x8A, 0x4B, 0x12), true),
            ("Cities Skylines", GamePlatform.Steam, "255710", "Cities", Color.FromRgb(0x2E, 0x7D, 0x8C), false),
            ("BeamNG.drive", GamePlatform.Steam, "284160", "BeamNG.drive", Color.FromRgb(0x5E, 0x2B, 0x7E), false),
            ("Asgard's Wrath 2", GamePlatform.Meta, "6117466224974542", "AW2", Color.FromRgb(0x7A, 0x1F, 0x1F), true),
            ("Beat Saber", GamePlatform.Meta, "1304877726278670", "Beat Saber", Color.FromRgb(0x9E, 0x1D, 0x6B), true)
        ];

        return games.Select((game, index) =>
        {
            var library = new LibraryGame
            {
                Name = game.Name,
                Platform = game.Platform,
                AppId = game.Id,
                ProcessName = game.Vr ? game.Process ?? string.Empty : string.Empty,
                SteamVrMode = game.Vr && game.Platform == GamePlatform.Steam ? SteamVrMode.OpenVr : null,
                ArtworkPath = FixtureArt(artDirectory, game.Id, game.Name, game.Color)
            };
            return new LibraryRow(null, library) { ProcessName = game.Vr ? null : game.Process, IsFavorite = index == 3 };
        }).ToArray();
    }

    /// <summary>A generated 460x215 fixture "header" image with the title, standing in for Steam's header.jpg.</summary>
    internal static string FixtureArt(string directory, string id, string title, Color color)
    {
        var path = Path.Combine(directory, $"fixture_{id}.png");
        if (File.Exists(path))
            return path;

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var brush = new LinearGradientBrush(color, Color.FromRgb((byte)(color.R / 3), (byte)(color.G / 3), (byte)(color.B / 3)), 35);
            context.DrawRectangle(brush, null, new Rect(0, 0, 460, 215));
            var text = new FormattedText(title.ToUpperInvariant(), System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                40, Brushes.White, 1.0) { MaxTextWidth = 420, TextAlignment = TextAlignment.Center };
            context.DrawText(text, new Point(20, (215 - text.Height) / 2));
        }

        var bitmap = new RenderTargetBitmap(460, 215, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    public void Dispose() => Directory.Delete(_art, recursive: true);
}
