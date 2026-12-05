using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Setup must close every running adb.exe before replacing or removing platform-tools\adb.exe. The tray leaves its
/// ADB server running after sessions and at exit, so a manual install over an existing one failed with
/// "DeleteFile failed; code 5" on platform-tools\adb.exe. The original fix (3aad55c) was removed in v1.1.20 (ca6b72a);
/// these checks keep it from being dropped again.
/// </summary>
public class InstallerScriptTests
{
    private static readonly string Script = File.ReadAllText(Path.Combine(RepositoryRoot(), "installer", "MetaQuestTrayTool.iss"));

    [Fact]
    public void CloseAllAdbForceClosesEveryAdbProcess()
    {
        var body = ProcedureBody("procedure CloseAllAdb()");
        Assert.Contains(@"Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM adb.exe /F'", body);
        Assert.Contains("Sleep(", body);
    }

    [Fact]
    public void InstallClosesTheTrayThenAdbBeforeReplacingFiles()
    {
        var body = ProcedureBody("function PrepareToInstall(");
        var tray = body.IndexOf("/IM MetaQuestTrayTool.exe /F", StringComparison.Ordinal);
        var adb = body.IndexOf("CloseAllAdb();", StringComparison.Ordinal);
        Assert.True(tray >= 0, "PrepareToInstall must close the tray.");
        Assert.True(adb > tray, "PrepareToInstall must close adb.exe after the tray (the tray could start ADB again).");
    }

    [Fact]
    public void UninstallClosesAdbSoPlatformToolsCanBeRemoved()
    {
        var body = ProcedureBody("procedure CurUninstallStepChanged(");
        Assert.Contains("CloseAllAdb();", body);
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
    public void SetupRunsProgramsOnlyByTheirSystem32Path()
    {
        // SEC-013: Setup runs elevated; a bare program name is searched in the current directory (often Downloads)
        // before System32, so a planted taskkill.exe would run as Administrator.
        var calls = Regex.Matches(Script, @"\bExec\(\s*([^,]+),");
        Assert.Equal(4, calls.Count);
        foreach (Match call in calls)
        {
            Assert.Matches(@"^ExpandConstant\('\{sys\}\\[A-Za-z]+\.exe'\)$", call.Groups[1].Value.Trim());
        }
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
