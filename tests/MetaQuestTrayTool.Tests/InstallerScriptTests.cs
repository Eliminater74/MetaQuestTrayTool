using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Setup must handle in-use files and preserve user data during upgrade and uninstall.
/// </summary>
public class InstallerScriptTests
{
    private static readonly string Script = ReadInstaller("MetaQuestTrayTool.iss").Replace(
        "#include \"UpgradeShutdown.iss\"", ReadInstaller("UpgradeShutdown.iss"), StringComparison.Ordinal);

    private static string ReadInstaller(string file) => File.ReadAllText(Path.Combine(RepositoryRoot(), "installer", file));

    [Fact]
    public void SetupRequestsGracefulShutdownBeforeCheckingLockedFiles()
    {
        Assert.DoesNotContain("AppMutex=", Script);
        var body = ProcedureBody("function PrepareToInstall(");
        Assert.Contains("PrepareApplicationFiles", body);
        Assert.Contains("CloseApplications=no", Script);
        Assert.Contains("RmShutdown(Session, 0, 0)", Script);
        Assert.DoesNotContain("taskkill", Script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SetupNeverForcesShutdownOrNamesLinkSteamVrOrGameProcesses()
    {
        // RmForceShutdown (flag 1) would end the tray without its graceful exit. Setup must also never stop Meta Horizon
        // Link, SteamVR, Steam or a running game: it terminates nothing and names none of their executables (messages
        // may still mention OVRService to explain what an installation can do).
        var calls = Regex.Matches(Script, @"RmShutdown\(([^)]*)\)").Select(match => match.Groups[1].Value)
            .Where(arguments => !arguments.StartsWith("Session, Flags", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(calls);
        Assert.All(calls, arguments => Assert.Equal("Session, 0, 0", arguments));
        Assert.DoesNotContain("TerminateProcess", Script, StringComparison.OrdinalIgnoreCase);
        foreach (var process in new[] { "OVRServer", "OVRServiceLauncher", "OculusClient", "OculusDash", "Horizon Link.exe",
                     "vrserver", "vrmonitor", "vrcompositor", "vrdashboard", "steam.exe", "steamwebhelper" })
            Assert.DoesNotContain(process, Script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UpgradeKeepsItsIdentityAndReplacesTheLegacyRecursiveUninstallLog()
    {
        Assert.Contains("{{A7C3E91F-4B2D-4F8A-9E15-6D0C2B8A1F44}", Script);
        Assert.Contains("UsePreviousAppDir=yes", Script);
        Assert.Contains("UninstallLogMode=overwrite", Script);
        Assert.DoesNotContain("Type: filesandordirs", Script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"(?im)^\s*(Source|Name|DestDir):[^\r\n]*\{(?:user)?appdata\}", Script);
    }

    [Fact]
    public void UninstallCanDeferRemovalOfLockedPackageFiles()
    {
        Assert.Contains("uninsrestartdelete", Script);
    }

    [Fact]
    public void OnlyTheInstalledTrayReceivesShutdownAndItsOwnedFilesAreChecked()
    {
        var body = ProcedureBody("function PrepareApplicationFiles(");
        Assert.Contains("TryCloseInstalledTray(TrayPath)", body);
        Assert.Contains(@"{app}\overlay\MetaQuestTrayTool.Overlay.exe", body);
        Assert.Contains(@"{app}\recovery\MetaQuestTrayTool.Recovery.exe", body);
        Assert.Contains(@"{app}\platform-tools\adb.exe", body);
        Assert.Contains("WaitForApplicationFiles", body);
        var shutdown = ProcedureBody("function TryCloseInstalledTray(");
        Assert.Contains("CompareText(Image, TrayPath)", shutdown);
        Assert.Contains("ReadProcessTimes", shutdown);
        Assert.Contains("RmRegisterProcess", shutdown);
        Assert.Contains("WaitForUpgradeProcess(Process, WaitMs)", shutdown);
        Assert.Contains("(ExitCode = 0)", shutdown);
    }

    [Fact]
    public void SetupDoesNotWaitOnAdbKillServer()
    {
        // Inno Setup's Exec cannot time out; a wedged ADB server would leave Setup waiting forever.
        Assert.DoesNotContain("kill-server", Script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SetupLaunchesTheOptionalTrayAsTheOriginalUser()
    {
        Assert.Contains(@"Filename: ""{app}\{#MyAppExeName}""; Description: ""Launch ", Script);
        Assert.Contains("postinstall skipifsilent runasoriginaluser", Script);
        Assert.DoesNotContain("runasoriginaluser unchecked", Script);
        Assert.Contains("ReleaseUpgradeGate", ProcedureBody("procedure CurStepChanged("));
        Assert.DoesNotMatch(@"\bExec\(", Script);
    }

    [Fact]
    public void SetupFencesCompanionStartsAndBlocksUnsafeOrStaleLegacyUpgrades()
    {
        Assert.Contains(@"Global\MetaQuestTrayTool.Setup.Upgrade", Script);
        Assert.Contains("CheckForMutexes(RecoveryWorkName)", Script);
        Assert.Contains("CompareText(Trim(String(Marker)), GetSHA256OfFile(TrayPath))", Script);
        var legacy = ProcedureBody("function CanRequestLegacyExit(");
        Assert.Contains("pcvr-game-power-recovery.json", legacy);
        Assert.Contains("stopservicewhentoolexits", legacy);
        Assert.Contains("InstalledFileFree(RecoveryPath)", legacy);
    }

    [Fact]
    public void SetupNeverLoosensThePermissionsOfTheInstallFolder()
    {
        // SEC-013 / SEC-015: the all-users folder under Program Files must stay administrator-only. The elevated
        // tray and its logon task run code from it, and the tray refuses to run elevated from a folder standard
        // users can change.
        Assert.DoesNotMatch(@"(?im)^\s*Permissions\s*:", Script);
        Assert.DoesNotMatch(@"(?im);\s*Permissions\s*:", Script);
        Assert.Matches(@"(?m)^PrivilegesRequired=admin\s*$", Script);
        Assert.Matches(@"(?m)^DefaultDirName=\{autopf\}\\", Script);
    }

    [Fact]
    public void APerUserInstallationIsToldThatAdministratorFeaturesNeedTheAllUsersInstallation()
    {
        var body = ProcedureBody("procedure InitializeWizard()");
        Assert.Contains("if not IsAdminInstallMode then", body);
        Assert.Contains("CreateOutputMsgPage(", body);
        Assert.Contains("install for all users", body);
        Assert.Contains("settings and profiles", body);
    }

    private static string ProcedureBody(string signature)
    {
        var start = Script.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{signature}' not found in the installer script.");
        var end = Regex.Match(Script[start..], @"^end;\s*$", RegexOptions.Multiline);
        Assert.True(end.Success, $"End of '{signature}' not found.");
        return Script.Substring(start, end.Index + end.Length);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
