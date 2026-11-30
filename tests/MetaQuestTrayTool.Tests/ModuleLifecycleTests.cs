using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Modules;

namespace MetaQuestTrayTool.Tests;

/// <summary>A module that counts what it holds, so tests can prove nothing is left behind.</summary>
internal sealed class CountingModule(string name = "Counting") : IOnDemandModule
{
    public int Held;
    public int ActivateCalls;
    public int DeactivateCalls;
    public string? Unavailable;
    public Exception? FailActivation;
    public CancellationToken Lifetime;

    public string Name { get; } = name;

    public string? CheckAvailability() => Unavailable;

    public void Activate(CancellationToken lifetime)
    {
        ActivateCalls++;
        Lifetime = lifetime;
        Held++; // acquired before a possible failure, like a timer created before a process fails to start
        if (FailActivation is { } failure)
        {
            throw failure;
        }
    }

    public void Deactivate()
    {
        DeactivateCalls++;
        Held = 0;
    }
}

internal sealed class FakeTelemetryTimer(Action callback, List<FakeTelemetryTimer> registry) : ITelemetryTimer
{
    public TimeSpan? Period { get; private set; }
    public TimeSpan? DueTime { get; private set; }
    public bool Disposed { get; private set; }

    public void Change(TimeSpan dueTime, TimeSpan period)
    {
        DueTime = dueTime;
        Period = period;
    }

    public void Fire()
    {
        if (!Disposed)
        {
            callback();
        }
    }

    public void Dispose()
    {
        Disposed = true;
        registry.Remove(this);
    }
}

/// <summary>
/// docs/RESOURCE-EFFICIENCY.md: optional modules hold nothing until a consumer asks, release everything when the last
/// one leaves, never run twice, survive failures without loops, and the shared telemetry hub runs one collector at the
/// interval its most demanding consumer needs — and none at all without consumers.
/// </summary>
public sealed class ModuleLifecycleTests
{
    private DateTimeOffset _now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private OnDemandModuleHost Host(CountingModule module, List<string>? log = null) =>
        new(module, message => log?.Add(message), () => _now, TimeSpan.FromSeconds(30));

    [Fact]
    public void NothingIsHeldUntilAConsumerAsks()
    {
        var module = new CountingModule();
        using var host = Host(module);
        Assert.Equal(ModuleState.Inactive, host.State);
        Assert.Equal(0, module.ActivateCalls);
        Assert.Equal(0, module.Held);
    }

    [Fact]
    public void TheFirstConsumerActivatesAndTheLastReleasesEverything()
    {
        var module = new CountingModule();
        using var host = Host(module);
        var a = host.Acquire("page");
        var b = host.Acquire("benchmark");
        Assert.Equal(ModuleState.Active, host.State);
        Assert.Equal(1, module.ActivateCalls); // never a second instance or a second activation
        Assert.Equal(2, host.Consumers);

        a.Dispose();
        a.Dispose(); // a lease releases once
        Assert.Equal(ModuleState.Active, host.State);
        Assert.Equal(1, host.Consumers);

        b.Dispose();
        Assert.Equal(ModuleState.Inactive, host.State);
        Assert.Equal(0, module.Held);
        Assert.True(module.Lifetime.IsCancellationRequested, "Work the module started is told to stop.");
    }

    [Fact]
    public void RepeatedActivationCyclesLeaveNothingBehind()
    {
        var module = new CountingModule();
        using var host = Host(module);
        for (var i = 0; i < 200; i++)
        {
            using (host.Acquire("cycle"))
            {
                Assert.Equal(1, module.Held);
            }

            Assert.Equal(0, module.Held);
        }

        Assert.Equal(200, host.Activations);
        Assert.Equal(200, host.Deactivations);
        Assert.Equal(0, host.Consumers);
    }

