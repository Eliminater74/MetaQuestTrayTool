using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Services;

public enum HardwareMetricState
{
    /// <summary>Read from the headset in this sample.</summary>
    Measured,

    /// <summary>A property value as stored, not a measurement of what the hardware does.</summary>
    PropertyReadback,

    /// <summary>Computed from two measured samples (CPU utilization).</summary>
    Derived,

    /// <summary>Not readable on this firmware (permission denied, missing file, or implausible value).</summary>
    Unavailable
}

/// <summary>One headset hardware value with its source. An unavailable value has no number and says why.</summary>
public sealed record HardwareMetric(string Name, double? Value, string? Text, string Unit, HardwareMetricState State, string Source, string? Reason)
{
    public static HardwareMetric Missing(string name, string unit, string source, string reason) =>
        new(name, null, null, unit, HardwareMetricState.Unavailable, source, reason);

    public string Describe()
    {
        if (State == HardwareMetricState.Unavailable)
        {
            return "unavailable (" + (Reason ?? "not readable") + ")";
        }

        var value = Value is double number
            ? number.ToString(Unit == "%" ? "0.#" : "0", CultureInfo.InvariantCulture) + (Unit.Length > 0 ? (Unit == "%" ? "%" : " " + Unit) : string.Empty)
            : Text ?? string.Empty;
        var kind = State switch
        {
            HardwareMetricState.PropertyReadback => "property readback",
            HardwareMetricState.Derived => "derived from two samples",
            _ => "measured"
        };
        return value + " (" + kind + ", " + Source + ")";
    }
}

public sealed record CpuClusterSample(string Cpus, HardwareMetric CurrentMHz, HardwareMetric MaxMHz);

/// <summary>Raw /proc/stat counters for utilization deltas.</summary>
public sealed record CpuTimes(string Name, long Busy, long Total);

/// <summary>
/// TEL-004 / TEL-006 headset side. One sample from <see cref="HeadsetHardwareTelemetry.Command"/>. Requested levels,
/// property readbacks, and measured clocks are separate fields; a documented level table is never used as a clock.
/// </summary>
public sealed class HeadsetHardwareSample
{
    public DateTimeOffset SampledUtc { get; init; }
    public string? Model { get; init; }
    public string? DeviceCodename { get; init; }
    public string? Manufacturer { get; init; }
    public string? Platform { get; init; }
    public string? AndroidVersion { get; init; }
    public string? BuildIncremental { get; init; }
    public string? Fingerprint { get; init; }
    public HeadsetFamily Family { get; init; }
    public HardwareMetric CpuLevelReadback { get; init; } = HardwareMetric.Missing("CPU level", "", "getprop", "not read");
    public HardwareMetric GpuLevelReadback { get; init; } = HardwareMetric.Missing("GPU level", "", "getprop", "not read");
    public HardwareMetric GpuClockMHz { get; init; } = HardwareMetric.Missing("GPU clock", "MHz", "kgsl", "not read");
    public HardwareMetric GpuMaxClockMHz { get; init; } = HardwareMetric.Missing("GPU max clock", "MHz", "kgsl", "not read");
    public HardwareMetric GpuMinClockMHz { get; init; } = HardwareMetric.Missing("GPU min clock", "MHz", "kgsl", "not read");
    public HardwareMetric GpuBusyPercent { get; init; } = HardwareMetric.Missing("GPU busy", "%", "kgsl", "not read");
    public IReadOnlyList<CpuClusterSample> CpuClusters { get; init; } = [];
    public HardwareMetric CpuUtilizationPercent { get; init; } = HardwareMetric.Missing("CPU utilization", "%", "/proc/stat", "needs two samples");
    public IReadOnlyList<HardwareMetric> CoreUtilization { get; init; } = [];
    public IReadOnlyList<CpuTimes> CpuTimes { get; init; } = [];
    public HardwareMetric BatteryCelsius { get; init; } = HardwareMetric.Missing("Battery temperature", "°C", "dumpsys battery", "not read");
    public HardwareMetric BatteryLevel { get; init; } = HardwareMetric.Missing("Battery level", "%", "dumpsys battery", "not read");
    public string? PowerSource { get; init; }
    public string? ChargingStatus { get; init; }
    public HardwareMetric ThermalStatus { get; init; } = HardwareMetric.Missing("Android thermal status", "", "dumpsys thermalservice", "not read");

