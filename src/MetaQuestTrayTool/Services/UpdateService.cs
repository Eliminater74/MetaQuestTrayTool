using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services.Updates;
using IOPath = System.IO.Path;

namespace MetaQuestTrayTool.Services;

public sealed class UpdateCheckResult
{
    public required Version CurrentVersion { get; init; }
    public Version? LatestVersion { get; init; }
    public string? TagName { get; init; }
    public string? ReleaseHtmlUrl { get; init; }
    public string? ReleaseNotes { get; init; }
    public string? InstallerFileName { get; init; }
    public Uri? InstallerDownloadUrl { get; init; }
    public string? InstallerSha256 { get; init; }
    public long? InstallerSize { get; init; }
    public string? CurrentDisplayVersion { get; init; }
    public string? Error { get; init; }

    /// <summary>Channel selected when the check ran.</summary>
    public ReleaseChannel SelectedChannel { get; init; } = ReleaseChannels.Default;

    public InstalledBuild? Installed { get; init; }
    public ReleaseDiscoveryResult? Discovery { get; init; }
    public UpdateDecision? Decision { get; init; }

    /// <summary>The release to offer, when there is one.</summary>
    public ReleaseCandidate? Release => Decision?.Offer;

    public bool Succeeded => Error is null && Decision is not null;

    public bool UpdateAvailable =>
        Succeeded
        && Decision!.Kind == UpdateDecisionKind.UpdateAvailable
        && Release is not null
        && InstallerDownloadUrl is not null;

    public bool IsUpToDate => Succeeded && !UpdateAvailable;
}

/// <summary>
/// Channel-aware updater. Reads this repository's published releases (<see cref="GitHubReleaseClient"/>), offers
/// the highest release eligible for the selected update channel that is newer than the installed build
/// (<see cref="UpdateSelector"/>), and downloads and verifies its Setup.exe. Stable is the default; Beta adds Beta
/// releases, Experimental adds both. Nothing is ever installed without the user's Yes, never during a PCVR session or
/// a profiled game, and never as a downgrade. See docs/UPDATE-SYSTEM.md.
/// </summary>
public sealed class UpdateService
{
    public const string Owner = "Eliminater74";
    public const string Repo = "MetaQuestTrayTool";

    /// <summary>GitHub's Latest release, which the release workflow only ever sets to a Stable release.</summary>
    public static readonly Uri StableReleasePage = new($"https://github.com/{Owner}/{Repo}/releases/latest");

    public static readonly Uri AllReleasesPage = new($"https://github.com/{Owner}/{Repo}/releases");

    private readonly App _app;
    private readonly HttpClient _http;
    private readonly GitHubReleaseClient _releases;
    private int _busy;
    private readonly VerifiedDownloadRegistry _verifiedDownloads = new();
    private readonly ConcurrentDictionary<string, byte> _declinedThisRun = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _deferredNoticeShown = new(StringComparer.Ordinal);