    [Fact]
    public void ADisabledModuleNeverActivatesAndComesBackWhenEnabled()
    {
        var module = new CountingModule();
        using var host = Host(module);
        host.Enabled = false;
        using var lease = host.Acquire("page");
        Assert.Equal(ModuleState.Disabled, host.State);
        Assert.Equal(0, module.ActivateCalls);

        host.Enabled = true;
        Assert.Equal(ModuleState.Active, host.State);
        host.Enabled = false;
        Assert.Equal(ModuleState.Disabled, host.State);
        Assert.Equal(0, module.Held);
    }

    [Fact]
    public void SuspendReleasesButKeepsConsumersAndResumeRestores()
    {
        var module = new CountingModule();
        using var host = Host(module);
        using var lease = host.Acquire("vr menu");
        host.Suspend("PCVR Performance");
        Assert.Equal(ModuleState.Suspended, host.State);
        Assert.Equal(0, module.Held);
        Assert.Equal(1, host.Consumers);
        Assert.Contains("PCVR Performance", host.Describe());

        using var another = host.Acquire("dashboard"); // asking again does not override a suspension
        Assert.Equal(ModuleState.Suspended, host.State);

        host.Resume();
        Assert.Equal(ModuleState.Active, host.State);
        Assert.Equal(1, module.Held);
    }

    [Fact]
    public void AFailedActivationReleasesWhatItHeldAndIsRetriedOnlyAfterTheDelay()
    {
        var log = new List<string>();
        var module = new CountingModule { FailActivation = new InvalidOperationException("probe missing") };
        using var host = Host(module, log);
        using var first = host.Acquire("page");
        Assert.Equal(ModuleState.Faulted, host.State);
        Assert.Equal(0, module.Held);
        Assert.Contains("probe missing", host.LastError);
        Assert.Contains(log, l => l.Contains("will be retried", StringComparison.Ordinal));

        using (host.Acquire("again too soon"))
        {
            Assert.Equal(1, module.ActivateCalls); // no retry loop
        }

        module.FailActivation = null;
        _now = _now.AddSeconds(31);
        using var later = host.Acquire("later");
        Assert.Equal(ModuleState.Active, host.State);
        Assert.Equal(2, module.ActivateCalls);
    }

    [Fact]
    public void AnUnavailableModuleSaysWhyAndHoldsNothing()
    {
        var module = new CountingModule { Unavailable = "SteamVR is not installed" };
        using var host = Host(module);
        using var lease = host.Acquire("vr menu");
        Assert.Equal(ModuleState.Unavailable, host.State);
        Assert.Equal(0, module.ActivateCalls);
        Assert.Contains("SteamVR is not installed", host.Describe());
    }

    [Fact]
    public void DisposeReleasesAndRefusesNewConsumers()
    {
        var module = new CountingModule();
        var host = Host(module);
        var lease = host.Acquire("page");
        host.Dispose();
        Assert.Equal(ModuleState.Disposed, host.State);
        Assert.Equal(0, module.Held);
        lease.Dispose(); // harmless after disposal
        Assert.Throws<ObjectDisposedException>(() => host.Acquire("late"));
    }

    [Fact]
    public void StateChangesAreReportedOutsideTheLock()
    {
        var module = new CountingModule();
        using var host = Host(module);
        var seen = new List<ModuleState>();
        host.StateChanged += (_, state) =>
        {
            seen.Add(state);
            _ = host.Describe(); // would deadlock if raised under the lock on another thread; must simply work here
        };
        using (host.Acquire("page"))
        {
        }

        Assert.Equal([ModuleState.Active, ModuleState.Inactive], seen);
    }

    [Fact]
    public void ConcurrentConsumersNeverActivateTwice()
    {
        var module = new CountingModule();
        using var host = Host(module);
        Parallel.For(0, 64, _ =>
        {
            using var lease = host.Acquire("parallel");
            Assert.True(module.Held <= 1);
        });
        Assert.Equal(0, module.Held);
        Assert.Equal(0, host.Consumers);
        Assert.Equal(host.Activations, host.Deactivations);
    }

