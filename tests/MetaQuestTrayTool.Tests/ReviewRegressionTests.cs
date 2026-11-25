using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Regression tests for defects found while re-reviewing the 2026-11-25 audit commits
/// (docs/TODO/01-AUDIT-FINDINGS.md, AUD-027 … AUD-030). Each test fails on the code before the fix.
/// </summary>
public class ReviewRegressionTests
{
    private const string Gpu = "debug.oculus.gpuLevel";
    private const string Refresh = "debug.oculus.refreshRate";
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    // AUD-027: automatic apply must respect the reapply block.
    [Theory]
    [InlineData(HeadsetApplyOrigin.Explicit, true, true)]
    [InlineData(HeadsetApplyOrigin.Automatic, true, false)]
    [InlineData(HeadsetApplyOrigin.Automatic, false, true)]
    [InlineData(HeadsetApplyOrigin.Explicit, false, true)]
    public void OnlyAnExplicitApplyMayWriteAThermallyBlockedOverride(HeadsetApplyOrigin origin, bool blocked, bool expected)
    {
        var session = new FakeSession { AutomaticReapplyBlocked = blocked };
        Assert.Equal(expected, HeadsetSettingsService.MayWriteThermalOverride(origin, session));
    }

    [Fact]
    public void AThermalTripLeavesTheBlockThatAutomaticApplyChecks()
    {
        var store = new Store();
        var service = new AdbPropertyTransactionService(store);
        service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { [Gpu] = "7" });
        var guard = new PerformanceOverrideGuard(_ => Hot(), (serial, fp) => service.Restore(serial, fp, [Gpu]));

        // Android thermal status 3 with a battery under the 45 C gate: the apply-time battery gate alone would allow level 7 again.
        var outcome = guard.Run("quest", "fp", _ => Hot(), (serial, fp) => service.Restore(serial, fp, [Gpu]), () => Now, (_, _) => { }, CancellationToken.None);

