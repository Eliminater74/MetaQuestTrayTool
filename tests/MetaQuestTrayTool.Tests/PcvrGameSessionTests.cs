using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using System.IO;

namespace MetaQuestTrayTool.Tests;

public sealed class PcvrGameSessionTests
{
    private static readonly PcvrGameSessionTarget First = new("steam:10", new LibraryGame { Name = "First", Platform = GamePlatform.Steam });
    private static readonly PcvrGameSessionTarget Second = new("meta:second", new LibraryGame { Name = "Second", Platform = GamePlatform.Meta });

    [Fact]
    public void ExplicitRequestAndAlreadyRunningChecksPrecedeDispatch()
    {
        var fixture = new Fixture();
        fixture.Tick(First);
        Assert.Equal(PcvrGameSessionStage.Running, fixture.Manager.Current!.Stage);
        Assert.False(fixture.Manager.RequestLaunch(First, null));
        Assert.Equal(0, fixture.Dispatches);
        Assert.False(fixture.Manager.RequestLaunch(Second, new GameProfile()));
    }

    [Fact]
    public void AnActivePersonalProfileRefusesAManagedLaunchBeforeAnyChange()
    {
        // One profiled game at a time: a personal profile that is already applied keeps the PC configuration.
        var fixture = new Fixture();
        Assert.True(fixture.Manager.RequestLaunch(First, new GameProfile()));
        fixture.Manager.Advance(DateTimeOffset.UnixEpoch.AddSeconds(5), [], legacyActive: true);

        Assert.Equal(PcvrGameSessionStage.Failed, fixture.Manager.Current!.Stage);
        Assert.Contains("profile owns the current PC configuration", fixture.Manager.Current.Detail);
        Assert.Equal(0, fixture.Preparations);
        Assert.Equal(0, fixture.Dispatches);
        Assert.Equal(0, fixture.Restores);
    }

    [Fact]
    public void CancelPendingRequestNeverDispatchesOrApplies()
    {
        var fixture = new Fixture();
        Assert.True(fixture.Manager.RequestLaunch(First, new GameProfile()));
        Assert.False(fixture.Manager.RequestLaunch(First, null));
        Assert.True(fixture.Manager.Cancel(fixture.Manager.Current!.Id));
        fixture.Tick();
        Assert.Equal(PcvrGameSessionStage.Interrupted, fixture.Manager.Current!.Stage);
        Assert.Equal(0, fixture.Dispatches);
        Assert.Equal(0, fixture.Preparations);
    }

    [Fact]
    public void FailedProfilePreparationRollsBackAndBlocksDispatch()
    {
        var fixture = new Fixture { Preparation = new(false, "Profile write failed") };
        Assert.True(fixture.Manager.RequestLaunch(First, new GameProfile()));
        fixture.Tick();
        Assert.Equal(PcvrGameSessionStage.Failed, fixture.Manager.Current!.Stage);
        Assert.Equal(1, fixture.Restores);
        Assert.Equal(0, fixture.Dispatches);
    }

    [Fact]
    public void LaunchWaitsForGameAndHoldsLeaseAcrossOverlappingGames()
    {
        var fixture = new Fixture();
        Assert.True(fixture.Manager.RequestLaunch(First, new GameProfile()));
        fixture.Tick();
        Assert.Equal(PcvrGameSessionStage.Launching, fixture.Manager.Current!.Stage);
        Assert.False(fixture.Manager.Cancel(fixture.Manager.Current.Id));
        fixture.Tick(First);
        Assert.Equal(PcvrGameSessionStage.Running, fixture.Manager.Current!.Stage);
        fixture.Tick(Second);
        fixture.Tick(Second);
        Assert.Equal(0, fixture.Restores);
        fixture.Tick();
        fixture.Tick();
        Assert.Equal(PcvrGameSessionStage.Completed, fixture.Manager.Current!.Stage);
        Assert.Equal(1, fixture.Restores);
    }

