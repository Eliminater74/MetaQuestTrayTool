using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Setup must handle in-use files and preserve user data during upgrade and uninstall.
/// </summary>
public class InstallerScriptTests
{
    private static readonly string Script = File.ReadAllText(Path.Combine(RepositoryRoot(), "installer", "MetaQuestTrayTool.iss"));

    [Fact]
    public void SetupWaitsForTheTrayAndLetsRestartManagerHandleInUseFiles()
    {
        Assert.Contains(@"AppMutex=Global\MetaQuestTrayTool.SingleInstance", Script);
        Assert.Contains("CloseApplications=yes", Script);
        Assert.DoesNotContain("taskkill", Script, StringComparison.OrdinalIgnoreCase);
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
    public void RestartManagerFilterCoversTheTrayItsCompanionsAndAdb()
    {
        var filter = Regex.Match(Script, @"^CloseApplicationsFilter=(.+)$", RegexOptions.Multiline).Groups[1].Value.Trim();
        var names = filter.Split(',', StringSplitOptions.TrimEntries);
        Assert.Contains("MetaQuestTrayTool.exe", names);
        Assert.Contains("MetaQuestTrayTool.Overlay.exe", names);
        Assert.Contains("MetaQuestTrayTool.Recovery.exe", names);
        Assert.Contains("adb.exe", names);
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
        Assert.Contains("postinstall skipifsilent runasoriginaluser unchecked", Script);
        Assert.DoesNotMatch(@"\bExec\(", Script);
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
