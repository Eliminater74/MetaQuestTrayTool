namespace MetaQuestTrayTool.Bridge.Client;

/// <summary>
/// Keeps a current <see cref="BridgeSnapshot"/> for a menu (desktop today, SteamVR or Meta overlay later). Polls at
/// <see cref="BridgeReconnectPolicy"/>'s pace — 5 s while connected, backing off to 60 s while the tray is away — and
/// never starts the tray or a privileged process, so a disconnect cannot turn into a loop or a UAC prompt.
/// <see cref="SnapshotChanged"/> is raised on a thread-pool thread; UI frontends marshal it themselves.
/// </summary>
public sealed class BridgeStatusMonitor : IAsyncDisposable
{
    private readonly BridgeClient _client;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private BridgeSnapshot? _current;

    public BridgeStatusMonitor(BridgeClient client, Func<DateTimeOffset>? utcNow = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public BridgeClient Client => _client;

    public BridgeSnapshot? Current => Volatile.Read(ref _current);

    public TimeSpan Interval { get; private set; } = BridgeReconnectPolicy.ConnectedInterval;

    public event EventHandler<BridgeSnapshot>? SnapshotChanged;

    /// <summary>Reads status, capabilities, OVRService and runtime configuration (four read-only requests).</summary>
    public async Task<BridgeSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = await TakeAsync(cancellationToken).ConfigureAwait(false);
            Interval = BridgeReconnectPolicy.Next(Interval, snapshot.Connected);
            Volatile.Write(ref _current, snapshot);
            SnapshotChanged?.Invoke(this, snapshot);
            return snapshot;
        }
        finally
        {
            _refresh.Release();
        }
    }

    /// <summary>Starts background polling (idempotent).</summary>
    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _loop = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await RefreshAsync(token).ConfigureAwait(false);
                    await Task.Delay(Interval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
            }
        }, CancellationToken.None);
    }

    public async Task StopAsync()
    {
        if (_stop is null || _loop is null)
        {
            return;
        }

        _stop.Cancel();
        try
        {
            await _loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _stop.Dispose();
        _stop = null;
        _loop = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task<BridgeSnapshot> TakeAsync(CancellationToken cancellationToken)
    {
        var status = await _client.QueryBackendStatusAsync(cancellationToken).ConfigureAwait(false);
        if (!status.IsSuccess)
        {
            return new BridgeSnapshot
            {
                TakenUtc = _utcNow(),
                State = _client.State,
                Trust = _client.LastTrust,
                TrustReason = _client.LastTrustReason,
                Problem = status.Message
            };
        }

        var capabilities = await _client.QueryCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
        var service = await _client.QueryServiceStatusAsync(cancellationToken).ConfigureAwait(false);
        var runtime = await _client.QueryRuntimeConfigurationAsync(cancellationToken).ConfigureAwait(false);
        return new BridgeSnapshot
        {
            TakenUtc = _utcNow(),
            State = _client.State,
            Trust = _client.LastTrust,
            TrustReason = _client.LastTrustReason,
            Status = status.Payload,
            Capabilities = capabilities.Payload,
            Service = service.Payload,
            Runtime = runtime.Payload,
            Problem = capabilities.IsSuccess ? string.Empty : capabilities.Message
        };
    }
}