    [Fact]
    public void NoProfileRequestNeverCallsProfileBackend()
    {
        var fixture = new Fixture();
        Assert.True(fixture.Manager.RequestLaunch(First, null));
        fixture.Tick();
        fixture.Tick(First);
        fixture.Tick();
        fixture.Tick();
        Assert.Equal(0, fixture.Preparations);
        Assert.Equal(0, fixture.Restores);
        Assert.Equal(1, fixture.Dispatches);
    }

    [Fact]
    public void StreamLossKeepsPreparedSettingsUntilObservationRecovers()
    {
        var fixture = new Fixture();
        Assert.True(fixture.Manager.RequestLaunch(First, new GameProfile()));
        fixture.Tick();
        fixture.Manager.Advance(DateTimeOffset.UnixEpoch.AddMinutes(2), [], false, observationCertain: false);
        Assert.Equal(PcvrGameSessionStage.Launching, fixture.Manager.Current!.Stage);
        Assert.Contains("interrupted", fixture.Manager.Current.Detail);
        Assert.Equal(0, fixture.Restores);
        fixture.Manager.Advance(DateTimeOffset.UnixEpoch.AddMinutes(3), [], false);
        Assert.Equal(PcvrGameSessionStage.Failed, fixture.Manager.Current!.Stage);
        Assert.Equal(1, fixture.Restores);
    }

    [Fact]
    public void CancelDuringPreparationRestoresAndNeverDispatches()
    {
        PcvrGameSessionManager? manager = null;
        var restores = 0;
        manager = new(_ => new(true, "Ready"), _ => throw new Exception("Cancelled launch reached dispatch"),
            (id, _, _) =>
            {
                Assert.Equal(PcvrGameSessionStage.PreparingProfile, manager!.Current!.Stage);
                Assert.True(manager.Cancel(id));
                return new(true, "Prepared");
            }, _ => { restores++; return "Restored"; });
        Assert.True(manager.RequestLaunch(First, new GameProfile()));
        manager.Advance(DateTimeOffset.UnixEpoch, [], false);
        Assert.Equal(PcvrGameSessionStage.RestoringProfile, manager.Current!.Stage);
        manager.Advance(DateTimeOffset.UnixEpoch.AddSeconds(5), [], false);
        Assert.Equal(PcvrGameSessionStage.Interrupted, manager.Current!.Stage);
        Assert.Equal(1, restores);
    }

    [Fact]
    public void LaunchTimeoutWhileAnotherGameIsActiveDefersProfileRestore()
    {
        var fixture = new Fixture();
        Assert.True(fixture.Manager.RequestLaunch(First, new GameProfile()));
        fixture.Tick();
        fixture.Manager.Advance(DateTimeOffset.UnixEpoch.AddMinutes(2), [Second], false);
        Assert.Equal(0, fixture.Restores);
        Assert.Equal(PcvrGameSessionStage.Launching, fixture.Manager.Current!.Stage);
        fixture.Manager.Advance(DateTimeOffset.UnixEpoch.AddMinutes(3), [], false);
        Assert.Equal(1, fixture.Restores);
    }

    [Fact]
    public void FirstIdleObservationAfterUncertainHandoffDoesNotRestore()
    {
        var fixture = new Fixture();
        Assert.True(fixture.Manager.RequestLaunch(First, new GameProfile()));
        fixture.Tick();
        fixture.Tick(First);
        fixture.Manager.Advance(DateTimeOffset.UnixEpoch.AddSeconds(15), [], false, observationCertain: false);
        fixture.Manager.Advance(DateTimeOffset.UnixEpoch.AddMinutes(2), [], false);
        Assert.Equal(0, fixture.Restores);
        fixture.Manager.Advance(DateTimeOffset.UnixEpoch.AddMinutes(2).AddSeconds(5), [], false);
        Assert.Equal(1, fixture.Restores);
    }

