using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Recovery;

internal static class RecoveryConsentDialog
{
    internal static RecoveryConsent? ShowFor(Window owner, RecoveryDefinition definition)
    {
        var dialog = new Window
        {
            Title = "Experimental recovery disclaimer",
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.Height,
            Width = 590,
            MinWidth = 460,
            MaxHeight = SystemParameters.WorkArea.Height,
            Background = Brushes.Black,
            Foreground = Brushes.WhiteSmoke,
            ShowInTaskbar = false
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        dialog.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock
        {
            Text = $"{definition.Id} · {definition.Title}\nDraft terms pending legal review before public distribution.\n"
                + (definition.OperationAvailable ? "Acknowledge every statement to authorize this operation." : "This operation is unavailable."),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 15,
            Margin = new Thickness(0, 0, 0, 10)
        });

        (RecoveryAcknowledgments Flag, string Text)[] statements =
        [
            (RecoveryAcknowledgments.Independent, "I understand that MetaQuestTrayTool and PureFusion VR are independent, unofficial projects."),
            (RecoveryAcknowledgments.ThirdPartyChanges, "I understand that experimental recovery may modify third-party software."),
            (RecoveryAcknowledgments.Risk, "I understand that recovery may fail or cause instability, corruption, or loss of functionality."),
            (RecoveryAcknowledgments.Backups, "I understand that backups and restoration cannot guarantee successful recovery."),
            (RecoveryAcknowledgments.Authorization, "I voluntarily authorize this specific experimental recovery operation.")
        ];
        var allow = new Button { Content = "Authorize this operation", Padding = new Thickness(10, 5, 10, 5), IsEnabled = false };
        var close = new Button { Content = definition.OperationAvailable ? "Cancel" : "Close", IsCancel = true, Padding = new Thickness(10, 5, 10, 5) };
        var accepted = RecoveryAcknowledgments.None;
        foreach (var statement in statements)
        {
            var box = new CheckBox
            {
                Content = new TextBlock { Text = statement.Text, TextWrapping = TextWrapping.Wrap },
                Foreground = dialog.Foreground,
                IsEnabled = definition.OperationAvailable,
                IsChecked = false,
                Margin = new Thickness(0, 0, 0, 10)
            };
            box.Checked += (_, _) => Update(accepted | statement.Flag);
            box.Unchecked += (_, _) => Update(accepted & ~statement.Flag);
            panel.Children.Add(box);
        }
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        if (definition.OperationAvailable)
            buttons.Children.Add(allow);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        allow.Click += (_, _) => dialog.DialogResult = true;
        return dialog.ShowDialog() == true && definition.OperationAvailable
            ? RecoveryConsent.Capture(definition, accepted, DateTimeOffset.UtcNow) : null;

        void Update(RecoveryAcknowledgments value)
        {
            accepted = value;
            allow.IsEnabled = accepted == RecoveryAcknowledgments.All;
        }
    }
}
