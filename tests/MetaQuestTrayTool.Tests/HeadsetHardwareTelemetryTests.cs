using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// TEL-004 / TEL-006 / CAP-004. Outputs are representative of AOSP sysfs and dumpsys formats; whether each
/// file is readable by the adb shell user on a given Horizon OS build is HW-006 and is not claimed here.
/// </summary>
public class HeadsetHardwareTelemetryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
    private const string Kgsl = HeadsetHardwareTelemetry.KgslDirectory;

    private static string Output(
        string gpuCur = "492000000",
        string busy = "37 %",
        string stat = "cpu  1000 0 500 8000 100 0 0 0 0 0\ncpu0 300 0 100 2000 0 0 0 0 0 0\ncpu1 300 0 100 2000 0 0 0 0 0 0",
        string cpuLevel = "",
        string gpuLevel = "4",
        string thermal = "Thermal Status: 0",
        string battery = "Current Battery Service state:\n  AC powered: false\n  USB powered: true\n  Wireless powered: false\n  status: 2\n  level: 81\n  temperature: 336") =>
        string.Join("\n",
            "@@prop:ro.product.model=Quest 3",
            "@@prop:ro.product.device=eureka",
            "@@prop:ro.product.manufacturer=Oculus",
            "@@prop:ro.board.platform=kalama",
            "@@prop:ro.hardware=eureka",
            "@@prop:ro.build.version.release=14",
            "@@prop:ro.build.version.incremental=72412300059200540",
            "@@prop:ro.build.fingerprint=oculus/eureka/eureka:14/UP1A/72412300059200540:user/release-keys",
            "@@prop:debug.oculus.cpuLevel=" + cpuLevel,
            "@@prop:debug.oculus.gpuLevel=" + gpuLevel,
            "@@file:" + Kgsl + "/devfreq/cur_freq", gpuCur,
            "@@file:" + Kgsl + "/devfreq/max_freq", "599000000",
            "@@file:" + Kgsl + "/devfreq/min_freq", "285000000",
            "@@file:" + Kgsl + "/gpu_busy_percentage", busy,
            "@@file:" + Kgsl + "/gpubusy", "120 1000",
            "@@file:/sys/devices/system/cpu/cpufreq/policy0/related_cpus", "0 1 2 3",
            "@@file:/sys/devices/system/cpu/cpufreq/policy0/scaling_cur_freq", "1497600",
            "@@file:/sys/devices/system/cpu/cpufreq/policy0/cpuinfo_max_freq", "2054400",
            "@@file:/sys/devices/system/cpu/cpufreq/policy0/scaling_max_freq", "2054400",
            "@@file:/sys/devices/system/cpu/cpufreq/policy4/related_cpus", "4 5 6",
            "@@file:/sys/devices/system/cpu/cpufreq/policy4/scaling_cur_freq", "cat: /sys/devices/system/cpu/cpufreq/policy4/scaling_cur_freq: Permission denied",
            "@@file:/sys/devices/system/cpu/cpufreq/policy4/cpuinfo_max_freq", "2361600",
            "@@file:/sys/devices/system/cpu/cpufreq/policy4/scaling_max_freq", "2361600",
            "@@stat", stat,
            "@@battery", battery,
            "@@thermal", thermal,
            "@@end");

    [Fact]
    public void MeasuredClocksReadbacksAndBatteryAreParsedWithTheirSources()
    {
        var sample = HeadsetHardwareTelemetry.Parse(Output(), T0);

        Assert.Equal(HeadsetFamily.Quest3, sample.Family);
        Assert.Equal("eureka", sample.DeviceCodename);
        Assert.Equal(492, sample.GpuClockMHz.Value);
        Assert.Equal(HardwareMetricState.Measured, sample.GpuClockMHz.State);
        Assert.Equal(599, sample.GpuMaxClockMHz.Value);
        Assert.Equal(37, sample.GpuBusyPercent.Value);
        Assert.Equal(4, sample.GpuLevelReadback.Value);
        Assert.Equal(HardwareMetricState.PropertyReadback, sample.GpuLevelReadback.State);
        Assert.Equal("not set (dynamic)", sample.CpuLevelReadback.Text);
        Assert.Equal(2, sample.CpuClusters.Count);
        Assert.Equal("0–3", sample.CpuClusters[0].Cpus);
        Assert.Equal(1497.6, sample.CpuClusters[0].CurrentMHz.Value);
        Assert.Equal(HardwareMetricState.Unavailable, sample.CpuClusters[1].CurrentMHz.State);
        Assert.Contains("permission denied", sample.CpuClusters[1].CurrentMHz.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2361.6, sample.CpuClusters[1].MaxMHz.Value);
        Assert.Equal(33.6, sample.BatteryCelsius.Value);
        Assert.Equal(81, sample.BatteryLevel.Value);
        Assert.Equal("USB", sample.PowerSource);
        Assert.Equal("charging", sample.ChargingStatus);
        Assert.Equal(0, sample.ThermalStatus.Value);
        Assert.True(sample.ChargingBoostMayApply);
    }

    [Fact]
    public void UnreadableOrImplausibleValuesAreUnavailableNeverZero()
    {
        var denied = HeadsetHardwareTelemetry.Parse(Output(gpuCur: "cat: " + Kgsl + "/devfreq/cur_freq: Permission denied", busy: "cat: x: No such file or directory", thermal: ""), T0);
        Assert.Null(denied.GpuClockMHz.Value);
        Assert.Equal(HardwareMetricState.Unavailable, denied.GpuClockMHz.State);
        Assert.Contains("permission denied", denied.GpuClockMHz.Reason, StringComparison.OrdinalIgnoreCase);
        // gpu_busy_percentage missing: the gpubusy busy/total window is used instead.
        Assert.Equal(12, denied.GpuBusyPercent.Value);
        Assert.Equal("sysfs kgsl gpubusy", denied.GpuBusyPercent.Source);
        Assert.Equal(HardwareMetricState.Unavailable, denied.ThermalStatus.State);

        Assert.Equal(HardwareMetricState.Unavailable, HeadsetHardwareTelemetry.Parse(Output(gpuCur: "0"), T0).GpuClockMHz.State);
        Assert.Equal(HardwareMetricState.Unavailable, HeadsetHardwareTelemetry.Parse(Output(gpuCur: "99999999999"), T0).GpuClockMHz.State);
        Assert.Equal(HardwareMetricState.Unavailable, HeadsetHardwareTelemetry.Parse(Output(gpuCur: "fast"), T0).GpuClockMHz.State);
        Assert.Equal(HardwareMetricState.Unavailable, HeadsetHardwareTelemetry.Parse(Output(battery: "  temperature: 1200"), T0).BatteryCelsius.State);

        var telemetry = denied.ToTelemetry(T0, "headset");
        var clock = Assert.Single(telemetry, metric => metric.Name == "HeadsetGpuClock");
        Assert.Equal(MetricAvailability.Unavailable, clock.Availability);
        Assert.Null(clock.Value);
    }

    [Fact]
    public void CpuUtilizationNeedsTwoComparableSamples()
    {
        var first = HeadsetHardwareTelemetry.Parse(Output(), T0);
        Assert.Equal(HardwareMetricState.Unavailable, first.CpuUtilizationPercent.State);
        Assert.Contains("second sample", first.CpuUtilizationPercent.Reason, StringComparison.Ordinal);

        // +400 busy, +600 idle on the aggregate line = 40 %; cpu0 +100 busy of +200 = 50 %.
        var second = HeadsetHardwareTelemetry.Parse(
            Output(stat: "cpu  1300 0 600 8600 100 0 0 0 0 0\ncpu0 350 0 150 2100 0 0 0 0 0 0\ncpu1 300 0 100 2000 0 0 0 0 0 0"),
            T0.AddSeconds(15),
            first);
        Assert.Equal(40, second.CpuUtilizationPercent.Value);
        Assert.Equal(HardwareMetricState.Derived, second.CpuUtilizationPercent.State);
        Assert.Equal(50, second.CoreUtilization.Single(core => core.Name == "cpu0").Value);
        Assert.Equal(HardwareMetricState.Unavailable, second.CoreUtilization.Single(core => core.Name == "cpu1").State);

        var reset = HeadsetHardwareTelemetry.Parse(Output(stat: "cpu  10 0 5 80 1 0 0 0 0 0"), T0.AddSeconds(30), second);
        Assert.Equal(HardwareMetricState.Unavailable, reset.CpuUtilizationPercent.State);
        Assert.Contains("reset", reset.CpuUtilizationPercent.Reason, StringComparison.Ordinal);

        var stale = HeadsetHardwareTelemetry.Parse(Output(), T0.AddMinutes(10), first);
        Assert.Contains("too old", stale.CpuUtilizationPercent.Reason, StringComparison.Ordinal);

        var unreadable = HeadsetHardwareTelemetry.Parse(Output(stat: "head: /proc/stat: Permission denied"), T0.AddSeconds(15), first);
        Assert.Contains("not readable", unreadable.CpuUtilizationPercent.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDisplayKeepsRequestedReadbackAndMeasuredApart()
    {
        var text = HeadsetHardwareTelemetry.Parse(Output(), T0).ToDisplayText(requestedCpu: null, requestedGpu: 4);

        Assert.Contains("CPU level: requested app default · readback not set (dynamic) (property readback", text, StringComparison.Ordinal);
        Assert.Contains("GPU level: requested 4 · readback 4 (property readback", text, StringComparison.Ordinal);
        Assert.Contains("GPU clock now: 492 MHz (measured, sysfs kgsl devfreq/cur_freq)", text, StringComparison.Ordinal);
        Assert.Contains("not clock measurements", text, StringComparison.Ordinal);
        Assert.Contains("charging boost", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCommandIsAConstantBoundedReadOnlyScript()
    {
        var command = HeadsetHardwareTelemetry.Command;

        Assert.Contains("head -n 24 /proc/stat", command, StringComparison.Ordinal);
        Assert.Contains("grep -m 1 'Thermal Status'", command, StringComparison.Ordinal);
        Assert.EndsWith("true", command, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "setprop", " rm ", ">", "reboot", "am ", "pm ", "settings put", "svc " })
        {
            Assert.DoesNotContain(forbidden, command.Replace("2>&1", string.Empty, StringComparison.Ordinal).Replace("2>/dev/null", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Quest", null, HeadsetFamily.Quest1)]
    [InlineData("Oculus Quest", null, HeadsetFamily.Quest1)]
    [InlineData("Quest 2", "hollywood", HeadsetFamily.Quest2)]
    [InlineData("Oculus Quest 2", null, HeadsetFamily.Quest2)]
    [InlineData("Quest Pro", "seacliff", HeadsetFamily.QuestPro)]
    [InlineData("Quest 3", "eureka", HeadsetFamily.Quest3)]
    [InlineData("Quest_3", null, HeadsetFamily.Quest3)]
    [InlineData("Quest 3S", "panther", HeadsetFamily.Quest3S)]
    [InlineData("Quest_3S", null, HeadsetFamily.Quest3S)]
    [InlineData("Quest 3S Xbox Edition", "panther", HeadsetFamily.Quest3S)]
    [InlineData(null, "eureka", HeadsetFamily.Quest3)]
    [InlineData(null, "panther", HeadsetFamily.Unknown)]
    [InlineData("Pixel 7", "panther", HeadsetFamily.Unknown)]
    [InlineData("Galaxy A3S", null, HeadsetFamily.Unknown)]
    [InlineData("Redmi 3S", null, HeadsetFamily.Unknown)]
    [InlineData("Conquest S9", null, HeadsetFamily.Unknown)]
    [InlineData("Quest 3", "hollywood", HeadsetFamily.Unknown)]
    [InlineData("Pico 4", null, HeadsetFamily.Unknown)]
    [InlineData("", null, HeadsetFamily.Unknown)]
    public void HeadsetFamilyUsesModelAndCodenameAndRefusesContradictions(string? model, string? codename, HeadsetFamily expected)
    {
        Assert.Equal(expected, HeadsetFamilyClassifier.Classify(model, codename));
    }

    [Theory]
    [InlineData("Quest_3", "eureka", null, null, null, true)]
    [InlineData("Conquest_X", "conquest", null, null, null, false)]
    [InlineData("SM-A305", "a30", "samsung", null, null, false)]
    [InlineData("Pixel_7", "panther", "Google", null, null, false)]
    [InlineData("", "", "Oculus", null, null, true)]
    [InlineData("", "", null, "oculus/hollywood/hollywood:12/SQ3A/1:user/release-keys", null, true)]
    [InlineData("", "", null, null, "eureka", true)]
    [InlineData("Request_Tablet", "request", null, null, null, false)]
    public void MetaQuestRecognitionUsesIdentityNotASubstring(string model, string device, string? manufacturer, string? fingerprint, string? oculusDevice, bool expected)
    {
        var adb = new AdbDevice { Serial = "1WMHH000000000", State = "device", Model = model, Product = device, DeviceName = device };
        var probe = new DeviceProbe { Model = model, Device = device, Manufacturer = manufacturer, Fingerprint = fingerprint, OculusDevice = oculusDevice };

        Assert.Equal(expected, VrHeadsetClassifier.LooksLikeMetaQuest(adb, probe));
    }

    [Fact]
    public void AMonitorTickWithoutAHeadsetSampleIsLabeledALiveSample()
    {
        var monitor = new LivePerformanceMonitor();
        monitor.Start();
        var calls = 0;
        monitor.Tick(true, () => { calls++; return []; }, [], T0);
        monitor.Tick(true, () => { calls++; return []; }, [], T0.AddSeconds(5));

        Assert.Equal(1, calls);
        Assert.Equal(EvidenceKind.RuntimeEvidence, monitor.History[0].Evidence);
        Assert.Equal(EvidenceKind.LiveSample, monitor.History[1].Evidence);
    }
}