    /// <summary>
    /// Quest 3 / 3S raise the GPU and CPU ceilings when on USB or AC power, including a Link cable (Meta,
    /// boost-cpu-gpu-levels). Reported only as an explanation, never as a measured clock.
    /// </summary>
    public bool ChargingBoostMayApply =>
        Family is HeadsetFamily.Quest3 or HeadsetFamily.Quest3S
        && PowerSource is not null
        && !PowerSource.Equals("none", StringComparison.OrdinalIgnoreCase);

    public string ToDisplayText(int? requestedCpu, int? requestedGpu)
    {
        var text = new StringBuilder();
        text.AppendLine($"Headset: {Model ?? "unknown"} · codename {DeviceCodename ?? "?"} · {Manufacturer ?? "?"} · family {Family} · platform {Platform ?? "?"} · Android {AndroidVersion ?? "?"} · build {BuildIncremental ?? "?"}");
        text.AppendLine($"CPU level: requested {(requestedCpu is int c ? c.ToString(CultureInfo.InvariantCulture) : "app default")} · readback {CpuLevelReadback.Describe()}");
        text.AppendLine($"GPU level: requested {(requestedGpu is int g ? g.ToString(CultureInfo.InvariantCulture) : "app default")} · readback {GpuLevelReadback.Describe()}");
        text.AppendLine($"GPU clock now: {GpuClockMHz.Describe()} · range {GpuMinClockMHz.Describe()} – {GpuMaxClockMHz.Describe()}");
        text.AppendLine($"GPU busy: {GpuBusyPercent.Describe()}");
        if (CpuClusters.Count == 0)
        {
            text.AppendLine("CPU clocks: unavailable (no cpufreq policy was readable)");
        }

        foreach (var cluster in CpuClusters)
        {
            text.AppendLine($"CPU {cluster.Cpus}: now {cluster.CurrentMHz.Describe()} · max {cluster.MaxMHz.Describe()}");
        }

        text.AppendLine($"CPU utilization: {CpuUtilizationPercent.Describe()}");
        if (CoreUtilization.Count > 0)
        {
            text.AppendLine("Per core: " + string.Join(", ", CoreUtilization.Select(core => core.Name + " " + (core.Value is double v ? v.ToString("0", CultureInfo.InvariantCulture) + "%" : "n/a"))));
        }

        text.AppendLine($"Battery: {BatteryCelsius.Describe()} · level {BatteryLevel.Describe()} · power {PowerSource ?? "unknown"} · {ChargingStatus ?? "status unknown"}");
        text.AppendLine($"Android thermal status: {ThermalStatus.Describe()}");
        if (ChargingBoostMayApply)
        {
            text.AppendLine("On USB/AC power a Quest 3 / 3S may run a higher GPU/CPU ceiling without any pin (Meta charging boost). Compare the measured clock, not the level.");
        }

        text.Append("A requested level and its property readback are not clock measurements; only the sysfs clocks above are measured.");
        return text.ToString();
    }

    public IReadOnlyList<TelemetryMetric> ToTelemetry(DateTimeOffset timestamp, string provider)
    {
        var metrics = new List<TelemetryMetric>();
        void Add(string name, HardwareMetric metric)
        {
            if (metric.State == HardwareMetricState.Unavailable || metric.Value is not double value)
            {
                metrics.Add(TelemetryMetric.Unavailable(name, metric.Unit, metric.Source, provider, timestamp, metric.Reason ?? "not readable"));
                return;
            }

            var quality = metric.State == HardwareMetricState.Derived ? MetricQuality.Inferred : MetricQuality.Measured;
            var note = metric.State == HardwareMetricState.PropertyReadback ? "Property readback, not a clock measurement." : null;
            metrics.Add(TelemetryMetric.AvailableNumber(name, metric.Unit, value, quality, metric.Source, provider, timestamp, note));
        }

        Add("HeadsetGpuClock", GpuClockMHz);
        Add("HeadsetGpuMaxClock", GpuMaxClockMHz);
        Add("HeadsetGpuBusy", GpuBusyPercent);
        for (var i = 0; i < CpuClusters.Count; i++)
        {
            Add("HeadsetCpuCluster" + i.ToString(CultureInfo.InvariantCulture) + "Clock", CpuClusters[i].CurrentMHz);
        }

        Add("HeadsetCpuUtilization", CpuUtilizationPercent);
        Add("HeadsetCpuLevelReadback", CpuLevelReadback);
        Add("HeadsetGpuLevelReadback", GpuLevelReadback);
        Add("HeadsetBatteryTemperature", BatteryCelsius);
        Add("HeadsetThermalStatus", ThermalStatus);
        return metrics;
    }
}

