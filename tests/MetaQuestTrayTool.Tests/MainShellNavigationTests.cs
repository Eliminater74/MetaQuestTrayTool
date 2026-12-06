using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Xml.Linq;
using MetaQuestTrayTool.Views;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// The main window's sidebar, rendered from the shipped MainShellWindow.xaml and App.xaml styles. Pins the owner's
/// December 2026 requirements: one consistent navigation design, no partially visible navigation rows at any scroll
/// position or window size, every entry reachable, and the fixed Donate / About footer exactly as it was.
/// </summary>
[Collection(WpfTestCollection.Name)]
public sealed class MainShellNavigationTests
{
    private const double SidebarWidth = 220;
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>The footer exactly as the owner approved it (MainShellWindow.xaml at 76e26e1). It must never change.</summary>
    private const string ApprovedFooter = """
        <StackPanel DockPanel.Dock="Bottom" Margin="12,8,12,16" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Button Content="Donate"
                  Style="{StaticResource AccentButtonStyle}"
                  Margin="0,0,0,8"
                  HorizontalAlignment="Stretch"
                  Click="Donate_Click"
                  ToolTip="Open the donation page to support Meta Quest Tray Tool development."/>
          <Button Content="About"
                  Style="{StaticResource GhostButtonStyle}"
                  Margin="0,0,0,8"
                  HorizontalAlignment="Stretch"
                  Click="About_Click"
                  ToolTip="Version, author, and project credits."/>
          <TextBlock x:Name="AuthorText"
                     HorizontalAlignment="Center"
                     Foreground="{DynamicResource AppMutedBrush}"
                     FontSize="11"
                     Margin="0,0,0,4"/>
          <TextBlock x:Name="VersionText"
                     HorizontalAlignment="Center"
                     Foreground="{DynamicResource AppMutedBrush}"
                     FontSize="11"/>
        </StackPanel>
        """;

    private static readonly string[] ForbiddenEntryOverrides =
    [
        "Margin", "Padding", "HorizontalContentAlignment", "HorizontalAlignment", "VerticalContentAlignment", "FontSize",
        "FontWeight", "FontFamily", "Height", "MinHeight", "MaxHeight", "Width", "MinWidth", "Background", "Foreground",
        "BorderThickness", "Template"
    ];

    public static TheoryData<double> ClientHeights => new() { 560, 600, 640, 661, 700, 720.5, 742, 760, 781, 800, 900, 1080 };

    [Fact]
    public void FooterXamlIsExactlyTheApprovedFooterAndStaysOutsideTheScrollingNavigation()
    {
        var document = XDocument.Load(Path.Combine(ShippedXamlHost.RepoSource(), "Views", "MainShellWindow.xaml"));
        var sidebar = document.Descendants(Presentation + "DockPanel").First();
        var footer = sidebar.Elements().First();
        Assert.Equal("Bottom", (string?)footer.Attribute("DockPanel.Dock"));
        Assert.True(XNode.DeepEquals(Normalize(XElement.Parse(ApprovedFooter)), Normalize(footer)),
            "The Donate / About footer changed. The owner requires it to stay exactly as approved.\n" + footer);
        var scroller = Assert.Single(sidebar.Elements(Presentation + "ScrollViewer"));
        Assert.DoesNotContain(scroller.Descendants(), element => (string?)element.Attribute("Content") is "Donate" or "About");
    }

