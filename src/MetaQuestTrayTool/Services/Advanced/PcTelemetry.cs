using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace MetaQuestTrayTool.Services;

public static class PcTelemetry
{
    private static (ulong Idle, ulong Kernel, ulong User, long Tick)? _previousCpuTimes;

    public static IReadOnlyList<TelemetryMetric> FromProbe(
        string? nvidiaSmiCsv,
        string? probeError,
        double? processorUtilizationPercent,
        DateTimeOffset timestamp)
    {
        var metrics = new List<TelemetryMetric>();
        AddOptional(metrics, "PcCpuUtilization", "%", processorUtilizationPercent, timestamp, "Windows processor counter");
        if (!string.IsNullOrWhiteSpace(probeError) || string.IsNullOrWhiteSpace(nvidiaSmiCsv))
        {
            var note = string.IsNullOrWhiteSpace(probeError)
                ? "No GPU probe output. Vendor tools are optional and are not required."
                : probeError.Trim();
            foreach (var name in new[] { "PcGpuUtilization", "PcGpuTemperature", "PcGpuClock", "PcGpuMemoryUsed", "PcGpuMemoryTotal", "PcVideoEncoderUtilization" })
            {
                metrics.Add(TelemetryMetric.Unavailable(name, null, "nvidia-smi", null, timestamp, note));
            }

            metrics.Add(TelemetryMetric.Unavailable("SteamVrFrameTime", "ms", "openvr", null, timestamp,
                "SteamVR frame timing is not read. An untested OpenVR binding is not loaded."));
            return metrics;
        }

        var line = nvidiaSmiCsv.Replace("\r", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(item => item.Contains(',', StringComparison.Ordinal));
        var parts = line?.Split(',').Select(part => part.Trim()).ToArray() ?? [];
        AddParsed(metrics, "PcGpuUtilization", "%", parts, 0, timestamp);
        AddParsed(metrics, "PcGpuTemperature", "C", parts, 1, timestamp);
        AddParsed(metrics, "PcGpuClock", "MHz", parts, 2, timestamp);
        AddParsed(metrics, "PcGpuMemoryUsed", "MiB", parts, 3, timestamp);
        AddParsed(metrics, "PcGpuMemoryTotal", "MiB", parts, 4, timestamp);
        AddParsed(metrics, "PcVideoEncoderUtilization", "%", parts, 5, timestamp);
        if (parts.Length > 6 && Version.TryParse(parts[6], out _))
        {
            metrics.Add(new TelemetryMetric("PcGpuDriverVersion", null, null, parts[6], MetricQuality.Measured,
                MetricAvailability.Available, "nvidia-smi", null, timestamp, "First GPU line only."));
        }

        metrics.Add(TelemetryMetric.Unavailable("SteamVrFrameTime", "ms", "openvr", null, timestamp,
            "SteamVR frame timing is not read. An untested OpenVR binding is not loaded."));
        return metrics;
    }

    /// <summary>
    /// One PC collection for the shared telemetry hub (<see cref="Modules.SharedTelemetryHub"/>): nvidia-smi when the
    /// driver installed it, otherwise every GPU metric reported as unavailable. Starts at most one short process.
    /// </summary>
    public static Modules.TelemetrySample Sample()
    {
        var timestamp = DateTimeOffset.UtcNow;
        var cpu = ReadCpuUtilization();
        var csv = TryQueryNvidiaSmi();
        var error = csv is null ? "nvidia-smi returned no data. The GPU may be unsupported or the tool is not installed." : null;
        var metrics = FromProbe(csv, error, cpu, timestamp).ToList();
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        var memoryRead = GlobalMemoryStatusEx(ref memory) && memory.AvailablePhysical <= memory.TotalPhysical;
        const double mib = 1024d * 1024;
        AddOptional(metrics, "PcMemoryUsed", "MiB",
            memoryRead ? (memory.TotalPhysical - memory.AvailablePhysical) / mib : null, timestamp, "Windows memory status");
        AddOptional(metrics, "PcMemoryTotal", "MiB",
            memoryRead ? memory.TotalPhysical / mib : null, timestamp, "Windows memory status");
        return new Modules.TelemetrySample(metrics, csv ?? error);
    }

    // The shared hub serializes calls to Sample. A long idle period must not count as a fresh utilization reading.
    private static double? ReadCpuUtilization()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            _previousCpuTimes = null;
            return null;
        }

        var now = Environment.TickCount64;
        var previous = _previousCpuTimes;
        _previousCpuTimes = (idle, kernel, user, now);
        if (previous is not { } old || now - old.Tick > 65_000 || idle < old.Idle || kernel < old.Kernel || user < old.User)
            return null;

        var idleDelta = idle - old.Idle;
        var total = (double)(kernel - old.Kernel) + (user - old.User);
        return total > 0 && idleDelta <= total ? 100 * (total - idleDelta) / total : null;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    public static string? TryQueryNvidiaSmi(string? fileName = null, int timeoutMs = 2000)
    {
        // SEC-013: never by bare name. CreateProcess would also search the current directory and PATH (which can hold
        // user folders) when the driver did not put nvidia-smi.exe into System32, and the tray may run elevated.
        fileName ??= ResolveNvidiaSmi();
        if (fileName is null)
        {
            return null;
        }

        if (!IsSafeExecutable(fileName) || !Path.IsPathFullyQualified(fileName))
        {
            throw new InvalidOperationException("The GPU probe executable was rejected.");
        }

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName!,
                    Arguments = "--query-gpu=utilization.gpu,temperature.gpu,clocks.gr,memory.used,memory.total,utilization.encoder,driver_version --format=csv,noheader,nounits",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            if (!process.Start())
            {
                return null;
            }

            if (!process.WaitForExit(Math.Clamp(timeoutMs, 200, 5000)))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(output) ? output : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// The NVIDIA driver's own copies only: System32 (current drivers) or Program Files\NVIDIA Corporation\NVSMI (older
    /// drivers), both administrator-only folders. Null when neither exists: the GPU probe is then unavailable.
    /// </summary>
    internal static string? ResolveNvidiaSmi(string? systemDirectory = null, string? programFiles = null)
    {
        var candidates = new[]
        {
            Path.Combine(systemDirectory ?? Environment.SystemDirectory, "nvidia-smi.exe"),
            Path.Combine(programFiles ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    internal static bool IsSafeExecutable(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var name = Path.GetFileName(fileName.Trim());
        return name.Equals("nvidia-smi", StringComparison.OrdinalIgnoreCase)
            || name.Equals("nvidia-smi.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static void AddOptional(List<TelemetryMetric> metrics, string name, string unit, double? value, DateTimeOffset timestamp, string source)
    {
        metrics.Add(value is double number
            ? TelemetryMetric.AvailableNumber(name, unit, number, MetricQuality.Measured, source, null, timestamp, null)
            : TelemetryMetric.Unavailable(name, unit, source, null, timestamp, "Not sampled."));
    }

    private static void AddParsed(List<TelemetryMetric> metrics, string name, string unit, string[] parts, int index, DateTimeOffset timestamp)
    {
        if (index < parts.Length
            && double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && !parts[index].Equals("[N/A]", StringComparison.OrdinalIgnoreCase)
            && !parts[index].Contains("N/A", StringComparison.OrdinalIgnoreCase))
        {
            metrics.Add(TelemetryMetric.AvailableNumber(name, unit, value, MetricQuality.Measured, "nvidia-smi", null, timestamp, "First GPU line only."));
            return;
        }

        metrics.Add(TelemetryMetric.Unavailable(name, unit, "nvidia-smi", null, timestamp, "GPU probe did not include this field."));
    }
}
