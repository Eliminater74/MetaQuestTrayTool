using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Hosts the shipped window XAML (MainShellWindow, LibraryPickerWindow) with the shipped App.xaml styles on an STA
/// thread, without starting the tray: the window's client area is laid out by WPF at a chosen size and can be rendered
/// to PNG. Code-behind and event handlers are not run, so data is supplied by the test. Used for layout regression
/// tests and for the owner's screenshot evidence (set MQT_VISUAL_CAPTURE_DIR to write PNGs; set MQT_VISUAL_SOURCE_ROOT
/// to render another copy of src/MetaQuestTrayTool, for example an older commit, for before/after images).
/// </summary>
internal sealed class ShippedXamlHost
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] EventAttributes =
        ["Checked", "Unchecked", "Click", "Closing", "Closed", "Loaded", "LostFocus", "MouseDoubleClick", "SelectionChanged", "TextChanged"];

    private readonly FrameworkElement _names;

    private ShippedXamlHost(Window window, Border host, FrameworkElement names)
    {
        Window = window;
        Host = host;
        _names = names;
    }

    public Window Window { get; }
    public Border Host { get; }

    public static string SourceRoot =>
        Environment.GetEnvironmentVariable("MQT_VISUAL_SOURCE_ROOT") is { Length: > 0 } custom ? custom : RepoSource();

    public static string? CaptureDirectory =>
        Environment.GetEnvironmentVariable("MQT_VISUAL_CAPTURE_DIR") is { Length: > 0 } directory ? directory : null;

    public static ResourceDictionary LoadAppResources(string? sourceRoot = null)
    {
        var document = XDocument.Parse(File.ReadAllText(Path.Combine(sourceRoot ?? SourceRoot, "App.xaml")));
        var resources = document.Root!.Element(Presentation + "Application.Resources")!;
        var dictionary = new XElement(Presentation + "ResourceDictionary",
            new XAttribute(XNamespace.Xmlns + "x", Xaml.NamespaceName), resources.Elements());
        return (ResourceDictionary)XamlReader.Parse(dictionary.ToString());
    }

    /// <summary>
    /// Parses a shipped window, or a page (UserControl) of the main window, and moves its content into a host that
    /// carries the App.xaml resources.
    /// </summary>
    public static ShippedXamlHost Load(string relativePath, string? sourceRoot = null)
    {
        var root = sourceRoot ?? SourceRoot;
        var resources = LoadAppResources(root);
        var text = File.ReadAllText(Path.Combine(root, relativePath));
        text = Regex.Replace(text, "clr-namespace:(MetaQuestTrayTool[.A-Za-z]*)\"", "clr-namespace:$1;assembly=MetaQuestTrayTool\"");
        // The test host is the entry assembly, so name the tray assembly for its packaged images (logo, icon).
        text = text.Replace("pack://application:,,,/Resources/", "pack://application:,,,/MetaQuestTrayTool;component/Resources/", StringComparison.Ordinal);
        var xml = XDocument.Parse(text, LoadOptions.PreserveWhitespace);
        xml.Root!.Attribute(Xaml + "Class")?.Remove();
        foreach (var attribute in xml.Descendants().Attributes()
                     .Where(attribute => EventAttributes.Contains(attribute.Name.LocalName) && !attribute.Name.LocalName.Contains('.'))
                     .ToList())
        {
            attribute.Remove();
        }

        // App-level styles are not reachable while parsing; resolve them once the content joins the host.
        var locallyDefined = xml.Descendants().Attributes(Xaml + "Key").Select(key => key.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var attribute in xml.Descendants().Attributes().ToList())
        {
            var match = Regex.Match(attribute.Value, @"^\{StaticResource\s+([A-Za-z0-9_]+)\}$");
            if (match.Success && !locallyDefined.Contains(match.Groups[1].Value))
                attribute.Value = "{DynamicResource " + match.Groups[1].Value + "}";
        }

        var parsed = (FrameworkElement)XamlReader.Parse(xml.ToString(SaveOptions.DisableFormatting));
        var window = parsed as Window ?? new Window { Content = parsed };
        var content = (UIElement)window.Content;
        window.Content = null;
        var host = new Border { Child = content, SnapsToDevicePixels = true, UseLayoutRounding = true };
        host.Resources.MergedDictionaries.Add(resources);
        foreach (var key in window.Resources.Keys)
            host.Resources[key] = window.Resources[key];
        host.SetResourceReference(Border.BackgroundProperty, "AppBackgroundBrush");
        host.SetResourceReference(TextElement.ForegroundProperty, "AppTextBrush");
        host.SetValue(TextElement.FontFamilyProperty, new FontFamily("Segoe UI"));
        host.SetValue(TextElement.FontSizeProperty, 13.0);
        return new ShippedXamlHost(window, host, parsed);
    }

    public T Find<T>(string name) where T : class => Assert.IsAssignableFrom<T>(_names.FindName(name));

    /// <summary>Lays the client area out at the given size (DIPs) and processes queued dispatcher work until stable.</summary>
    public void Layout(double width, double height)
    {
        Host.Width = width;
        Host.Height = height;
        Settle();
    }

    public void Settle()
    {
        for (var pass = 0; pass < 8; pass++)
        {
            Host.Measure(new Size(Host.Width, Host.Height));
            Host.Arrange(new Rect(0, 0, Host.Width, Host.Height));
            Host.UpdateLayout();
            DoEvents();
        }
    }

    public static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Writes a PNG of the host (or a region of it) when MQT_VISUAL_CAPTURE_DIR is set.</summary>
    public string? Capture(string name, double scale = 1, Rect? region = null)
    {
        if (CaptureDirectory is not { } directory)
            return null;
        return Render(Host, Path.Combine(directory, name + ".png"), scale, region);
    }

    public static string Render(FrameworkElement element, string path, double scale = 1, Rect? region = null)
    {
        var width = (int)Math.Ceiling(element.ActualWidth * scale);
        var height = (int)Math.Ceiling(element.ActualHeight * scale);
        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(element);
        BitmapSource output = bitmap;
        if (region is { } r)
        {
            var crop = new Int32Rect((int)(r.X * scale), (int)(r.Y * scale),
                (int)Math.Min(width - r.X * scale, r.Width * scale), (int)Math.Min(height - r.Y * scale, r.Height * scale));
            output = new CroppedBitmap(bitmap, crop);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(output));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }

    public static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public static string RepoSource()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
            directory = directory.Parent;
        return Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found."),
            "src", "MetaQuestTrayTool");
    }
}
