using System.Text.Json;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Host-side simulations of headset property restoration. These do not prove that Horizon OS
/// treats an empty debug.oculus.gpuLevel like an unset one; that needs a physical Quest 3.
/// </summary>
public class PropertyRestoreHardeningTests
{
    private const string Gpu = "debug.oculus.gpuLevel";
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ThermalTripClearsLevelSevenWhenTheOriginalWasUnset()
    {
        var store = new ClearableStore();
        var service = new AdbPropertyTransactionService(store);
        Assert.Equal(PropertyTransactionStatus.Verified, service.Apply("quest", "Quest 3", "fp", Changes(Gpu, "7")).Status);
        Assert.Equal("7", store.Read("quest", Gpu));

        var guard = new ExperimentalGpuThermalGuard(_ => Sample(46), (serial, fingerprint) => service.Restore(serial, fingerprint, [Gpu]));
        var outcome = guard.Run("quest", "fp", _ => Sample(46), (serial, fingerprint) => service.Restore(serial, fingerprint, [Gpu]), () => Now, (_, _) => { }, CancellationToken.None);

        Assert.True(outcome.Restored);
        Assert.Equal(PropertyTransactionStatus.Restored, outcome.RestorationStatus);
        Assert.False(outcome.RestorationPending);
        Assert.Null(store.Read("quest", Gpu));
        Assert.Equal(1, store.Clears);
        Assert.True(guard.AutomaticReapplyBlocked);
    }