    [Fact]
    public void UnconfirmedPowerWriteLeavesRecoveryOwnershipToTheJournal()
    {
        var fixture = new Fixture { Preparation = new(false, "Power write timed out", RetainForRecovery: true) };
        Assert.True(fixture.Manager.RequestLaunch(First, new GameProfile()));
        fixture.Tick();
        Assert.Equal(PcvrGameSessionStage.Failed, fixture.Manager.Current!.Stage);
        Assert.Equal(0, fixture.Dispatches);
        Assert.Equal(0, fixture.Restores);
    }

    [Fact]
    public void AssociationRequiresExplicitPolicyAndRejectsStaleConfirmations()
    {
        var id = Guid.NewGuid();
        var associated = new PcvrLibraryPreference(ProfileId: id);
        Assert.Equal(PcvrGameProfileMode.Never, associated.EffectiveMode);
        Assert.True(associated.Accepts(PcvrGameLaunchChoice.Default, null));
        Assert.False(associated.Accepts(PcvrGameLaunchChoice.WithProfile, id));
        var ask = associated with { Mode = PcvrGameProfileMode.Ask };
        Assert.False(ask.Accepts(PcvrGameLaunchChoice.Default, null));
        Assert.False(ask.Accepts(PcvrGameLaunchChoice.WithProfile, Guid.NewGuid()));
        Assert.True(ask.Accepts(PcvrGameLaunchChoice.WithoutProfile, id));
        Assert.True(ask.Accepts(PcvrGameLaunchChoice.WithProfile, id));
        var automatic = associated with { Mode = PcvrGameProfileMode.Automatic };
        Assert.True(automatic.Accepts(PcvrGameLaunchChoice.Default, id));
        Assert.False(automatic.Accepts(PcvrGameLaunchChoice.Default, Guid.NewGuid()));
        Assert.Equal(PcvrGameProfileMode.Never, (automatic with { Mode = (PcvrGameProfileMode)255 }).EffectiveMode);
    }

    [Fact]
    public void FavoriteAssociationAndInterruptedPlaySurviveAStoreRestartAcrossProviderKeys()
    {
        var directory = Directory.CreateTempSubdirectory("pcvr-library-state-");
        try
        {
            var state = Path.Combine(directory.FullName, "library.json");
            var first = new PcvrLibraryState(state, _ => { });
            var profile = Guid.NewGuid();
            var id = Guid.NewGuid();
            first.Set(First.Key, rule => rule with { Favorite = true, ProfileId = profile, Mode = PcvrGameProfileMode.Ask });
            first.Record(new(id, First, PcvrGameSessionStage.Running, "Running", Started: DateTimeOffset.UnixEpoch));

            var afterRestart = new PcvrLibraryState(state, _ => { });
            Assert.Equal(new PcvrLibraryPreference(true, profile, PcvrGameProfileMode.Ask), afterRestart.Get(First.Key));
            Assert.Equal(new PcvrLibraryPreference(), afterRestart.Get(Second.Key));
            Assert.Equal(PcvrGameSessionStage.Interrupted, Assert.Single(afterRestart.History).Stage);
            Assert.Equal(id, afterRestart.History[0].Id);
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed class Fixture
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public PcvrGameSessionManager Manager { get; }
        public PcvrGamePreparation Preparation { get; init; } = new(true, "Profile applied");
        public int Dispatches { get; private set; }
        public int Preparations { get; private set; }
        public int Restores { get; private set; }

        public Fixture()
        {
            Manager = new(
                _ => new(true, "Ready"),
                _ => Dispatches++,
                (_, _, _) => { Preparations++; return Preparation; },
                _ => { Restores++; return "Restored"; });
        }

        public void Tick(params PcvrGameSessionTarget[] running)
        {
            _now = _now.AddSeconds(5);
            Manager.Advance(_now, running, false);
        }
    }
}
