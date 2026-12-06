using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using Xunit.Abstractions;

namespace MetaQuestTrayTool.Tests;

/// <summary>A folder tree with explicit owners, ACLs and attributes. Nothing here reads the real disk.</summary>
internal sealed class FakeInstallEnvironment : IInstallLocationEnvironment
{
    public static readonly SecurityIdentifier Users = FakeRuntimeEnvironment.Users;
    public static readonly SecurityIdentifier Admins = FakeRuntimeEnvironment.Admins;
    public static readonly SecurityIdentifier LocalSystem = FakeRuntimeEnvironment.LocalSystem;
    public static readonly SecurityIdentifier Person = FakeRuntimeEnvironment.Person;
    public static readonly SecurityIdentifier AuthenticatedUsers = new(WellKnownSidType.AuthenticatedUserSid, null);

    /// <summary>What Setup's all-users installation gets: owned by Administrators, users read and run only.</summary>
    public static RuntimeObjectSecurity Protected() => new(Admins,
    [
        new RuntimeAce(Admins, true, 0x1F01FF, false),
        new RuntimeAce(LocalSystem, true, 0x1F01FF, false),
        new RuntimeAce(Users, true, 0x1200A9, false)
    ]);

    /// <summary>What "Install for me only" gets under %LOCALAPPDATA%\Programs: owned by the person, full control.</summary>
    public static RuntimeObjectSecurity PersonOwned() => new(Person,
    [
        new RuntimeAce(Person, true, 0x1F01FF, false),
        new RuntimeAce(Admins, true, 0x1F01FF, false),
        new RuntimeAce(LocalSystem, true, 0x1F01FF, false)
    ]);

    private sealed class Entry
    {
        public bool Directory;
        public FileAttributes Attributes;
        public RuntimeObjectSecurity? Security;
        public string? FinalPath;
        public bool Unlistable;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> RemovableRoots { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int SecurityReads { get; private set; }

    public FakeInstallEnvironment Folder(string path, RuntimeObjectSecurity? security = null, FileAttributes extra = 0, string? finalPath = null, bool unlistable = false)
    {
        _entries[Key(path)] = new Entry
        {
            Directory = true,
            Attributes = FileAttributes.Directory | extra,
            Security = security ?? Protected(),
            FinalPath = finalPath,
            Unlistable = unlistable
        };
        return this;
    }

    public FakeInstallEnvironment Unreadable(string path)
    {
        _entries[Key(path)].Security = null;
        return this;
    }

    public FakeInstallEnvironment File(string path, RuntimeObjectSecurity? security = null, FileAttributes extra = 0)
    {
        _entries[Key(path)] = new Entry { Attributes = FileAttributes.Normal | extra, Security = security ?? Protected() };
        return this;
    }

    /// <summary>C:\, C:\Program Files and an all-users installation with a few files, all protected.</summary>
    public static FakeInstallEnvironment AllUsersInstall(string app = @"C:\Program Files\Meta Quest Tray Tool")
    {
        var env = new FakeInstallEnvironment();
        foreach (var folder in FileSystemProtection.Components(app))
        {
            env.Folder(folder);
        }

        return env
            .File(Path.Combine(app, "MetaQuestTrayTool.exe"))
            .File(Path.Combine(app, "MetaQuestTrayTool.dll"))
            .File(Path.Combine(app, "coreclr.dll"))
            .Folder(Path.Combine(app, "overlay"))
            .File(Path.Combine(app, "overlay", "MetaQuestTrayTool.Overlay.exe"))
            .Folder(Path.Combine(app, "platform-tools"))
            .File(Path.Combine(app, "platform-tools", "adb.exe"));
    }

    private static string Key(string path) => path.Length > 3 ? path.TrimEnd('\\') : path;

    public bool FileExists(string path) => _entries.TryGetValue(Key(path), out var e) && !e.Directory;

    public bool DirectoryExists(string path) => _entries.TryGetValue(Key(path), out var e) && e.Directory;

    public FileAttributes? GetAttributes(string path) => _entries.TryGetValue(Key(path), out var e) ? e.Attributes : null;

    public string? GetFinalPath(string path) => _entries.TryGetValue(Key(path), out var e) ? e.FinalPath ?? @"\\?\" + Key(path) : null;

    public RuntimeObjectSecurity? GetFileSecurity(string path, bool directory)
    {
        SecurityReads++;
        return _entries.TryGetValue(Key(path), out var e) ? e.Security : null;
    }

    public bool IsFixedDrive(string root) => !RemovableRoots.Contains(root);

    public IReadOnlyList<string>? ListDirectory(string directory)
    {
        var key = Key(directory);
        if (!_entries.TryGetValue(key, out var folder) || folder.Unlistable)
        {
            return null;
        }

        var prefix = key.EndsWith('\\') ? key : key + "\\";
        return _entries.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && k.Length > prefix.Length && !k[prefix.Length..].Contains('\\'))
            .ToList();
    }
}

/// <summary>
/// SEC-013: the tray must never run as Administrator — or register the elevated logon task — from a folder a standard
/// user can change, and the elevated tray must not resolve programs or DLLs through user folders.
/// </summary>
public sealed class InstallationTrustTests
{
    private const string App = @"C:\Program Files\Meta Quest Tray Tool";
    private const string PerUser = @"C:\Users\someone\AppData\Local\Programs\Meta Quest Tray Tool";
    private readonly ITestOutputHelper _output;

