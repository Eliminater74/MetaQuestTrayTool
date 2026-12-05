using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Recovery;

internal static class RecoveryConsentDialog
{
    internal static RecoveryConsent? ShowFor(Window owner, RecoveryDefinition definition, Guid? operationId = null,
        RecoveryConsentPurpose purpose = RecoveryConsentPurpose.Backup, string? operation = null)
    {
        var canAuthorize = definition.OperationAvailable && operationId is { } id && id != Guid.Empty;
        var dialog = new Window
        {
            Title = "Experimental recovery disclaimer",
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.Height,
            Width = 650,
            MinWidth = 460,
            MaxHeight = SystemParameters.WorkArea.Height,
            Background = Brushes.Black,
            Foreground = Brushes.WhiteSmoke,
            ShowInTaskbar = false
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        dialog.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Paragraph($"{definition.Id} · {definition.Title}", heading: true);
        Paragraph($"Draft {RecoveryConsent.DisclaimerVersion} · Pending legal review before public distribution");
        if (canAuthorize)
        {
            Paragraph(operation ?? definition.Description, heading: true);
            Paragraph("This operation affects only a disposable synthetic fixture. Consent applies to this operation and expires after five minutes. "
                      + "The local journal records the recovery ID, operation ID, action, disclaimer version and UTC acceptance time.");
        }
        else
        {
            Paragraph("Live repair is unavailable. This screen provides the experimental recovery terms for review.");
        }
        Paragraph("MetaQuestTrayTool and PureFusion VR are independently developed, unofficial projects. Meta does not endorse or support this tool. "
                  + "Meta and its licensors retain rights in their software, names and assets.");
        Paragraph("Experimental changes to third-party software can cause instability, corruption, failed updates, interruption or loss of functionality. "
                  + "Recovery, backups and restoration can fail. A return to the prior state cannot be guaranteed. "
                  + "Review the proposed operation and decide whether to accept its risks before authorizing it.");
        Paragraph("The project is provided as is under its license. Applicable law governs warranty and liability limitations and preserves any rights it provides. "
                  + "Third-party software and data remain subject to their applicable licenses and terms.");
        if (canAuthorize)
            Paragraph("Select every acknowledgment to authorize this operation.", heading: true);

        (RecoveryAcknowledgments Flag, string Text)[] statements =
        [
            (RecoveryAcknowledgments.Independent, "I understand that MetaQuestTrayTool and PureFusion VR are independent, unofficial projects."),
            (RecoveryAcknowledgments.ThirdPartyChanges, "I understand which files this operation affects."),
            (RecoveryAcknowledgments.Risk, "I understand the risks, including instability, corruption, failed updates and loss of functionality."),
            (RecoveryAcknowledgments.Backups, "I understand that backups and restoration cannot guarantee successful recovery."),
            (RecoveryAcknowledgments.Authorization, "I voluntarily authorize this specific experimental recovery operation.")
        ];
        var allow = new Button { Content = "Authorize this operation", Padding = new Thickness(10, 5, 10, 5), IsEnabled = false };
        var close = new Button { Content = canAuthorize ? "Cancel" : "Close", IsCancel = true, Padding = new Thickness(10, 5, 10, 5) };
        var accepted = RecoveryAcknowledgments.None;
        foreach (var statement in canAuthorize ? statements : [])
        {
            var box = new CheckBox
            {
                Content = new TextBlock { Text = statement.Text, TextWrapping = TextWrapping.Wrap },
                Foreground = dialog.Foreground,
                IsEnabled = canAuthorize,
                IsChecked = false,
                Margin = new Thickness(0, 0, 0, 10)
            };
            box.Checked += (_, _) => Update(accepted | statement.Flag);
            box.Unchecked += (_, _) => Update(accepted & ~statement.Flag);
            panel.Children.Add(box);
        }
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        if (canAuthorize)
            buttons.Children.Add(allow);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        allow.Click += (_, _) => dialog.DialogResult = true;
        return dialog.ShowDialog() == true && canAuthorize
            ? RecoveryConsent.Capture(definition, operationId!.Value, purpose, accepted, DateTimeOffset.UtcNow) : null;

        void Paragraph(string text, bool heading = false) => panel.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = heading ? 15 : 13,
            FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(0, 0, 0, 10)
        });

        void Update(RecoveryAcknowledgments value)
        {
            accepted = value;
            allow.IsEnabled = accepted == RecoveryAcknowledgments.All;
        }
    }
}
