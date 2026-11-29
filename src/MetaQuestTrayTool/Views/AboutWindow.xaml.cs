using System.Windows;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        TitleText.Text = AppInfo.ProductName;
        AuthorText.Text = $"By {AppInfo.Author}";
        var build = Services.Updates.InstalledBuild.Current;
        VersionText.Text = $"Version {build.Label} · {build.ChannelName}"
                           + (build.IsDevelopmentBuild ? $"\nDevelopment build ({build.BuildMetadata}) — not an official release" : string.Empty)
                           + $"\nUpdate channel: {Models.ReleaseChannels.DisplayName(App.Instance.Settings.Current.Tray.SelectedUpdateChannel)}";
        DonateBlurbText.Text = AppInfo.DonateBlurb;
    }

    private void Donate_Click(object sender, RoutedEventArgs e) => DonateService.Open(this);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
