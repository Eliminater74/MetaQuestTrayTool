namespace MetaQuestTrayTool.Services.Modules;

/// <summary>Lifecycle of an optional module (docs/RESOURCE-EFFICIENCY.md, "Module lifecycle").</summary>
public enum ModuleState
{
    /// <summary>Cannot run on this PC (for example no NVIDIA driver); checked again at the next activation.</summary>
    Unavailable,

    /// <summary>Turned off by the user or by policy: never activated, whatever consumers ask.</summary>
    Disabled,

    /// <summary>Constructed but holding nothing: no timer, process, handle or subscription. The default.</summary>
    Inactive,

    Activating,

    /// <summary>Holding what it needs because at least one consumer asked for it.</summary>
    Active,

    /// <summary>Consumers still want it, but it was told to release everything (for example during a PCVR session).</summary>
    Suspended,

    Deactivating,

    /// <summary>Activation failed; holds nothing; retried on the next request after a delay.</summary>
    Faulted,

    Disposed
}

/// <summary>
/// What an optional module does; <see cref="OnDemandModuleHost"/> decides when. A module owns everything it acquires
/// in <see cref="Activate"/> and releases all of it in <see cref="Deactivate"/>. The host serializes both calls, so a
/// module never runs them concurrently or twice in a row; a module must never call back into its host.
/// </summary>
public interface IOnDemandModule
{
    string Name { get; }

    /// <summary>Null when the module can run here; otherwise the reason it cannot (shown as-is).</summary>
    string? CheckAvailability();

    /// <summary>
    /// Acquire what the module needs (timers, processes, handles, subscriptions). Quick: offload slow work. The token is
    /// cancelled when the module is deactivated, so work it started can stop. Throwing leaves the module Faulted; the
    /// host then calls <see cref="Deactivate"/> to release anything acquired before the failure.
    /// </summary>
    void Activate(CancellationToken lifetime);

    /// <summary>Release everything <see cref="Activate"/> acquired. Idempotent and bounded; must not throw for "already released".</summary>
    void Deactivate();
}

/// <summary>A consumer's claim on a module. Disposing it (once is enough; more is harmless) releases the claim.</summary>
public sealed class ModuleLease : IDisposable
{
    private OnDemandModuleHost? _host;

    internal ModuleLease(OnDemandModuleHost host, string consumer)
    {
        _host = host;
        Consumer = consumer;
    }

    public string Consumer { get; }

    public bool IsReleased => Volatile.Read(ref _host) is null;

    public void Dispose() => Interlocked.Exchange(ref _host, null)?.Release(this);
}

/// <summary>
/// Owns one optional module and activates it only while someone needs it: the first <see cref="Acquire"/> activates,
/// releasing the last lease deactivates (everything the module holds is released, nothing keeps running), and a
/// disabled or suspended module never activates. There is never more than one instance and never two transitions at
/// once. Activation failures leave the module Faulted, release what it held and are retried after
/// <see cref="FaultRetryDelay"/> on the next request — never in a loop.
/// <para>
/// This is the whole "framework": no reflection, no plugin loading, no dependency injection container. Modules are
/// ordinary classes constructed lazily by their owner. Heavy future modules (VR rendering, capture, local AI) are
/// expected to be companion processes; their in-tray module then only starts and stops that process.
/// </para>
/// </summary>
public sealed class OnDemandModuleHost : IDisposable
{
    public static readonly TimeSpan DefaultFaultRetryDelay = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly IOnDemandModule _module;
    private readonly Action<string> _log;
    private readonly Func<DateTimeOffset> _clock;
    private readonly List<ModuleLease> _leases = [];
    private CancellationTokenSource? _lifetime;
    private ModuleState _state = ModuleState.Inactive;
    private bool _enabled = true;
    private bool _suspended;
    private string? _suspendReason;

