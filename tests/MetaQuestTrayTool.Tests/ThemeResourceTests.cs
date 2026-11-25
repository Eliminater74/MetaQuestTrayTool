using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Xml.Linq;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Theme regressions for the Pure Black, Dark, and Light palettes. These render real WPF templates
/// from App.xaml on an STA thread without starting the tray application.
/// </summary>
[Collection(WpfTestCollection.Name)]
public class ThemeResourceTests
{
    private const double TextContrast = 4.5;
    private const double ComponentContrast = 3.0;
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static TheoryData<AppTheme> Themes => new() { AppTheme.Black, AppTheme.Dark, AppTheme.Light };

    [Fact]
    public void EveryThemedBrushUsedByXamlIsSetByEveryTheme()
    {
        var sourceRoot = FindRepoDirectory("src/MetaQuestTrayTool");
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(sourceRoot, "*.xaml", SearchOption.AllDirectories)
                     .Where(path => !path.Contains($"{System.IO.Path.DirectorySeparatorChar}obj{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                    && !path.Contains($"{System.IO.Path.DirectorySeparatorChar}bin{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(file), @"DynamicResource\s+(App\w+Brush)\b"))
            {
                used.Add(match.Groups[1].Value);
            }
        }

        Assert.Contains("AppTextBrush", used);
        var declared = DeclaredAppBrushes();
        foreach (var theme in new[] { AppTheme.Black, AppTheme.Dark, AppTheme.Light })
        {
            var colors = ThemeService.BrushColors(theme);
            foreach (var key in used)
            {
                Assert.True(colors.ContainsKey(key), $"{theme} does not set {key}; it would keep the Pure Black color after a theme switch.");
                Assert.True(declared.ContainsKey(key), $"App.xaml does not declare {key}.");
            }
        }
    }