    /// <summary>The Donate and About button styles the footer uses (App.xaml at 76e26e1).</summary>
    private const string ApprovedFooterButtonStyles = """
        <Styles xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
        <Style x:Key="AccentButtonStyle" TargetType="Button">
          <Setter Property="Background" Value="{DynamicResource AppAccentDarkBrush}"/>
          <Setter Property="Foreground" Value="White"/>
          <Setter Property="Padding" Value="14,8"/>
          <Setter Property="Margin" Value="0,0,8,0"/>
          <Setter Property="BorderThickness" Value="0"/>
          <Setter Property="Cursor" Value="Hand"/>
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="Button">
                <Border Background="{TemplateBinding Background}"
                        CornerRadius="6"
                        Padding="{TemplateBinding Padding}">
                  <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                </Border>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
          <Style.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter Property="Background" Value="{DynamicResource AppAccentHoverBrush}"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False">
              <Setter Property="Opacity" Value="0.45"/>
            </Trigger>
          </Style.Triggers>
        </Style>
        <Style x:Key="GhostButtonStyle" TargetType="Button" BasedOn="{StaticResource AccentButtonStyle}">
          <Setter Property="Background" Value="{DynamicResource AppGhostButtonBrush}"/>
          <Setter Property="Foreground" Value="{DynamicResource AppTextBrush}"/>
          <Style.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter Property="Background" Value="{DynamicResource AppGhostButtonHoverBrush}"/>
            </Trigger>
          </Style.Triggers>
        </Style>
        </Styles>
        """;

    [Fact]
    public void FooterButtonStylesAreUnchanged()
    {
        var app = XDocument.Load(Path.Combine(ShippedXamlHost.RepoSource(), "App.xaml"));
        var approved = XElement.Parse(ApprovedFooterButtonStyles).Elements().ToList();
        foreach (var expected in approved)
        {
            var key = (string)expected.Attribute(Xaml + "Key")!;
            var actual = app.Descendants(Presentation + "Style").Single(style => (string?)style.Attribute(Xaml + "Key") == key);
            Assert.True(XNode.DeepEquals(Normalize(expected), Normalize(actual)), $"{key} changed; the fixed footer uses it. {actual}");
        }
    }

    [Fact]
    public void EveryNavigationEntryUsesTheSharedNavigationStylesWithoutLocalOverrides()
    {
        var document = XDocument.Load(Path.Combine(ShippedXamlHost.RepoSource(), "Views", "MainShellWindow.xaml"));
        var panel = document.Descendants(Presentation + "StackPanel").Single(element => (string?)element.Attribute(Xaml + "Name") == "NavPanel");
        var entries = panel.Elements().Skip(1).ToList(); // the first child is the logo header

        Assert.True(entries.Count >= 12);
        foreach (var entry in entries)
        {
            var label = (string?)entry.Attribute("Content");
            var style = (string?)entry.Attribute("Style");
            Assert.True(entry.Name == Presentation + "RadioButton" && style == "{StaticResource NavButtonStyle}"
                        || entry.Name == Presentation + "Button" && style == "{StaticResource NavActionButtonStyle}",
                $"Sidebar entry '{label}' does not use a navigation style ({entry.Name.LocalName}, {style}).");
            foreach (var attribute in ForbiddenEntryOverrides)
                Assert.True(entry.Attribute(attribute) is null, $"Sidebar entry '{label}' overrides {attribute}.");
            Assert.False(string.IsNullOrWhiteSpace((string?)entry.Attribute("ToolTip")), $"Sidebar entry '{label}' has no tooltip.");
        }

        var labels = entries.Select(entry => (string?)entry.Attribute("Content")).ToList();
        Assert.DoesNotContain(labels, label => label?.Contains("Game Library", StringComparison.OrdinalIgnoreCase) == true);
        Assert.Contains("Update Recovery Center…", labels);
        Assert.Equal(labels.Count, labels.Distinct().Count());
    }

    [Fact]
    public void NavigationStylesShareEveryMetricAndTheSameHoverState()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var resources = ShippedXamlHost.LoadAppResources();
            var page = Assert.IsType<Style>(resources["NavButtonStyle"]);
            var action = Assert.IsType<Style>(resources["NavActionButtonStyle"]);
            foreach (var property in new[] { Control.PaddingProperty, FrameworkElement.MarginProperty, Control.FontSizeProperty,
                         Control.FontWeightProperty, FrameworkElement.CursorProperty })
            {
                Assert.Equal(Setter(page, property), Setter(action, property));
            }