    [Fact]
    public void TheRegistryRefusesDuplicatesAndReleasesEveryModuleAtExit()
    {
        var a = new CountingModule("A");
        var b = new CountingModule("B");
        var registry = new ModuleRegistry();
        var hostA = registry.Register(Host(a));
        registry.Register(Host(b));
        Assert.Throws<InvalidOperationException>(() => registry.Register(Host(new CountingModule("A"))));
        hostA.Acquire("x");
        registry.Dispose();
        Assert.All(registry.Hosts, h => Assert.Equal(ModuleState.Disposed, h.State));
        Assert.Equal(0, a.Held);
        Assert.Equal(2, registry.Describe().Count());
    }

    // ---- shared telemetry -------------------------------------------------------------------------------------------

    private SharedTelemetryHub Hub(List<FakeTelemetryTimer> timers, Func<TelemetrySample>? sample = null, Action? onSample = null)
    {
        var count = 0;
        return new SharedTelemetryHub(
            "PC telemetry",
            sample ?? (() =>
            {
                onSample?.Invoke();
                count++;
                return new TelemetrySample(
                    [TelemetryMetric.AvailableNumber("PcGpuUtilization", "%", count, MetricQuality.Measured, "test", null, _now, null)],
                    "sample " + count);
            }),
            null,
            callback =>
            {
                FakeTelemetryTimer? timer = null;
                timer = new FakeTelemetryTimer(callback, timers);
                timers.Add(timer);
                return timer;
            },
            () => _now);
    }

    [Fact]
    public void WithoutSubscribersTheHubCollectsNothing()
    {
        var timers = new List<FakeTelemetryTimer>();
        using var hub = Hub(timers);
        Assert.Empty(timers);
        Assert.Equal(0, hub.SamplesTaken);
        Assert.Null(hub.EffectiveInterval);
        Assert.Equal(ModuleState.Inactive, hub.Host.State);
    }

    [Fact]
    public void ManyConsumersShareOneCollectorAtTheShortestInterval()
    {
        var timers = new List<FakeTelemetryTimer>();
        using var hub = Hub(timers);
        var pageSeen = new List<long>();
        var menuSeen = new List<long>();
        var page = hub.Subscribe("Performance page", TimeSpan.FromSeconds(5), s => pageSeen.Add(s.Sequence));
        var menu = hub.Subscribe("VR menu", TimeSpan.FromSeconds(2), s => menuSeen.Add(s.Sequence));

        var timer = Assert.Single(timers); // one collector, not one loop per consumer
        Assert.Equal(TimeSpan.FromSeconds(2), timer.Period);
        timer.Fire();
        timer.Fire();
        Assert.Equal(2, hub.SamplesTaken);
        Assert.Equal([1L, 2L], pageSeen);
        Assert.Equal(pageSeen, menuSeen);

        // The demanding consumer leaves: collection slows down again.
        menu.Dispose();
        Assert.Equal(TimeSpan.FromSeconds(5), Assert.Single(timers).Period);

        // The last consumer leaves: the timer is gone and nothing runs.
        page.Dispose();
        Assert.Empty(timers);
        Assert.Equal(ModuleState.Inactive, hub.Host.State);
        Assert.Null(hub.EffectiveInterval);
    }

    [Fact]
    public void IntervalsAreClampedAndCanChange()
    {
        var timers = new List<FakeTelemetryTimer>();
        using var hub = Hub(timers);
        using var fast = hub.Subscribe("too fast", TimeSpan.FromMilliseconds(10), _ => { });
        Assert.Equal(SharedTelemetryHub.MinimumInterval, Assert.Single(timers).Period);
        Assert.Equal(TimeSpan.Zero, timers[0].DueTime); // first sample right away

        fast.ChangeInterval(TimeSpan.FromHours(1));
        Assert.Equal(SharedTelemetryHub.MaximumInterval, timers[0].Period);
    }

