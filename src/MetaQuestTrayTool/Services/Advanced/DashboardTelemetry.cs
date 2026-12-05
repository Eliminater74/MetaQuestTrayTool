using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Services.Modules;

namespace MetaQuestTrayTool.Services;

/// <summary>Holds at most one shared PC sampling lease. A lost companion cannot renew it.</summary>
public sealed class DashboardTelemetry(SharedTelemetryHub hub) : IDisposable
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan SampleFreshness = TimeSpan.FromSeconds(12);
    private readonly object _gate = new();
    private TelemetrySubscription? _subscription;
    private System.Threading.Timer? _expiration;
    private DateTimeOffset _deadline;
    private bool _disposed;

    public void Update(DashboardDemand demand, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            if (demand != DashboardDemand.Performance)
            {
                Release();
                return;
            }

            _subscription ??= hub.Subscribe("PureFusion VR Performance", TimeSpan.FromSeconds(2), _ => { });
            _deadline = now + LeaseDuration;
            _expiration ??= new System.Threading.Timer(_ => Expire(DateTimeOffset.UtcNow));
            _expiration.Change(LeaseDuration, Timeout.InfiniteTimeSpan);
        }
    }

    public void Expire(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_subscription is null)
                return;
            if (now >= _deadline)
                Release();
            else
                _expiration?.Change(_deadline - now, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Release();
        }
    }

    private void Release()
    {
        _expiration?.Dispose();
        _expiration = null;
        _subscription?.Dispose();
        _subscription = null;
    }

    public static DashboardSnapshot FromSample(TelemetrySnapshot? sample, DateTimeOffset now)
    {
        if (sample is null || now - sample.CapturedAt > SampleFreshness || sample.CapturedAt > now)
            return new();

        double? Read(string name, double min, double max)
        {
            var metric = sample.Metrics.FirstOrDefault(m => m.Name == name && m.Availability == MetricAvailability.Available);
            return metric?.Value is double value && double.IsFinite(value) && value >= min && value <= max ? value : null;
        }

        var vramTotal = Read("PcGpuMemoryTotal", 1, double.MaxValue);
        var ramTotal = Read("PcMemoryTotal", 1, double.MaxValue);
        var driver = sample.Metrics.FirstOrDefault(metric => metric.Name == "PcGpuDriverVersion"
            && metric.Availability == MetricAvailability.Available)?.Text;
        return new(
            GraphicsDriver: driver,
            CpuPercent: Read("PcCpuUtilization", 0, 100),
            CpuTemperature: Read("PcCpuTemperature", -30, 150),
            GpuPercent: Read("PcGpuUtilization", 0, 100),
            GpuTemperature: Read("PcGpuTemperature", -30, 150),
            VramUsedMiB: Read("PcGpuMemoryUsed", 0, vramTotal ?? double.MaxValue),
            VramTotalMiB: vramTotal,
            MemoryUsedMiB: Read("PcMemoryUsed", 0, ramTotal ?? double.MaxValue),
            MemoryTotalMiB: ramTotal);
    }
}
