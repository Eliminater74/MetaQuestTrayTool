using System.Diagnostics;
using System.Security.Principal;
using System.Text.RegularExpressions;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using Microsoft.Win32;
using Xunit.Abstractions;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// A registry and file system for OpenXR runtime switching with explicit owners and ACLs. Nothing here touches the
/// real registry or disk; every write is recorded.
/// </summary>
internal sealed class FakeRuntimeEnvironment : IOpenXrRuntimeEnvironment
{
    public static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);
    public static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    public static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    public static readonly SecurityIdentifier TrustedInstaller = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
    public static readonly SecurityIdentifier Person = new("S-1-5-21-1000000000-2000000000-3000000000-1001");

    /// <summary>Program Files style: administrators and services may write, users may read and run.</summary>
    public static RuntimeObjectSecurity Protected() => new(TrustedInstaller,
    [
        new RuntimeAce(Admins, true, 0x1F01FF, false),
        new RuntimeAce(LocalSystem, true, 0x1F01FF, false),
        new RuntimeAce(Users, true, 0x1200A9, false)
    ]);

    /// <summary>Steam style: BUILTIN\Users Full Control.</summary>
    public static RuntimeObjectSecurity UserWritable() => new(Admins,
    [
        new RuntimeAce(Users, true, 0x1F01FF, false),
        new RuntimeAce(Admins, true, 0x1F01FF, false)
    ]);

    private sealed class Entry
    {
        public bool Directory;
        public string Content = string.Empty;
        public FileAttributes Attributes = FileAttributes.Normal;
        public RuntimeObjectSecurity? Security = Protected();
        public string? FinalPath;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<RegistryView, List<string>> Available = new() { [RegistryView.Registry64] = [], [RegistryView.Registry32] = [] };
    public readonly Dictionary<RegistryView, string?> Active = new() { [RegistryView.Registry64] = null, [RegistryView.Registry32] = null };
    public readonly List<string> Writes = [];
    public RuntimeObjectSecurity? KhronosKeySecurity { get; set; } = Protected();
    public string? SteamInstallPath { get; set; }
    public RuntimeObjectSecurity? SteamKeySecurity { get; set; } = UserWritable();
    public string? SteamUserPath { get; set; }
    public HashSet<string> RemovableRoots { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Exception? WriteFailure { get; set; }
    public string ProgramFiles => @"C:\Program Files";
    public string ProgramFilesX86 => @"C:\Program Files (x86)";

    public FakeRuntimeEnvironment Directory(string path, RuntimeObjectSecurity? security = null, FileAttributes extra = 0)
    {
        _entries[path.TrimEnd('\\') + (path.Length == 3 ? "\\" : string.Empty)] = new Entry
        {
            Directory = true,
            Attributes = FileAttributes.Directory | extra,
            Security = security ?? Protected()
        };
        return this;
    }

    public FakeRuntimeEnvironment File(string path, string content, RuntimeObjectSecurity? security = null, FileAttributes extra = 0, string? finalPath = null)
    {
        _entries[path] = new Entry { Content = content, Attributes = FileAttributes.Normal | extra, Security = security ?? Protected(), FinalPath = finalPath };
        return this;
    }

    /// <summary>A manifest, its library and every folder on the way, all with <paramref name="security"/> (drive roots and Program Files stay protected).</summary>
    public FakeRuntimeEnvironment Runtime(string manifest, string libraryValue = @".\runtime.dll", RuntimeObjectSecurity? security = null, string? libraryRelative = null)
    {
        security ??= Protected();
        var components = OpenXrRuntimeTrustPolicy.Components(manifest).ToList();
        foreach (var folder in components.Take(components.Count - 1))
        {
            if (!_entries.ContainsKey(folder))
            {
                var keepProtected = folder.Length <= 3 || folder.EndsWith("Program Files", StringComparison.OrdinalIgnoreCase)
                                    || folder.EndsWith("Program Files (x86)", StringComparison.OrdinalIgnoreCase);
                Directory(folder, keepProtected ? Protected() : security);
            }
        }

        File(manifest, Manifest(libraryValue), security);
        var library = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(manifest)!, libraryRelative ?? libraryValue));
        foreach (var folder in OpenXrRuntimeTrustPolicy.Components(Path.GetDirectoryName(library)!))
        {
            if (!_entries.ContainsKey(folder))
            {
                Directory(folder, security);
            }
        }

        if (library.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            File(library, "MZ", security);
        }

        return this;
    }

    public static string Manifest(string library) =>
        "{\"file_format_version\":\"1.0.0\",\"runtime\":{\"name\":\"test\",\"library_path\":" + System.Text.Json.JsonSerializer.Serialize(library) + "}}";

    public void SetSecurity(string path, RuntimeObjectSecurity? security) => _entries[path].Security = security;
    public void SetAttributes(string path, FileAttributes extra) => _entries[path].Attributes |= extra;
    public void SetFinalPath(string path, string final) => _entries[path].FinalPath = final;
    public void SetContent(string path, string content) => _entries[path].Content = content;
    public void Remove(string path) => _entries.Remove(path);

    public IReadOnlyList<string> ReadAvailableRuntimes(RegistryView view) => Available[view];
    public IReadOnlyList<RuntimeObjectSecurity?> AvailableRuntimesKeySecurity(RegistryView view) => [KhronosKeySecurity, KhronosKeySecurity];
    public (string? Path, RuntimeObjectSecurity? KeySecurity) ReadSteamInstallPath() => (SteamInstallPath, SteamKeySecurity);
    public string? ReadSteamUserPath() => SteamUserPath;
    public bool FileExists(string path) => _entries.TryGetValue(path, out var e) && !e.Directory;
    public bool DirectoryExists(string path) => _entries.TryGetValue(path, out var e) && e.Directory;
    public long FileLength(string path) => _entries[path].Content.Length;
    public string ReadAllText(string path) => _entries[path].Content;
    public FileAttributes? GetAttributes(string path) => _entries.TryGetValue(path, out var e) ? e.Attributes : null;
    public string? GetFinalPath(string path) => _entries.TryGetValue(path, out var e) ? @"\\?\" + (e.FinalPath ?? path) : null;
    public RuntimeObjectSecurity? GetFileSecurity(string path, bool directory) => _entries.TryGetValue(path, out var e) ? e.Security : null;
    public bool IsFixedDrive(string root) => !RemovableRoots.Contains(root);
    public string? ReadActiveRuntime(RegistryView view) => Active[view];

    public void WriteActiveRuntime(RegistryView view, string manifestPath)
    {
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        Writes.Add($"{view}={manifestPath}");
        Active[view] = manifestPath;
    }

    public void ClearActiveRuntime(RegistryView view)
    {
        Writes.Add($"{view}=<cleared>");
        Active[view] = null;
    }
}