/// <summary>
/// Builds and parses one bounded, read-only headset hardware sample. The command is a constant (no user input),
/// runs as the adb shell user without root, reads only world-readable sysfs/proc files and getprop/dumpsys, and
/// prints a marker before each item so a permission error is attributed to the right value.
/// </summary>
public static class HeadsetHardwareTelemetry
{
    public const string KgslDirectory = "/sys/class/kgsl/kgsl-3d0";

    private static readonly string[] PropertyKeys =
    [
        "ro.product.model", "ro.product.device", "ro.product.manufacturer", "ro.board.platform", "ro.hardware",
        "ro.build.version.release", "ro.build.version.incremental", "ro.build.fingerprint",
        PerformancePins.CpuProperty, PerformancePins.GpuProperty
    ];

    private static readonly string[] GpuFiles =
    [
        KgslDirectory + "/devfreq/cur_freq",
        KgslDirectory + "/devfreq/max_freq",
        KgslDirectory + "/devfreq/min_freq",
        KgslDirectory + "/gpu_busy_percentage",
        KgslDirectory + "/gpubusy"
    ];

    private static readonly string[] PolicyFiles = ["related_cpus", "scaling_cur_freq", "cpuinfo_max_freq", "scaling_max_freq"];

    /// <summary>The single shell command. Output is bounded: /proc/stat to 24 lines, thermal service to its status line.</summary>
    public static string Command { get; } = BuildCommand();

    private static string BuildCommand()
    {
        var command = new StringBuilder();
        command.Append("for k in ").Append(string.Join(' ', PropertyKeys)).Append("; do echo \"@@prop:$k=$(getprop $k)\"; done; ");
        command.Append("for f in ").Append(string.Join(' ', GpuFiles)).Append("; do echo \"@@file:$f\"; cat \"$f\" 2>&1; done; ");
        command.Append("for d in /sys/devices/system/cpu/cpufreq/policy*; do for n in ").Append(string.Join(' ', PolicyFiles))
            .Append("; do echo \"@@file:$d/$n\"; cat \"$d/$n\" 2>&1; done; done; ");
        command.Append("echo @@stat; head -n 24 /proc/stat 2>&1; ");
        command.Append("echo @@battery; dumpsys battery 2>&1; ");
        command.Append("echo @@thermal; dumpsys thermalservice 2>/dev/null | grep -m 1 'Thermal Status'; ");
        command.Append("echo @@end; true");
        return command.ToString();
    }

    private static readonly Regex PolicyPath = new(@"^/sys/devices/system/cpu/cpufreq/(?<policy>policy\d+)/(?<file>\w+)$", RegexOptions.Compiled);
    private static readonly Regex StatLine = new(@"^(?<name>cpu\d*)\s+(?<values>(\d+\s*){4,})$", RegexOptions.Compiled);
    private static readonly Regex BatteryField = new(@"^\s*(?<key>[A-Za-z ]+):\s*(?<value>.*)$", RegexOptions.Compiled);

    public static HeadsetHardwareSample Parse(string? output, DateTimeOffset sampledUtc, HeadsetHardwareSample? previous = null)
    {
        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var sections = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        string? currentFile = null;
        string? currentSection = null;
        foreach (var raw in (output ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("@@prop:", StringComparison.Ordinal))
            {
                currentFile = null;
                currentSection = null;
                var body = line["@@prop:".Length..];
                var eq = body.IndexOf('=');
                if (eq > 0)
                {
                    props[body[..eq]] = body[(eq + 1)..].Trim();
                }

                continue;
            }

            if (line.StartsWith("@@file:", StringComparison.Ordinal))
            {
                currentSection = null;
                currentFile = line["@@file:".Length..];
                files[currentFile] = string.Empty;
                continue;
            }

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                currentFile = null;
                currentSection = line[2..];
                sections[currentSection] = new StringBuilder();
                continue;
            }

            if (currentFile is not null)
            {
                files[currentFile] = files[currentFile].Length == 0 ? line : files[currentFile] + "\n" + line;
            }
            else if (currentSection is not null)
            {
                sections[currentSection].AppendLine(line);
            }
        }