    public OnDemandModuleHost(IOnDemandModule module, Action<string>? log = null, Func<DateTimeOffset>? clock = null, TimeSpan? faultRetryDelay = null)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _log = log ?? (_ => { });
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        FaultRetryDelay = faultRetryDelay ?? DefaultFaultRetryDelay;
    }

    public string Name => _module.Name;

    public TimeSpan FaultRetryDelay { get; }

    public ModuleState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public int Consumers
    {
        get
        {
            lock (_gate)
            {
                return _leases.Count;
            }
        }
    }

    public IReadOnlyList<string> ConsumerNames
    {
        get
        {
            lock (_gate)
            {
                return _leases.Select(l => l.Consumer).ToList();
            }
        }
    }

    /// <summary>How many times the module was activated (for diagnostics and resource-regression tests).</summary>
    public int Activations { get; private set; }

    public int Deactivations { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset? LastFaultUtc { get; private set; }

    /// <summary>Raised after every state change, outside the host's lock, on the thread that caused it.</summary>
    public event EventHandler<ModuleState>? StateChanged;

    /// <summary>False: the module is deactivated now and never activates until enabled again; leases are kept.</summary>
    public bool Enabled
    {
        get
        {
            lock (_gate)
            {
                return _enabled;
            }
        }
        set => Transition(() =>
        {
            _enabled = value;
            return Reconcile(value ? "enabled" : "disabled");
        });
    }

    public bool IsSuspended
    {
        get
        {
            lock (_gate)
            {
                return _suspended;
            }
        }
    }

    public ModuleLease Acquire(string consumer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
        ModuleLease? lease = null;
        Transition(() =>
        {
            ObjectDisposedException.ThrowIf(_state == ModuleState.Disposed, this);
            lease = new ModuleLease(this, consumer);
            _leases.Add(lease);
            return Reconcile("requested by " + consumer);
        });
        return lease!;
    }

    /// <summary>Releases everything the module holds while keeping its consumers; only <see cref="Resume"/> brings it back.</summary>
    public void Suspend(string reason) => Transition(() =>
    {
        _suspended = true;
        _suspendReason = reason;
        return Reconcile("suspended: " + reason);
    });

    public void Resume() => Transition(() =>
    {
        _suspended = false;
        _suspendReason = null;
        return Reconcile("resumed");
    });

    public string Describe()
    {
        lock (_gate)
        {
            var consumers = _leases.Count == 0 ? "no consumers" : $"{_leases.Count} consumer(s): {string.Join(", ", _leases.Select(l => l.Consumer).Distinct())}";
            var detail = _state switch
            {
                ModuleState.Suspended => $" ({_suspendReason})",
                ModuleState.Faulted or ModuleState.Unavailable => $" ({LastError})",
                _ => string.Empty
            };
            return $"{Name}: {_state}{detail}, {consumers}, activated {Activations} time(s).";
        }
    }

    public void Dispose() => Transition(() =>
    {
        if (_state == ModuleState.Disposed)
        {
            return null;
        }

        _leases.Clear();
        DeactivateLocked("disposed");
        _state = ModuleState.Disposed;
        return ModuleState.Disposed;
    });

    internal void Release(ModuleLease lease) => Transition(() =>
    {
        if (!_leases.Remove(lease) || _state == ModuleState.Disposed)
        {
            return null;
        }

        return Reconcile("released by " + lease.Consumer);
    });

    /// <summary>Runs <paramref name="change"/> under the lock; raises StateChanged afterwards if the state changed.</summary>
    private void Transition(Func<ModuleState?> change)
    {
        ModuleState before;
        ModuleState? after;
        lock (_gate)
        {
            before = _state;
            after = change();
        }

        if (after is { } now && now != before)
        {
            StateChanged?.Invoke(this, now);
        }
    }

    /// <summary>Brings the module to the state its consumers, switches and availability call for. Caller holds the lock.</summary>
    private ModuleState? Reconcile(string why)
    {
        if (_state == ModuleState.Disposed)
        {
            return null;
        }

        var wanted = _enabled && !_suspended && _leases.Count > 0;
        if (!wanted)
        {
            DeactivateLocked(why);
            _state = !_enabled ? ModuleState.Disabled
                : _suspended && _leases.Count > 0 ? ModuleState.Suspended
                : _state is ModuleState.Faulted or ModuleState.Unavailable && _leases.Count > 0 ? _state
                : ModuleState.Inactive;
            return _state;
        }

        if (_state == ModuleState.Active)
        {
            return _state;
        }

        if (_state == ModuleState.Faulted && LastFaultUtc is { } fault && _clock() - fault < FaultRetryDelay)
        {
            return _state;
        }

        var unavailable = SafeAvailability();
        if (unavailable is not null)
        {
            LastError = unavailable;
            _state = ModuleState.Unavailable;
            return _state;
        }

        _state = ModuleState.Activating;
        var lifetime = new CancellationTokenSource();
        try
        {
            _module.Activate(lifetime.Token);
            _lifetime = lifetime;
            Activations++;
            LastError = null;
            _state = ModuleState.Active;
            _log($"{Name} activated ({why}).");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lifetime.Cancel();
            lifetime.Dispose();
            SafeDeactivate();
            LastError = ex.GetType().Name + ": " + ex.Message;
            LastFaultUtc = _clock();
            _state = ModuleState.Faulted;
            _log($"{Name} could not start ({LastError}); it holds nothing and will be retried on the next request after {FaultRetryDelay.TotalSeconds:0} s.");
        }

        return _state;
    }

    private void DeactivateLocked(string why)
    {
        if (_state is not (ModuleState.Active or ModuleState.Activating))
        {
            return;
        }

        _state = ModuleState.Deactivating;
        try
        {
            _lifetime?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _lifetime?.Dispose();
        _lifetime = null;
        SafeDeactivate();
        Deactivations++;
        _log($"{Name} released its resources ({why}).");
    }

    private void SafeDeactivate()
    {
        try
        {
            _module.Deactivate();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LastError = "release failed: " + ex.GetType().Name + ": " + ex.Message;
            _log($"{Name}: {LastError}");
        }
    }

    private string? SafeAvailability()
    {
        try
        {
            return _module.CheckAvailability();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return "availability check failed: " + ex.GetType().Name;
        }
    }
}

/// <summary>Every optional module the tray owns, for diagnostics, the PCVR resource policy and shutdown.</summary>
public sealed class ModuleRegistry : IDisposable
{
    private readonly List<OnDemandModuleHost> _hosts = [];
    private readonly object _gate = new();

    public OnDemandModuleHost Register(OnDemandModuleHost host)
    {
        lock (_gate)
        {
            if (_hosts.Any(h => string.Equals(h.Name, host.Name, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"A module named {host.Name} is already registered.");
            }

            _hosts.Add(host);
        }

        return host;
    }

    public IReadOnlyList<OnDemandModuleHost> Hosts
    {
        get
        {
            lock (_gate)
            {
                return _hosts.ToList();
            }
        }
    }

    public IEnumerable<string> Describe() => Hosts.Select(h => h.Describe());

    /// <summary>Releases every module (each release is bounded by the module itself). Used at exit.</summary>
    public void Dispose()
    {
        foreach (var host in Hosts)
        {
            host.Dispose();
        }
    }
}