    [Fact]
    public void OneSampleAtATimeAndOneOffReadersReuseRecentResults()
    {
        var timers = new List<FakeTelemetryTimer>();
        SharedTelemetryHub? hub = null;
        TelemetrySnapshot? nested = null;
        var reentered = false;
        hub = Hub(timers, onSample: () =>
        {
            if (!reentered)
            {
                reentered = true;
                // A second request while the first collection runs does not start another probe.
                nested = hub!.SampleNow(TimeSpan.Zero);
            }
        });
        using (hub)
        {
            var first = hub.SampleNow(TimeSpan.Zero);
            Assert.NotNull(first);
            Assert.Null(nested);
            Assert.Equal(1, hub.SamplesTaken);

            _now = _now.AddMilliseconds(300);
            Assert.Same(first, hub.SampleNow(TimeSpan.FromMilliseconds(500)));
            Assert.Equal(1, hub.SamplesTaken);

            _now = _now.AddSeconds(1);
            Assert.NotSame(first, hub.SampleNow(TimeSpan.FromMilliseconds(500)));
            Assert.Equal(2, hub.SamplesTaken);
            Assert.Empty(timers); // one-off readings hold nothing
        }
    }

    [Fact]
    public void HistoryIsBounded()
    {
        var timers = new List<FakeTelemetryTimer>();
        using var hub = Hub(timers);
        using var sub = hub.Subscribe("page", TimeSpan.FromSeconds(1), _ => { });
        for (var i = 0; i < SharedTelemetryHub.HistoryCapacity + 50; i++)
        {
            timers[0].Fire();
        }

        Assert.Equal(SharedTelemetryHub.HistoryCapacity, hub.History.Count);
        Assert.Equal(SharedTelemetryHub.HistoryCapacity + 50, hub.Latest!.Sequence);
    }

    [Fact]
    public void AFailingConsumerOrSamplerStopsNothing()
    {
        var timers = new List<FakeTelemetryTimer>();
        var fail = true;
        using var hub = Hub(timers, sample: () => fail
            ? throw new InvalidOperationException("nvidia-smi crashed")
            : new TelemetrySample([], "ok"));
        var good = new List<TelemetrySnapshot>();
        using var bad = hub.Subscribe("bad", TimeSpan.FromSeconds(5), _ => throw new InvalidOperationException("consumer bug"));
        using var ok = hub.Subscribe("good", TimeSpan.FromSeconds(5), good.Add);
        timers[0].Fire();
        Assert.Contains("nvidia-smi crashed", Assert.Single(good).Detail);
        fail = false;
        timers[0].Fire();
        Assert.Equal("ok", good[1].Detail);
        Assert.Equal(ModuleState.Active, hub.Host.State);
    }

    [Fact]
    public void UnavailableMeasurementsStayUnavailable()
    {
        // The PC sampler reports a missing nvidia-smi as unavailable metrics, never as zero.
        var metrics = PcTelemetry.FromProbe(null, "nvidia-smi returned no data.", null, DateTimeOffset.UnixEpoch);
        Assert.All(metrics.Where(m => m.Name.StartsWith("PcGpu", StringComparison.Ordinal)), m => Assert.Equal(MetricAvailability.Unavailable, m.Availability));
    }

    [Fact]
    public void TheTrayRegistersTheSharedCollectorAndThePerformancePageUsesIt()
    {
        // Source contract: the page no longer runs its own nvidia-smi loop, and the benchmark reuses recent samples.
        var root = RepositoryRoot();
        var page = File.ReadAllText(Path.Combine(root, "src", "MetaQuestTrayTool", "Views", "Pages", "PerformancePage.xaml.cs"));
        Assert.DoesNotContain("PcTelemetry.TryQueryNvidiaSmi", page);
        Assert.Contains("App.Instance.Telemetry.Subscribe(", page);
        Assert.Contains("App.Instance.Telemetry.SampleNow(", page);
        var app = File.ReadAllText(Path.Combine(root, "src", "MetaQuestTrayTool", "App.xaml.cs"));
        Assert.Contains("Modules.Register(Telemetry.Host);", app);
        Assert.Contains("Modules.Dispose();", app);
        var callers = Directory.EnumerateFiles(Path.Combine(root, "src", "MetaQuestTrayTool"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("TryQueryNvidiaSmi(", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Equal(["PcTelemetry.cs"], callers); // one collector owns the probe
    }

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