        Assert.True(outcome.Restored);
        Assert.True(guard.AutomaticReapplyBlocked);
        Assert.False(HeadsetSettingsService.MayWriteThermalOverride(HeadsetApplyOrigin.Automatic, guard));
        Assert.True(HeadsetSettingsService.MayWriteThermalOverride(HeadsetApplyOrigin.Explicit, guard));
        Assert.True(ExperimentalGpuPolicy.Evaluate(true, "Quest 3", 38).ApplyLevel7);
    }

    // AUD-028: restoring a name the snapshot does not track is not a failed restoration.
    [Fact]
    public void RestoringAnUntrackedNameOwnsNothingAndRecordsNoPendingRestoration()
    {
        var store = new Store();
        store.Set("quest", Refresh, "90");
        var service = new AdbPropertyTransactionService(store);
        Assert.Equal(PropertyTransactionStatus.Verified, service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { [Refresh] = "144" }).Status);
        var writes = store.Writes;

        var result = service.Restore("quest", "fp", [Gpu]);

        Assert.Equal(PropertyTransactionStatus.Restored, result.Status);
        Assert.Equal(writes, store.Writes);
        Assert.True(service.TracksProperty("quest", Refresh));
        Assert.Equal("144", store.Read("quest", Refresh));

        var latch = TempPath();
        try
        {
            var guard = new PerformanceOverrideGuard(_ => Sample(30), (_, _) => result, latchPath: latch);
            guard.NoteRestoreResult("quest", result);
            Assert.False(guard.RestorationPending);
            Assert.False(guard.AutomaticReapplyBlocked);
            Assert.Null(guard.PendingSummary);
            Assert.False(File.Exists(latch));
        }
        finally
        {
            Delete(latch);
        }
    }

    [Fact]
    public void AnExplicitApplyClearsAnIdleBlockButKeepsAPendingRestoration()
    {
        var idle = TempPath();
        var pending = TempPath();
        try
        {
            File.WriteAllText(idle, "{\"Blocked\":true,\"Owned\":false,\"RestorationFailed\":false,\"Serial\":\"quest\",\"Reason\":\"watch ended\"}");
            var guard = new PerformanceOverrideGuard(_ => Sample(30), (_, _) => throw new InvalidOperationException("no restore"), latchPath: idle);
            Assert.True(guard.AutomaticReapplyBlocked);
            guard.ClearReapplyBlockAfterExplicitApply();
            Assert.False(guard.AutomaticReapplyBlocked);
            Assert.False(File.Exists(idle));

            File.WriteAllText(pending, "{\"Blocked\":true,\"Owned\":true,\"RestorationFailed\":true,\"Serial\":\"quest\",\"Reason\":\"restore failed\"}");
            var stuck = new PerformanceOverrideGuard(_ => Sample(30), (_, _) => throw new InvalidOperationException("no restore"), latchPath: pending);
            stuck.ClearReapplyBlockAfterExplicitApply();
            Assert.True(stuck.AutomaticReapplyBlocked);
            Assert.True(stuck.RestorationPending);
            Assert.True(File.Exists(pending));
        }
        finally
        {
            Delete(idle);
            Delete(pending);
        }
    }

    // AUD-029: a fully rolled-back apply leaves no ownership record behind.
    [Fact]
    public void AFullyRolledBackApplyRemovesItsSnapshot()
    {
        var path = TempPath();
        try
        {
            var store = new Store { IgnoreWritesTo = Gpu };
            var service = new AdbPropertyTransactionService(store, path);

            var result = service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { [Gpu] = "7" });

            Assert.Equal(PropertyTransactionStatus.RolledBack, result.Status);
            Assert.False(File.Exists(path));
            Assert.False(service.TracksProperty("quest", Gpu));

            store.IgnoreWritesTo = null;
            var other = service.Apply("other", "Quest 3", "fp2", new Dictionary<string, string> { [Gpu] = "4" });
            Assert.Equal(PropertyTransactionStatus.Verified, other.Status);
        }
        finally
        {
            Delete(path);
            Delete(path + ".bak");
        }
    }

    [Fact]
    public void ARolledBackApplyRestoresThePreviousSnapshotInsteadOfDroppingIt()
    {
        var path = TempPath();
        try
        {
            var store = new Store();
            store.Set("quest", Refresh, "90");
            var service = new AdbPropertyTransactionService(store, path);
            Assert.Equal(PropertyTransactionStatus.Verified, service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { [Refresh] = "144" }).Status);

            store.IgnoreWritesTo = Gpu;
            var result = service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { [Gpu] = "7" });

            Assert.Equal(PropertyTransactionStatus.RolledBack, result.Status);
            Assert.True(service.TracksProperty("quest", Refresh));
            Assert.False(service.TracksProperty("quest", Gpu));
            Assert.Equal("144", store.Read("quest", Refresh));
        }
        finally
        {
            Delete(path);
            Delete(path + ".bak");
        }
    }

    [Fact]
    public void AWriteThatFailsAfterReachingTheDeviceIsRolledBack()
    {
        var path = TempPath();
        try
        {
            var store = new Store { ThrowAfterWriteTo = Gpu };
            store.Set("quest", Gpu, "2");
            var service = new AdbPropertyTransactionService(store, path);

            var result = service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { [Gpu] = "4" });

            Assert.Equal(PropertyTransactionStatus.RolledBack, result.Status);
            Assert.Equal("2", store.Read("quest", Gpu));
            Assert.False(File.Exists(path));
        }
        finally
        {
            Delete(path);
            Delete(path + ".bak");
        }
    }

    [Fact]
    public void AnIncompleteRollbackKeepsTheSnapshotForRecovery()
    {
        var path = TempPath();
        try
        {
            // The clear needed to roll back an unset original is not supported, so the rollback is incomplete.
            var store = new Store { IgnoreWritesTo = Gpu, ClearSupported = false };
            var service = new AdbPropertyTransactionService(store, path);
            store.ApplyIgnoredWriteAnyway = true;

            var result = service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { [Gpu] = "7" });

            Assert.Equal(PropertyTransactionStatus.Incomplete, result.Status);
            Assert.True(File.Exists(path));
            Assert.True(service.TracksProperty("quest", Gpu));
        }
        finally
        {
            Delete(path);
            Delete(path + ".bak");
        }
    }

    private static ThermalReading Hot() => new()
    {
        HeadsetReachable = true,
        BatteryCelsius = 38,
        ThermalStatusText = "Thermal Status: 3",
        SampledUtc = Now
    };

    private static ThermalReading Sample(double celsius) => new()
    {
        HeadsetReachable = true,
        BatteryCelsius = celsius,
        SampledUtc = Now
    };

    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mqt-review-" + Guid.NewGuid().ToString("N") + ".json");

    private static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private sealed class FakeSession : IPerformanceOverrideSession
    {
        public bool AutomaticReapplyBlocked { get; init; }
        public bool RestorationPending => false;
        public string? PendingSummary => null;
        public PerformanceOverrideStatus Status => new();
        public void PrepareExplicitApply() { }
        public void BeginExplicit(string serial, string? model, string? fingerprint, PerformanceOwnership? ownership = null) { }
        public void ExplicitApplyFailed() { }
        public void StopWithoutRestore(string reason) { }
        public void NoteRestoreResult(string serial, PropertyTransactionResult result) { }
        public ThermalSessionOutcome RestoreOwnedAndStop(string reason, TimeSpan timeout) => new();
        public void ClearReapplyBlockAfterExplicitApply() { }
        public void ForgetForeignOwnership(string currentSerial, string reason) { }
    }

    /// <summary>
    /// In-memory headset properties. <see cref="IgnoreWritesTo"/> simulates a property whose write does not
    /// read back (for example a value the OS rejects); <see cref="ThrowAfterWriteTo"/> simulates an adb
    /// command that times out after it already ran on the device.
    /// </summary>
    private sealed class Store : IHeadsetPropertyStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public string? IgnoreWritesTo { get; set; }
        public bool ApplyIgnoredWriteAnyway { get; set; }
        public string? ThrowAfterWriteTo { get; set; }
        public bool ClearSupported { get; init; } = true;
        public int Writes { get; private set; }

        public void Set(string serial, string name, string value) => _values[serial + "|" + name] = value;

        public string? Read(string serial, string name)
        {
            if (string.Equals(name, IgnoreWritesTo, StringComparison.Ordinal) && ApplyIgnoredWriteAnyway)
            {
                // Reads back something other than what was requested.
                return _values.TryGetValue(serial + "|" + name, out var raw) && raw.Length > 0 ? raw + "0" : null;
            }

            return _values.TryGetValue(serial + "|" + name, out var value) && value.Length > 0 ? value : null;
        }

        public void Write(string serial, string name, string value)
        {
            Writes++;
            if (string.Equals(name, IgnoreWritesTo, StringComparison.Ordinal) && !ApplyIgnoredWriteAnyway)
            {
                return;
            }

            Set(serial, name, value);
            if (string.Equals(name, ThrowAfterWriteTo, StringComparison.Ordinal))
            {
                ThrowAfterWriteTo = null;
                throw new TimeoutException("adb timed out after the command ran");
            }
        }

        public void Clear(string serial, string name)
        {
            if (!ClearSupported)
            {
                throw new NotSupportedException();
            }

            Writes++;
            Set(serial, name, string.Empty);
        }
    }
}
