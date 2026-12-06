namespace MetaQuestTrayTool.Bridge.Security;

public static class InstallerActivity
{
    public const string UpgradeGateName = @"Global\MetaQuestTrayTool.Setup.Upgrade";
    public const string RecoveryWorkName = @"Global\MetaQuestTrayTool.Recovery.Work";

    public static bool UpgradeInProgress => Exists(UpgradeGateName);
    public static bool RecoveryInProgress => Exists(RecoveryWorkName);

    public static Mutex? TryBeginRecoveryWork()
    {
        if (UpgradeInProgress)
            return null;

        var marker = new Mutex(false, RecoveryWorkName);
        if (!UpgradeInProgress)
            return marker;

        marker.Dispose();
        return null;
    }

    private static bool Exists(string name)
    {
        try
        {
            using var marker = Mutex.OpenExisting(name);
            return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // A marker owned by an elevated or different user can still block these operations.
            return true;
        }
    }
}