    public InstallationTrustTests(ITestOutputHelper output) => _output = output;

    // ---- the policy --------------------------------------------------------------------------------------------

    [Fact]
    public void TheAllUsersInstallationIsProtected()
    {
        var inspection = InstallLocationTrustPolicy.Inspect(App, FakeInstallEnvironment.AllUsersInstall());
        Assert.Equal(InstallLocationVerdict.Protected, inspection.Verdict);
        Assert.True(inspection.IsProtected);
        Assert.Empty(inspection.Findings);
        Assert.Equal(8, inspection.EntriesChecked);
    }

    [Fact]
    public void APerUserInstallationIsUserWritableAndNamesNoPerson()
    {
        var env = new FakeInstallEnvironment()
            .Folder(@"C:\")
            .Folder(@"C:\Users")
            .Folder(@"C:\Users\someone", FakeInstallEnvironment.PersonOwned())
            .Folder(@"C:\Users\someone\AppData", FakeInstallEnvironment.PersonOwned())
            .Folder(@"C:\Users\someone\AppData\Local", FakeInstallEnvironment.PersonOwned())
            .Folder(@"C:\Users\someone\AppData\Local\Programs", FakeInstallEnvironment.PersonOwned())
            .Folder(PerUser, FakeInstallEnvironment.PersonOwned())
            .File(Path.Combine(PerUser, "MetaQuestTrayTool.exe"), FakeInstallEnvironment.PersonOwned());

        var inspection = InstallLocationTrustPolicy.Inspect(PerUser, env);
        Assert.Equal(InstallLocationVerdict.UserWritable, inspection.Verdict);
        Assert.Contains(inspection.Findings, f => f.Contains("a user account", StringComparison.Ordinal));
        Assert.DoesNotContain(inspection.Findings, f => f.Contains(FakeInstallEnvironment.Person.Value, StringComparison.Ordinal));
        Assert.Contains("can be changed without administrator rights", inspection.Describe());
    }

    [Fact]
    public void OneWritableLibraryDeepInTheFolderIsEnough()
    {
        var env = FakeInstallEnvironment.AllUsersInstall()
            .Folder(Path.Combine(App, "runtimes"))
            .Folder(Path.Combine(App, "runtimes", "win"))
            .File(Path.Combine(App, "runtimes", "win", "System.Speech.dll"), new RuntimeObjectSecurity(FakeInstallEnvironment.Admins,
            [
                new RuntimeAce(FakeInstallEnvironment.Admins, true, 0x1F01FF, false),
                new RuntimeAce(FakeInstallEnvironment.Users, true, 0x1301BF, false) // Modify
            ]));

        var inspection = InstallLocationTrustPolicy.Inspect(App, env);
        Assert.Equal(InstallLocationVerdict.UserWritable, inspection.Verdict);
        Assert.Contains(inspection.Findings, f => f.Contains("System.Speech.dll", StringComparison.Ordinal) && f.Contains("can change or replace", StringComparison.Ordinal));
    }

    [Fact]
    public void UsersWhoCanAddFilesToTheFolderCanPlantALibrary()
    {
        var env = FakeInstallEnvironment.AllUsersInstall()
            .Folder(App, new RuntimeObjectSecurity(FakeInstallEnvironment.Admins,
            [
                new RuntimeAce(FakeInstallEnvironment.Admins, true, 0x1F01FF, false),
                new RuntimeAce(FakeInstallEnvironment.AuthenticatedUsers, true, 0x2, false) // FILE_ADD_FILE only
            ]));

        var inspection = InstallLocationTrustPolicy.Inspect(App, env);
        Assert.Equal(InstallLocationVerdict.UserWritable, inspection.Verdict);
        Assert.Contains(inspection.Findings, f => f.Contains("can add, change or delete files in", StringComparison.Ordinal));
    }

    [Fact]
    public void AWritableFolderAboveTheInstallationIsRefused()
    {
        // C:\Tools lets users delete and re-create folders, so the protected folder inside can be swapped out.
        const string app = @"C:\Tools\Meta Quest Tray Tool";
        var env = FakeInstallEnvironment.AllUsersInstall(app)
            .Folder(@"C:\Tools", new RuntimeObjectSecurity(FakeInstallEnvironment.Admins,
            [
                new RuntimeAce(FakeInstallEnvironment.Admins, true, 0x1F01FF, false),
                new RuntimeAce(FakeInstallEnvironment.Users, true, 0x1301BF, false)
            ]));

        var inspection = InstallLocationTrustPolicy.Inspect(app, env);
        Assert.Equal(InstallLocationVerdict.UserWritable, inspection.Verdict);
        // Modify includes DELETE on C:\Tools itself: users can rename it away and put their own tree in its place.
        Assert.Contains(inspection.Findings, f => f.Contains(@"can rename, delete or re-permission C:\Tools", StringComparison.Ordinal));

        // Full Control adds FILE_DELETE_CHILD: users can remove the protected folder from C:\Tools directly.
        env.Folder(@"C:\Tools", new RuntimeObjectSecurity(FakeInstallEnvironment.Admins,
        [
            new RuntimeAce(FakeInstallEnvironment.Admins, true, 0x1F01FF, false),
            new RuntimeAce(FakeInstallEnvironment.Users, true, 0x1F01FF, false)
        ]));
        inspection = InstallLocationTrustPolicy.Inspect(app, env);
        Assert.Contains(inspection.Findings, f => f.Contains(@"can delete or re-permission folders in C:\Tools", StringComparison.Ordinal));
    }

    [Fact]
    public void TheNameProgramFilesIsNotTrustedButTheRealAclIs()
    {
        // A writable folder called "Program Files" on another drive is refused …
        const string fake = @"D:\Program Files\Meta Quest Tray Tool";
        var writable = FakeInstallEnvironment.AllUsersInstall(fake).Folder(fake, FakeRuntimeEnvironment.UserWritable());
        Assert.Equal(InstallLocationVerdict.UserWritable, InstallLocationTrustPolicy.Inspect(fake, writable).Verdict);

        // … and an administrator-only folder with any other name is accepted.
        const string custom = @"E:\Apps\MQTT";
        Assert.Equal(InstallLocationVerdict.Protected, InstallLocationTrustPolicy.Inspect(custom, FakeInstallEnvironment.AllUsersInstall(custom)).Verdict);
    }

    [Fact]
    public void AJunctionOnThePathIsRefused()
    {
        var env = FakeInstallEnvironment.AllUsersInstall().Folder(@"C:\Program Files", extra: FileAttributes.ReparsePoint);
        var inspection = InstallLocationTrustPolicy.Inspect(App, env);
        Assert.Equal(InstallLocationVerdict.UserWritable, inspection.Verdict);
        Assert.Contains("junction or symbolic link", inspection.Findings[0]);
    }

    [Fact]
    public void AJunctionInsideTheFolderIsRefusedNotFollowed()
    {
        var env = FakeInstallEnvironment.AllUsersInstall().Folder(Path.Combine(App, "platform-tools"), extra: FileAttributes.ReparsePoint);
        var inspection = InstallLocationTrustPolicy.Inspect(App, env);
        Assert.Equal(InstallLocationVerdict.UserWritable, inspection.Verdict);
        Assert.Contains(inspection.Findings, f => f.Contains("platform-tools is a junction or symbolic link", StringComparison.Ordinal));
        Assert.DoesNotContain(inspection.Findings, f => f.Contains("adb.exe", StringComparison.Ordinal));
    }

    [Fact]
    public void APathThatResolvesElsewhereIsRefused()
    {
        var env = FakeInstallEnvironment.AllUsersInstall().Folder(App, finalPath: @"\\?\D:\Elsewhere\Meta Quest Tray Tool");
        var inspection = InstallLocationTrustPolicy.Inspect(App, env);
        Assert.Equal(InstallLocationVerdict.UserWritable, inspection.Verdict);
        Assert.Contains("resolves to another location", inspection.Findings[0]);
    }

    [Theory]
    [InlineData(@"\\server\share\Meta Quest Tray Tool", "network or device path")]
    [InlineData(@"\\?\C:\Program Files\Meta Quest Tray Tool", "network or device path")]
    [InlineData(@"Meta Quest Tray Tool", "not an absolute local drive path")]
    [InlineData(@"C:\Program Files\..\Users\x", "relative segments")]
    [InlineData(@"C:\Program Files\x:stream", "not an absolute local drive path")]
    [InlineData("", "empty")]
    public void PathsThatCannotBeVerifiedAreNotProtected(string path, string reason)
    {
        var inspection = InstallLocationTrustPolicy.Inspect(path, FakeInstallEnvironment.AllUsersInstall());
        Assert.Equal(InstallLocationVerdict.Unverifiable, inspection.Verdict);
        Assert.False(inspection.IsProtected);
        Assert.Contains(reason, inspection.Findings[0]);
    }

    [Fact]
    public void ARemovableDriveIsNotProtected()
    {
        const string usb = @"F:\Meta Quest Tray Tool";
        var env = FakeInstallEnvironment.AllUsersInstall(usb);
        env.RemovableRoots.Add(@"F:\");
        var inspection = InstallLocationTrustPolicy.Inspect(usb, env);
        Assert.Equal(InstallLocationVerdict.Unverifiable, inspection.Verdict);
        Assert.Contains("not a local fixed drive", inspection.Findings[0]);
    }

    [Fact]
    public void UnreadablePermissionsOrContentsFailClosed()
    {
        var unreadable = FakeInstallEnvironment.AllUsersInstall().Unreadable(Path.Combine(App, "coreclr.dll"));
        var a = InstallLocationTrustPolicy.Inspect(App, unreadable);
        Assert.Equal(InstallLocationVerdict.Unverifiable, a.Verdict);
        Assert.Contains("could not be read", a.Findings[0]);

        var unlistable = FakeInstallEnvironment.AllUsersInstall().Folder(Path.Combine(App, "overlay"), unlistable: true);
        var b = InstallLocationTrustPolicy.Inspect(App, unlistable);
        Assert.Equal(InstallLocationVerdict.Unverifiable, b.Verdict);
        Assert.Contains("could not be listed", b.Findings[0]);
    }

    [Fact]
    public void TooManyEntriesIsNotProtected()
    {
        var env = FakeInstallEnvironment.AllUsersInstall();
        for (var i = 0; i < 40; i++)
        {
            env.File(Path.Combine(App, $"extra{i}.dll"));
        }

        var inspection = InstallLocationTrustPolicy.Inspect(App, env, maxEntries: 20);
        Assert.Equal(InstallLocationVerdict.Unverifiable, inspection.Verdict);
        Assert.Contains("more than 20 files and folders", inspection.Findings.Single());
    }

    [Fact]
    public void InheritOnlyEntriesAreIgnoredAndDenyEntriesAreNotCredited()
    {
        // An inherit-only "Users: Modify" applies to future children only; the folder itself stays protected.
        var inheritOnly = FakeInstallEnvironment.AllUsersInstall().Folder(App, new RuntimeObjectSecurity(FakeInstallEnvironment.Admins,
        [
            new RuntimeAce(FakeInstallEnvironment.Admins, true, 0x1F01FF, false),
            new RuntimeAce(FakeInstallEnvironment.Users, true, 0x1301BF, true)
        ]));
        Assert.Equal(InstallLocationVerdict.Protected, InstallLocationTrustPolicy.Inspect(App, inheritOnly).Verdict);

        // Allow + deny for the same group: the policy does not rely on deny entries.
        var allowAndDeny = FakeInstallEnvironment.AllUsersInstall().File(Path.Combine(App, "coreclr.dll"), new RuntimeObjectSecurity(FakeInstallEnvironment.Admins,
        [
            new RuntimeAce(FakeInstallEnvironment.Users, false, 0x1301BF, false),
            new RuntimeAce(FakeInstallEnvironment.Users, true, 0x1301BF, false)
        ]));
        Assert.Equal(InstallLocationVerdict.UserWritable, InstallLocationTrustPolicy.Inspect(App, allowAndDeny).Verdict);
    }

    [Fact]
    public void ARefusalStopsEarlyInsteadOfReadingEveryFile()
    {
        var env = new FakeInstallEnvironment().Folder(@"C:\").Folder(@"C:\Portable", FakeInstallEnvironment.PersonOwned());
        for (var i = 0; i < 500; i++)
        {
            env.File($@"C:\Portable\file{i}.dll", FakeInstallEnvironment.PersonOwned());
        }

        var inspection = InstallLocationTrustPolicy.Inspect(@"C:\Portable", env);
        Assert.Equal(InstallLocationVerdict.UserWritable, inspection.Verdict);
        Assert.True(inspection.Findings.Count <= 8);
        Assert.True(env.SecurityReads < 40, $"{env.SecurityReads} ACL reads for a folder refused at the first file.");
    }

    // ---- the decision --------------------------------------------------------------------------------------------

    private static InstallLocationInspection Inspection(InstallLocationVerdict verdict) =>
        new(App, verdict, 1, verdict == InstallLocationVerdict.Protected ? [] : ["a user account can change or replace x.dll"], TimeSpan.Zero);

    [Fact]
    public void AProtectedFolderMayElevateAndRegisterTheLogonTask()
    {
        var result = ElevationLocationGate.Evaluate(Inspection(InstallLocationVerdict.Protected), developmentBuild: false, []);
        Assert.Equal(ElevationLocationDecision.Allowed, result.Decision);
        Assert.True(result.MayElevate);
        Assert.True(result.MayRegisterElevatedTask);
    }

    [Theory]
    [InlineData(InstallLocationVerdict.UserWritable, false, false)]
    [InlineData(InstallLocationVerdict.UserWritable, false, true)] // official build: the switch is ignored
    [InlineData(InstallLocationVerdict.UserWritable, true, false)] // development build without the switch
    [InlineData(InstallLocationVerdict.Unverifiable, false, false)]
    [InlineData(InstallLocationVerdict.Unverifiable, false, true)]
    public void AnUnprotectedFolderNeverElevates(InstallLocationVerdict verdict, bool developmentBuild, bool switchGiven)
    {
        var args = switchGiven ? new[] { "--restart", ElevationLocationGate.DevelopmentOverrideArgument } : new[] { "--restart" };
        var result = ElevationLocationGate.Evaluate(Inspection(verdict), developmentBuild, args);
        Assert.Equal(ElevationLocationDecision.Refused, result.Decision);
        Assert.False(result.MayElevate);
        Assert.False(result.MayRegisterElevatedTask);
        Assert.StartsWith(ElevationLocationGate.RefusalMessage, result.Explanation);
        Assert.Contains("install it for all users", result.Explanation);
    }

    [Fact]
    public void TheDevelopmentSwitchAllowsOneRunButNeverThePersistentTask()
    {
        var result = ElevationLocationGate.Evaluate(Inspection(InstallLocationVerdict.UserWritable), developmentBuild: true,
            ["--restart", ElevationLocationGate.DevelopmentOverrideArgument.ToUpperInvariant()]);
        Assert.Equal(ElevationLocationDecision.AllowedForDevelopmentRun, result.Decision);
        Assert.True(result.MayElevate);
        Assert.False(result.MayRegisterElevatedTask);
        Assert.Contains("Official releases ignore this switch", result.Explanation);
    }

    [Fact]
    public void AnOfficialBuildIsNeverADevelopmentBuild()
    {
        // The switch is honoured only when the product version carries build metadata (+dev…), which only
        // non-official builds get (Directory.Build.props, OfficialRelease).
        Assert.True(MetaQuestTrayTool.Services.Updates.InstalledBuild.FromInformationalVersion("1.3.0-experimental.2").IsDevelopmentBuild is false);
        Assert.True(MetaQuestTrayTool.Services.Updates.InstalledBuild.FromInformationalVersion("1.3.0-experimental.2+dev.experimental.abc1234").IsDevelopmentBuild);
    }

    // ---- startup registration --------------------------------------------------------------------------------------

    private static StartupRegistrationService Registration(ElevationLocationDecision decision, InstallLocationVerdict verdict = InstallLocationVerdict.UserWritable) =>
        new(() => new ElevationLocationResult(decision, Inspection(decision == ElevationLocationDecision.Allowed ? InstallLocationVerdict.Protected : verdict)));

    [Fact]
    public void TheElevatedLogonTaskIsRefusedBeforeAnythingIsWritten()
    {
        // Refused before schtasks or the Run key is touched: nothing on this machine changes.
        var refused = Registration(ElevationLocationDecision.Refused);
        var ex = Assert.Throws<ElevationRefusedException>(() => refused.Apply(startWithWindows: true, asAdministrator: true));
        Assert.Contains("install it for all users", ex.Message);

        var development = Registration(ElevationLocationDecision.AllowedForDevelopmentRun);
        Assert.Throws<ElevationRefusedException>(() => development.Apply(startWithWindows: true, asAdministrator: true));
    }

    [Fact]
    public void RestartAsAdministratorIsRefusedBeforeAnyPrompt()
    {
        var refused = Registration(ElevationLocationDecision.Refused);
        var ex = Assert.Throws<ElevationRefusedException>(refused.RestartElevated);
        Assert.StartsWith(ElevationLocationGate.RefusalMessage, ex.Message);
    }

    [Fact]
    public void HandsFreeModeNeitherPromptsNorRegistersFromAnUnprotectedFolder()
    {
        var refused = Registration(ElevationLocationDecision.Refused);
        var log = new List<string>();
        var settings = new AppSettings { AutomaticElevation = true };
        var relaunching = refused.TryEnterHandsFreeMode(settings, log.Add, (m, _) => log.Add(m));

        Assert.False(relaunching);
        Assert.DoesNotContain(log, l => l.Contains("Requesting Administrator", StringComparison.Ordinal));
        Assert.DoesNotContain(log, l => l.Contains("Hands-free Administrator start is active", StringComparison.Ordinal));
        Assert.Contains(log, l => l.Contains("SEC-013", StringComparison.Ordinal) || l.Contains("Elevated logon task not registered", StringComparison.Ordinal)
                                  || l.Contains("--no-elevate", StringComparison.Ordinal));
        Assert.False(settings.StartWithWindowsAsAdministrator);
    }

    [Fact]
    public void TheInstallLocationIsCheckedOnceAndAgainBeforeTheTask()
    {
        var calls = 0;
        var registration = new StartupRegistrationService(() =>
        {
            calls++;
            return new ElevationLocationResult(ElevationLocationDecision.Refused, Inspection(InstallLocationVerdict.UserWritable));
        });
        _ = registration.InstallLocation;
        _ = registration.InstallLocation;
        Assert.Equal(1, calls);
        Assert.Throws<ElevationRefusedException>(() => registration.Apply(true, true));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void OnlyTheTaskThatStartsThisExecutableIsRetired()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Actions Context="Author"><Exec><Command>C:\Users\someone\AppData\Local\Programs\Meta Quest Tray Tool\MetaQuestTrayTool.exe</Command></Exec></Actions>
            </Task>
            """;
        var command = StartupRegistrationService.ParseTaskCommand(xml);
        Assert.Equal(@"C:\Users\someone\AppData\Local\Programs\Meta Quest Tray Tool\MetaQuestTrayTool.exe", command);
        Assert.True(StartupRegistrationService.IsSameExecutable("\"" + command + "\"", command!.ToUpperInvariant()));
        Assert.False(StartupRegistrationService.IsSameExecutable(command, @"C:\Program Files\Meta Quest Tray Tool\MetaQuestTrayTool.exe"));
        Assert.Null(StartupRegistrationService.ParseTaskCommand("not xml"));
        Assert.Null(StartupRegistrationService.ParseTaskCommand("<Task><Actions /></Task>"));
    }

    [Fact]
    public void AnElevatedStartFromAnUnprotectedFolderHandsOverBeforeAnythingStarts()
    {
        // Source contract for App.OnStartup (WPF startup is not run in tests): the step-down runs after the settings
        // load and before hands-free elevation, the tray, watchers and the privileged bridge; its exit does not run the
        // full exit sequence (which could stop OVRService); the unelevated copy is never sent back up.
        var app = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "MetaQuestTrayTool", "App.xaml.cs"));
        var stepDown = app.IndexOf("if (StepDownFromUnprotectedElevation(e.Args))", StringComparison.Ordinal);
        Assert.True(stepDown > app.IndexOf("Settings.Load();", StringComparison.Ordinal));
        Assert.True(stepDown < app.IndexOf("StartupRegistration.TryEnterHandsFreeMode(", StringComparison.Ordinal));
        Assert.True(stepDown < app.IndexOf("_tray = new TrayIconHost(this);", StringComparison.Ordinal));
        Assert.True(stepDown < app.IndexOf("Log.Info(Bridge.Start());", StringComparison.Ordinal));
        Assert.Contains("\"--restart --no-elevate \" + StartupRegistrationService.SteppedDownArgument", app);
        Assert.Contains("if (_handingOver)", app);
        var handOverStart = app.IndexOf("if (_handingOver)", StringComparison.Ordinal);
        var fullShutdownStart = app.IndexOf("IsShuttingDown = true;", handOverStart, StringComparison.Ordinal);
        var handOverExit = app[handOverStart..fullShutdownStart];
        Assert.DoesNotContain("_metaExit", handOverExit);
        Assert.DoesNotContain("Power.", handOverExit);
        Assert.Contains("ReleaseMutex", handOverExit);
    }

    // ---- program and library resolution ----------------------------------------------------------------------------

    private static readonly string[] SystemLibraries =
        ["advapi32.dll", "cfgmgr32.dll", "dwmapi.dll", "iphlpapi.dll", "kernel32", "kernel32.dll", "setupapi.dll", "user32.dll", "wintrust.dll", "wlanapi.dll", "wtsapi32.dll"];

    [Fact]
    public void ElevatedAssembliesImportOnlySystemLibrariesFromSystem32()
    {
        foreach (var assembly in new[] { typeof(App).Assembly, typeof(MetaQuestTrayTool.Bridge.Client.BridgeClient).Assembly })
        {
            var attribute = assembly.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>();
            Assert.NotNull(attribute);
            Assert.Equal(DllImportSearchPath.System32, attribute!.Paths);
        }

        foreach (var project in new[] { "MetaQuestTrayTool", "MetaQuestTrayTool.Bridge" })
        {
            foreach (var file in SourceFiles(project))
            {
                foreach (Match import in Regex.Matches(File.ReadAllText(file), @"(?:DllImport|LibraryImport)\(\s*""([^""]+)"""))
                {
                    Assert.True(SystemLibraries.Contains(import.Groups[1].Value, StringComparer.OrdinalIgnoreCase),
                        $"{Path.GetFileName(file)} imports {import.Groups[1].Value}, which is not in the System32 allowlist (SEC-013).");
                }
            }
        }

