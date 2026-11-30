namespace MetaQuestTrayTool.Services.Modules;

/// <summary>What one collection produced: the metrics (unavailable ones say so) and the raw text behind them.</summary>
public sealed record TelemetrySample(IReadOnlyList<TelemetryMetric> Metrics, string? Detail);

/// <summary>One shared result, numbered so consumers can tell a new sample from one they already saw.</summary>
public sealed record TelemetrySnapshot(long Sequence, DateTimeOffset CapturedAt, IReadOnlyList<TelemetryMetric> Metrics, string? Detail);

/// <summary>A periodic timer the hub can re-time; tests replace it.</summary>
public interface ITelemetryTimer : IDisposable
{
    void Change(TimeSpan dueTime, TimeSpan period);
}

/// <summary>A consumer's subscription. Dispose to stop receiving (and, as the last one, to stop collection).</summary>
public sealed class TelemetrySubscription : IDisposable
{
    private SharedTelemetryHub? _hub;

    internal TelemetrySubscription(SharedTelemetryHub hub, string consumer, TimeSpan interval, Action<TelemetrySnapshot> onSnapshot)
    {
        _hub = hub;
        Consumer = consumer;
        Interval = interval;
        OnSnapshot = onSnapshot;
    }

    public string Consumer { get; }

    public TimeSpan Interval { get; internal set; }

    internal Action<TelemetrySnapshot> OnSnapshot { get; }

    internal ModuleLease? Lease { get; set; }

    /// <summary>Ask for another sampling interval; the hub samples at the shortest interval any consumer asks for.</summary>
    public void ChangeInterval(TimeSpan interval) => Volatile.Read(ref _hub)?.ChangeInterval(this, interval);

    public void Dispose() => Interlocked.Exchange(ref _hub, null)?.Unsubscribe(this);
}

/// <summary>
/// One collector, many consumers (docs/RESOURCE-EFFICIENCY.md, "Shared telemetry"). Every consumer — the Performance
/// page, the benchmark, later the VR menus, PCVR Doctor, automatic tuning or AI analysis — subscribes here instead of
/// running its own polling loop.
/// <list type="bullet">
/// <item>No subscribers: nothing runs. No timer, no process, no thread (the collector module is Inactive).</item>
/// <item>Subscribers: one timer at the shortest interval any of them asks for (clamped to 1–60 s); it slows down again
/// when the most demanding one leaves.</item>
/// <item>One sample at a time: a tick that finds a sample still running is skipped, never queued.</item>
/// <item>History is a fixed-size ring; one-off readers reuse a recent result instead of collecting again.</item>
/// </list>
/// It never fabricates values: what the sampler cannot measure stays unavailable in the snapshot.
/// </summary>
public sealed class SharedTelemetryHub : IDisposable
{
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromSeconds(60);
    public const int HistoryCapacity = 120;

    private readonly object _gate = new();
    private readonly List<TelemetrySubscription> _subscriptions = [];
    private readonly Queue<TelemetrySnapshot> _history = new();
    private readonly Func<TelemetrySample> _sample;
    private readonly Func<Action, ITelemetryTimer> _createTimer;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Collector _collector;
    private readonly Action<string> _log;
    private TelemetrySnapshot? _latest;
    private long _sequence;
    private int _inFlight;

    public SharedTelemetryHub(
        string name,
        Func<TelemetrySample> sample,
        Action<string>? log = null,
        Func<Action, ITelemetryTimer>? createTimer = null,
        Func<DateTimeOffset>? clock = null)
    {
        _sample = sample ?? throw new ArgumentNullException(nameof(sample));
        _log = log ?? (_ => { });
        _createTimer = createTimer ?? (callback => new ThreadingTelemetryTimer(callback));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _collector = new Collector(this, name);
        Host = new OnDemandModuleHost(_collector, _log, _clock);
    }

    /// <summary>The collector's lifecycle (state, consumers, activations) for diagnostics and the module registry.</summary>
    public OnDemandModuleHost Host { get; }

    public TelemetrySnapshot? Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    public IReadOnlyList<TelemetrySnapshot> History
    {
        get
        {
            lock (_gate)
            {
                return _history.ToList();
            }
        }
    }

    /// <summary>Collections actually performed (each one may start an external probe such as nvidia-smi).</summary>
    public int SamplesTaken => Volatile.Read(ref _samplesTaken);

    private int _samplesTaken;

    /// <summary>The interval the collector runs at now; null while nobody subscribes.</summary>
    public TimeSpan? EffectiveInterval
    {
        get
        {
            lock (_gate)
            {
                return EffectiveIntervalLocked();
            }
        }
    }

    public int Subscribers
    {
        get
        {
            lock (_gate)
            {
                return _subscriptions.Count;
            }
        }
    }

    /// <summary>
    /// Receive a snapshot about every <paramref name="interval"/> (callbacks run on a thread-pool thread; marshal to the
    /// UI yourself). The first subscriber starts collection; disposing the last one stops it.
    /// </summary>
    public TelemetrySubscription Subscribe(string consumer, TimeSpan interval, Action<TelemetrySnapshot> onSnapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
        ArgumentNullException.ThrowIfNull(onSnapshot);
        var subscription = new TelemetrySubscription(this, consumer, Clamp(interval), onSnapshot);
        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }

