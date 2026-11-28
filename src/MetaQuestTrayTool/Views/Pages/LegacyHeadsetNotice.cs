using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Services.Diagnostics;

namespace MetaQuestTrayTool.Views.Pages;

/// <summary>
/// LEG-002: shows the Rift notice on Quest-only pages when a PC-connected Rift is plugged in. Detection is a local
/// USB device list (no ADB, no network) taken off the UI thread when the page becomes visible. Nothing is hidden;
/// with no headset connected the notice stays collapsed.
/// </summary>
internal static class LegacyHeadsetNotice
{
    public static async Task ShowAsync(TextBlock target)
    {
        LegacyHeadsetDetection detection;
        try
        {
            detection = await Task.Run(LegacyHeadsetDetector.DetectConnected).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or DllNotFoundException)
        {
            return;
        }

        target.Text = detection.Notice;
        target.Visibility = detection.Detected ? Visibility.Visible : Visibility.Collapsed;
    }
}