    public UpdateService(App app)
    {
        _app = app;
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        _http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("MetaQuestTrayTool", AppInfo.Version));
        _http.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _releases = new GitHubReleaseClient(_http, Owner, Repo);
    }

    public bool IsBusy => Interlocked.CompareExchange(ref _busy, 0, 0) != 0;

    /// <summary>The running build's own identity (version and channel), independent of the selected channel.</summary>
    public static InstalledBuild Installed => InstalledBuild.Current;

    public ReleaseChannel SelectedChannel => _app.Settings.Current.Tray.SelectedUpdateChannel;

    /// <summary>What the last completed check saw (for support bundles).</summary>
    public UpdateCheckDiagnostics? LastCheck { get; private set; }

    /// <summary>Last download / install step and its result (for support bundles).</summary>
    public string? LastInstallStatus { get; private set; }

    public async Task<UpdateCheckResult> CheckLatestAsync(CancellationToken cancellationToken = default)
    {
        var installed = Installed;
        var selected = SelectedChannel;
        var current = installed.ComparableVersion?.BaseVersion ?? ParseVersion(installed.Label) ?? new Version(0, 0, 0);
        var discovery = await _releases.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        if (!discovery.Succeeded)
        {
            LastCheck = UpdateCheckDiagnostics.From(DateTimeOffset.UtcNow, installed, selected, discovery, null);
            return new UpdateCheckResult
            {
                CurrentVersion = current,
                CurrentDisplayVersion = installed.Label,
                SelectedChannel = selected,
                Installed = installed,
                Discovery = discovery,
                Error = discovery.Error ?? "The update check failed."
            };
        }

        var decision = UpdateSelector.Decide(installed, selected, discovery.Releases);
        LastCheck = UpdateCheckDiagnostics.From(DateTimeOffset.UtcNow, installed, selected, discovery, decision);
        return FromDecision(installed, selected, discovery, decision, current);
    }

    internal static UpdateCheckResult FromDecision(
        InstalledBuild installed,
        ReleaseChannel selected,
        ReleaseDiscoveryResult discovery,
        UpdateDecision decision,
        Version current)
    {
        var shown = decision.Offer ?? decision.NewestEligible;
        return new UpdateCheckResult
        {
            CurrentVersion = current,
            CurrentDisplayVersion = installed.Label,
            SelectedChannel = selected,
            Installed = installed,
            Discovery = discovery,
            Decision = decision,
            LatestVersion = shown?.Version.BaseVersion,
            TagName = shown?.Tag,
            ReleaseHtmlUrl = shown?.HtmlUrl?.AbsoluteUri,
            ReleaseNotes = shown?.Notes,
            InstallerFileName = decision.Offer?.Installer.Name,
            InstallerDownloadUrl = decision.Offer?.Installer.DownloadUrl,
            InstallerSha256 = decision.Offer?.Installer.GitHubSha256,
            InstallerSize = decision.Offer?.Installer.Size
        };
    }

    /// <summary>
    /// Downloads the offered installer and its checksum and verifies them. The channel is checked again afterwards:
    /// if the user switched to a channel this release is not eligible for while it downloaded, the file is deleted.
    /// </summary>
    public async Task<string> DownloadInstallerAsync(
        UpdateCheckResult update,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        var release = update.Release;
        if (release is null || update.InstallerDownloadUrl is null || string.IsNullOrWhiteSpace(update.InstallerFileName))
        {
            throw new InvalidOperationException("No installer download URL.");
        }

        if (!IsTrustedInstallerAsset(update))
        {
            throw new InvalidOperationException("Installer metadata is not a trusted GitHub release asset.");
        }

        if (!UpdateSelector.MayInstall(Installed, SelectedChannel, release.Version, out var before))
        {
            throw new InvalidOperationException(before);
        }

        SetInstallStatus($"Downloading {release.Installer.Name} ({release.Version.ToDisplayString()}).");
        VerifiedInstaller verified;
        try
        {
            verified = await _releases.DownloadAsync(release, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetInstallStatus($"Download of {release.Tag} failed: {ex.Message}");
            throw;
        }
        catch (OperationCanceledException)
        {
            SetInstallStatus($"Download of {release.Tag} was cancelled; the partial file was removed.");
            throw;
        }

        if (!UpdateSelector.MayInstall(Installed, SelectedChannel, release.Version, out var after))
        {
            GitHubReleaseClient.DeleteDownload(verified.Path);
            SetInstallStatus($"Downloaded {release.Tag} was discarded: {after}");
            throw new InvalidOperationException(after);
        }

        _verifiedDownloads.Add(verified);
        SetInstallStatus($"Downloaded and verified {release.Installer.Name}: size {verified.Size} bytes, SHA-256 {verified.Sha256} matches the release checksum"
                         + (release.Installer.GitHubSha256 is null ? "." : " and GitHub's digest.")
                         + " This is an integrity check, not a publisher signature (the installer is not code-signed).");
        return verified.Path;
    }

    /// <summary>
    /// Called after the user changed the update channel. A download that is no longer eligible is deleted, so a
    /// prerelease fetched under Beta or Experimental cannot be installed after switching back to Stable.
    /// </summary>
    public void OnUpdateChannelChanged(ReleaseChannel previous, ReleaseChannel current)
    {
        _declinedThisRun.Clear();
        _deferredNoticeShown.Clear();
        foreach (var installer in _verifiedDownloads.DiscardIneligible(current))
        {
            _app.Log.Info($"Discarded the downloaded {installer.Release.Version.ToDisplayString()} installer: it is not eligible for the {ReleaseChannels.DisplayName(current)} channel.");
        }

        _app.Log.Info($"Update channel changed from {ReleaseChannels.DisplayName(previous)} to {ReleaseChannels.DisplayName(current)}. "
                      + $"Installed build: {Installed.Describe()}. Nothing is installed until you accept an offered update.");
    }

    /// <summary>
    /// Once per installed prerelease (for example a Beta Setup run by hand over a Stable install): if the selected
    /// update channel would not offer that build's later releases, ask whether to switch to the build's own channel.
    /// Default No; the channel changes only on Yes. Not asked during a PCVR session or game profile (asked at a later
    /// start instead), and never for development builds.
    /// </summary>
    public async Task OfferInstalledBuildChannelAsync()
    {
        var tray = _app.Settings.Current.Tray;
        var installed = Installed;
        var selected = tray.SelectedUpdateChannel;
        if (UpdateChannelPresenter.InstalledChannelToOffer(installed, selected, tray.InstalledChannelOfferShownFor) is not { } offered)
        {
            return;
        }

        if (!UpdateInstallGuard.CanInstallNow(GatherInstallContext(), out var busy))
        {
            _app.Log.Info($"Update channel offer for {installed.Describe()} postponed to a later start: {busy}");
            return;
        }

        await _app.Dispatcher.InvokeAsync(() =>
        {
            // Recorded before asking, so a crash or a closed dialog does not bring the question back every start.
            tray.InstalledChannelOfferShownFor = installed.Label;
            _app.Settings.Save();
            var answer = System.Windows.MessageBox.Show(
                UpdateChannelPresenter.OfferInstalledChannel(installed, selected, offered),
                App.AppName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes || tray.SelectedUpdateChannel != selected)
            {
                _app.Log.Info($"Update channel stays {ReleaseChannels.DisplayName(tray.SelectedUpdateChannel)} (offered {ReleaseChannels.DisplayName(offered)} for {installed.Describe()}).");
                return;
            }

            tray.SelectedUpdateChannel = offered;
            _app.Settings.Save();
            OnUpdateChannelChanged(selected, offered);
        });
    }

    /// <summary>Current PCVR session / game profile state for <see cref="UpdateInstallGuard"/>.</summary>
    private UpdateInstallContext GatherInstallContext()
    {
        var context = new UpdateInstallContext
        {
            GameProfileActive = _app.IsGameProfileActive || _app.GameSessions.Active,
            GameProfileName = _app.ActiveProfileName
        };
        try
        {
            var caps = _app.LinkConnection.GetCapabilities();
            return context with
            {
                PcvrSessionActive = caps.SessionActive,
                SessionDescription = GlobalPresetApplier.DescribeSession(caps.Kind)
            };
        }
        catch (Exception ex)
        {
            // Fail closed: when the session state cannot be read, treat it as active.
            _app.Log.Warn("Update install guard could not read the PCVR session state: " + ex.Message);
            return context with { PcvrSessionActive = true, SessionDescription = "session state unknown" };
        }
    }

    internal bool TryPrepareInstallerShutdown(out string reason) =>
        TryPrepareInstallerShutdown(GatherInstallContext(), MetaQuestTrayTool.Bridge.Security.InstallerActivity.RecoveryInProgress,
            _app.Oculus.IsMutationInProgress, _app.GameSessions.FinishRestorationForInstaller, out reason);

    internal static bool TryPrepareInstallerShutdown(UpdateInstallContext context, bool recoveryBusy, bool serviceBusy,
        Func<bool> finishRestoration, out string reason)
    {
        if (!UpdateInstallGuard.CanInstallNow(context, out reason))
            return false;
        if (recoveryBusy || serviceBusy)
        {
            reason = "A Recovery Center or Meta service operation is still running.";
            return false;
        }
        if (!finishRestoration())
        {
            reason = "A Windows power-plan restoration still needs to finish safely.";
            return false;
        }
        return true;
    }

    /// <summary>
    /// Starts the Setup.exe, then fully exits this process so the installer can overwrite Program Files.
    /// Refuses when the file was not verified by this session, when the release is no longer eligible for the
    /// selected channel or not newer than the installed build, during a PCVR session or game profile, or when the
    /// pre-update settings backup cannot be written.
    /// </summary>
    /// <param name="installerPath">A path returned by <see cref="DownloadInstallerAsync"/> in this process.</param>
    /// <param name="sessionState">Session state read off the UI thread just before; read here when not given.</param>
    public void LaunchInstallerAndExit(string installerPath, UpdateInstallContext? sessionState = null)
    {
        installerPath = IOPath.GetFullPath(installerPath);
        if (!_verifiedDownloads.TryGet(installerPath, out var receipt))
            throw new InvalidOperationException("Installer was not verified by this update session. Download it again.");

        if (!UpdateSelector.MayInstall(Installed, SelectedChannel, receipt.Release.Version, out var notEligible))
        {
            _verifiedDownloads.Discard(installerPath);
            SetInstallStatus("Install refused: " + notEligible);
            throw new InvalidOperationException(notEligible);
        }

        if (!TryPrepareInstallerShutdown(sessionState ?? GatherInstallContext(),
                MetaQuestTrayTool.Bridge.Security.InstallerActivity.RecoveryInProgress, _app.Oculus.IsMutationInProgress,
                _app.GameSessions.FinishRestorationForInstaller, out var blocked))
        {
            SetInstallStatus("Install deferred: " + blocked);
            throw new InvalidOperationException(blocked);
        }

        string backup;
        try
        {
            backup = _app.Settings.ExportPreUpdateBackup(receipt.Release.Version.ToString());
        }
        catch (Exception ex)
        {
            SetInstallStatus("Install refused: the settings backup could not be written: " + ex.Message);
            throw new InvalidOperationException("Your settings could not be backed up before the update (" + ex.Message + "), so Setup was not started.", ex);
        }

        _app.Log.Info($"Settings and profiles backed up before the update: {backup}");
        using var verifiedFile = InstallerIntegrity.VerifyAndLock(installerPath, receipt.Sha256, receipt.Size);

        // Installer-only. Session end must not call this. It stops our watcher, then
        // KillServerForUpdate terminates this app's packaged adb.exe so Setup can replace
        // platform-tools. It does not run `adb kill-server` against a shared server.
        try
        {
            _app.HeadsetWatch?.Stop();
        }
        catch
        {
            // update path
        }

        // ADB's background server holds platform-tools\adb.exe open even with no headset —
        // Inno then prompts to skip/retry that file on upgrade.
        try
        {
            var adb = _app.Adb.KillServerForUpdate();
            var wait = _app.Adb.WaitUntilProcessesExit(TimeSpan.FromSeconds(8));
            _app.Log.Info("Pre-update ADB unlock: " + adb + " " + wait);
        }
        catch (Exception ex)
        {
            _app.Log.Warn($"Pre-update ADB unlock failed: {ex.Message}");
        }

        try
        {
            SessionHelperClient.RequestQuit();
        }
        catch
        {
            // helper is best-effort so Setup can overwrite the exe
        }

        SetInstallStatus($"Started Setup for {receipt.Release.Version.ToDisplayString()}.");
        _app.Log.Info($"Launching updater: {installerPath}");
        _app.Log.Info("Shutting down for in-place update — the installer will restart the tray when it finishes.");
        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true,
            WorkingDirectory = IOPath.GetDirectoryName(installerPath) ?? Environment.CurrentDirectory
        });

        // Exit after the installer has started so Program Files can be overwritten.
        try
        {
            _app.RequestUserExit(UserExitSource.Updater);
        }
        catch
        {
            Environment.Exit(0);
        }
    }

    public async Task CheckInteractivelyAsync(Window? owner, bool quietIfUpToDate)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            if (!quietIfUpToDate)
            {
                await _app.Dispatcher.InvokeAsync(() =>
                {
                    ShowMessage(
                        owner,
                        "An update check or download is already in progress.",
                        App.AppName,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                });
            }

            return;
        }

        try
        {
            _app.Log.Info($"Checking GitHub for updates (channel {ReleaseChannels.DisplayName(SelectedChannel)})…");
            var result = await CheckLatestAsync().ConfigureAwait(false);
            if (result.Succeeded)
            {
                MarkLastCheck();
            }

            LogCheck(result, detailed: !quietIfUpToDate);
            await HandleCheckResultAsync(owner, result, quietIfUpToDate).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    public void MarkLastCheck()
    {
        _app.Settings.Current.Tray.LastUpdateCheckUtc = DateTimeOffset.UtcNow;
        _app.Settings.Save();
    }

    public string DescribeSchedule()
    {
        var tray = _app.Settings.Current.Tray;
        var interval = UpdateCheckIntervalHelper.Describe(tray.AutoUpdateCheckInterval);
        var channel = $"Update channel: {ReleaseChannels.DisplayName(tray.SelectedUpdateChannel)}.";
        if (tray.LastUpdateCheckUtc is null)
        {
            return $"{channel} Auto-check: {interval}. Not checked yet.";
        }

        var local = tray.LastUpdateCheckUtc.Value.ToLocalTime();
        return $"{channel} Auto-check: {interval}. Last check: {local:g}.";
    }

    /// <summary>Update section of the support bundle.</summary>
    public string DescribeForSupport()
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine("Updates");
        text.AppendLine($"  Installed build: {Installed.Describe()}");
        text.AppendLine($"  Installed build channel: {Installed.ChannelName}");
        text.AppendLine($"  Selected update channel: {ReleaseChannels.DisplayName(SelectedChannel)}");
        text.AppendLine($"  {DescribeSchedule()}");
        if (LastCheck is { } check)
        {
            foreach (var line in check.Describe().Split(Environment.NewLine))
            {
                text.AppendLine("  " + line);
            }
        }
        else
        {
            text.AppendLine("  No update check in this session.");
        }

        text.AppendLine($"  Last download / install: {LastInstallStatus ?? "none in this session"}");
        return text.ToString().TrimEnd();
    }

    private void SetInstallStatus(string status)
    {
        LastInstallStatus = status;
        _app.Log.Info("Update: " + status);
    }

    private void LogCheck(UpdateCheckResult result, bool detailed)
    {
        var check = LastCheck;
        if (check is null)
        {
            return;
        }

        var line = check.DescribeOneLine();
        if (result.Succeeded)
        {
            _app.Log.Info(line);
        }
        else
        {
            _app.Log.Warn(line);
        }

        if (detailed && check.RejectedSample.Count > 0)
        {
            _app.Log.Info("Releases skipped: " + string.Join("; ", check.RejectedSample.Select(item => $"{item.Tag ?? "(no tag)"} ({item.Reason})")));
        }
    }

    private async Task HandleCheckResultAsync(Window? owner, UpdateCheckResult result, bool quietIfUpToDate)
    {
        var channel = ReleaseChannels.DisplayName(result.SelectedChannel);
        if (!result.Succeeded)
        {
            if (!quietIfUpToDate)
            {
                await _app.Dispatcher.InvokeAsync(() => ShowMessage(
                    owner,
                    $"Could not check for updates.\n\n{result.Error}\n\nThis does not mean you are up to date.",
                    App.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning));
            }

            return;
        }

        var decision = result.Decision!;
        var installed = result.Installed ?? Installed;
        if (!result.UpdateAvailable)
        {
            if (quietIfUpToDate)
            {
                return;
            }

            await _app.Dispatcher.InvokeAsync(() =>
            {
                switch (decision.Kind)
                {
                    case UpdateDecisionKind.InstalledNewerThanChannel:
                        var explain = UpdateSelector.DescribeNoDowngrade(installed, result.SelectedChannel, decision.NewestEligible?.Version);
                        if (result.SelectedChannel == ReleaseChannel.Stable)
                        {
                            var open = ShowMessage(owner, explain + "\n\nOpen the official Stable release page?", App.AppName, MessageBoxButton.YesNo, MessageBoxImage.Information);
                            if (open == MessageBoxResult.Yes)
                            {
                                try
                                {
                                    UrlLaunchService.Open(StableReleasePage.AbsoluteUri);
                                }
                                catch (Exception ex)
                                {
                                    _app.Log.Warn("Could not open the Stable release page: " + ex.Message);
                                }
                            }
                        }
                        else
                        {
                            ShowMessage(owner, explain, App.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                        }

                        break;
                    case UpdateDecisionKind.NoEligibleRelease:
                        ShowMessage(owner, $"No {channel} release has been published yet. You are on {installed.Describe()}.", App.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                        break;
                    case UpdateDecisionKind.InstalledVersionUnrecognized:
                        ShowMessage(owner, $"This build's version ({installed.Label}) is not a release version, so it cannot be compared with published releases. Install a release from {AllReleasesPage} to receive updates.", App.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                        break;
                    default:
                        var newest = decision.NewestEligible?.Version.ToDisplayString() ?? "none";
                        ShowMessage(owner, $"You are on the latest version for the {channel} channel.\n\nInstalled: {installed.Describe()}\nNewest {channel}-eligible release: {newest}", App.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                        break;
                }
            });
            return;
        }

        var release = result.Release!;
        var offered = release.Version.ToDisplayString();
        if (!UpdateSelector.MayInstall(Installed, SelectedChannel, release.Version, out var stale))
        {
            // The channel changed while the check ran.
            _app.Log.Info($"Update {offered} not offered: {stale}");
            if (!quietIfUpToDate)
            {
                await _app.Dispatcher.InvokeAsync(() => ShowMessage(owner, stale + "\n\nCheck for updates again to see what your current channel offers.", App.AppName, MessageBoxButton.OK, MessageBoxImage.Information));
            }

            return;
        }

        if (!UpdateInstallGuard.CanInstallNow(GatherInstallContext(), out var blocked))
        {
            _app.Log.Info($"Update {offered} available; not offered now: {blocked}");
            if (!quietIfUpToDate)
            {
                await _app.Dispatcher.InvokeAsync(() => ShowMessage(owner, $"{offered} is available.\n\n{blocked}", App.AppName, MessageBoxButton.OK, MessageBoxImage.Information));
            }
            else if (_deferredNoticeShown.TryAdd(release.Tag, 0) && _app.Settings.Current.ShowNotifications)
            {
                await _app.Dispatcher.InvokeAsync(() => _app.TrayNotify("Update available", $"{offered} can be installed after your PCVR session or game ends."));
            }

            return;
        }

        if (quietIfUpToDate && _declinedThisRun.ContainsKey(release.Tag))
        {
            _app.Log.Info($"Update {offered} is still available (declined earlier while the tray has been running; Check now offers it again).");
            return;
        }

        var answer = MessageBoxResult.No;
        await _app.Dispatcher.InvokeAsync(() =>
        {
            _app.Log.Info($"Update available: {installed.Describe()} → {offered}.");
            if (_app.Settings.Current.ShowNotifications)
            {
                _app.TrayNotify("Update available", $"{offered} is ready to install.");
            }

            answer = ShowMessage(owner, BuildPrompt(installed, result, release), App.AppName, MessageBoxButton.YesNo, MessageBoxImage.Question);
        });

        if (answer != MessageBoxResult.Yes)
        {
            _declinedThisRun.TryAdd(release.Tag, 0);
            _app.Log.Info("Update declined by user.");
            return;
        }

        try
        {
            _app.Log.Info($"Downloading {result.InstallerFileName}…");
            await _app.Dispatcher.InvokeAsync(() =>
            {
                if (_app.Settings.Current.ShowNotifications)
                {
                    _app.TrayNotify("Updating", "Downloading installer…");
                }
            });

            var path = await DownloadInstallerAsync(result).ConfigureAwait(false);
            _app.Log.Info($"Download complete: {path}");
            // The session probe can take a moment, so read it here (off the UI thread) right before launching.
            var sessionState = GatherInstallContext();
            await _app.Dispatcher.InvokeAsync(() => LaunchInstallerAndExit(path, sessionState));
        }
        catch (Exception ex)
        {
            _app.Log.Error("Update download/install failed.", ex);
            await _app.Dispatcher.InvokeAsync(() =>
            {
                ShowMessage(
                    owner,
                    $"The update was not installed.\n\n{ex.Message}",
                    App.AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            });
        }
    }

    internal static string BuildPrompt(InstalledBuild installed, UpdateCheckResult result, ReleaseCandidate release)
    {
        var prompt = new System.Text.StringBuilder();
        prompt.Append("A newer version is available.\n\n");
        prompt.Append($"Installed: {installed.Describe()}\n");
        prompt.Append($"Available: {release.Version.ToDisplayString()}\n");
        prompt.Append($"Your update channel: {ReleaseChannels.DisplayName(result.SelectedChannel)}\n\n");
        if (release.Version.IsPrerelease)
        {
            prompt.Append($"This is a {ReleaseChannels.DisplayName(release.Channel)} build, not a Stable release. "
                          + ReleaseChannels.Description(release.Channel) + "\n\n");
        }

        var notes = FormatReleaseNotesForPrompt(result.ReleaseNotes);
        if (!string.IsNullOrWhiteSpace(notes))
        {
            prompt.Append("What's new:\n" + notes + "\n\n");
        }
        else if (!string.IsNullOrWhiteSpace(result.ReleaseHtmlUrl))
        {
            prompt.Append($"Release notes: {result.ReleaseHtmlUrl}\n\n");
        }

        prompt.Append("Download the Setup installer and install over this copy?\n"
                      + "Your settings and profiles are backed up first. Meta Quest Tray Tool will close so files can be replaced.\n"
                      + "The download is checked against the release's SHA-256 checksum; the installer is not code-signed.\n\n"
                      + "Choose No to stay on your current version.");
        return prompt.ToString();
    }

    private static MessageBoxResult ShowMessage(
        Window? owner,
        string message,
        string caption,
        MessageBoxButton buttons,
        MessageBoxImage icon)
    {
        // Tray-only / scheduled checks have no shell window — owner overload throws on null.
        return owner is null
            ? System.Windows.MessageBox.Show(message, caption, buttons, icon)
            : System.Windows.MessageBox.Show(owner, message, caption, buttons, icon);
    }

    /// <summary>
    /// Strip markdown noise and keep the prompt readable in a WinForms/WPF MessageBox.
    /// </summary>
    private static string FormatReleaseNotesForPrompt(string? markdown, int maxChars = 1200)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        var lines = markdown
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Select(line => line.TrimEnd())
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Where(line => !line.StartsWith("---", StringComparison.Ordinal))
            .Where(line => !line.StartsWith("**Windows Setup", StringComparison.OrdinalIgnoreCase))
            .Where(line => !line.StartsWith("### Requirements", StringComparison.OrdinalIgnoreCase))
            .Where(line => !line.StartsWith("- Self-contained", StringComparison.OrdinalIgnoreCase))
            .Where(line => !line.StartsWith("- Settings persist", StringComparison.OrdinalIgnoreCase))
            .Where(line => !line.StartsWith("- Full history", StringComparison.OrdinalIgnoreCase))
            .Where(line => !line.StartsWith("- Windows 10", StringComparison.OrdinalIgnoreCase))
            .Where(line => !line.StartsWith("- Meta Quest PC", StringComparison.OrdinalIgnoreCase))
            .Select(line =>
            {
                var cleaned = line
                    .Replace("**", "", StringComparison.Ordinal)
                    .Replace("`", "", StringComparison.Ordinal);
                if (cleaned.StartsWith("## ", StringComparison.Ordinal))
                {
                    cleaned = cleaned[3..].Trim();
                }
                else if (cleaned.StartsWith("### ", StringComparison.Ordinal))
                {
                    cleaned = cleaned[4..].Trim() + ":";
                }

                return cleaned;
            })
            .ToList();

        if (lines.Count == 0)
        {
            return string.Empty;
        }

        var text = string.Join(Environment.NewLine, lines);
        if (text.Length <= maxChars)
        {
            return text;
        }

        return text[..(maxChars - 1)].TrimEnd() + "…";
    }

    // ---- Legacy release rules -------------------------------------------------------------------------------
    // The helpers below model the rules shipped in v1.2.0-beta.1 … v1.2.2 (GitHub Latest only, any suffix).
    // NumericReleasePolicyTests and UpdateInstallerTrustTests use them to prove those installed updaters still
    // reach new Stable releases. The channel-aware path uses ReleaseVersion / GitHubReleaseClient instead and
    // calls IsTrustedInstallerAsset only as an extra check before a download.

    /// <summary>
    /// The download must be this repository's release asset for the checked tag, with the installer
    /// name the release workflow publishes for that tag. A beta tag keeps its suffix in the file name
    /// (MetaQuestTrayTool-Setup-1.2.0-beta.1.exe), so the name is derived from the tag rather than
    /// from the numeric version.
    /// </summary>
    internal static bool IsTrustedInstallerAsset(UpdateCheckResult update)
    {
        ArgumentNullException.ThrowIfNull(update);
        var url = update.InstallerDownloadUrl;
        var fileName = update.InstallerFileName;
        var tag = update.TagName;
        if (url is null
            || string.IsNullOrWhiteSpace(fileName)
            || update.LatestVersion is null
            || !IsReleaseTag(tag))
        {
            return false;
        }

        var tagVersion = ParseVersion(tag);
        if (tagVersion is null || tagVersion != update.LatestVersion)
        {
            return false;
        }

        return string.Equals(fileName, InstallerFileNameForTag(tag!), StringComparison.OrdinalIgnoreCase)
            && string.Equals(fileName, IOPath.GetFileName(fileName), StringComparison.Ordinal)
            && url.IsAbsoluteUri
            && url.Scheme == Uri.UriSchemeHttps
            && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            && url.IsDefaultPort
            && string.IsNullOrEmpty(url.Query)
            && string.Equals(
                url.AbsolutePath,
                $"/{Owner}/{Repo}/releases/download/{tag}/{fileName}",
                StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsReleaseTag(string? tag) =>
        tag is not null
        && System.Text.RegularExpressions.Regex.IsMatch(tag, @"^v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$");

    public static bool IsStableReleaseTag(string? tag) =>
        tag is not null && System.Text.RegularExpressions.Regex.IsMatch(tag, @"^v\d+\.\d+\.\d+$");

    public static bool IsPrereleaseTag(string? tag) =>
        tag is not null && System.Text.RegularExpressions.Regex.IsMatch(tag, @"^v?\d+\.\d+\.\d+-[0-9A-Za-z.-]+$");

    public static string InstallerFileNameForTag(string tag)
    {
        var label = tag.Trim();
        if (label.StartsWith('v') || label.StartsWith('V'))
        {
            label = label[1..];
        }

        return $"MetaQuestTrayTool-Setup-{label}.exe";
    }

    /// <summary>
    /// A higher numeric version is newer, including a beta such as 1.2.0-beta.1 over 1.1.37.
    /// The same number does not offer a beta over a stable build, and it does not offer an older beta.
    /// </summary>
    public static bool IsNewerRelease(string? current, string? latest)
    {
        if (!TryParseRelease(current, out var installed) || !TryParseRelease(latest, out var published))
        {
            return false;
        }

        var numeric = published.Number.CompareTo(installed.Number);
        if (numeric != 0)
        {
            return numeric > 0;
        }

        if (installed.Prerelease is null)
        {
            return false;
        }

        if (published.Prerelease is null)
        {
            return true;
        }

        return ComparePrerelease(published.Prerelease, installed.Prerelease) > 0;
    }

    private readonly record struct ReleaseIdentity(Version Number, string? Prerelease);

    private static bool TryParseRelease(string? text, out ReleaseIdentity identity)
    {
        identity = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var match = System.Text.RegularExpressions.Regex.Match(
            trimmed,
            @"^(\d+\.\d+\.\d+)(?:-([0-9A-Za-z.-]+))?$");
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var number))
        {
            return false;
        }

        identity = new ReleaseIdentity(number, match.Groups[2].Success ? match.Groups[2].Value : null);
        return true;
    }

    private static int ComparePrerelease(string left, string right)
    {
        var a = left.Split('.');
        var b = right.Split('.');
        var count = Math.Min(a.Length, b.Length);
        for (var i = 0; i < count; i++)
        {
            var aNumeric = int.TryParse(a[i], out var aNumber);
            var bNumeric = int.TryParse(b[i], out var bNumber);
            int compared;
            if (aNumeric && bNumeric)
            {
                compared = aNumber.CompareTo(bNumber);
            }
            else if (aNumeric)
            {
                compared = -1;
            }
            else if (bNumeric)
            {
                compared = 1;
            }
            else
            {
                compared = string.Compare(a[i], b[i], StringComparison.Ordinal);
            }

            if (compared != 0)
            {
                return compared;
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        if (!System.Text.RegularExpressions.Regex.IsMatch(
                trimmed,
                @"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$"))
        {
            return null;
        }

        // Strip pre-release suffix: 1.0.1-beta
        var dash = trimmed.IndexOf('-');
        if (dash >= 0)
        {
            trimmed = trimmed[..dash];
        }

        return Version.TryParse(trimmed, out var version) ? version : null;
    }

    private static bool TryGetSha256(string? digest, out string sha256)
    {
        sha256 = string.Empty;
        if (string.IsNullOrWhiteSpace(digest))
        {
            return false;
        }

        var value = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? digest["sha256:".Length..]
            : digest;
        if (value.Length != 64 || !value.All(Uri.IsHexDigit))
        {
            return false;
        }

        sha256 = value.ToLowerInvariant();
        return true;
    }

    private static string Truncate(string text)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= 160 ? text : text[..160] + "…";
    }
}