/// <summary>SEC-011: one OpenXR runtime trust policy for every path that writes HKLM ActiveRuntime.</summary>
public class OpenXrRuntimeTrustTests
{
    private const string MetaManifest = @"C:\Program Files\Meta Horizon\Support\oculus-runtime\oculus_openxr_64.json";
    private const string MetaManifest32 = @"C:\Program Files\Meta Horizon\Support\oculus-runtime\oculus_openxr_32.json";
    private const string SteamDefault = @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\steamxr_win64.json";
    private const string SteamCustom = @"D:\Games\Steam\steamapps\common\SteamVR\steamxr_win64.json";
    private const string Planted = @"C:\Users\Person\AppData\Local\Temp\x\steamapps\common\SteamVR\steamxr_win64.json";

    private readonly ITestOutputHelper _output;

    public OpenXrRuntimeTrustTests(ITestOutputHelper output) => _output = output;

    private static RuntimeManifestInspection Inspect(FakeRuntimeEnvironment env, string path, RuntimeManifestSource source = RuntimeManifestSource.AdministratorRegistered) =>
        OpenXrRuntimeTrustPolicy.Inspect(path, source, env);

    private static (OpenXrRuntimeService Service, FakeRuntimeEnvironment Env) Service(Action<FakeRuntimeEnvironment> setup)
    {
        var env = new FakeRuntimeEnvironment();
        setup(env);
        return (new OpenXrRuntimeService(env), env);
    }