        // Activates the collector for the first subscriber (outside the hub's lock; the host serializes transitions).
        subscription.Lease = Host.Acquire(consumer);
        _collector.Retime();
        return subscription;
    }

    /// <summary>
    /// A one-off reading: the latest snapshot if it is at most <paramref name="maxAge"/> old, otherwise a new collection
    /// (shared with every subscriber). While another collection is running, returns the latest snapshot instead of
    /// starting a second probe. Holds nothing afterwards.
    /// </summary>
    public TelemetrySnapshot? SampleNow(TimeSpan maxAge)
    {
        var latest = Latest;
        if (latest is not null && _clock() - latest.CapturedAt <= maxAge)
        {
            return latest;
        }

        return Collect(notify: true) ?? Latest;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _subscriptions.Clear();
        }

        Host.Dispose();
    }

    internal void ChangeInterval(TelemetrySubscription subscription, TimeSpan interval)
    {
        lock (_gate)
        {
            subscription.Interval = Clamp(interval);
        }

        _collector.Retime();
    }

    internal void Unsubscribe(TelemetrySubscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
        }

        // The last release deactivates the collector: its timer is disposed and nothing runs.
        subscription.Lease?.Dispose();
        _collector.Retime();
    }

    private static TimeSpan Clamp(TimeSpan interval) =>
        interval < MinimumInterval ? MinimumInterval : interval > MaximumInterval ? MaximumInterval : interval;

    private TimeSpan? EffectiveIntervalLocked() => _subscriptions.Count == 0 ? null : _subscriptions.Min(s => s.Interval);

    /// <summary>Runs one collection unless one is already running. Returns the new snapshot, or null when skipped.</summary>
    private TelemetrySnapshot? Collect(bool notify, CancellationToken lifetime = default)
    {
        if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0)
        {
            return null;
        }

        TelemetrySnapshot snapshot;
        List<TelemetrySubscription> targets;
        try
        {
            TelemetrySample sample;
            try
            {
                sample = _sample();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                sample = new TelemetrySample([], "Telemetry collection failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            Interlocked.Increment(ref _samplesTaken);
            if (lifetime.IsCancellationRequested)
            {
                return null;
            }

            lock (_gate)
            {
                snapshot = new TelemetrySnapshot(++_sequence, _clock(), sample.Metrics, sample.Detail);
                _latest = snapshot;
                _history.Enqueue(snapshot);
                while (_history.Count > HistoryCapacity)
                {
                    _history.Dequeue();
                }

                targets = notify ? _subscriptions.ToList() : [];
            }
        }
        finally
        {
            Interlocked.Exchange(ref _inFlight, 0);
        }

        foreach (var target in targets)
        {
            try
            {
                target.OnSnapshot(snapshot);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // One consumer's failure never stops the others or the collector.
                _log($"{Host.Name}: consumer {target.Consumer} failed on a snapshot: {ex.GetType().Name}.");
            }
        }

        return snapshot;
    }

    /// <summary>The module the host activates: it owns exactly one timer while active and nothing while inactive.</summary>
    private sealed class Collector(SharedTelemetryHub hub, string name) : IOnDemandModule
    {
        private readonly object _timerGate = new();
        private ITelemetryTimer? _timer;
        private TimeSpan? _period;
        private CancellationToken _lifetime;

        public string Name { get; } = name;

        public string? CheckAvailability() => null;

        public void Activate(CancellationToken lifetime)
        {
            lock (_timerGate)
            {
                _lifetime = lifetime;
                _timer = hub._createTimer(Tick);
                _period = null;
            }

            Retime(firstTickNow: true);
        }

        public void Deactivate()
        {
            lock (_timerGate)
            {
                _timer?.Dispose();
                _timer = null;
                _period = null;
            }
        }

        public void Retime(bool firstTickNow = false)
        {
            TimeSpan? interval;
            lock (hub._gate)
            {
                interval = hub.EffectiveIntervalLocked();
            }

            lock (_timerGate)
            {
                if (_timer is null || interval is null || (_period == interval && !firstTickNow))
                {
                    return;
                }

                _period = interval;
                _timer.Change(firstTickNow ? TimeSpan.Zero : interval.Value, interval.Value);
            }
        }

        private void Tick()
        {
            CancellationToken lifetime;
            lock (_timerGate)
            {
                if (_timer is null)
                {
                    return;
                }

                lifetime = _lifetime;
            }

            hub.Collect(notify: true, lifetime);
        }
    }

    private sealed class ThreadingTelemetryTimer : ITelemetryTimer
    {
        private readonly System.Threading.Timer _timer;

        public ThreadingTelemetryTimer(Action callback) =>
            _timer = new System.Threading.Timer(_ => callback(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public void Change(TimeSpan dueTime, TimeSpan period) => _timer.Change(dueTime, period);

        public void Dispose() => _timer.Dispose();
    }
}
