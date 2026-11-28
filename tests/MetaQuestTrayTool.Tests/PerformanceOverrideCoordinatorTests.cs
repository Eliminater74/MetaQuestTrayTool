using System.Diagnostics;
using System.Text.Json;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// GPU-006: standard CPU/GPU pins 0-4 are snapshotted, watched, and restored like experimental level 7.
/// The guard's background watch runs for real; an injected wait lets each test release one sample at a time,
/// so no test sleeps for the 20 s interval. These are simulations, not headset acceptance.
/// </summary>
public sealed class PerformanceOverrideCoordinatorTests : IDisposable
{
    private const string Cpu = PerformancePins.CpuProperty;
    private const string Gpu = PerformancePins.GpuProperty;
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly string _recovery = TempPath("recovery");
    private readonly string _latch = TempPath("latch");
    private readonly List<PerformanceOverrideGuard> _guards = [];

    public void Dispose()
    {
        foreach (var guard in _guards)
        {
            guard.StopWithoutRestore("test end");
        }

        foreach (var path in new[] { _recovery, _recovery + ".bak", _recovery + ".tmp", _latch, _latch + ".tmp" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void AStandardCpuPinIsSnapshottedReadBackAndWatched()
    {
        var h = Harness();
        h.Store.Set("quest", Cpu, "2");

        var result = h.Coordinator.Apply(Request(Pins((Cpu, "4"))));

        Assert.Equal(PerformancePinOutcome.Applied, result.Outcome);
        Assert.Equal("4", h.Store.Read("quest", Cpu));
        Assert.True(new AdbPropertyTransactionService(h.Store, _recovery).TracksProperty("quest", Cpu));
        Assert.Contains(result.Lines, line => line.Contains("readback verified; clock not measured", StringComparison.Ordinal));
        var status = h.Guard.Status;
        Assert.Equal(PerformanceOverrideState.Monitoring, status.State);
        Assert.Equal("CPU level 4", status.OwnedDescription);
        Assert.Contains("not a clock measurement", status.ToDisplayText(Now), StringComparison.Ordinal);
    }

    [Fact]
    public void SimultaneousCpuAndGpuPinsShareOneWatchAndBothRestoreOnASevereThermalStatus()
    {
        var h = Harness();
        h.Store.Set("quest", Cpu, "2");

        h.Coordinator.Apply(Request(Pins((Cpu, "4"), (Gpu, "4"))));
        Assert.Equal("CPU level 4, GPU level 4", h.Guard.Status.OwnedDescription);

        h.Reading = Reading(38, "Thermal Status: 3");
        h.Wait.Step();
        Eventually(() => h.Guard.Status.State == PerformanceOverrideState.Blocked && h.NotificationCount > 0);

        Assert.Equal("2", h.Store.Read("quest", Cpu));
        Assert.Null(h.Store.Read("quest", Gpu));
        Assert.True(h.Guard.AutomaticReapplyBlocked);
        Assert.False(File.Exists(_recovery));
        lock (h.Notifications)
        {
            Assert.Contains(h.Notifications, text => text.Contains("thermal status is 3", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(6, true)]
    public void NumericAndroidThermalStatusDecidesForStandardPins(int status, bool restores)
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Gpu, "3"))));
        h.Reading = Reading(36, "Thermal Status: " + status);
        h.Wait.Step();

        if (restores)
        {
            Eventually(() => h.Guard.Status.State == PerformanceOverrideState.Blocked);
            Assert.Null(h.Store.Read("quest", Gpu));
        }
        else
        {
            Eventually(() => h.Guard.Status.LastSampleUtc is not null);
            Assert.Equal(PerformanceOverrideState.Monitoring, h.Guard.Status.State);
            Assert.Equal(2, h.Guard.Status.LastThermalStatus);
            Assert.Equal("3", h.Store.Read("quest", Gpu));
        }
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unreachable")]
    [InlineData("stale")]
    [InlineData("implausible")]
    [InlineData("hot")]
    public void MissingStaleInvalidOrHotTelemetryRemovesAStandardPin(string kind)
    {
        var h = Harness();
        h.Store.Set("quest", Cpu, "1");
        h.Coordinator.Apply(Request(Pins((Cpu, "3"))));

        h.Reading = kind switch
        {
            "missing" => Reading(null),
            "unreachable" => ThermalReading.Unreachable(Now, "IOException"),
            "stale" => new ThermalReading { HeadsetReachable = true, BatteryCelsius = 30, SampledUtc = Now.AddMinutes(-5) },
            "implausible" => HeadsetSettingsService.ParseThermalSample("  temperature: -400\n" + HeadsetSettingsService.ThermalSampleMarker + "\nThermal Status: 0", Now),
            _ => Reading(45.0)
        };
        h.Wait.Step();
        Eventually(() => h.Guard.Status.State == PerformanceOverrideState.Blocked);

        Assert.Equal("1", h.Store.Read("quest", Cpu));
        Assert.True(h.Guard.AutomaticReapplyBlocked);
    }

    [Fact]
    public void AnAutomaticApplyAfterAThermalTripWritesNothingAndAnExplicitApplyPinsAgain()
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Gpu, "4"))));
        h.Reading = Reading(46);
        h.Wait.Step();
        Eventually(() => h.Guard.AutomaticReapplyBlocked);
        var writes = h.Store.Writes;
        var samples = h.ThermalReads;

        h.Reading = Reading(30);
        var automatic = h.Coordinator.Apply(Request(Pins((Gpu, "4")), HeadsetApplyOrigin.Automatic));

        Assert.Equal(PerformancePinOutcome.SkippedBlocked, automatic.Outcome);
        Assert.Equal(writes, h.Store.Writes);
        Assert.Equal(samples, h.ThermalReads);
        Assert.Null(h.Store.Read("quest", Gpu));

        var explicitApply = h.Coordinator.Apply(Request(Pins((Gpu, "4"))));
        Assert.Equal(PerformancePinOutcome.Applied, explicitApply.Outcome);
        Assert.False(h.Guard.AutomaticReapplyBlocked);
        Assert.Equal("4", h.Store.Read("quest", Gpu));
    }

    [Fact]
    public void TheBlockSurvivesARestartSoTheNextAutomaticApplyIsStillRefused()
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Cpu, "4"))));
        h.Reading = Reading(36, "Thermal Status: 5");
        h.Wait.Step();
        Eventually(() => h.Guard.AutomaticReapplyBlocked);
        h.Guard.StopWithoutRestore("process exit");

        var restarted = Harness(store: h.Store);
        Assert.True(restarted.Guard.AutomaticReapplyBlocked);
        var automatic = restarted.Coordinator.Apply(Request(Pins((Cpu, "4")), HeadsetApplyOrigin.Automatic));
        Assert.Equal(PerformancePinOutcome.SkippedBlocked, automatic.Outcome);
        Assert.Null(h.Store.Read("quest", Cpu));
    }

    [Fact]
    public void ThePreApplyCheckRefusesAPinOnAHotHeadsetAndRemovesTheOnesAlreadyOwned()
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Cpu, "4"))));
        Assert.Equal("4", h.Store.Read("quest", Cpu));

        h.Reading = Reading(39, "Thermal Status: 3");
        var refused = h.Coordinator.Apply(Request(Pins((Cpu, "4"), (Gpu, "4"))));

        Assert.Equal(PerformancePinOutcome.Refused, refused.Outcome);
        Assert.Contains("thermal status is 3", refused.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.Null(h.Store.Read("quest", Cpu));
        Assert.Null(h.Store.Read("quest", Gpu));
        Assert.Equal(PerformanceOverrideState.None, h.Guard.Status.State);
    }

    [Fact]
    public void AMissingFirmwareFingerprintWritesNoPin()
    {
        var h = Harness();
        var result = h.Coordinator.Apply(Request(Pins((Gpu, "2"))) with { Fingerprint = null });

        Assert.Equal(PerformancePinOutcome.Refused, result.Outcome);
        Assert.Equal(0, h.Store.Writes);
        Assert.Equal(PerformanceOverrideState.None, h.Guard.Status.State);
    }

    [Fact]
    public void NothingRequestedAndNothingOwnedTouchesNoHeadsetAndStartsNoWatch()
    {
        var h = Harness();

        var result = h.Coordinator.Apply(Request(Pins()));

        Assert.Equal(PerformancePinOutcome.NothingRequested, result.Outcome);
        Assert.Equal(0, h.Store.Reads);
        Assert.Equal(0, h.Store.Writes);
        Assert.Equal(0, h.ThermalReads);
        Assert.False(h.Guard.IsWatching);
        Assert.Equal(PerformanceOverrideState.None, h.Guard.Status.State);
        Assert.Contains("does not poll", h.Guard.Status.ToDisplayText(Now), StringComparison.Ordinal);
    }

    [Fact]
    public void APinNoLongerRequestedIsReleasedAndTheRemainingPinKeepsItsWatch()
    {
        var h = Harness();
        h.Store.Set("quest", Gpu, "1");
        h.Coordinator.Apply(Request(Pins((Cpu, "4"), (Gpu, "4"))));

        var result = h.Coordinator.Apply(Request(Pins((Cpu, "4"))));

        Assert.Equal(PerformancePinOutcome.Applied, result.Outcome);
        Assert.Equal("1", h.Store.Read("quest", Gpu));
        Assert.Equal("4", h.Store.Read("quest", Cpu));
        Assert.Equal(PerformanceOverrideState.Monitoring, h.Guard.Status.State);
        Assert.Equal("CPU level 4", h.Guard.Status.OwnedDescription);
    }

    [Fact]
    public void SettingBothLevelsBackToAppDefaultRestoresTheOriginalsAndStopsTheWatch()
    {
        var h = Harness();
        h.Store.Set("quest", Cpu, "2");
        h.Coordinator.Apply(Request(Pins((Cpu, "4"), (Gpu, "4"))));

        var result = h.Coordinator.Apply(Request(Pins()));

        Assert.Equal(PerformancePinOutcome.Released, result.Outcome);
        Assert.Equal("2", h.Store.Read("quest", Cpu));
        Assert.Null(h.Store.Read("quest", Gpu));
        Assert.False(File.Exists(_recovery));
        Assert.False(File.Exists(_latch));
        Eventually(() => !h.Guard.IsWatching);
        Assert.Equal(PerformanceOverrideState.None, h.Guard.Status.State);
        Assert.False(h.Guard.AutomaticReapplyBlocked);
    }

    [Fact]
    public void AnExternallyChangedPinIsLeftInPlaceAndRecordedAsPending()
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Gpu, "4"))));
        h.Store.Set("quest", Gpu, "2");

        h.Reading = Reading(47);
        h.Wait.Step();
        Eventually(() => h.Guard.Status.State == PerformanceOverrideState.RestorationPending);

        Assert.Equal("2", h.Store.Read("quest", Gpu));
        Assert.True(h.Guard.AutomaticReapplyBlocked);
        Assert.Contains("Conflict", h.Guard.PendingSummary, StringComparison.Ordinal);
    }

    [Fact]
    public void ASnapshotForAnotherHeadsetIsNeverRestoredOrOverwrittenFromThisOne()
    {
        var h = Harness();
        h.Store.Set("other", Gpu, "1");
        h.Coordinator.Apply(Request(Pins((Gpu, "4"))));

        var foreign = h.Coordinator.Apply(Request(Pins((Gpu, "3"))) with { Serial = "other" });
        Assert.Equal(PerformancePinOutcome.Refused, foreign.Outcome);
        Assert.Contains("different headset", foreign.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("1", h.Store.Read("other", Gpu));
        // The first headset's watch was not interrupted by the refused apply.
        Assert.Equal(PerformanceOverrideState.Monitoring, h.Guard.Status.State);

        var restore = h.Coordinator.RestoreAllOwned("other", "fp", null);
        Assert.Equal(PropertyTransactionStatus.Failed, restore.Status);
        Assert.Equal("4", h.Store.Read("quest", Gpu));
        Assert.Equal("1", h.Store.Read("other", Gpu));
    }

    [Fact]
    public void AGameProfileAddsLevelSevenWithoutReleasingTheCpuPinAndItsReleaseKeepsTheCpuWatched()
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Cpu, "4"))));

        var profile = h.Coordinator.Apply(Request(Pins((Gpu, "7")), HeadsetApplyOrigin.Automatic) with { ReplaceOwnedSet = false });
        Assert.Equal(PerformancePinOutcome.Applied, profile.Outcome);
        Assert.Equal("CPU level 4, GPU level 7 (experimental)", h.Guard.Status.OwnedDescription);

        var released = h.Coordinator.Release("quest", "fp", null, [Gpu]);

        Assert.Equal(PropertyTransactionStatus.Restored, released.Status);
        Assert.Null(h.Store.Read("quest", Gpu));
        Assert.Equal("4", h.Store.Read("quest", Cpu));
        Assert.Equal(PerformanceOverrideState.Monitoring, h.Guard.Status.State);
        Assert.Equal("CPU level 4", h.Guard.Status.OwnedDescription);
        Assert.False(h.Guard.AutomaticReapplyBlocked);
    }

    [Theory]
    [InlineData(Cpu, "5")]
    [InlineData(Cpu, "7")]
    [InlineData(Gpu, "6")]
    [InlineData(Gpu, "8")]
    [InlineData(Gpu, "04")]
    [InlineData(Gpu, "4;reboot")]
    [InlineData("debug.oculus.refreshRate", "4")]
    public void OnlyLevelsZeroToFourAndExperimentalGpuSevenCanBePinned(string name, string value)
    {
        var h = Harness();
        Assert.Throws<InvalidOperationException>(() => h.Coordinator.Apply(Request(Pins((name, value)))));
        Assert.Equal(0, h.Store.Writes);
    }

    [Fact]
    public void ConcurrentRestorationsLeaveThePinAtItsOriginalExactlyOnce()
    {
        var h = Harness();
        h.Store.Set("quest", Cpu, "2");
        h.Coordinator.Apply(Request(Pins((Cpu, "4"))));
        h.Guard.StopWithoutRestore("test");
        h.Store.WriteDelay = TimeSpan.FromMilliseconds(50);

        var results = new PropertyTransactionResult[2];
        Parallel.For(0, 2, i => results[i] = h.Coordinator.RestoreAllOwned("quest", "fp", null));

        Assert.Contains(results, r => r.Status == PropertyTransactionStatus.Restored);
        Assert.All(results, r => Assert.True(r.Status is PropertyTransactionStatus.Restored or PropertyTransactionStatus.Failed));
        Assert.Equal("2", h.Store.Read("quest", Cpu));
        Assert.Equal(1, h.Store.WritesTo(Cpu, "2"));
    }

    [Fact]
    public void AFailedRestorationIsKeptAndRecoveredAfterARestart()
    {
        var h = Harness();
        h.Store.Set("quest", Cpu, "2");
        h.Coordinator.Apply(Request(Pins((Cpu, "4"))));
        h.Store.FailWrites = true;

        h.Reading = Reading(50);
        h.Wait.Step();
        Eventually(() => h.Guard.Status.State == PerformanceOverrideState.RestorationPending);
        Assert.Equal("4", h.Store.Read("quest", Cpu));
        Assert.True(File.Exists(_recovery));
        Assert.True(File.Exists(_latch));
        h.Guard.StopWithoutRestore("process exit");

        h.Store.FailWrites = false;
        var restarted = Harness(store: h.Store);
        var recovered = restarted.Guard.RecoverPendingLease();

        Assert.NotNull(recovered);
        Assert.True(recovered!.Restored);
        Assert.Equal("2", h.Store.Read("quest", Cpu));
        Assert.False(File.Exists(_recovery));
        Assert.True(restarted.Guard.AutomaticReapplyBlocked);
    }

    [Fact]
    public void RetriesWhileUnreachableBackOffToFiveMinutes()
    {
        Assert.Equal(TimeSpan.FromSeconds(20), PerformanceThermalPolicy.RetryDelay(0));
        Assert.Equal(TimeSpan.FromSeconds(40), PerformanceThermalPolicy.RetryDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(80), PerformanceThermalPolicy.RetryDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(160), PerformanceThermalPolicy.RetryDelay(3));
        Assert.Equal(TimeSpan.FromMinutes(5), PerformanceThermalPolicy.RetryDelay(4));
        Assert.Equal(TimeSpan.FromMinutes(5), PerformanceThermalPolicy.RetryDelay(40));

        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Cpu, "4"))));
        h.Store.FailReads = true;
        h.Reading = ThermalReading.Unreachable(Now, "IOException");
        h.Wait.Step(4);
        Eventually(() => h.Wait.Delays.Count >= 4);

        Assert.Equal(
            [TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(80)],
            h.Wait.Delays.Take(4).ToArray());
    }

    [Fact]
    public void ACleanShutdownRestoresStandardPinsWithoutBlockingTheNextAutomaticApply()
    {
        var h = Harness();
        h.Store.Set("quest", Cpu, "2");
        h.Coordinator.Apply(Request(Pins((Cpu, "4"))));

        var outcome = h.Guard.RestoreOwnedAndStop("Application shutting down.", TimeSpan.FromSeconds(5));

        Assert.True(outcome.Restored);
        Assert.Equal("2", h.Store.Read("quest", Cpu));
        Assert.False(h.Guard.AutomaticReapplyBlocked);
        Assert.False(File.Exists(_latch));
        var restarted = Harness(store: h.Store);
        Assert.Equal(PerformancePinOutcome.Applied, restarted.Coordinator.Apply(Request(Pins((Cpu, "4")), HeadsetApplyOrigin.Automatic)).Outcome);
    }

    [Fact]
    public void ACleanShutdownStillBlocksAutomaticReapplyOfExperimentalLevelSeven()
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Gpu, "7"))));

        var outcome = h.Guard.RestoreOwnedAndStop("Application shutting down.", TimeSpan.FromSeconds(5));

        Assert.True(outcome.Restored);
        Assert.Null(h.Store.Read("quest", Gpu));
        Assert.True(h.Guard.AutomaticReapplyBlocked);
        Assert.True(Harness(store: h.Store).Guard.AutomaticReapplyBlocked);
    }

    [Fact]
    public void StartupRestoresAStandardPinSnapshotThatHasNoWatchLease()
    {
        var h = Harness();
        h.Store.Set("quest", Gpu, "1");
        var transactions = new AdbPropertyTransactionService(h.Store, _recovery);
        Assert.Equal(PropertyTransactionStatus.Verified, transactions.Apply("quest", "Quest 3", "fp", Pins((Gpu, "4"))).Status);

        var outcome = PerformanceOverrideCoordinator.RecoverSnapshotWithoutWatch(h.Guard, _recovery);

        Assert.NotNull(outcome);
        Assert.True(outcome!.Restored);
        Assert.Equal("1", h.Store.Read("quest", Gpu));
        Assert.False(h.Guard.AutomaticReapplyBlocked);
        Assert.Null(PerformanceOverrideCoordinator.RecoverSnapshotWithoutWatch(h.Guard, _recovery));
    }

    [Fact]
    public void TheCombinedThermalSampleIsParsedWithoutMixingItsTwoDumps()
    {
        var text = "Current Battery Service state:\n  AC powered: false\n  temperature: 342\n"
            + HeadsetSettingsService.ThermalSampleMarker
            + "\nIsStatusOverride: false\nThermal Status: 1\nCached temperatures:\n\tTemperature{mValue=36.0, mType=2, mName=battery, mStatus=0}";

        var reading = HeadsetSettingsService.ParseThermalSample(text, Now);

        Assert.True(reading.HeadsetReachable);
        Assert.Equal(34.2, reading.BatteryCelsius);
        Assert.Equal(1, PerformanceThermalPolicy.ParseThermalStatus(reading.ThermalStatusText));
        Assert.Null(HeadsetSettingsService.ParseThermalSample("error: closed", Now).BatteryCelsius);
        Assert.Null(HeadsetSettingsService.ParseThermalSample("temperature: 342\n" + HeadsetSettingsService.ThermalSampleMarker, Now).ThermalStatusText);
    }

    [Fact]
    public void AWordInTheDumpDoesNotTripTheWatchWhenTheNumericStatusIsPrinted()
    {
        var reading = Reading(30, "Thermal Status: 0\nCoolingDevice{mName=shutdown-guard}\nmode: critical-path");
        Assert.Equal(ThermalGuardAction.Continue, PerformanceThermalPolicy.Evaluate(reading, Now).Action);
        Assert.Equal(ThermalGuardAction.Restore, PerformanceThermalPolicy.Evaluate(Reading(30, "status severe"), Now).Action);
    }

    [Fact]
    public async Task OverlappingAppliesAreSerializedAndTheLastOneOwnsTheWatch()
    {
        var h = Harness();
        h.Store.WriteDelay = TimeSpan.FromMilliseconds(40);
        var first = Task.Run(() => h.Coordinator.Apply(Request(Pins((Cpu, "4"), (Gpu, "4")))));
        var second = Task.Run(() => h.Coordinator.Apply(Request(Pins((Cpu, "3"), (Gpu, "3")), HeadsetApplyOrigin.Automatic)));
        var results = await Task.WhenAll(first, second);

        Assert.Equal(PerformancePinOutcome.Applied, results[0].Outcome);
        Assert.Equal(PerformancePinOutcome.Applied, results[1].Outcome);
        var cpu = h.Store.Read("quest", Cpu);
        var gpu = h.Store.Read("quest", Gpu);
        Assert.Equal(cpu, gpu);
        Assert.Contains(cpu, new[] { "3", "4" });
        Assert.Equal("CPU level " + cpu + ", GPU level " + gpu, h.Guard.Status.OwnedDescription);
        Assert.Equal(PerformanceOverrideState.Monitoring, h.Guard.Status.State);
    }

    [Fact]
    public void AnotherHeadsetsSnapshotCanBeSetAsideButNeverThisHeadsetsOwn()
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Gpu, "4"))));
        var transactions = new AdbPropertyTransactionService(h.Store, _recovery);

        var own = transactions.SetAsideForeignSnapshot("quest");
        Assert.Equal(PropertyTransactionStatus.Failed, own.Status);
        Assert.True(File.Exists(_recovery));

        var writes = h.Store.Writes;
        var aside = transactions.SetAsideForeignSnapshot("replacement");
        try
        {
            Assert.Equal(PropertyTransactionStatus.Restored, aside.Status);
            Assert.False(File.Exists(_recovery));
            Assert.True(File.Exists(_recovery + ".discarded"));
            Assert.Equal(writes, h.Store.Writes);
            Assert.Equal(PerformancePinOutcome.Applied, h.Coordinator.Apply(Request(Pins((Gpu, "4"))) with { Serial = "replacement" }).Outcome);
        }
        finally
        {
            if (File.Exists(_recovery + ".discarded"))
            {
                File.Delete(_recovery + ".discarded");
            }
        }
    }

    [Fact]
    public void ForgettingAForeignOwnershipDropsItsPendingRetryButNeverThisHeadsets()
    {
        var h = Harness();
        h.Coordinator.Apply(Request(Pins((Cpu, "4"))));
        h.Store.FailWrites = true;
        h.Reading = Reading(50);
        h.Wait.Step();
        Eventually(() => h.Guard.RestorationPending);

        h.Guard.ForgetForeignOwnership("quest", "same headset");
        Assert.True(h.Guard.RestorationPending);

        h.Guard.ForgetForeignOwnership("replacement", "user set the other snapshot aside");
        Assert.False(h.Guard.RestorationPending);
        Assert.False(h.Guard.AutomaticReapplyBlocked);
        Assert.False(File.Exists(_latch));
        Eventually(() => !h.Guard.IsWatching);
    }

    [Theory]
    [InlineData(PerformanceOverrideState.None, "does not poll")]
    [InlineData(PerformanceOverrideState.Blocked, "blocked until you apply")]
    [InlineData(PerformanceOverrideState.RestorationPending, "restoration is pending")]
    public void StatusTextNamesEveryState(PerformanceOverrideState state, string expected)
    {
        var text = new PerformanceOverrideStatus { State = state, Detail = "detail" }.ToDisplayText(Now);
        Assert.Contains(expected, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MonitoringTextShowsTheLastSampleAndNeverInventsAReading()
    {
        var waiting = new PerformanceOverrideStatus { State = PerformanceOverrideState.Monitoring, OwnedDescription = "GPU level 4" }.ToDisplayText(Now);
        Assert.Contains("first battery and thermal sample", waiting, StringComparison.Ordinal);

        var sampled = new PerformanceOverrideStatus
        {
            State = PerformanceOverrideState.Monitoring,
            OwnedDescription = "GPU level 4",
            LastSampleUtc = Now.AddSeconds(-12),
            LastBatteryCelsius = 34.2,
            LastThermalStatus = null
        }.ToDisplayText(Now);
        Assert.Contains("12 s ago", sampled, StringComparison.Ordinal);
        Assert.Contains("34.2 °C", sampled, StringComparison.Ordinal);
        Assert.Contains("thermal status unavailable", sampled, StringComparison.Ordinal);
        Assert.DoesNotContain("status 0", sampled, StringComparison.Ordinal);
    }

    private TestHarness Harness(MemoryStore? store = null)
    {
        var harness = new TestHarness(store ?? new MemoryStore());
        var guard = new PerformanceOverrideGuard(
            serial => harness.ReadThermal(serial),
            (serial, fingerprint) => new AdbPropertyTransactionService(harness.Store, _recovery).Restore(serial, fingerprint, PerformancePins.Properties.ToList()),
            log: null,
            latchPath: _latch,
            notify: message => { lock (harness.Notifications) harness.Notifications.Add(message); },
            clock: () => Now,
            wait: harness.Wait.Wait);
        _guards.Add(guard);
        harness.Guard = guard;
        harness.Coordinator = new PerformanceOverrideCoordinator(harness.Store, _recovery, guard, harness.ReadThermal, () => Now);
        return harness;
    }

    private static PerformancePinRequest Request(IReadOnlyDictionary<string, string> pins, HeadsetApplyOrigin origin = HeadsetApplyOrigin.Explicit) => new()
    {
        Serial = "quest",
        Model = "Quest 3",
        Fingerprint = "fp",
        Pins = pins,
        Origin = origin
    };

    private static Dictionary<string, string> Pins(params (string Name, string Value)[] pins) =>
        pins.ToDictionary(pin => pin.Name, pin => pin.Value, StringComparer.Ordinal);

    private static ThermalReading Reading(double? celsius, string? thermal = "Thermal Status: 0") => new()
    {
        HeadsetReachable = true,
        BatteryCelsius = celsius,
        ThermalStatusText = thermal,
        SampledUtc = Now
    };

    private static void Eventually(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
            {
                throw new Xunit.Sdk.XunitException("Condition was not reached within 10 s.");
            }

            Thread.Sleep(5);
        }
    }

    private static string TempPath(string kind) => Path.Combine(Path.GetTempPath(), "mqt-pins-" + kind + "-" + Guid.NewGuid().ToString("N") + ".json");

    private sealed class TestHarness
    {
        private int _thermalReads;

        public TestHarness(MemoryStore store) => Store = store;

        public MemoryStore Store { get; }
        public SteppedWait Wait { get; } = new();
        public PerformanceOverrideGuard Guard { get; set; } = null!;
        public PerformanceOverrideCoordinator Coordinator { get; set; } = null!;
        public List<string> Notifications { get; } = [];

        public int NotificationCount
        {
            get { lock (Notifications) return Notifications.Count; }
        }
        public volatile ThermalReading Reading = new() { HeadsetReachable = true, BatteryCelsius = 33, ThermalStatusText = "Thermal Status: 0", SampledUtc = Now };
        public int ThermalReads => Volatile.Read(ref _thermalReads);

        public ThermalReading ReadThermal(string serial)
        {
            Interlocked.Increment(ref _thermalReads);
            return Reading;
        }
    }

    /// <summary>Each call blocks until the test releases a step or the watch is cancelled.</summary>
    private sealed class SteppedWait
    {
        private readonly SemaphoreSlim _steps = new(0);
        private readonly List<TimeSpan> _delays = [];

        public IReadOnlyList<TimeSpan> Delays
        {
            get { lock (_delays) return _delays.ToList(); }
        }

        public void Wait(TimeSpan delay, CancellationToken token)
        {
            lock (_delays)
            {
                _delays.Add(delay);
            }

            try
            {
                _steps.Wait(token);
            }
            catch (OperationCanceledException)
            {
            }
        }

        public void Step(int count = 1) => _steps.Release(count);
    }

    private sealed class MemoryStore : IHeadsetPropertyStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        private readonly List<(string Name, string Value)> _writes = [];
        private int _reads;
        public volatile bool FailWrites;
        public volatile bool FailReads;
        public TimeSpan WriteDelay { get; set; }

        public int Reads => Volatile.Read(ref _reads);

        public int Writes
        {
            get { lock (_values) return _writes.Count; }
        }

        public int WritesTo(string name, string value)
        {
            lock (_values) return _writes.Count(write => write.Name == name && write.Value == value);
        }

        public void Set(string serial, string name, string value)
        {
            lock (_values) _values[serial + "|" + name] = value;
        }

        public string? Read(string serial, string name)
        {
            Interlocked.Increment(ref _reads);
            if (FailReads)
            {
                throw new IOException("headset unreachable");
            }

            lock (_values)
            {
                return _values.TryGetValue(serial + "|" + name, out var value) && value.Length > 0 ? value : null;
            }
        }

        public void Write(string serial, string name, string value)
        {
            if (FailWrites)
            {
                throw new IOException("injected write failure");
            }

            if (WriteDelay > TimeSpan.Zero)
            {
                Thread.Sleep(WriteDelay);
            }

            lock (_values)
            {
                _writes.Add((name, value));
                _values[serial + "|" + name] = value;
            }
        }

        public void Clear(string serial, string name)
        {
            if (FailWrites)
            {
                throw new IOException("injected clear failure");
            }

            lock (_values)
            {
                _writes.Add((name, string.Empty));
                _values[serial + "|" + name] = string.Empty;
            }
        }
    }
}