    [Fact]
    public void AProtectedMetaRuntimeIsTrustedAndRegistered()
    {
        var (service, env) = Service(e =>
        {
            e.Runtime(MetaManifest, @".\LibOVRRTImpl64_1.dll");
            e.Runtime(MetaManifest32, @".\LibOVRRTImpl32_1.dll");
            e.Available[RegistryView.Registry64].Add(MetaManifest);
            e.Available[RegistryView.Registry32].Add(MetaManifest32);
        });

        Assert.Equal(RuntimeTrustVerdict.Trusted, Inspect(env, MetaManifest).Verdict);
        var result = service.SetResult(OpenXrRuntimeKind.Meta);

        Assert.Equal(ProfileStepStatus.Succeeded, result.Status);
        Assert.DoesNotContain("Note:", result.Summary);
        Assert.Equal([$"Registry64={MetaManifest}", $"Registry32={MetaManifest32}"], env.Writes);
    }

    [Fact]
    public void SteamVrRegisteredByItsInstallerInAUserWritableSteamFolderIsRegisteredWithAWarning()
    {
        var (service, env) = Service(e =>
        {
            e.Runtime(SteamDefault, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
            e.Available[RegistryView.Registry64].Add(SteamDefault);
        });

        var inspection = Inspect(env, SteamDefault);
        Assert.Equal(RuntimeTrustVerdict.TrustedWithWarning, inspection.Verdict);
        Assert.Contains(inspection.Findings, f => f.Contains("Users"));

        var result = service.SetResult(OpenXrRuntimeKind.SteamVr);
        Assert.Equal(ProfileStepStatus.Succeeded, result.Status);
        Assert.Contains("Note:", result.Summary);
        Assert.Equal([$"Registry64={SteamDefault}", "Registry32=<cleared>"], env.Writes);
    }

    [Fact]
    public void ARuntimeFoundOnlyThroughTheUsersSteamSettingsIsRefusedAndNothingIsWritten()
    {
        var (service, env) = Service(e =>
        {
            e.Runtime(Planted, @"bin\vrclient_x64.dll", new RuntimeObjectSecurity(FakeRuntimeEnvironment.Person,
                [new RuntimeAce(FakeRuntimeEnvironment.Person, true, 0x1F01FF, false)]));
            e.SteamUserPath = @"C:\Users\Person\AppData\Local\Temp\x";
        });

        var result = service.SetResult(OpenXrRuntimeKind.SteamVr);

        Assert.Equal(ProfileStepStatus.Failed, result.Status);
        Assert.Contains("safety checks", result.Summary);
        Assert.Contains("standard user can change", result.Summary);
        Assert.Contains("Set SteamVR as OpenXR Runtime", result.Summary);
        Assert.Empty(env.Writes);
        Assert.False(service.IsAvailable(OpenXrRuntimeKind.SteamVr));
    }

    [Fact]
    public void SteamsHklmKeyCountsAsUserConfiguredWhenUsersCanWriteIt()
    {
        // As found on a real install: HKLM\SOFTWARE\WOW6432Node\Valve\Steam grants BUILTIN\Users Full Control.
        var (service, env) = Service(e =>
        {
            e.Runtime(SteamCustom, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
            e.SteamInstallPath = @"D:\Games\Steam";
            e.SteamKeySecurity = FakeRuntimeEnvironment.UserWritable();
        });

        Assert.Equal(RuntimeManifestSource.UserConfigured, Assert.Single(service.EnumerateCandidates(OpenXrRuntimeKind.SteamVr, RegistryView.Registry64),
            c => c.Path == SteamCustom).Source);
        Assert.Equal(ProfileStepStatus.Failed, service.SetResult(OpenXrRuntimeKind.SteamVr).Status);
        Assert.Empty(env.Writes);
    }

    [Fact]
    public void ACustomSteamInstallInAProtectedFolderStillWorks()
    {
        // Only reachable through user-configurable settings, but its files really are protected: allowed.
        var (service, env) = Service(e =>
        {
            e.Runtime(SteamCustom, @"bin\vrclient_x64.dll");
            e.SteamUserPath = @"D:\Games\Steam";
        });

        Assert.Equal(RuntimeTrustVerdict.Trusted, Inspect(env, SteamCustom, RuntimeManifestSource.UserConfigured).Verdict);
        Assert.Equal(ProfileStepStatus.Succeeded, service.SetResult(OpenXrRuntimeKind.SteamVr).Status);
        Assert.Contains($"Registry64={SteamCustom}", env.Writes);
    }

    [Fact]
    public void ACustomSteamInstallRegisteredByTheInstallerWorksWithAWarning()
    {
        var (service, env) = Service(e =>
        {
            e.Runtime(SteamCustom, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
            e.Available[RegistryView.Registry64].Add(SteamCustom);
        });

        var result = service.SetResult(OpenXrRuntimeKind.SteamVr);
        Assert.Equal(ProfileStepStatus.Succeeded, result.Status);
        Assert.Contains("Note:", result.Summary);
    }

    [Fact]
    public void AnAvailableRuntimesKeyUsersCanWriteIsNotAnAdministratorRegistration()
    {
        var (service, env) = Service(e =>
        {
            e.Runtime(SteamCustom, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
            e.Available[RegistryView.Registry64].Add(SteamCustom);
            e.KhronosKeySecurity = FakeRuntimeEnvironment.UserWritable();
        });

        Assert.Equal(RuntimeManifestSource.UserConfigured, service.EnumerateCandidates(OpenXrRuntimeKind.SteamVr, RegistryView.Registry64)[0].Source);
        Assert.Equal(ProfileStepStatus.Failed, service.SetResult(OpenXrRuntimeKind.SteamVr).Status);
        Assert.Empty(env.Writes);
    }

    [Fact]
    public void AnUnreadableKhronosKeyIsNotTrusted()
    {
        var (service, _) = Service(e =>
        {
            e.Available[RegistryView.Registry64].Add(SteamCustom);
            e.KhronosKeySecurity = null;
        });

        Assert.Equal(RuntimeManifestSource.UserConfigured, service.EnumerateCandidates(OpenXrRuntimeKind.SteamVr, RegistryView.Registry64)[0].Source);
    }

    [Fact]
    public void ARuntimePlantedInTheDefaultSteamFolderIsRefusedWithoutAnInstallerRegistration()
    {
        // Steam lets every user write its folder, so a standard user could create a fake SteamVR there.
        var (service, env) = Service(e => e.Runtime(SteamDefault, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable()));

        var candidate = Assert.Single(service.EnumerateCandidates(OpenXrRuntimeKind.SteamVr, RegistryView.Registry64));
        Assert.Equal(RuntimeManifestSource.VendorDefault, candidate.Source);
        var result = service.SetResult(OpenXrRuntimeKind.SteamVr);
        Assert.Equal(ProfileStepStatus.Failed, result.Status);
        Assert.Contains("not registered by an administrator", result.Summary);
        Assert.Empty(env.Writes);
    }

    [Theory]
    [InlineData(@"..\..\..\..\Users\Public\evil.dll", "outside the manifest's folder")]
    [InlineData(@"C:\Users\Public\evil.dll", "outside the manifest's folder")]
    [InlineData(@".\runtime.exe", "not a .dll")]
    public void TheRuntimeLibraryMustBeADllInsideTheRuntimeFolder(string library, string expected)
    {
        var env = new FakeRuntimeEnvironment().Runtime(MetaManifest, library);
        var inspection = Inspect(env, MetaManifest);
        Assert.Equal(RuntimeTrustVerdict.Refused, inspection.Verdict);
        Assert.Contains(expected, inspection.Findings[0]);
    }

    [Fact]
    public void AMissingRuntimeLibraryIsRefused()
    {
        var env = new FakeRuntimeEnvironment().Runtime(MetaManifest, @".\LibOVRRTImpl64_1.dll");
        env.Remove(@"C:\Program Files\Meta Horizon\Support\oculus-runtime\LibOVRRTImpl64_1.dll");
        Assert.Contains("does not exist", Inspect(env, MetaManifest).Findings[0]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"runtime\":{\"library_path\":\"x.dll\"}}")]
    [InlineData("{\"file_format_version\":\"1.0.0\",\"runtime\":{}}")]
    [InlineData("{\"file_format_version\":\"1.0.0\",\"runtime\":{\"library_path\":7}}")]
    [InlineData("{\"file_format_version\":\"1.0.0\",\"runtime\":{\"library_path\":\"\"}}")]
    [InlineData("{\"file_format_version\":\"1.0.0\",/*c*/\"runtime\":{\"library_path\":\"x.dll\"}}")]
    public void MalformedManifestsAreRefused(string content)
    {
        var env = new FakeRuntimeEnvironment().Runtime(MetaManifest, @".\x.dll");
        env.SetContent(MetaManifest, content);
        Assert.Equal(RuntimeTrustVerdict.Refused, Inspect(env, MetaManifest).Verdict);
    }

    [Fact]
    public void OversizedManifestsAreRefused()
    {
        var env = new FakeRuntimeEnvironment().Runtime(MetaManifest, @".\x.dll");
        env.SetContent(MetaManifest, FakeRuntimeEnvironment.Manifest(@".\x.dll") + new string(' ', 70 * 1024));
        Assert.Contains("bytes", Inspect(env, MetaManifest).Findings[0]);
    }

    [Theory]
    [InlineData(@"\\server\share\steamxr_win64.json", "network and device")]
    [InlineData(@"\\?\C:\Program Files\x.json", "network and device")]
    [InlineData(@"\\.\pipe\x.json", "network and device")]
    [InlineData(@"steamxr_win64.json", "absolute local drive")]
    [InlineData(@"C:\Program Files\..\Users\x.json", "relative segments")]
    [InlineData(@"C:\Program Files\x.json:evil", "alternate data streams")]
    [InlineData(@"C:\Program Files\x.txt", "not a .json")]
    [InlineData(@"E:\Steam\steamxr_win64.json", "local fixed drive")]
    [InlineData("", "empty")]
    public void UnsafePathsAreRefusedBeforeAnythingIsRead(string path, string expected)
    {
        var env = new FakeRuntimeEnvironment();
        env.RemovableRoots.Add(@"E:\");
        var inspection = Inspect(env, path);
        Assert.Equal(RuntimeTrustVerdict.Refused, inspection.Verdict);
        Assert.Contains(expected, inspection.Findings[0]);
    }

    [Fact]
    public void AJunctionAnywhereOnThePathIsRefused()
    {
        var env = new FakeRuntimeEnvironment().Runtime(SteamCustom, @"bin\vrclient_x64.dll");
        env.SetAttributes(@"D:\Games\Steam\steamapps\common", FileAttributes.ReparsePoint);
        var inspection = Inspect(env, SteamCustom);
        Assert.Equal(RuntimeTrustVerdict.Refused, inspection.Verdict);
        Assert.Contains("junction or symbolic link", inspection.Findings[0]);
    }

    [Fact]
    public void ALibraryThatResolvesElsewhereIsRefused()
    {
        var env = new FakeRuntimeEnvironment().Runtime(SteamCustom, @"bin\vrclient_x64.dll");
        env.SetFinalPath(@"D:\Games\Steam\steamapps\common\SteamVR\bin\vrclient_x64.dll", @"C:\Users\Person\evil.dll");
        Assert.Contains("resolves to another location", Inspect(env, SteamCustom).Findings[0]);
    }

    [Fact]
    public void AFileOwnedByAStandardUserIsNotProtected()
    {
        var env = new FakeRuntimeEnvironment().Runtime(SteamCustom, @"bin\vrclient_x64.dll");
        env.SetSecurity(SteamCustom, FakeRuntimeEnvironment.Protected() with { Owner = FakeRuntimeEnvironment.Person });
        var inspection = Inspect(env, SteamCustom, RuntimeManifestSource.UserConfigured);
        Assert.Equal(RuntimeTrustVerdict.Refused, inspection.Verdict);
        Assert.Contains(inspection.Findings, f => f.Contains("is owned by"));
    }

    [Fact]
    public void AFolderAboveTheRuntimeThatLetsUsersDeleteItsChildrenIsNotProtected()
    {
        var env = new FakeRuntimeEnvironment().Runtime(SteamCustom, @"bin\vrclient_x64.dll");
        env.SetSecurity(@"D:\Games", FakeRuntimeEnvironment.Protected() with
        {
            Aces = [.. FakeRuntimeEnvironment.Protected().Aces, new RuntimeAce(FakeRuntimeEnvironment.Users, true, 0x40, false)]
        });
        var inspection = Inspect(env, SteamCustom, RuntimeManifestSource.UserConfigured);
        Assert.False(inspection.Protected);
        Assert.Contains(inspection.Findings, f => f.Contains(@"folders in D:\Games"));
    }

    [Fact]
    public void InheritOnlyEntriesDoNotCount()
    {
        var env = new FakeRuntimeEnvironment().Runtime(SteamCustom, @"bin\vrclient_x64.dll");
        env.SetSecurity(@"D:\Games\Steam\steamapps\common\SteamVR", FakeRuntimeEnvironment.Protected() with
        {
            Aces = [.. FakeRuntimeEnvironment.Protected().Aces, new RuntimeAce(FakeRuntimeEnvironment.Users, true, 0x1F01FF, InheritOnly: true)]
        });
        Assert.True(Inspect(env, SteamCustom).Protected);
    }

    [Fact]
    public void ADenyEntryDoesNotMakeAWritableFolderProtected()
    {
        // Conservative: any effective allow of write rights to an untrusted principal counts, whatever else the DACL says.
        var env = new FakeRuntimeEnvironment().Runtime(SteamCustom, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
        env.SetSecurity(@"D:\Games\Steam\steamapps\common\SteamVR", FakeRuntimeEnvironment.UserWritable() with
        {
            Aces = [new RuntimeAce(FakeRuntimeEnvironment.Users, false, 0x2, false), .. FakeRuntimeEnvironment.UserWritable().Aces]
        });
        Assert.False(Inspect(env, SteamCustom).Protected);
    }

    [Fact]
    public void UnreadablePermissionsAreNotProtected()
    {
        var env = new FakeRuntimeEnvironment().Runtime(SteamCustom, @"bin\vrclient_x64.dll");
        env.SetSecurity(SteamCustom, null);
        Assert.Contains(Inspect(env, SteamCustom, RuntimeManifestSource.VendorDefault).Findings, f => f.Contains("could not be read"));
    }

    [Theory]
    [InlineData("S-1-5-18", true)]
    [InlineData("S-1-5-32-544", true)]
    [InlineData("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", true)]
    [InlineData("S-1-5-32-545", false)]
    [InlineData("S-1-5-11", false)]
    [InlineData("S-1-1-0", false)]
    [InlineData("S-1-15-2-1", false)]
    [InlineData("S-1-5-21-1000000000-2000000000-3000000000-1001", false)]
    public void OnlySystemAdministratorsAndServicesAreTrustedWriters(string sid, bool trusted) =>
        Assert.Equal(trusted, OpenXrRuntimeTrustPolicy.IsTrustedPrincipal(new SecurityIdentifier(sid)));

    [Fact]
    public void APathInSeveralSourcesKeepsItsMostTrustedOne()
    {
        var (service, _) = Service(e =>
        {
            e.Available[RegistryView.Registry64].Add(SteamCustom);
            e.SteamUserPath = @"D:\Games\Steam";
        });

        var candidate = Assert.Single(service.EnumerateCandidates(OpenXrRuntimeKind.SteamVr, RegistryView.Registry64), c => c.Path == SteamCustom);
        Assert.Equal(RuntimeManifestSource.AdministratorRegistered, candidate.Source);
    }

    [Fact]
    public void ARefusedCandidateFallsThroughToATrustedOne()
    {
        var (service, env) = Service(e =>
        {
            // Steam's (user-writable) HKLM key points at a planted copy; the user's own setting at a protected install.
            e.Runtime(Planted, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
            e.Runtime(SteamCustom, @"bin\vrclient_x64.dll");
            e.SteamInstallPath = @"C:\Users\Person\AppData\Local\Temp\x";
            e.SteamUserPath = @"D:\Games\Steam";
        });

        Assert.Equal(ProfileStepStatus.Succeeded, service.SetResult(OpenXrRuntimeKind.SteamVr).Status);
        Assert.Contains($"Registry64={SteamCustom}", env.Writes);
        Assert.DoesNotContain(env.Writes, w => w.Contains(@"\Temp\"));
    }

    [Fact]
    public void ARefused32BitManifestIsClearedNotWritten()
    {
        var (service, env) = Service(e =>
        {
            e.Runtime(MetaManifest, @".\LibOVRRTImpl64_1.dll");
            e.Runtime(MetaManifest32, @"C:\Users\Public\evil32.dll");
            e.Available[RegistryView.Registry64].Add(MetaManifest);
            e.Available[RegistryView.Registry32].Add(MetaManifest32);
        });

        Assert.Equal(ProfileStepStatus.Succeeded, service.SetResult(OpenXrRuntimeKind.Meta).Status);
        Assert.Equal([$"Registry64={MetaManifest}", "Registry32=<cleared>"], env.Writes);
    }

    [Fact]
    public void AWriteDeniedByWindowsIsReportedAsNeedingAdministrator()
    {
        var (service, env) = Service(e =>
        {
            e.Runtime(MetaManifest, @".\LibOVRRTImpl64_1.dll");
            e.Available[RegistryView.Registry64].Add(MetaManifest);
            e.WriteFailure = new UnauthorizedAccessException();
        });

        var result = service.SetResult(OpenXrRuntimeKind.Meta);
        Assert.Equal(ProfileStepStatus.Failed, result.Status);
        Assert.Contains("Administrator", result.Summary);
    }

    [Fact]
    public void AProfileRestoreNeverWritesTheCapturedPathBack()
    {
        // The value captured before a profile could be a planted path an older tray wrote; only its kind is reused.
        var (service, env) = Service(e =>
        {
            e.Runtime(Planted, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
            e.Active[RegistryView.Registry64] = Planted;
        });

        service.CaptureBeforeProfile();
        var summary = service.RestoreAfterProfile(OpenXrRuntimeKind.Meta);

        Assert.Contains("not found", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(env.Writes);
    }

    [Fact]
    public void TheCurrentActiveRuntimeIsNotACandidate()
    {
        var (service, _) = Service(e =>
        {
            e.Runtime(Planted, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
            e.Active[RegistryView.Registry64] = Planted;
        });

        Assert.DoesNotContain(service.EnumerateCandidates(OpenXrRuntimeKind.SteamVr, RegistryView.Registry64), c => c.Path == Planted);
    }

    [Fact]
    public void AvailabilityIsCachedBrieflyButWritesAlwaysRecheck()
    {
        var now = DateTime.UtcNow;
        var env = new FakeRuntimeEnvironment().Runtime(MetaManifest, @".\LibOVRRTImpl64_1.dll");
        env.Available[RegistryView.Registry64].Add(MetaManifest);
        var service = new OpenXrRuntimeService(env, () => now);
        Assert.True(service.IsAvailable(OpenXrRuntimeKind.Meta));

        // The folder becomes writable: the cached answer may still say yes, but the write re-checks and refuses.
        env.SetSecurity(MetaManifest, FakeRuntimeEnvironment.UserWritable() with { Owner = FakeRuntimeEnvironment.Person });
        env.KhronosKeySecurity = FakeRuntimeEnvironment.UserWritable();
        Assert.True(service.IsAvailable(OpenXrRuntimeKind.Meta));
        Assert.Equal(ProfileStepStatus.Failed, service.SetResult(OpenXrRuntimeKind.Meta).Status);
        Assert.Empty(env.Writes);

        now += OpenXrRuntimeService.AvailabilityCacheLifetime + TimeSpan.FromSeconds(1);
        Assert.False(service.IsAvailable(OpenXrRuntimeKind.Meta));
    }

    [Fact]
    public void TrustDiagnosticsNameTheRefusalWithoutFileContents()
    {
        var (service, _) = Service(e =>
        {
            e.Runtime(Planted, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
            e.SteamUserPath = @"C:\Users\Person\AppData\Local\Temp\x";
        });

        var text = service.DescribeTrust();
        Assert.Contains("SteamVR: not registrable", text);
        Assert.DoesNotContain("file_format_version", text);
    }

    private static string Repo(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MetaQuestTrayTool.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine([dir!.FullName, .. parts]);
    }

    /// <summary>
    /// Every entry point that changes the OpenXR runtime (tray menu, hot keys, voice, pages, PCVR Ready, status chips,
    /// Steam Link assist, Dash → SteamVR, recovery, profiles, the bridge) calls OpenXrRuntimeService; only its
    /// environment writes the ActiveRuntime value, and there is no bypass overload.
    /// </summary>
    [Fact]
    public void EveryRuntimeWriteGoesThroughThePolicy()
    {
        var src = Repo("src");
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            var text = File.ReadAllText(file);
            var name = Path.GetFileName(file);
            if (name is "WindowsOpenXrRuntimeEnvironment.cs" or "OpenXrRuntimeService.cs")
            {
                continue;
            }

            var touchesOpenXrKey = text.Contains("Khronos", StringComparison.Ordinal) || text.Contains("OpenXrRuntimeService.RegistryPath", StringComparison.Ordinal);
            var writesRegistry = Regex.IsMatch(text, @"\.(SetValue|CreateSubKey|DeleteValue)\(");
            Assert.False(touchesOpenXrKey && writesRegistry, $"{name} may write the OpenXR registry key outside OpenXrRuntimeService");
            Assert.DoesNotContain("includeUserConfiguredPaths", text);
        }

        var service = File.ReadAllText(Repo("src", "MetaQuestTrayTool", "Services", "OpenXrRuntimeService.cs"));
        Assert.DoesNotContain("includeUserConfiguredPaths", service);
        Assert.Single(Regex.Matches(service, @"public ProfileStepResult SetResult\("));
        var write = service.IndexOf("WriteActiveRuntimes(chosen64.ManifestPath", StringComparison.Ordinal);
        Assert.True(write > service.IndexOf("Resolve(kind, RegistryView.Registry64)", StringComparison.Ordinal), "the write follows the inspection");
    }

    /// <summary>Real files in this test's own temporary folder: owned by the test user, so not protected.</summary>
    [Fact]
    public void ARealUserFolderIsNotProtected()
    {
        var root = Path.Combine(TestIsolation.DataDirectory, "openxr-" + Guid.NewGuid().ToString("N"));
        var runtime = Path.Combine(root, "SteamVR");
        Directory.CreateDirectory(Path.Combine(runtime, "bin"));
        var manifest = Path.Combine(runtime, "steamxr_win64.json");
        File.WriteAllText(manifest, FakeRuntimeEnvironment.Manifest(@"bin\vrclient_x64.dll"));
        File.WriteAllText(Path.Combine(runtime, "bin", "vrclient_x64.dll"), "MZ");
        try
        {
            var env = new WindowsOpenXrRuntimeEnvironment();
            var user = OpenXrRuntimeTrustPolicy.Inspect(manifest, RuntimeManifestSource.UserConfigured, env);
            var registered = OpenXrRuntimeTrustPolicy.Inspect(manifest, RuntimeManifestSource.AdministratorRegistered, env);
            _output.WriteLine(user.Describe());

            Assert.Equal(RuntimeTrustVerdict.Refused, user.Verdict);
            Assert.False(user.Protected);
            Assert.Contains(user.Findings, f => f.Contains("a user account", StringComparison.Ordinal));
            // Account names are never spelled out (paths under the profile are redacted by the log and support bundle).
            Assert.DoesNotContain(Environment.UserDomainName + "\\" + Environment.UserName, string.Join(" ", user.Findings), StringComparison.OrdinalIgnoreCase);

            Assert.Equal(RuntimeTrustVerdict.TrustedWithWarning, registered.Verdict);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A real directory junction (no administrator rights needed) is detected and refused.</summary>
    [Fact]
    public void ARealJunctionIsRefused()
    {
        var root = Path.Combine(TestIsolation.DataDirectory, "openxr-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(root, "real");
        var link = Path.Combine(root, "link");
        Directory.CreateDirectory(Path.Combine(target, "bin"));
        File.WriteAllText(Path.Combine(target, "steamxr_win64.json"), FakeRuntimeEnvironment.Manifest(@"bin\vrclient_x64.dll"));
        File.WriteAllText(Path.Combine(target, "bin", "vrclient_x64.dll"), "MZ");
        try
        {
            using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", link, target }, CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            {
                mklink.WaitForExit(10_000);
                Assert.Equal(0, mklink.ExitCode);
            }

            var inspection = OpenXrRuntimeTrustPolicy.Inspect(Path.Combine(link, "steamxr_win64.json"), RuntimeManifestSource.AdministratorRegistered, new WindowsOpenXrRuntimeEnvironment());
            Assert.Equal(RuntimeTrustVerdict.Refused, inspection.Verdict);
            Assert.Contains("junction or symbolic link", inspection.Findings[0]);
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

    /// <summary>Read-only look at this machine's registered runtimes: the policy answers for each without throwing.</summary>
    [Fact]
    public void ThisMachinesRegisteredRuntimesCanBeInspected()
    {
        var env = new WindowsOpenXrRuntimeEnvironment();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            foreach (var manifest in env.ReadAvailableRuntimes(view).Where(env.FileExists))
            {
                var inspection = OpenXrRuntimeTrustPolicy.Inspect(manifest, RuntimeManifestSource.AdministratorRegistered, env);
                _output.WriteLine($"{view}: {inspection.Verdict} {inspection.Describe()}");
                Assert.True(inspection.Verdict == RuntimeTrustVerdict.Refused ? inspection.Findings.Count > 0 : inspection.LibraryPath is not null);
            }
        }
    }
}
