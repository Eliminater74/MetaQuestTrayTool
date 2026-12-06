using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

public sealed class PcvrGameProfileTransactionTests : IDisposable
{
    private const string GameKey = "steam:1234";
    private static readonly Guid Original = Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid Preferred = Guid.Parse("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Guid UserSelected = Guid.Parse("a1841308-3541-4fab-bc81-f71556f20b4a");
    private readonly Guid _session = Guid.NewGuid();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "pcvr-plan-" + Guid.NewGuid().ToString("N"));
    private readonly FakePower _power = new();

    private string Journal => Path.Combine(_directory, "recovery.json");

    [Fact]
    public void WritesOriginalBeforeSwitchingAndRestoresItWhenSessionEnds()
    {
        var transaction = Create();
        _power.BeforeWrite = requested =>
        {
            if (requested == Preferred)
                Assert.Contains(Original.ToString("D"), File.ReadAllText(Journal));
        };

        var applied = transaction.Begin(_session, Profile(), GameKey);

        Assert.Equal(PcvrGameProfileStatus.Applied, applied.Status);
        Assert.True(applied.RecoveryPending);
        Assert.Equal(GameKey, transaction.PendingGameKey);
        Assert.Equal(Preferred, _power.Active);

        var restored = transaction.Restore(_session);

        Assert.Equal(PcvrGameProfileStatus.Restored, restored.Status);
        Assert.False(restored.RecoveryPending);
        Assert.Equal(new[] { Preferred, Original }, _power.Writes);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void RestartRecoversTheOwnedPlanWithoutUsingGlobalFallback()
    {
        Assert.Equal(PcvrGameProfileStatus.Applied, Create().Begin(_session, Profile(), GameKey).Status);

        var restarted = Create();
        Assert.True(restarted.HasPendingRecovery);
        Assert.Equal(GameKey, restarted.PendingGameKey);
        Assert.Equal(PcvrGameProfileStatus.Restored, restarted.Recover().Status);
        Assert.False(restarted.HasPendingRecovery);
        Assert.Equal(Original, _power.Active);
    }

    [Fact]
    public void RestartHasTheLatestConfirmedProcessIdentity()
    {
        var transaction = Create();
        Assert.Equal(PcvrGameProfileStatus.Applied, transaction.Begin(_session, Profile(), GameKey).Status);
        var started = new DateTimeOffset(2026, 12, 5, 19, 0, 0, TimeSpan.Zero);

        Assert.False(transaction.RecordProcess(Guid.NewGuid(), 21, started));
        Assert.False(transaction.RecordProcess(_session, 0, started));
        Assert.True(transaction.RecordProcess(_session, 21, started));
        Assert.True(transaction.RecordProcess(_session, 42, started.AddSeconds(2)));

        Assert.Equal(new PcvrGameProfileProcess(42, started.AddSeconds(2)), Create().PendingProcess);
    }

    [Fact]
    public void InterruptedPreparationDoesNotOwnAPlanChosenByTheUser()
    {
        string? preparedJournal = null;
        var result = Create().Begin(_session, Profile(), GameKey, () =>
        {
            preparedJournal = File.ReadAllText(Journal);
            return false;
        });
        Assert.Equal(PcvrGameProfileStatus.Unavailable, result.Status);
        Assert.Empty(_power.Writes);
        File.WriteAllText(Journal, Assert.IsType<string>(preparedJournal));
        _power.Active = Preferred;
        var restarted = Create();
        Assert.Null(restarted.PendingLaunchSince);
        Assert.Equal(PcvrGameProfileStatus.NoChange, restarted.Recover().Status);
        Assert.Equal(Preferred, _power.Active);
        Assert.Empty(_power.Writes);
    }

    [Fact]
    public void DispatchTimeSurvivesRestartBeforeAnyGameProcessAppears()
    {
        var transaction = Create();
        Assert.Equal(PcvrGameProfileStatus.Applied, transaction.Begin(_session, Profile(), GameKey).Status);
        var before = DateTimeOffset.UtcNow;
        Assert.False(transaction.RecordDispatch(Guid.NewGuid()));
        Assert.True(transaction.RecordDispatch(_session));
        var restarted = Create();
        Assert.Null(restarted.PendingProcess);
        Assert.InRange(Assert.IsType<DateTimeOffset>(restarted.PendingLaunchSince), before, DateTimeOffset.UtcNow);
    }

    [Fact]
    public void LastMomentRestoreConflictKeepsTheJournalAndCanBeRetried()
    {
        Assert.Equal(PcvrGameProfileStatus.Applied, Create().Begin(_session, Profile(), GameKey).Status);
        var restarted = Create();
        var waiting = restarted.Recover(canRestore: () => false);
        Assert.Equal(PcvrGameProfileStatus.Deferred, waiting.Status);
        Assert.True(waiting.RecoveryPending);
        Assert.Equal(new[] { Preferred }, _power.Writes);
        Assert.Equal(PcvrGameProfileStatus.Restored, restarted.Recover(canRestore: () => true).Status);
        Assert.Equal(new[] { Preferred, Original }, _power.Writes);
    }

    [Fact]
    public async Task PendingRecoveryReadDoesNotWaitOnAPowerOperation()
    {
        var transaction = Create();
        using var mutationStarted = new ManualResetEventSlim();
        using var releaseMutation = new ManualResetEventSlim();
        _power.BeforeWrite = _ =>
        {
            mutationStarted.Set();
            releaseMutation.Wait(TimeSpan.FromSeconds(10));
        };
        var apply = Task.Run(() => transaction.Begin(_session, Profile(), GameKey));
        try
        {
            Assert.True(mutationStarted.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(await Task.Run(() => transaction.HasPendingRecovery).WaitAsync(TimeSpan.FromSeconds(2)));
        }
        finally
        {
            releaseMutation.Set();
            await apply;
        }
    }

    [Fact]
    public void RestartPreservesAnUnrelatedPowerPlanChange()
    {
        Create().Begin(_session, Profile(), GameKey);
        _power.Active = UserSelected;
        var restarted = Create();

        Assert.Equal(PcvrGameProfileStatus.PreservedUserChange, restarted.Recover().Status);
        Assert.Equal(UserSelected, _power.Active);
        Assert.Equal(new[] { Preferred }, _power.Writes);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void AnotherSessionCannotTakeOrReleaseTheExistingLease()
    {
        var transaction = Create();
        transaction.Begin(_session, Profile(), GameKey);
        var otherSession = Guid.NewGuid();

        Assert.Equal(PcvrGameProfileStatus.Unavailable, transaction.Begin(otherSession, Profile(), "steam:5678").Status);
        Assert.Equal(PcvrGameProfileStatus.Unavailable, transaction.Restore(otherSession).Status);
        Assert.Equal(Preferred, _power.Active);
        Assert.True(transaction.HasPendingRecovery);
        Assert.Equal(PcvrGameProfileStatus.Restored, transaction.Restore(_session).Status);
    }

    [Fact]
    public void AlreadyActivePlanDoesNotCreateRestorationOwnership()
    {
        _power.Active = Preferred;
        var transaction = Create();

        Assert.Equal(PcvrGameProfileStatus.NoChange, transaction.Begin(_session, Profile(), GameKey).Status);
        Assert.Equal(PcvrGameProfileStatus.NoChange, transaction.Restore(_session).Status);
        Assert.Empty(_power.Writes);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void SelectingOriginalDuringTheSessionDoesNotTriggerAnotherWrite()
    {
        var transaction = Create();
        transaction.Begin(_session, Profile(), GameKey);
        _power.Active = Original;

        Assert.Equal(PcvrGameProfileStatus.NoChange, transaction.Restore(_session).Status);
        Assert.Equal(new[] { Preferred }, _power.Writes);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void SelectingAnotherPlanBeforeApplyPreservesThatChoice()
    {
        _power.OnList = () =>
        {
            if (File.Exists(Journal))
                _power.Active = UserSelected;
        };

        Assert.Equal(PcvrGameProfileStatus.Unavailable, Create().Begin(_session, Profile(), GameKey).Status);
        Assert.Empty(_power.Writes);
        Assert.Equal(UserSelected, _power.Active);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void WinningUserSelectionWhilePreparingRestoreIsPreserved()
    {
        var transaction = Create();
        transaction.Begin(_session, Profile(), GameKey);
        var restoredReads = 0;
        _power.OnList = () =>
        {
            if (++restoredReads == 2)
                _power.Active = UserSelected;
        };

        Assert.Equal(PcvrGameProfileStatus.PreservedUserChange, transaction.Restore(_session).Status);
        Assert.Equal(new[] { Preferred }, _power.Writes);
        Assert.Equal(UserSelected, _power.Active);
    }

    [Fact]
    public void ApplyFailureWithACompletedWriteRollsBackBeforeLaunch()
    {
        _power.AfterWrite = requested =>
        {
            if (requested == Preferred)
                throw new IOException("Synthetic response failure");
        };

        var result = Create().Begin(_session, Profile(), GameKey);

        Assert.Equal(PcvrGameProfileStatus.Failed, result.Status);
        Assert.False(result.RecoveryPending);
        Assert.Equal(new[] { Preferred, Original }, _power.Writes);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void FailedRestoreRetainsTheJournalForLaterRecovery()
    {
        var transaction = Create();
        transaction.Begin(_session, Profile(), GameKey);
        _power.BeforeWrite = _ => throw new IOException("Synthetic refusal");

        Assert.Equal(PcvrGameProfileStatus.Failed, transaction.Restore(_session).Status);
        Assert.True(transaction.HasPendingRecovery);
        Assert.Equal(Preferred, _power.Active);
        _power.BeforeWrite = null;
        Assert.Equal(PcvrGameProfileStatus.Restored, Create().Recover().Status);
    }

    [Fact]
    public void MissingOriginalPlanIsNeverReplacedWithAConfiguredDefault()
    {
        var transaction = Create();
        transaction.Begin(_session, Profile(), GameKey);
        _power.Available.Remove(Original);

        Assert.Equal(PcvrGameProfileStatus.Failed, transaction.Restore(_session).Status);
        Assert.True(transaction.HasPendingRecovery);
        Assert.Equal(new[] { Preferred }, _power.Writes);
    }

    [Fact]
    public void LegacyAutomationOrElevatedTrayDoesNotReceiveGamePlanWrites()
    {
        Assert.Equal(PcvrGameProfileStatus.Unavailable, Create(legacyEnabled: true).Begin(_session, Profile(), GameKey).Status);
        Assert.Equal(PcvrGameProfileStatus.Unavailable, Create(writesAllowed: false).Begin(_session, Profile(), GameKey).Status);
        Assert.Empty(_power.Writes);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void ElevatedTrayLeavesPendingRecoveryForTheUnelevatedTray()
    {
        Create().Begin(_session, Profile(), GameKey);

        var result = Create(writesAllowed: false).Recover();

        Assert.Equal(PcvrGameProfileStatus.Unavailable, result.Status);
        Assert.True(result.RecoveryPending);
        Assert.Equal(new[] { Preferred }, _power.Writes);
        Assert.Equal(PcvrGameProfileStatus.Restored, Create().Recover().Status);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{ malformed")]
    [InlineData("{\"Version\":1,\"Version\":1}")]
    public void MalformedRecoveryStateBlocksWritesAndIsRetained(string text)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Journal, text);
        var transaction = Create();

        Assert.Equal(PcvrGameProfileStatus.Failed, transaction.Recover().Status);
        Assert.Equal(PcvrGameProfileStatus.Failed, transaction.Begin(_session, Profile(), GameKey).Status);
        Assert.True(transaction.HasPendingRecovery);
        Assert.Null(transaction.PendingGameKey);
        Assert.Empty(_power.Writes);
        Assert.Equal(text, File.ReadAllText(Journal));
    }

    [Fact]
    public void AdditionalOrDuplicateJournalFieldsAreRejectedBeforeAnyRecoveryWrite()
    {
        Create().Begin(_session, Profile(), GameKey);
        var valid = File.ReadAllText(Journal);
        foreach (var prefix in new[] { "\"Version\":1,", "\"Command\":\"synthetic unexpected field\"," })
        {
            File.WriteAllText(Journal, valid.Insert(1, prefix));
            Assert.Equal(PcvrGameProfileStatus.Failed, Create().Recover().Status);
        }

        Assert.Equal(new[] { Preferred }, _power.Writes);
    }

    [Fact]
    public void UnwritableJournalPreventsAnyPlanWrite()
    {
        Directory.CreateDirectory(_directory);
        Directory.CreateDirectory(Journal + ".tmp");

        var result = Create().Begin(_session, Profile(), GameKey);

        Assert.Equal(PcvrGameProfileStatus.Failed, result.Status);
        Assert.Empty(_power.Writes);
        Assert.False(File.Exists(Journal));
    }

    [Fact]
    public void UnsupportedOrUnconfiguredPlanDoesNotSwitch()
    {
        var transaction = Create();
        Assert.Equal(PcvrGameProfileStatus.NoChange, transaction.Begin(_session, new GameProfile(), GameKey).Status);
        Assert.Equal(PcvrGameProfileStatus.Unavailable, transaction.Begin(_session,
            new GameProfile { PowerPlanGuid = Guid.NewGuid() }, GameKey).Status);
        Assert.Empty(_power.Writes);
    }

    [Fact]
    public void LegacyProfileKeepsExplicitGamePowerPlanWhenCopied()
    {
        var profile = new GameProfile();
        Assert.NotEqual(Guid.Empty, profile.LibraryId);
        Assert.Null(profile.PowerPlanGuid);
        var saved = Profile();
        profile.CopyFrom(saved.Clone());
        Assert.Equal(saved.LibraryId, profile.LibraryId);
        Assert.Equal(Preferred, profile.PowerPlanGuid);
    }

    private PcvrGameProfileTransaction Create(bool legacyEnabled = false, bool writesAllowed = true) =>
        new(_power.ListPlans, _power.SetActivePlan, Journal, () => legacyEnabled, () => writesAllowed);

    private static GameProfile Profile() => new() { PowerPlanGuid = Preferred };

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private sealed class FakePower
    {
        public Guid Active { get; set; } = Original;
        public List<Guid> Available { get; } = [Original, Preferred, UserSelected];
        public List<Guid> Writes { get; } = [];
        public Action? OnList { get; set; }
        public Action<Guid>? BeforeWrite { get; set; }
        public Action<Guid>? AfterWrite { get; set; }

        public IReadOnlyList<PowerPlanInfo> ListPlans()
        {
            OnList?.Invoke();
            return Available.Select(id => new PowerPlanInfo { Guid = id, Name = id.ToString("D"), IsActive = id == Active }).ToArray();
        }

        public void SetActivePlan(Guid requested)
        {
            BeforeWrite?.Invoke(requested);
            Writes.Add(requested);
            Active = requested;
            AfterWrite?.Invoke(requested);
        }
    }
}