            Assert.Equal(new Thickness(14, 12, 14, 12), resources["NavItemPadding"]);
            Assert.Equal(new Thickness(8, 2, 8, 2), resources["NavItemMargin"]);
            Assert.Equal(new CornerRadius(8), resources["NavItemCornerRadius"]);
        });
    }

    [Theory]
    [InlineData(600)]
    [InlineData(781)]
    [InlineData(1080)]
    public void RenderedEntriesAreIdenticalInSizePositionAndTextAlignment(double height)
    {
        ShippedXamlHost.RunSta(() =>
        {
            var shell = LoadShell(height);
            var entries = NavEntries(shell);
            var first = entries[0];
            foreach (var entry in entries)
            {
                var label = entry.Content as string;
                Assert.Equal(first.ActualHeight, entry.ActualHeight, 1);
                Assert.Equal(first.ActualWidth, entry.ActualWidth, 1);
                Assert.Equal(X(first), X(entry), 1);
                var text = ShippedXamlHost.Descendants<TextBlock>(entry).Single();
                Assert.Equal(TextX(first), TextX(entry), 1);
                Assert.Equal(TextAlignment.Left, text.TextAlignment);
                Assert.True(TextX(entry) < 20, $"{label} text starts {TextX(entry)}px in; it is not left-aligned.");
                var chrome = ShippedXamlHost.Descendants<Border>(entry).First();
                Assert.Equal(new CornerRadius(8), chrome.CornerRadius);
                Assert.Equal(13, entry.FontSize);
                Assert.Equal(FontWeights.SemiBold, entry.FontWeight);
                Assert.True(entry.ActualHeight > 30, $"{label} is {entry.ActualHeight}px tall.");
            }
        });
    }

    [Theory]
    [MemberData(nameof(ClientHeights))]
    public void NoNavigationRowIsEverPartiallyVisibleWhileScrollingByWheel(double height)
    {
        ShippedXamlHost.RunSta(() =>
        {
            var shell = LoadShell(height);
            var viewer = shell.Find<ScrollViewer>("NavScroller");
            var seen = new HashSet<string>();
            Assert.Equal(0, viewer.VerticalOffset);
            AssertWholeRows(shell, seen);
            Assert.Equal(1, NavEntries(shell)[0].Opacity);

            var offsets = ScrollThrough(shell, _ => AssertWholeRows(shell, seen));

            Assert.True(seen.SetEquals(NavEntries(shell).Select(entry => (string)entry.Content)),
                "Some navigation entries were never shown whole: " + string.Join(", ", NavEntries(shell).Select(entry => (string)entry.Content).Except(seen)));
            Assert.Equal(1, NavEntries(shell)[^1].Opacity);                                    // last row whole at the end
            var plan = WholeRowScrolling.CurrentPlan(viewer)!;
            Assert.All(offsets, offset => Assert.Contains(plan.SnapPoints, snap => Math.Abs(snap - offset) <= WholeRowLayout.Tolerance));

            for (var step = 0; step < 40 && viewer.VerticalOffset > 0; step++)
            {
                Wheel(shell, +120);
                AssertWholeRows(shell, seen);
            }

            Assert.Equal(0, viewer.VerticalOffset);
            Assert.Equal(1, NavEntries(shell)[0].Opacity);
        });
    }

    [Theory]
    [InlineData(640)]
    [InlineData(742)]
    public void ScrollBarDraggingHidesPartialRowsAndSnapsWhenReleased(double height)
    {
        ShippedXamlHost.RunSta(() =>
        {
            var shell = LoadShell(height);
            var viewer = shell.Find<ScrollViewer>("NavScroller");
            Assert.True(viewer.ScrollableHeight > 0);
            viewer.RaiseEvent(new DragStartedEventArgs(0, 0));
            foreach (var raw in new[] { 7.3, 23.9, viewer.ScrollableHeight / 2 + 0.4, viewer.ScrollableHeight - 3.2 })
            {
                viewer.ScrollToVerticalOffset(raw);
                shell.Settle();
                Assert.Equal(raw, viewer.VerticalOffset, 1); // not snapped while the thumb is held
                AssertWholeRows(shell, []);
            }

            viewer.RaiseEvent(new DragCompletedEventArgs(0, 0, false));
            shell.Settle();
            var plan = WholeRowScrolling.CurrentPlan(viewer)!;
            Assert.Contains(plan.SnapPoints, snap => Math.Abs(snap - viewer.VerticalOffset) <= WholeRowLayout.Tolerance);
            AssertWholeRows(shell, []);
        });
    }

    [Theory]
    [InlineData(640)]
    [InlineData(781)]
    public void KeyboardFocusBringsAHiddenRowFullyIntoView(double height)
    {
        ShippedXamlHost.RunSta(() =>
        {
            var shell = LoadShell(height);
            var viewer = shell.Find<ScrollViewer>("NavScroller");
            var entries = NavEntries(shell);
            var last = entries[^1];
            Assert.True(last.Focusable);
            Assert.Equal(0, last.Opacity); // below the viewport at the top of the range

            last.BringIntoView(); // what FrameworkElement.OnGotFocus does for keyboard focus
            shell.Settle();
            Assert.Equal(1, last.Opacity);
            AssertWholeRows(shell, []);

            entries[0].BringIntoView();
            shell.Settle();
            Assert.Equal(1, entries[0].Opacity);
            AssertWholeRows(shell, []);
            Assert.All(entries, entry => Assert.True(entry.Focusable, $"{entry.Content} is not focusable."));
        });
    }

    [Fact]
    public void ResizingKeepsWholeRowsAndTheFooterFixed()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var shell = LoadShell(742);
            var footer = Footer(shell);
            var footerHeight = footer.ActualHeight;
            ScrollThrough(shell, _ => { });
            foreach (var height in new[] { 560, 600.25, 661, 700, 781, 742, 1080, 640.75 })
            {
                shell.Layout(980, height);
                AssertWholeRows(shell, []);
                Assert.Equal(footerHeight, footer.ActualHeight, 1);
                var footerBottom = footer.TranslatePoint(new Point(0, footer.ActualHeight), shell.Host).Y + footer.Margin.Bottom;
                Assert.InRange(Math.Abs(shell.Host.ActualHeight - footerBottom), 0, 0.01); // docked to the bottom edge
                Assert.InRange(Math.Abs(height - shell.Host.ActualHeight), 0, 0.5);         // layout rounding only
                var viewer = shell.Find<ScrollViewer>("NavScroller");
                var viewerBottom = viewer.TranslatePoint(new Point(0, viewer.ActualHeight), shell.Host).Y;
                Assert.True(viewerBottom <= footer.TranslatePoint(new Point(0, 0), shell.Host).Y - footer.Margin.Top + 0.5,
                    "The navigation area overlaps the footer.");
            }
        });
    }

    [Fact]
    public void FooterKeepsItsRenderedLayoutAtEveryScrollPosition()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var shell = LoadShell(700);
            var footer = Footer(shell);
            var donate = (Button)footer.Children[0];
            var about = (Button)footer.Children[1];
            var initial = (footer.TranslatePoint(new Point(), shell.Host), footer.ActualWidth, footer.ActualHeight,
                donate.ActualWidth, donate.ActualHeight, about.ActualHeight);
            Assert.Equal(SidebarWidth - 1 - 24, donate.ActualWidth, 1); // stretched between the 12px footer margins
            Assert.Same(shell.Host.FindResource("AccentButtonStyle"), donate.Style);
            Assert.Same(shell.Host.FindResource("GhostButtonStyle"), about.Style);

            ScrollThrough(shell, _ =>
            {
                Assert.Equal(initial, (footer.TranslatePoint(new Point(), shell.Host), footer.ActualWidth, footer.ActualHeight,
                    donate.ActualWidth, donate.ActualHeight, about.ActualHeight));
            });
        });
    }

    internal static ShippedXamlHost LoadShell(double height, string? sourceRoot = null)
    {
        var shell = ShippedXamlHost.Load(Path.Combine("Views", "MainShellWindow.xaml"), sourceRoot);
        ((RadioButton)shell.Window.FindName("NavStatus")).IsChecked = true;
        ((TextBlock)shell.Window.FindName("AuthorText")).Text = "By Eliminater74";
        ((TextBlock)shell.Window.FindName("VersionText")).Text = "v1.3.0-experimental.1 · Private";
        shell.Layout(980, height);
        if (shell.Window.FindName("NavScroller") is ScrollViewer viewer)
        {
            WholeRowScrolling.Update(viewer);
            shell.Settle();
        }

        return shell;
    }

    internal static IReadOnlyList<ButtonBase> NavEntries(ShippedXamlHost shell)
    {
        var panel = (StackPanel)((ScrollViewer)shell.Window.FindName("NavScroller")).Content;
        return panel.Children.OfType<ButtonBase>().ToList();
    }

    internal static List<double> ScrollThrough(ShippedXamlHost shell, Action<double> check)
    {
        var viewer = shell.Find<ScrollViewer>("NavScroller");
        var offsets = new List<double> { viewer.VerticalOffset };
        for (var step = 0; step < 40; step++)
        {
            var before = viewer.VerticalOffset;
            Wheel(shell, -120);
            check(viewer.VerticalOffset);
            if (Math.Abs(viewer.VerticalOffset - before) < 0.01)
                break;
            offsets.Add(viewer.VerticalOffset);
        }

        return offsets;
    }

    /// <summary>
    /// One wheel notch routed as WPF input does: PreviewMouseWheel, then MouseWheel unless the preview was handled.
    /// Older shell XAML (before the navigation scroller was named) is found as the first ScrollViewer.
    /// </summary>
    internal static void Wheel(ShippedXamlHost shell, int delta)
    {
        var viewer = shell.Window.FindName("NavScroller") as ScrollViewer
            ?? ShippedXamlHost.Descendants<ScrollViewer>(shell.Host).First();
        var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent
        };
        viewer.RaiseEvent(preview);
        if (!preview.Handled)
            viewer.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent
            });
        shell.Settle();
    }

    private static StackPanel Footer(ShippedXamlHost shell)
    {
        var dock = ShippedXamlHost.Descendants<DockPanel>(shell.Host).First();
        return Assert.IsType<StackPanel>(dock.Children[0]);
    }

    private static void AssertWholeRows(ShippedXamlHost shell, HashSet<string> seen)
    {
        var viewer = shell.Find<ScrollViewer>("NavScroller");
        var top = viewer.TranslatePoint(new Point(0, 0), shell.Host).Y;
        var bottom = top + viewer.ViewportHeight;
        foreach (var entry in NavEntries(shell))
        {
            var entryTop = entry.TranslatePoint(new Point(0, 0), shell.Host).Y;
            var entryBottom = entryTop + entry.ActualHeight;
            var whole = entryTop >= top - WholeRowLayout.Tolerance && entryBottom <= bottom + WholeRowLayout.Tolerance;
            var drawn = entry.Opacity > 0;
            Assert.True(!drawn || whole,
                $"'{entry.Content}' is drawn while only partly visible ({entryTop:0.##}–{entryBottom:0.##} in {top:0.##}–{bottom:0.##}, offset {viewer.VerticalOffset:0.##}).");
            Assert.Equal(drawn, entry.IsHitTestVisible);
            if (drawn)
                seen.Add((string)entry.Content);
        }
    }

    private static double X(FrameworkElement element) => element.TranslatePoint(new Point(), (UIElement)element.Parent).X;

    private static double TextX(ButtonBase entry) =>
        ShippedXamlHost.Descendants<TextBlock>(entry).Single().TranslatePoint(new Point(), entry).X;

    private static object? Setter(Style style, DependencyProperty property) =>
        style.Setters.OfType<Setter>().Single(setter => setter.Property == property).Value;

    private static XElement Normalize(XElement element)
    {
        var copy = new XElement(element);
        foreach (var node in copy.DescendantNodesAndSelf().Where(node => node is XText or XComment).ToList())
            node.Remove();
        foreach (var attribute in copy.DescendantsAndSelf().Attributes().Where(attribute => attribute.IsNamespaceDeclaration).ToList())
            attribute.Remove();
        return copy;
    }
}
