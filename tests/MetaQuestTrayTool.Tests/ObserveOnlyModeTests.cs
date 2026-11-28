using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>Troubleshooting Mode — Observe Only (Phase 3, DIAG-001). Fake clock; no timers.</summary>
public class ObserveOnlyModeTests
{
    private sealed class Clock
    {
        public DateTime Now { get; set; } = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    }

    [Fact]
    public void ObserveOnly_Off_AllowsEverything()
    {
        var policy = new AutomationPolicy();

        Assert.All(Enum.GetValues<AutomaticAction>(), action => Assert.True(policy.Allows(action, "x")));
    }

    [Fact]
    public void ObserveOnly_On_SuppressesEveryAutomaticActionAndLogsWouldHaveOnce()
    {
        var log = new List<string>();
        var clock = new Clock();
        var policy = new AutomationPolicy(log.Add, () => clock.Now);
        policy.SetObserveOnly(true, "test");
        log.Clear();

        Assert.All(Enum.GetValues<AutomaticAction>(), action => Assert.False(policy.Allows(action, "do it")));
        Assert.False(policy.Allows(AutomaticAction.AudioSwitching, "do it"));
        clock.Now += AutomationPolicy.SuppressedLogInterval;
        Assert.False(policy.Allows(AutomaticAction.AudioSwitching, "do it"));

        Assert.Equal(Enum.GetValues<AutomaticAction>().Length + 1, log.Count);
        Assert.All(log, line => Assert.StartsWith("Observe-only: would do it", line, StringComparison.Ordinal));
    }

    [Fact]
    public void ObserveOnly_ToggleIsIdempotentAndRaisesChangedOnce()
    {
        var policy = new AutomationPolicy();
        var changes = 0;
        policy.Changed += (_, _) => changes++;

        var on = policy.SetObserveOnly(true, "test");
        var again = policy.SetObserveOnly(true, "test");
        policy.SetObserveOnly(false, "test");

        Assert.Contains("Thermal protection", on, StringComparison.Ordinal);
        Assert.Contains("already on", again, StringComparison.Ordinal);
        Assert.Equal(2, changes);
        Assert.False(policy.ObserveOnly);
    }

    [Fact]
    public void ObserveOnly_HasNoThermalGate()
    {
        // The thermal watch is not an AutomaticAction: observe-only cannot switch it off.
        Assert.DoesNotContain(Enum.GetNames<AutomaticAction>(), name => name.Contains("Thermal", StringComparison.OrdinalIgnoreCase));
    }
}
