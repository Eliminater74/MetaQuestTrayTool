using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// The update channel section of the real Tray Tool page XAML, parsed without App, handlers or theme resources (as
/// PowerOptionsLayoutTests does): selector, description, installed build and selected channel are present, accessible,
/// themed through dynamic resources, and lay out at narrow and wide window sizes with the three channel options.
/// </summary>
[Collection(WpfTestCollection.Name)]
public class TrayToolUpdateChannelLayoutTests
{
    private static readonly string[] SectionElements = ["UpdateChannelBox", "UpdateChannelDescription", "InstalledBuildText", "SelectedChannelText"];

    [Theory]
    [InlineData(480, 2400)]
    [InlineData(900, 2000)]
    public void UpdateChannelSectionIsCompleteAndLaysOut(double width, double height)
    {
        RunSta(() =>
        {
            var page = LoadPage();
            var box = (ComboBox)page.FindName("UpdateChannelBox");
            foreach (var channel in ReleaseChannels.All)
            {
                box.Items.Add(new ComboBoxItem { Content = ReleaseChannels.OptionLabel(channel), Tag = channel, ToolTip = ReleaseChannels.Description(channel) });
            }

            box.SelectedIndex = 0;
            ((TextBlock)page.FindName("UpdateChannelDescription")).Text = ReleaseChannels.Description(ReleaseChannel.Stable);
            ((TextBlock)page.FindName("InstalledBuildText")).Text = UpdateChannelPresenter.InstalledText(InstalledBuild.FromInformationalVersion("1.3.0-experimental.2+dev"));
            ((TextBlock)page.FindName("SelectedChannelText")).Text = UpdateChannelPresenter.SelectedText(ReleaseChannel.Stable);

            page.Measure(new Size(width, height));
            page.Arrange(new Rect(0, 0, width, height));
            page.UpdateLayout();

            var section = (StackPanel)page.FindName("UpdateChannelSection");
            Assert.NotNull(section);
            foreach (var name in SectionElements)
            {
                var element = (FrameworkElement)page.FindName(name);
                Assert.NotNull(element);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(element)), $"{name} has no accessible name.");
                Assert.True(element.ActualHeight > 0, $"{name} did not lay out at {width}px.");
            }

            Assert.False(string.IsNullOrWhiteSpace(box.ToolTip as string));
            Assert.Equal("Stable (Recommended)", ((ComboBoxItem)box.SelectedItem).Content);
            Assert.Equal(3, box.Items.Count);
            Assert.True(section.ActualWidth <= width + 0.5, $"Section is {section.ActualWidth}px wide in a {width}px page.");
        });
    }

    [Fact]
    public void TheSectionSitsWithTheOtherUpdateSettingsAndUsesThemeResources()
    {
        using var source = typeof(TrayToolUpdateChannelLayoutTests).Assembly.GetManifestResourceStream("TrayToolLayout.xaml")!;
        var xml = XDocument.Load(source);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var names = xml.Descendants().Select(e => (string?)e.Attribute(x + "Name")).Where(n => n is not null).ToList();
        Assert.True(names.IndexOf("UpdateIntervalBox") < names.IndexOf("UpdateChannelBox"));
        Assert.True(names.IndexOf("UpdateChannelBox") < names.IndexOf("NotificationsBox"));

        var section = xml.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "UpdateChannelSection");
        // Colors come from the theme (Pure Black, Dark, Light), never hard-coded.
        Assert.DoesNotContain(section.DescendantsAndSelf().Attributes(), a => a.Name.LocalName is "Foreground" or "Background" && !a.Value.StartsWith("{DynamicResource", StringComparison.Ordinal));
        Assert.Equal("UpdateChannel_Changed", (string?)section.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "UpdateChannelBox").Attribute("SelectionChanged"));
    }

    private static UserControl LoadPage()
    {
        using var source = typeof(TrayToolUpdateChannelLayoutTests).Assembly.GetManifestResourceStream("TrayToolLayout.xaml")!;
        var xml = XDocument.Load(source);
        var root = xml.Root!;
        foreach (var attr in root.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList())
        {
            attr.Remove();
        }

        foreach (var attr in root.Descendants().Attributes().Where(a =>
                     a.Name.LocalName is "Click" or "Checked" or "Unchecked" or "SelectionChanged"
                     || a.Value.StartsWith("{StaticResource", StringComparison.Ordinal)).ToList())
        {
            attr.Remove();
        }

        return (UserControl)XamlReader.Parse(xml.ToString());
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