    [Fact]
    public void StoreWithoutClearStillReportsThatARebootIsNeeded()
    {
        var store = new WriteOnlyStore();
        var service = new AdbPropertyTransactionService(store);
        service.Apply("quest", "Quest 3", "fp", Changes(Gpu, "7"));

        var restored = service.Restore("quest", "fp", [Gpu]);

        Assert.Equal(PropertyTransactionStatus.Incomplete, restored.Status);
        Assert.Contains(restored.Details, detail => detail.Contains("Reboot", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("7", store.Read("quest", Gpu));
    }

    [Fact]
    public void AnExternalValueIsLeftInPlaceWhenTheOriginalWasUnset()
    {
        var store = new ClearableStore();
        var service = new AdbPropertyTransactionService(store);
        service.Apply("quest", "Quest 3", "fp", Changes(Gpu, "7"));
        store.Write("quest", Gpu, "5");

        var restored = service.Restore("quest", "fp", [Gpu]);

        Assert.Equal(PropertyTransactionStatus.Conflict, restored.Status);
        Assert.Equal("5", store.Read("quest", Gpu));
        Assert.Equal(0, store.Clears);
    }

    [Fact]
    public void AClearThatDoesNotReadBackEmptyStaysIncomplete()
    {
        var store = new ClearableStore { IgnoreClear = true };
        var service = new AdbPropertyTransactionService(store);
        service.Apply("quest", "Quest 3", "fp", Changes(Gpu, "7"));

        var restored = service.Restore("quest", "fp", [Gpu]);

        Assert.Equal(PropertyTransactionStatus.Incomplete, restored.Status);
        Assert.Equal("7", store.Read("quest", Gpu));
        Assert.NotNull(restored.Snapshot);
    }

    [Fact]
    public void RollbackClearsAWriteWhoseOriginalWasUnset()
    {
        var store = new ClearableStore();
        store.Coerce["debug.oculus.refreshRate"] = "120";
        var service = new AdbPropertyTransactionService(store);

        var result = service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string>
        {
            [Gpu] = "7",
            ["debug.oculus.refreshRate"] = "144"
        });

        Assert.Equal(PropertyTransactionStatus.RolledBack, result.Status);
        Assert.Null(store.Read("quest", Gpu));
        Assert.Null(store.Read("quest", "debug.oculus.refreshRate"));
    }

    [Theory]
    [InlineData("4; reboot")]
    [InlineData("4 5")]
    [InlineData("$(id)")]
    [InlineData("4`id`")]
    public void AnOriginalValueThatSetpropCannotRestoreSafelyIsNotSnapshotted(string original)
    {
        var store = new ClearableStore();
        store.Write("quest", Gpu, original);
        var path = TempPath();
        try
        {
            var service = new AdbPropertyTransactionService(store, path);
            var result = service.Apply("quest", "Quest 3", "fp", Changes(Gpu, "7"));

            Assert.Equal(PropertyTransactionStatus.Failed, result.Status);
            Assert.Contains("cannot be restored safely", result.Summary, StringComparison.Ordinal);
            Assert.Equal(original, store.Read("quest", Gpu));
            Assert.False(File.Exists(path));
            Assert.Equal(1, store.Writes);
        }
        finally
        {
            Delete(path);
        }
    }

    [Theory]
    [InlineData(Gpu, "4;reboot", "7")]
    [InlineData(Gpu, "4", "7 && reboot")]
    [InlineData("persist.sys.anything", "4", "7")]
    [InlineData("debug.oculus.gpuLevel;reboot", "4", "7")]
    public void ARecoveryFileWithAnUnsafeEntryIsTreatedAsCorrupt(string name, string original, string applied)
    {
        var store = new ClearableStore();
        store.Write("quest", Gpu, "7");
        var path = TempPath();
        try
        {
            var snapshot = new AdbPropertySnapshot
            {
                Serial = "quest",
                Model = "Quest 3",
                Fingerprint = "fp",
                CapturedUtc = Now,
                Properties =
                [
                    new TrackedHeadsetProperty
                    {
                        Name = name,
                        OriginalPresence = PropertyPresence.Present,
                        OriginalValue = original,
                        AppliedValue = applied
                    }
                ]
            };
            File.WriteAllText(path, JsonSerializer.Serialize(snapshot));
            var writesBefore = store.Writes;
            var service = new AdbPropertyTransactionService(store, path);

            var restored = service.Restore("quest", "fp");
            var applyResult = service.Apply("quest", "Quest 3", "fp", Changes(Gpu, "4"));

            Assert.Equal(PropertyTransactionStatus.Failed, restored.Status);
            Assert.Contains("corrupt", restored.Summary, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(PropertyTransactionStatus.Failed, applyResult.Status);
            Assert.Equal(writesBefore, store.Writes);
            Assert.Equal(0, store.Clears);
            Assert.True(File.Exists(path));
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void ClearCommandQuotesTheEmptyValueForTheDeviceShell()
    {
        Assert.Equal("setprop debug.oculus.gpuLevel ''", AdbService.BuildClearPropCommand(Gpu));
        Assert.Equal("setprop debug.oculus.refreshRate ''", AdbService.BuildClearPropCommand("debug.oculus.refreshRate"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("persist.oculus.gpuLevel")]
    [InlineData("debug.oculus.gpuLevel;reboot")]
    [InlineData("debug.oculus.gpuLevel ''; reboot")]
    [InlineData("debug.oculus gpuLevel")]
    [InlineData("debug.$(id)")]
    public void ClearCommandRefusesNamesThatAreNotPlainDebugProperties(string name)
    {
        Assert.Throws<ArgumentException>(() => AdbService.BuildClearPropCommand(name));
    }

    [Theory]
    [InlineData(0, ThermalGuardAction.Continue)]
    [InlineData(2, ThermalGuardAction.Continue)]
    [InlineData(3, ThermalGuardAction.Restore)]
    [InlineData(6, ThermalGuardAction.Restore)]
    public void NumericAndroidThermalStatusIsEvaluated(int status, ThermalGuardAction expected)
    {
        // Shape of AOSP ThermalManagerService's dump: the overall status is an integer.
        var dump = string.Join('\n',
            "IsStatusOverride: false",
            "ThermalEventListeners:",
            "\tcallbacks: 1",
            $"Thermal Status: {status}",
            "Cached temperatures:",
            "\tTemperature{mValue=38.0, mType=2, mName=battery, mStatus=0}",
            "HAL Ready: true");

        var decision = ExperimentalGpuThermalPolicy.Evaluate(new ThermalReading
        {
            HeadsetReachable = true,
            BatteryCelsius = 38,
            ThermalStatusText = dump,
            SampledUtc = Now
        }, Now);

        Assert.Equal(status, ExperimentalGpuThermalPolicy.ParseThermalStatus(dump));
        Assert.Equal(expected, decision.Action);
        if (expected == ThermalGuardAction.Restore)
        {
            Assert.Contains("thermal status is " + status, decision.Reason, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("HAL Ready: true")]
    [InlineData("Thermal Status: high")]
    public void MissingThermalStatusIsNotParsed(string? dump)
    {
        Assert.Null(ExperimentalGpuThermalPolicy.ParseThermalStatus(dump));
    }

    [Fact]
    public void ALockedThermalLatchFailsClosedWithoutThrowing()
    {
        var path = TempPath();
        try
        {
            File.WriteAllText(path, "{\"Blocked\":false,\"Owned\":false}");
            using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var guard = new ExperimentalGpuThermalGuard(_ => Sample(30), (_, _) => throw new InvalidOperationException("must not restore"), latchPath: path);

            Assert.True(guard.AutomaticReapplyBlocked);
            Assert.True(guard.RestorationPending);
            Assert.Contains("unreadable", guard.PendingSummary, StringComparison.OrdinalIgnoreCase);
            Assert.Null(guard.RecoverPendingLease());
        }
        finally
        {
            Delete(path);
        }
    }

    private static Dictionary<string, string> Changes(string name, string value) => new() { [name] = value };

    private static ThermalReading Sample(double celsius) => new()
    {
        HeadsetReachable = true,
        BatteryCelsius = celsius,
        SampledUtc = Now
    };

    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mqt-restore-" + Guid.NewGuid().ToString("N") + ".json");

    private static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private class WriteOnlyStore : IHeadsetPropertyStore
    {
        protected readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);
        public Dictionary<string, string> Coerce { get; } = new(StringComparer.Ordinal);
        public int Writes { get; private set; }

        public string? Read(string serial, string name) =>
            Values.TryGetValue(serial + "|" + name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

        public void Write(string serial, string name, string value)
        {
            Writes++;
            Values[serial + "|" + name] = Coerce.TryGetValue(name, out var coerced) ? coerced : value;
        }
    }

    private sealed class ClearableStore : WriteOnlyStore, IHeadsetPropertyStore
    {
        public int Clears { get; private set; }
        public bool IgnoreClear { get; init; }

        public void Clear(string serial, string name)
        {
            Clears++;
            if (!IgnoreClear)
            {
                Values[serial + "|" + name] = string.Empty;
            }
        }
    }
}

public class ExperimentalRefreshReleaseTests
{
    [Fact]
    public void RefreshReleaseRestoresOnlyTheRefreshPropertyAndKeepsGpuOwnership()
    {
        var store = new SimpleStore();
        store.Write("quest", "debug.oculus.gpuLevel", "4");
        store.Write("quest", "debug.oculus.refreshRate", "90");
        var path = Path.Combine(Path.GetTempPath(), "mqt-refresh-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var service = new AdbPropertyTransactionService(store, path);
            service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { ["debug.oculus.gpuLevel"] = "7" });
            service.Apply("quest", "Quest 3", "fp", new Dictionary<string, string> { ["debug.oculus.refreshRate"] = "144" });
            Assert.True(service.TracksProperty("quest", "debug.oculus.refreshRate"));
            Assert.False(service.TracksProperty("other", "debug.oculus.refreshRate"));

            var released = service.Restore("quest", "fp", ["debug.oculus.refreshRate"]);

            Assert.Equal(PropertyTransactionStatus.Restored, released.Status);
            Assert.Equal("90", store.Read("quest", "debug.oculus.refreshRate"));
            Assert.Equal("7", store.Read("quest", "debug.oculus.gpuLevel"));
            Assert.False(service.TracksProperty("quest", "debug.oculus.refreshRate"));
            Assert.True(service.TracksProperty("quest", "debug.oculus.gpuLevel"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
        }
    }

    [Fact]
    public void ACorruptSnapshotDoesNotReportTrackedProperties()
    {
        var path = Path.Combine(Path.GetTempPath(), "mqt-refresh-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{ not json");
            var service = new AdbPropertyTransactionService(new SimpleStore(), path);
            Assert.False(service.TracksProperty("quest", "debug.oculus.refreshRate"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private sealed class SimpleStore : IHeadsetPropertyStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public string? Read(string serial, string name) =>
            _values.TryGetValue(serial + "|" + name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
        public void Write(string serial, string name, string value) => _values[serial + "|" + name] = value;
    }
}

public class ThermalDisclosureTests
{
    [Fact]
    public void DisclaimerStatesTheDocumentedPinOverrideInsteadOfClaimingNothingChanged()
    {
        var text = ExperimentalGpuThermalPolicy.GateDisclaimer;
        Assert.Contains("not an established universal hardware safety limit", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("overrides the one-level reduction", text, StringComparison.Ordinal);
        Assert.DoesNotContain("thermal management is unchanged", text, StringComparison.OrdinalIgnoreCase);

        var refusal = ExperimentalGpuPolicy.Evaluate(true, "Quest 3", 46).Refusal;
        Assert.NotNull(refusal);
        Assert.DoesNotContain("thermal limits are unchanged", refusal, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("overrides", refusal, StringComparison.Ordinal);
    }
}

public class AbsentOriginalOwnershipTests
{
    [Fact]
    public void ASnapshotWithoutAnAppliedValueIsNotCleared()
    {
        var store = new OwnershipStore();
        store.Write("quest", "debug.oculus.gpuLevel", "7");
        var path = Path.Combine(Path.GetTempPath(), "mqt-owner-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var snapshot = new AdbPropertySnapshot
            {
                Serial = "quest",
                Fingerprint = "fp",
                CapturedUtc = DateTimeOffset.UtcNow,
                Properties = [new TrackedHeadsetProperty { Name = "debug.oculus.gpuLevel", OriginalPresence = PropertyPresence.AbsentOrEmpty }]
            };
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(snapshot));

            var restored = new AdbPropertyTransactionService(store, path).Restore("quest", "fp", ["debug.oculus.gpuLevel"]);

            Assert.Equal(PropertyTransactionStatus.Incomplete, restored.Status);
            Assert.Equal(0, store.Clears);
            Assert.Equal("7", store.Read("quest", "debug.oculus.gpuLevel"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private sealed class OwnershipStore : IHeadsetPropertyStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public int Clears { get; private set; }
        public string? Read(string serial, string name) =>
            _values.TryGetValue(serial + "|" + name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
        public void Write(string serial, string name, string value) => _values[serial + "|" + name] = value;
        public void Clear(string serial, string name)
        {
            Clears++;
            _values[serial + "|" + name] = string.Empty;
        }
    }
}
