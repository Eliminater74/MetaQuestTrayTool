using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// The shared ToolTip style (App.xaml) is at most 400 px wide. These lay out every literal string tooltip in the shipped
/// XAML in that style, as the tooltip popup shows it, and check that the text wraps inside the panel. From 6b5ce38
/// (2026-08-13) to 2026-12-06 the style did not wrap, so most tooltips showed a single line cut off at the right edge.
/// A clipped TextBlock keeps its whole unwrapped width as ActualWidth (WPF hides the rest with a layout clip), so the
/// checks compare that width with the room inside the panel.
/// </summary>
[Collection(WpfTestCollection.Name)]
public sealed class TooltipWrappingTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    internal sealed record ShippedTooltip(string File, string Element, string Text)
    {
        public string Caption => $"{Path.GetFileNameWithoutExtension(File)} · {Element}";
    }

    [Fact]
    public void EveryShippedStringTooltipWrapsInsideTheTooltipPanel()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var tooltips = ShippedStringTooltips();
            Assert.True(tooltips.Count > 200, $"Only {tooltips.Count} string tooltips were found in the shipped XAML.");
            var resources = ShippedXamlHost.LoadAppResources();
            var failures = new List<string>();
            foreach (var tooltip in tooltips)
            {
                var tip = LayOut(tooltip.Text, resources);
                var text = ShippedXamlHost.Descendants<TextBlock>(tip).Single();
                if (tip.ActualWidth > 400.5 || text.ActualWidth > Room(tip) + 0.5)
                    failures.Add($"{tooltip.Caption}: {text.ActualWidth:0} px of text in {Room(tip):0} px");
            }

            Assert.True(failures.Count == 0,
                $"{failures.Count} of {tooltips.Count} tooltips run past the panel:{Environment.NewLine}"
                + string.Join(Environment.NewLine, failures.Take(20)));
        });
    }

    [Fact]
    public void CodeBehindTooltipsWrapToo()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var resources = ShippedXamlHost.LoadAppResources();
            // The sidebar footer's version label (MainShellWindow) and the library's Add button (LibraryPickerWindow).
            foreach (var value in new[] { VersionTooltip, "Use the selected game for this profile." })
            {
                var tip = LayOut(value, resources);
                var text = ShippedXamlHost.Descendants<TextBlock>(tip).Single();
                Assert.True(text.ActualWidth <= Room(tip) + 0.5, $"\"{value}\" runs past the panel.");
            }
        });
    }

    [Fact]
    public void WrappingKeepsTheTooltipLookAndShortTipsCompact()
    {
        ShippedXamlHost.RunSta(() =>
        {
            var resources = ShippedXamlHost.LoadAppResources();
            var style = (Style)resources[typeof(ToolTip)];
            object Setting(DependencyProperty property) => style.Setters.OfType<Setter>().Single(setter => setter.Property == property).Value;
            Assert.Equal(400d, Setting(FrameworkElement.MaxWidthProperty));
            Assert.Equal(13d, Setting(Control.FontSizeProperty));
            Assert.Equal(FontWeights.SemiBold, Setting(Control.FontWeightProperty));
            Assert.Equal(new Thickness(12, 10, 12, 10), Setting(Control.PaddingProperty));
            Assert.Equal(new Thickness(2), Setting(Control.BorderThicknessProperty));

            var tip = LayOut("−90° to 90°", resources);
            var text = ShippedXamlHost.Descendants<TextBlock>(tip).Single();
            Assert.True(tip.ActualWidth < 150, $"A short tooltip is {tip.ActualWidth} px wide.");
            Assert.True(text.ActualHeight < 2 * text.FontSize, "A short tooltip wrapped.");
            Assert.Equal(13d, text.FontSize);
            Assert.Equal(FontWeights.SemiBold, text.FontWeight);
            Assert.Equal(((SolidColorBrush)resources["AppTooltipForegroundBrush"]).Color, ((SolidColorBrush)text.Foreground).Color);
            var border = ShippedXamlHost.Descendants<Border>(tip).First();
            Assert.Equal(((SolidColorBrush)resources["AppTooltipBackgroundBrush"]).Color, ((SolidColorBrush)border.Background).Color);
            Assert.Equal(new CornerRadius(8), border.CornerRadius);

            // Element tooltips keep their own settings: the Global defaults presets set a TextBlock (code-behind).
            var custom = new TextBlock { Text = "short", TextWrapping = TextWrapping.NoWrap };
            LayOut(custom, resources);
            Assert.Equal(TextWrapping.NoWrap, custom.TextWrapping);
        });
    }

    /// <summary>The version tooltip of a private testing build, as the sidebar footer sets it.</summary>
    internal static string VersionTooltip => InstalledBuild.FromInformationalVersion("1.3.0-experimental.1+private.5b25fb7").Describe();

    /// <summary>Every literal ToolTip attribute in the shipped XAML; bindings and resource references are skipped.</summary>
    internal static IReadOnlyList<ShippedTooltip> ShippedStringTooltips(string? sourceRoot = null)
    {
        var root = sourceRoot ?? ShippedXamlHost.SourceRoot;
        var list = new List<ShippedTooltip>();
        foreach (var path in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(root, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
                continue;
            foreach (var attribute in XDocument.Load(path).Descendants().Attributes())
            {
                if (attribute.Name.LocalName is not ("ToolTip" or "ToolTipService.ToolTip"))
                    continue;
                var value = attribute.Value;
                if (value.StartsWith("{}", StringComparison.Ordinal))
                    value = value[2..];
                else if (value.StartsWith('{'))
                    continue;
                var element = attribute.Parent!;
                var name = element.Attribute(Xaml + "Name")?.Value ?? element.Attribute("Name")?.Value ?? element.Name.LocalName;
                list.Add(new ShippedTooltip(relative, name, value));
            }
        }

        return list;
    }

    /// <summary>Lays a tooltip out in the shipped ToolTip style, as the root of its own tree like its popup.</summary>
    internal static ToolTip LayOut(object content, ResourceDictionary resources)
    {
        var tip = new ToolTip { Content = content, Style = (Style)resources[typeof(ToolTip)] };
        tip.Resources.MergedDictionaries.Add(resources);
        tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        tip.Arrange(new Rect(tip.DesiredSize));
        tip.UpdateLayout();
        return tip;
    }

    /// <summary>The width available to the content inside the panel's border and padding.</summary>
    internal static double Room(ToolTip tip) =>
        tip.ActualWidth - tip.Padding.Left - tip.Padding.Right - tip.BorderThickness.Left - tip.BorderThickness.Right;

    /// <summary>Draws captioned tooltips, laid out by <see cref="LayOut"/>, one under another on the app background.</summary>
    internal static string RenderSheet(IReadOnlyList<(string Caption, ToolTip Tip)> items, ResourceDictionary resources, string path, double scale = 1.25)
    {
        const double margin = 16, gap = 18, captionSize = 12;
        var background = (Brush)resources["AppBackgroundBrush"];
        var muted = (Brush)resources["AppMutedBrush"];
        var typeface = new Typeface("Segoe UI");
        var width = 2 * margin + Math.Max(400, items.Max(item => item.Tip.ActualWidth));
        var visual = new DrawingVisual();
        double y = margin;
        using (var context = visual.RenderOpen())
        {
            var height = margin + items.Sum(item => captionSize * 1.4 + 4 + item.Tip.ActualHeight + gap);
            context.DrawRectangle(background, null, new Rect(0, 0, width, height));
            foreach (var (caption, tip) in items)
            {
                var label = new FormattedText(caption, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, captionSize, muted, scale);
                context.DrawText(label, new Point(margin, y));
                y += captionSize * 1.4 + 4;
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(tip.ActualWidth * scale), (int)Math.Ceiling(tip.ActualHeight * scale),
                    96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(tip);
                context.DrawImage(bitmap, new Rect(margin, y, tip.ActualWidth, tip.ActualHeight));
                y += tip.ActualHeight + gap;
            }
        }

        var sheet = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling((y - gap + margin) * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        sheet.Render(visual);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(sheet));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }
}
