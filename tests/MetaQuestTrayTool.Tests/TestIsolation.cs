using System.Runtime.CompilerServices;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Safety net (TST-004): before any test touches AppPaths, every application path is redirected to a temporary
/// folder, so a test that reaches settings, logs, or recovery files can never overwrite the developer's real
/// %AppData%\MetaQuestTrayTool.
/// </summary>
internal static class TestIsolation
{
    public static string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "mqt-tests-" + Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));

    [ModuleInitializer]
    internal static void Initialize() => Environment.SetEnvironmentVariable(AppPaths.DataDirectoryVariable, DataDirectory);
}

public class TestIsolationTests
{
    [Fact]
    public void TestsNeverUseTheRealAppDataFolder()
    {
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MetaQuestTrayTool");
        Assert.True(AppPaths.IsDataDirectoryOverridden);
        Assert.NotEqual(real, AppPaths.AppDataDirectory, StringComparer.OrdinalIgnoreCase);
        Assert.StartsWith(Path.GetTempPath(), AppPaths.SettingsFile, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(Path.GetTempPath(), AppPaths.PropertyRecoveryFile, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null, @"C:\Users\u\AppData\Roaming\MetaQuestTrayTool")]
    [InlineData("", @"C:\Users\u\AppData\Roaming\MetaQuestTrayTool")]
    [InlineData(@"relative\dir",@"C:\Users\u\AppData\Roaming\MetaQuestTrayTool")]
    [InlineData(@"D:\mqt-dev", @"D:\mqt-dev")]
    [InlineData(@"  D:\mqt-dev\..\mqt-iso  ", @"D:\mqt-iso")]
    public void OnlyAnAbsoluteOverrideReplacesTheDefault(string? value, string expected)
    {
        Assert.Equal(expected, AppPaths.ResolveDataDirectory(value, @"C:\Users\u\AppData\Roaming"));
    }
}