    [Fact]
    public void AppXamlDefaultsMatchThePureBlackPalette()
    {
        var declared = DeclaredAppBrushes();
        var black = ThemeService.BrushColors(AppTheme.Black);
        foreach (var (key, color) in black)
        {
            Assert.True(declared.TryGetValue(key, out var xamlColor), $"App.xaml does not declare {key}.");
            Assert.Equal(color, xamlColor);
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void ExpanderHeaderAndExpandedLabelsAreReadable(AppTheme theme)
    {
        RunSta(() =>
        {
            var colors = ThemeService.BrushColors(theme);
            var host = ThemedHost(theme, out var surface);
            var label = new TextBlock { Text = "Quest Pro local dimming" };
            var expander = new Expander
            {
                Header = "Advanced & Experimental Options",
                IsExpanded = true,
                Content = label
            };
            host.Child = expander;
            Layout(host, 640, 400);

            var toggle = (ToggleButton)expander.Template.FindName("HeaderSite", expander);
            Assert.NotNull(toggle);
            var chrome = (Border)toggle.Template.FindName("HeaderChrome", toggle);
            var chevron = (System.Windows.Shapes.Path)toggle.Template.FindName("Chevron", toggle);
            var headerText = Descendants<TextBlock>(toggle).Single(block => block.Text == "Advanced & Experimental Options");

            var chromeColor = SolidColor(chrome.Background);
            Assert.True(Contrast(SolidColor(headerText.Foreground), chromeColor) >= TextContrast,
                $"{theme}: header text contrast {Contrast(SolidColor(headerText.Foreground), chromeColor):0.00} is below {TextContrast}.");
            Assert.True(Contrast(SolidColor(chevron.Stroke), chromeColor) >= ComponentContrast,
                $"{theme}: expand indicator contrast is below {ComponentContrast}.");
            Assert.True(Contrast(SolidColor(label.Foreground), surface) >= TextContrast,
                $"{theme}: expanded label contrast {Contrast(SolidColor(label.Foreground), surface):0.00} is below {TextContrast}.");
            Assert.Equal(colors["AppTextBrush"], SolidColor(label.Foreground));
            Assert.True(toggle.ActualWidth >= expander.ActualWidth - 4, "The whole header row should be clickable.");

            // Collapsing hides the content but keeps the header and indicator.
            var expandSite = (ContentPresenter)expander.Template.FindName("ExpandSite", expander);
            Assert.Equal(Visibility.Visible, expandSite.Visibility);
            expander.IsExpanded = false;
            Layout(host, 640, 400);
            Assert.Equal(Visibility.Visible, chevron.Visibility);
            Assert.Equal(Visibility.Visible, toggle.Visibility);
            Assert.Equal(Visibility.Collapsed, expandSite.Visibility);
            Assert.True(toggle.ActualHeight > 0);
        });
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void ExpanderHoverAndPressedStatesStayReadable(AppTheme theme)
    {
        var colors = ThemeService.BrushColors(theme);
        foreach (var state in new[] { "AppHoverBrush", "AppNavSelectedBrush", "AppFieldBrush" })
        {
            Assert.True(Contrast(colors["AppTextBrush"], colors[state]) >= TextContrast, $"{theme}: text on {state}");
            Assert.True(Contrast(colors["AppAccentBrush"], colors[state]) >= ComponentContrast, $"{theme}: accent on {state}");
            Assert.True(Contrast(colors["AppMutedBrush"], colors[state]) >= TextContrast, $"{theme}: muted text on {state}");
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void ScrollBarsUseTheThemeInsteadOfTheLightSystemStyle(AppTheme theme)
    {
        var colors = ThemeService.BrushColors(theme);
        foreach (var background in new[] { "AppBackgroundBrush", "AppSurfaceBrush", "AppSidebarBrush", "AppFieldBrush" })
        {
            Assert.True(Contrast(colors["AppScrollThumbBrush"], colors[background]) >= ComponentContrast,
                $"{theme}: scroll thumb on {background} is {Contrast(colors["AppScrollThumbBrush"], colors[background]):0.00}.");
        }

        RunSta(() =>
        {
            var host = ThemedHost(theme, out _);
            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
                Content = new Border { Height = 2000 }
            };
            host.Child = scroller;
            Layout(host, 300, 200);
            var bar = Descendants<ScrollBar>(scroller).First(item => item.Orientation == Orientation.Vertical);
            var thumb = Descendants<Thumb>(bar).Single();
            var thumbBorder = (Border)thumb.Template.FindName("ThumbBorder", thumb);
            Assert.NotNull(thumbBorder);
            Assert.Equal(colors["AppScrollThumbBrush"], SolidColor(thumbBorder.Background));
            Assert.True(bar.ActualWidth <= 14, "Themed scroll bar should stay slim.");
        });
    }

    [Fact]
    public void LongCheckBoxLabelsWrapInsteadOfRunningPastTheEdge()
    {
        RunSta(() =>
        {
            var host = ThemedHost(AppTheme.Black, out _);
            var shortBox = new CheckBox { Content = "Apply on tool start" };
            var longBox = new CheckBox
            {
                Content = "Optional: when enabling PreventDashLaunch, also set CoreChannel to NO_UPDATES (blocks Meta updates)"
            };
            var panel = new StackPanel { Width = 300 };
            panel.Children.Add(shortBox);
            panel.Children.Add(longBox);
            host.Child = panel;
            Layout(host, 300, 400);

            foreach (var block in Descendants<TextBlock>(longBox))
            {
                var bounds = block.TransformToAncestor(host).TransformBounds(new Rect(block.RenderSize));
                Assert.True(bounds.Right <= 300.5, $"Check box text ends at {bounds.Right:0.#}, past the 300 px panel.");
            }

            Assert.True(longBox.ActualHeight > shortBox.ActualHeight + 8, "A long label should wrap onto more lines.");
            var box = (Border)longBox.Template.FindName("Box", longBox);
            Assert.Equal(VerticalAlignment.Top, box.VerticalAlignment);
        });
    }

    [Fact]
    public void HeadsetAdvancedSectionIsDiscoverableAndStaysOptIn()
    {
        var xaml = XDocument.Parse(File.ReadAllText(System.IO.Path.Combine(FindRepoDirectory("src/MetaQuestTrayTool"), "Views", "Pages", "HeadsetPage.xaml")));
        Assert.DoesNotContain("Experimental headset rendering", xaml.ToString(), StringComparison.Ordinal);
        var expander = Assert.Single(xaml.Descendants(Presentation + "Expander"));
        Assert.Equal("False", (string?)expander.Attribute("IsExpanded"));
        var header = expander.Element(Presentation + "Expander.Header");
        Assert.NotNull(header);
        var texts = header!.Descendants(Presentation + "TextBlock").Select(block => (string?)block.Attribute("Text")).ToList();
        Assert.Contains("Advanced & Experimental Options", texts);
        Assert.Contains(texts, text => text is not null && text.Contains("GPU level 7", StringComparison.Ordinal) && text.Contains("refresh", StringComparison.OrdinalIgnoreCase));
        Assert.All(header.Descendants(Presentation + "TextBlock"), block => Assert.Equal("Wrap", (string?)block.Attribute("TextWrapping")));

        var names = expander.Descendants().Select(element => (string?)element.Attribute(Xaml + "Name")).Where(name => name is not null).ToList();
        foreach (var required in new[] { "LocalDimmingBox", "SubsampledFoveationBox", "ExperimentalGpuBox", "ExperimentalRefreshBox", "ExperimentalRefreshRateBox" })
        {
            Assert.Contains(required, names);
        }

        foreach (var box in expander.Descendants(Presentation + "CheckBox"))
        {
            Assert.Null(box.Attribute("IsChecked"));
        }
    }

    [Fact]
    public void FixedWidthHeadsetLabelsWrapInsteadOfClipping()
    {
        var xaml = XDocument.Parse(File.ReadAllText(System.IO.Path.Combine(FindRepoDirectory("src/MetaQuestTrayTool"), "Views", "Pages", "HeadsetPage.xaml")));
        foreach (var block in xaml.Descendants(Presentation + "TextBlock"))
        {
            var text = (string?)block.Attribute("Text");
            var column = (string?)block.Attribute("Grid.Column");
            if (text is null || (column is not null && column != "0") || block.Attribute("Style") is not null)
            {
                continue;
            }

            var grid = block.Parent;
            var fixedFirstColumn = grid?.Name == Presentation + "Grid"
                && grid.Element(Presentation + "Grid.ColumnDefinitions")?.Elements().FirstOrDefault()?.Attribute("Width")?.Value == "200";
            if (fixedFirstColumn && text.Length > 26)
            {
                Assert.Equal("Wrap", (string?)block.Attribute("TextWrapping"));
            }
        }
    }

    private static Border ThemedHost(AppTheme theme, out System.Windows.Media.Color surface)
    {
        var resources = LoadAppResources();
        foreach (var (key, color) in ThemeService.BrushColors(theme))
        {
            resources[key] = new SolidColorBrush(color);
        }

        surface = ThemeService.BrushColors(theme)["AppSurfaceBrush"];
        return new Border
        {
            Resources = resources,
            Background = new SolidColorBrush(surface)
        };
    }

    private static void Layout(FrameworkElement element, double width, double height)
    {
        element.Measure(new System.Windows.Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    private static ResourceDictionary LoadAppResources()
    {
        var document = XDocument.Parse(File.ReadAllText(System.IO.Path.Combine(FindRepoDirectory("src/MetaQuestTrayTool"), "App.xaml")));
        var resources = document.Root!.Element(Presentation + "Application.Resources")!;
        var dictionary = new XElement(
            Presentation + "ResourceDictionary",
            new XAttribute(XNamespace.Xmlns + "x", Xaml.NamespaceName),
            resources.Elements());
        return (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
    }

    private static Dictionary<string, System.Windows.Media.Color> DeclaredAppBrushes()
    {
        var document = XDocument.Parse(File.ReadAllText(System.IO.Path.Combine(FindRepoDirectory("src/MetaQuestTrayTool"), "App.xaml")));
        return document.Descendants(Presentation + "SolidColorBrush")
            .Where(brush => ((string?)brush.Attribute(Xaml + "Key"))?.StartsWith("App", StringComparison.Ordinal) == true)
            .ToDictionary(
                brush => (string)brush.Attribute(Xaml + "Key")!,
                brush => (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString((string)brush.Attribute("Color")!),
                StringComparer.Ordinal);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in Descendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    private static System.Windows.Media.Color SolidColor(System.Windows.Media.Brush? brush) =>
        Assert.IsType<SolidColorBrush>(brush).Color;

    internal static double Contrast(System.Windows.Media.Color left, System.Windows.Media.Color right)
    {
        var a = Luminance(left);
        var b = Luminance(right);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(System.Windows.Media.Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static string FindRepoDirectory(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = System.IO.Path.Combine(dir.FullName, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException(relative);
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