        // Each one is really there, so System32-only loading finds it (wlanapi.dll is absent on servers without WLAN).
        foreach (var library in SystemLibraries.Where(l => l.EndsWith(".dll", StringComparison.Ordinal) && l != "wlanapi.dll"))
        {
            Assert.True(File.Exists(Path.Combine(Environment.SystemDirectory, library)), library);
        }
    }

    [Fact]
    public void ProgramsStartedByAFixedNameUseTheirFullSystemPath()
    {
        // CreateProcess searches the current directory before System32 for a bare name; the elevated tray must never
        // run a planted sc.exe or powercfg.exe from a user folder.
        var bare = new Regex(@"(?:FileName\s*=\s*|new\s+ProcessStartInfo\(\s*|Process\.Start\(\s*)""([^""\\/:]+\.(?:exe|cmd|bat|com))""", RegexOptions.IgnoreCase);
        foreach (var project in new[] { "MetaQuestTrayTool", "MetaQuestTrayTool.Bridge", "MetaQuestTrayTool.Overlay" })
        {
            foreach (var file in SourceFiles(project))
            {
                var match = bare.Match(File.ReadAllText(file));
                Assert.False(match.Success, $"{Path.GetFileName(file)} starts {match.Groups[1].Value} by a bare name (SEC-013).");
            }
        }

        var runtime = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "MetaQuestTrayTool", "Services", "OculusRuntimeService.cs"));
        Assert.Contains("Path.Combine(Environment.SystemDirectory, \"sc.exe\")", runtime);
        var power = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "MetaQuestTrayTool", "Services", "PowerPlanService.cs"));
        Assert.Contains("Path.Combine(Environment.SystemDirectory, \"powercfg.exe\")", power);
    }

    [Fact]
    public void TheGpuProbeRunsOnlyTheDriversOwnNvidiaSmi()
    {
        // A bare name would be searched in the current directory and PATH when System32 has no nvidia-smi.exe.
        Assert.Throws<InvalidOperationException>(() => PcTelemetry.TryQueryNvidiaSmi("nvidia-smi"));
        Assert.Throws<InvalidOperationException>(() => PcTelemetry.TryQueryNvidiaSmi(@"tools\nvidia-smi.exe"));

        var root = Path.Combine(TestIsolation.DataDirectory, "nvsmi-" + Guid.NewGuid().ToString("N"));
        var system = Path.Combine(root, "System32");
        var programFiles = Path.Combine(root, "Program Files");
        var legacy = Path.Combine(programFiles, "NVIDIA Corporation", "NVSMI");
        Directory.CreateDirectory(system);
        Directory.CreateDirectory(legacy);
        try
        {
            Assert.Null(PcTelemetry.ResolveNvidiaSmi(system, programFiles));
            File.WriteAllText(Path.Combine(legacy, "nvidia-smi.exe"), "MZ");
            Assert.Equal(Path.Combine(legacy, "nvidia-smi.exe"), PcTelemetry.ResolveNvidiaSmi(system, programFiles));
            File.WriteAllText(Path.Combine(system, "nvidia-smi.exe"), "MZ");
            Assert.Equal(Path.Combine(system, "nvidia-smi.exe"), PcTelemetry.ResolveNvidiaSmi(system, programFiles));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TheCurrentDirectoryLeavesTheDllSearchBeforeAnythingLoads()
    {
        var app = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "MetaQuestTrayTool", "App.xaml.cs"));
        Assert.Contains("static App()", app);
        Assert.Contains("ProcessHardening.ApplyEarly();", app);
        Assert.Contains("ProcessHardening.UseApplicationFolderAsCurrentDirectory(", app);
    }

    // ---- real Windows, read-only ------------------------------------------------------------------------------------

    [Fact]
    public void ARealUserFolderIsNotProtectedAndARealJunctionIsRefused()
    {
        var root = Path.Combine(TestIsolation.DataDirectory, "install-" + Guid.NewGuid().ToString("N"));
        var app = Path.Combine(root, "app");
        var target = Path.Combine(root, "elsewhere");
        Directory.CreateDirectory(app);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(app, "MetaQuestTrayTool.exe"), "MZ");
        var link = Path.Combine(app, "platform-tools");
        try
        {
            var plain = InstallLocationTrustPolicy.Inspect(app, new WindowsInstallLocationEnvironment());
            Assert.NotEqual(InstallLocationVerdict.Protected, plain.Verdict);
            _output.WriteLine(plain.Describe());

            using (var mklink = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
                   { ArgumentList = { "/c", "mklink", "/J", link, target }, CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            {
                mklink.WaitForExit(10_000);
                Assert.Equal(0, mklink.ExitCode);
            }

            var junction = InstallLocationTrustPolicy.Inspect(app, new WindowsInstallLocationEnvironment());
            Assert.NotEqual(InstallLocationVerdict.Protected, junction.Verdict);
        }
        finally
        {
            // The junction first (removing it never touches its target), then this test's own folder.
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }

            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Read-only report of this machine: the installed tray (if any, from its uninstall entry) and this test build's
    /// folder. Never changes anything; reports the verdicts and the time the check takes.
    /// </summary>
    [Fact]
    public void ThisMachinesInstallationCanBeInspected()
    {
        foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A7C3E91F-4B2D-4F8A-9E15-6D0C2B8A1F44}_is1");
            if (key?.GetValue("InstallLocation") is string location && Directory.Exists(location))
            {
                var inspection = InstallLocationTrustPolicy.Inspect(location, new WindowsInstallLocationEnvironment());
                _output.WriteLine($"{hive.Name}: {inspection.Verdict}, {inspection.EntriesChecked} entries, {inspection.Duration.TotalMilliseconds:0} ms. {inspection.Describe()}");
                Assert.True(inspection.Duration < TimeSpan.FromSeconds(15));
            }
        }

        var build = InstallLocationTrustPolicy.Inspect(AppContext.BaseDirectory, new WindowsInstallLocationEnvironment());
        _output.WriteLine($"Test build folder: {build.Verdict}. {build.Describe()}");
    }

    private static IEnumerable<string> SourceFiles(string project) =>
        Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src", project), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