        string? Prop(string key) => props.TryGetValue(key, out var value) && value.Length > 0 ? value : null;
        string Section(string key) => sections.TryGetValue(key, out var value) ? value.ToString() : string.Empty;

        var model = Prop("ro.product.model");
        var codename = Prop("ro.product.device");
        var cpuTimes = ParseStat(Section("stat"));
        var (total, cores) = Utilization(previous, cpuTimes, sampledUtc);
        var battery = ParseBattery(Section("battery"));
        var thermal = PerformanceThermalPolicy.ParseThermalStatus(Section("thermal"));
        return new HeadsetHardwareSample
        {
            SampledUtc = sampledUtc,
            Model = model,
            DeviceCodename = codename,
            Manufacturer = Prop("ro.product.manufacturer"),
            Platform = Prop("ro.board.platform") ?? Prop("ro.hardware"),
            AndroidVersion = Prop("ro.build.version.release"),
            BuildIncremental = Prop("ro.build.version.incremental"),
            Fingerprint = Prop("ro.build.fingerprint"),
            Family = HeadsetFamilyClassifier.Classify(model, codename),
            CpuLevelReadback = Readback("CPU level", props, PerformancePins.CpuProperty),
            GpuLevelReadback = Readback("GPU level", props, PerformancePins.GpuProperty),
            GpuClockMHz = Frequency("GPU clock", files, KgslDirectory + "/devfreq/cur_freq", divisor: 1_000_000, "sysfs kgsl devfreq/cur_freq", 50, 2000),
            GpuMaxClockMHz = Frequency("GPU max clock", files, KgslDirectory + "/devfreq/max_freq", divisor: 1_000_000, "sysfs kgsl devfreq/max_freq", 50, 2000),
            GpuMinClockMHz = Frequency("GPU min clock", files, KgslDirectory + "/devfreq/min_freq", divisor: 1_000_000, "sysfs kgsl devfreq/min_freq", 1, 2000),
            GpuBusyPercent = GpuBusy(files),
            CpuClusters = Clusters(files),
            CpuTimes = cpuTimes,
            CpuUtilizationPercent = total,
            CoreUtilization = cores,
            BatteryCelsius = battery.Temperature,
            BatteryLevel = battery.Level,
            PowerSource = battery.Power,
            ChargingStatus = battery.Status,
            ThermalStatus = thermal is int status
                ? new HardwareMetric("Android thermal status", status, PerformanceThermalPolicy.DescribeThermalStatus(status), "", HardwareMetricState.Measured, "dumpsys thermalservice", null)
                : HardwareMetric.Missing("Android thermal status", "", "dumpsys thermalservice", "no 'Thermal Status: N' line")
        };
    }

    private static HardwareMetric Readback(string name, Dictionary<string, string> props, string key)
    {
        if (!props.TryGetValue(key, out var value))
        {
            return HardwareMetric.Missing(name, "", "getprop " + key, "not read");
        }

        if (value.Length == 0)
        {
            return new HardwareMetric(name, null, "not set (dynamic)", "", HardwareMetricState.PropertyReadback, "getprop " + key, null);
        }

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level)
            ? new HardwareMetric(name, level, value, "", HardwareMetricState.PropertyReadback, "getprop " + key, null)
            : new HardwareMetric(name, null, value, "", HardwareMetricState.PropertyReadback, "getprop " + key, null);
    }

    /// <summary>Reads one integer frequency file. A permission error, a missing file, or a value outside the plausible range is unavailable, never 0.</summary>
    private static HardwareMetric Frequency(string name, Dictionary<string, string> files, string path, double divisor, string source, double minMHz, double maxMHz)
    {
        if (!files.TryGetValue(path, out var raw))
        {
            return HardwareMetric.Missing(name, "MHz", source, "not read");
        }

        var reason = ReadError(raw);
        if (reason is not null)
        {
            return HardwareMetric.Missing(name, "MHz", source, reason);
        }

        if (!long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            return HardwareMetric.Missing(name, "MHz", source, "unexpected content");
        }

        var mhz = value / divisor;
        return mhz < minMHz || mhz > maxMHz
            ? HardwareMetric.Missing(name, "MHz", source, "implausible value " + raw.Trim())
            : new HardwareMetric(name, Math.Round(mhz, 1), null, "MHz", HardwareMetricState.Measured, source, null);
    }

    private static HardwareMetric GpuBusy(Dictionary<string, string> files)
    {
        const string source = "sysfs kgsl gpu_busy_percentage";
        if (files.TryGetValue(KgslDirectory + "/gpu_busy_percentage", out var raw) && ReadError(raw) is null)
        {
            var match = Regex.Match(raw, @"^\s*(?<n>\d{1,3})\s*%?\s*$");
            if (match.Success && int.TryParse(match.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent) && percent <= 100)
            {
                return new HardwareMetric("GPU busy", percent, null, "%", HardwareMetricState.Measured, source, null);
            }
        }

        // gpubusy prints "<busy> <total>" for the last kgsl sampling window.
        if (files.TryGetValue(KgslDirectory + "/gpubusy", out var busyRaw) && ReadError(busyRaw) is null)
        {
            var parts = busyRaw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var busy)
                && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var window)
                && window > 0 && busy >= 0 && busy <= window)
            {
                return new HardwareMetric("GPU busy", Math.Round(100.0 * busy / window, 1), null, "%", HardwareMetricState.Measured, "sysfs kgsl gpubusy", null);
            }
        }

        var reason = files.TryGetValue(KgslDirectory + "/gpu_busy_percentage", out var any) ? ReadError(any) ?? "unexpected content" : "not read";
        return HardwareMetric.Missing("GPU busy", "%", source, reason);
    }

    private static IReadOnlyList<CpuClusterSample> Clusters(Dictionary<string, string> files)
    {
        var policies = new SortedDictionary<int, Dictionary<string, string>>();
        foreach (var (path, value) in files)
        {
            var match = PolicyPath.Match(path);
            if (!match.Success)
            {
                continue;
            }

            var index = int.Parse(match.Groups["policy"].Value["policy".Length..], CultureInfo.InvariantCulture);
            if (!policies.TryGetValue(index, out var entries))
            {
                entries = new Dictionary<string, string>(StringComparer.Ordinal);
                policies[index] = entries;
            }

            entries[match.Groups["file"].Value] = value;
        }

        var clusters = new List<CpuClusterSample>();
        foreach (var (index, entries) in policies)
        {
            var prefix = "/sys/devices/system/cpu/cpufreq/policy" + index.ToString(CultureInfo.InvariantCulture) + "/";
            var cpus = entries.TryGetValue("related_cpus", out var related) && ReadError(related) is null
                ? Compact(related)
                : "policy" + index.ToString(CultureInfo.InvariantCulture);
            var map = entries.ToDictionary(pair => prefix + pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var current = Frequency("CPU clock", map, prefix + "scaling_cur_freq", divisor: 1000, "sysfs cpufreq scaling_cur_freq", 50, 5000);
            var max = Frequency("CPU max clock", map, prefix + "cpuinfo_max_freq", divisor: 1000, "sysfs cpufreq cpuinfo_max_freq", 50, 5000);
            clusters.Add(new CpuClusterSample(cpus, current, max));
        }

        return clusters;
    }

    private static string Compact(string related)
    {
        var numbers = related.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1)
            .Where(n => n >= 0)
            .OrderBy(n => n)
            .ToList();
        if (numbers.Count == 0)
        {
            return related.Trim();
        }

        return numbers.Count > 1 && numbers[^1] - numbers[0] == numbers.Count - 1
            ? numbers[0].ToString(CultureInfo.InvariantCulture) + "–" + numbers[^1].ToString(CultureInfo.InvariantCulture)
            : string.Join(",", numbers);
    }

    internal static IReadOnlyList<CpuTimes> ParseStat(string text)
    {
        var result = new List<CpuTimes>();
        foreach (var raw in text.Split('\n'))
        {
            var match = StatLine.Match(raw.Trim());
            if (!match.Success)
            {
                continue;
            }

            var values = match.Groups["values"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1)
                .ToList();
            if (values.Count < 4 || values.Any(n => n < 0))
            {
                continue;
            }

            // user nice system idle iowait irq softirq steal ...; idle time is idle + iowait.
            var idle = values[3] + (values.Count > 4 ? values[4] : 0);
            var total = values.Take(Math.Min(values.Count, 8)).Sum();
            result.Add(new CpuTimes(match.Groups["name"].Value, total - idle, total));
        }

        return result;
    }

    /// <summary>
    /// Utilization needs two samples of the same counters. A missing previous sample, a counter that went
    /// backwards (reboot or reset), a different core set, or no elapsed ticks makes the value unavailable.
    /// </summary>
    private static (HardwareMetric Total, IReadOnlyList<HardwareMetric> Cores) Utilization(HeadsetHardwareSample? previous, IReadOnlyList<CpuTimes> current, DateTimeOffset sampledUtc)
    {
        const string source = "/proc/stat delta";
        if (current.Count == 0)
        {
            return (HardwareMetric.Missing("CPU utilization", "%", source, "/proc/stat not readable"), []);
        }

        if (previous is null || previous.CpuTimes.Count == 0)
        {
            return (HardwareMetric.Missing("CPU utilization", "%", source, "needs a second sample"), []);
        }

        if (sampledUtc - previous.SampledUtc > TimeSpan.FromMinutes(2) || sampledUtc <= previous.SampledUtc)
        {
            return (HardwareMetric.Missing("CPU utilization", "%", source, "previous sample too old"), []);
        }

        HardwareMetric? total = null;
        var cores = new List<HardwareMetric>();
        foreach (var now in current)
        {
            var before = previous.CpuTimes.FirstOrDefault(item => item.Name == now.Name);
            HardwareMetric metric;
            if (before is null)
            {
                metric = HardwareMetric.Missing(now.Name, "%", source, "core not in previous sample");
            }
            else
            {
                var totalDelta = now.Total - before.Total;
                var busyDelta = now.Busy - before.Busy;
                metric = totalDelta <= 0 || busyDelta < 0 || busyDelta > totalDelta
                    ? HardwareMetric.Missing(now.Name, "%", source, "counters reset or did not advance")
                    : new HardwareMetric(now.Name, Math.Round(100.0 * busyDelta / totalDelta, 1), null, "%", HardwareMetricState.Derived, source, null);
            }

            if (now.Name == "cpu")
            {
                total = metric with { Name = "CPU utilization" };
            }
            else
            {
                cores.Add(metric);
            }
        }

        return (total ?? HardwareMetric.Missing("CPU utilization", "%", source, "no aggregate cpu line"), cores);
    }

    private sealed record BatteryInfo(HardwareMetric Temperature, HardwareMetric Level, string? Power, string? Status);

    private static BatteryInfo ParseBattery(string text)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var match = BatteryField.Match(raw);
            if (match.Success)
            {
                fields.TryAdd(match.Groups["key"].Value.Trim(), match.Groups["value"].Value.Trim());
            }
        }

        var temperature = HeadsetCapabilityDiscovery.ParseTemperature(text) is double celsius && celsius is >= -20 and <= 90
            ? new HardwareMetric("Battery temperature", celsius, null, "°C", HardwareMetricState.Measured, "dumpsys battery", null)
            : HardwareMetric.Missing("Battery temperature", "°C", "dumpsys battery", "no plausible temperature line");
        var level = fields.TryGetValue("level", out var levelText)
            && int.TryParse(levelText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent) && percent is >= 0 and <= 100
                ? new HardwareMetric("Battery level", percent, null, "%", HardwareMetricState.Measured, "dumpsys battery", null)
                : HardwareMetric.Missing("Battery level", "%", "dumpsys battery", "no level line");
        var sources = new List<string>();
        foreach (var (key, label) in new[] { ("AC powered", "AC"), ("USB powered", "USB"), ("Wireless powered", "wireless"), ("Dock powered", "dock") })
        {
            if (fields.TryGetValue(key, out var value) && value.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                sources.Add(label);
            }
        }

        var power = fields.Count == 0 ? null : sources.Count == 0 ? "none" : string.Join("+", sources);
        var status = fields.TryGetValue("status", out var statusText) ? statusText switch
        {
            "2" => "charging",
            "3" => "discharging",
            "4" => "not charging",
            "5" => "full",
            _ => "status " + statusText
        } : null;
        return new BatteryInfo(temperature, level, power, status);
    }

    private static string? ReadError(string raw)
    {
        var text = raw.Trim();
        if (text.Length == 0)
        {
            return "empty";
        }

        if (text.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
        {
            return "permission denied for the adb shell user on this build";
        }

        if (text.Contains("No such file", StringComparison.OrdinalIgnoreCase))
        {
            return "not present on this build";
        }

        return text.Contains("cat:", StringComparison.Ordinal) ? "read error" : null;
    }
}
