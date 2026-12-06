using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

public sealed class InstallerShutdownTests
{
    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void ActiveSessionsAndCompanionWorkVetoShutdownBeforeRestoration(
        bool vr, bool game, bool recovery, bool mutation)
    {
        var context = new UpdateInstallContext { PcvrSessionActive = vr, GameProfileActive = game };
        Assert.False(UpdateService.TryPrepareInstallerShutdown(context, recovery, mutation,
            () => throw new InvalidOperationException("A blocked update must leave the power plan alone."), out var reason));
        Assert.NotEmpty(reason);
    }

    [Fact]
    public void PendingPowerPlanMustRestoreBeforeSetupCanCloseTheTray()
    {
        var restorationChecks = 0;
        bool FinishRestoration() => ++restorationChecks == 2;

        Assert.False(UpdateService.TryPrepareInstallerShutdown(new(), false, false, FinishRestoration, out var blocked));
        Assert.Contains("power-plan restoration", blocked);
        Assert.True(UpdateService.TryPrepareInstallerShutdown(new(), false, false, FinishRestoration, out var ready));
        Assert.Empty(ready);
    }
}
