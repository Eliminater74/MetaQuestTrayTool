using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// The "PCVR Display Management" section of the real Power Options page XAML, parsed without App, handlers or theme
/// resources (as HotKeysLayoutTests does): controls exist, carry tooltips and accessible names, only transports with a
/// confirmed-session signal are offered, and the section lays out at narrow and wide window sizes.
/// </summary>
[Collection(WpfTestCollection.Name)]
public class PowerOptionsLayoutTests
{
    private static readonly string[] SectionControls =
    [
        "DisplaySleepEnabledBox", "DisplaySleepDelayBox", "DisplaySleepAirLinkBox", "DisplaySleepWiredLinkBox",
        "DisplaySleepSteamLinkBox", "ReturnToSleepBox", "ReturnToSleepAfterBox", "WakeOnSessionEndBox", "KeepComputerAwakeBox"
    ];

    [Theory]
    [InlineData(480, 1600)]
    [InlineData(900, 1200)]
    public void DisplayManagementSectionIsCompleteAndLaysOut(double width, double height)
    {
        RunSta(() =>
        {
            var control = LoadPage();
            control.Measure(new Size(width, height));
            control.Arrange(new Rect(0, 0, width, height));
            control.UpdateLayout();

            var section = (StackPanel)control.FindName("DisplayManagementSection");
            Assert.NotNull(section);
            var heading = section.Children.OfType<TextBlock>().First();
            Assert.Equal("PCVR Display Management", heading.Text);

            foreach (var name in SectionControls)
            {
                var element = (Control)control.FindName(name);
                Assert.NotNull(element);
                Assert.False(string.IsNullOrWhiteSpace(element.ToolTip as string), $"{name} has no tooltip.");
                Assert.True(element.ActualHeight > 0, $"{name} did not lay out at {width}px.");
            }

            foreach (var name in new[] { "DisplaySleepEnabledBox", "DisplaySleepDelayBox", "ReturnToSleepAfterBox" })
            {
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName((DependencyObject)control.FindName(name))),
                    $"{name} has no accessible name.");
            }

            Assert.True(section.ActualWidth <= width + 0.5, $"Section is {section.ActualWidth}px wide in a {width}px page.");
        });
    }

    [Fact]
    public void OnlyTransportsWithAConfirmedSessionAreOfferedAndTheOthersAreExplained()
    {
        RunSta(() =>
        {
            var control = LoadPage();
            var section = (StackPanel)control.FindName("DisplayManagementSection");
            var checkBoxes = Descendants<CheckBox>(section).Select(box => box.Content as string).ToList();

            Assert.Contains("Meta Air Link — wireless", checkBoxes);
            Assert.Contains("Meta Link — USB", checkBoxes);
            Assert.Contains("Steam Link", checkBoxes);
            Assert.DoesNotContain(checkBoxes, text => text?.Contains("Virtual Desktop", StringComparison.Ordinal) == true);
            Assert.DoesNotContain(checkBoxes, text => text?.Contains("ALVR", StringComparison.Ordinal) == true);

            var note = (TextBlock)control.FindName("DisplaySleepTransportNote");
            Assert.Contains("Virtual Desktop", note.Text);
            Assert.Contains("ALVR", note.Text);

            var enabled = (CheckBox)control.FindName("DisplaySleepEnabledBox");
            Assert.NotEqual(true, enabled.IsChecked); // nothing in XAML turns it on
            Assert.Contains("mouse or pressing a keyboard key wakes", Descendants<TextBlock>(section).First(t => t.Text.Contains("power-saving", StringComparison.Ordinal)).Text);
        });
    }

    private static UserControl LoadPage()
    {
        using var source = typeof(PowerOptionsLayoutTests).Assembly.GetManifestResourceStream("PowerOptionsLayout.xaml")!;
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

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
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
