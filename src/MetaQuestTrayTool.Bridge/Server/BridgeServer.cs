using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Bridge.Serialization;
using MetaQuestTrayTool.Bridge.Transport;

namespace MetaQuestTrayTool.Bridge.Server;

/// <summary>
/// The backend end of the bridge. Per connection: read the 8-byte preamble, capture the client's Windows token,
/// authorize it, check the protocol version, read one bounded request, validate it against the catalog, apply the
/// generic policy (changes allowed, Observe Only, privilege, confirmation, one mutation at a time), run the handler
/// within its budget, write one response, wait for the client to close, and reuse the instance.
/// </summary>
public sealed class BridgeServer : IAsyncDisposable
{
    private delegate Task<HandlerOutcome> Handler(object request, BridgeCallContext context, CancellationToken cancellationToken);

    private sealed record HandlerOutcome(BridgeStatus Status, string Message, bool Executed, JsonElement? Payload);

    private readonly BridgeServerOptions _options;
    private readonly Dictionary<BridgeOperation, Handler> _handlers = new();
    private readonly SemaphoreSlim _mutation = new(1, 1);
    private readonly BridgeRequestJournal _journal;
    private readonly ConcurrentDictionary<string, long> _rejections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _outcomes = new(StringComparer.Ordinal);
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly List<Task> _loops = new();
    private List<NamedPipeServerStream> _instances = new();
    private CancellationTokenSource? _stop;
    private BridgeTokenIdentity? _backend;
    private BridgeEndpointLayout _layout;
    private long _accepted;
    private long _rejected;
    private string? _lastError;
    private DateTimeOffset? _startedUtc;
    private int _started;

    public BridgeServer(BridgeServerOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _utcNow = options.UtcNow ?? (() => DateTimeOffset.UtcNow);
        _journal = new BridgeRequestJournal(_utcNow);
        Register<OperationResultRequest, OperationResultResponse>(BridgeOperation.QueryOperationResult, RecallAsync);
    }

    public bool IsListening { get; private set; }

    public BridgeRequestJournal Journal => _journal;

    /// <summary>
    /// Registers the handler for an operation. The types must be exactly those the catalog lists, so a handler can
    /// never be reached with a request type of the client's choosing.
    /// </summary>
    public void Register<TRequest, TResponse>(BridgeOperation operation, Func<TRequest, BridgeCallContext, CancellationToken, Task<BridgeResult<TResponse>>> handler)
        where TRequest : class
        where TResponse : class
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (Volatile.Read(ref _started) != 0)
        {
            throw new InvalidOperationException("Handlers are registered before the server starts.");
        }

        if (!BridgeOperationCatalog.TryGet(operation, out var descriptor)
            || descriptor.RequestType != typeof(TRequest)
            || descriptor.ResponseType != typeof(TResponse))
        {
            throw new ArgumentException($"{operation} is not in the catalog with {typeof(TRequest).Name} / {typeof(TResponse).Name}.");
        }

        _handlers[operation] = async (request, context, token) =>
        {
            var result = await handler((TRequest)request, context, token).ConfigureAwait(false);
            if (result.Status == BridgeStatus.Success && result.Payload is null)
            {
                return new HandlerOutcome(BridgeStatus.InternalError, "The backend produced no result.", result.Executed, null);
            }

            JsonElement? payload = result.Payload is null ? null : BridgeJson.ToElement(result.Payload, typeof(TResponse));
            return new HandlerOutcome(result.Status, Truncate(result.Message), result.Executed, payload);
        };
    }

    /// <summary>Creates every pipe instance and starts serving. Throws <see cref="BridgeEndpointException"/> when the endpoint cannot be owned.</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The bridge server was already started.");
        }

        _backend = _options.BackendIdentity ?? BridgeTokenInspector.CurrentProcess();
        _layout = BridgePipeSecurity.LayoutFor(_backend);
        var sddl = BridgePipeSecurity.BuildSddl(_layout, _backend.User);
        try
        {
            _instances = BridgePipeSecurity.CreateServerInstances(_options.PipeName, sddl, _options.Instances);
        }
        catch (BridgeEndpointException ex)
        {
            _lastError = ex.Message;
            Log(BridgeLogLevel.Error, "endpoint", ex.Message);
            throw;
        }

        _stop = new CancellationTokenSource();
        _startedUtc = _utcNow();
        IsListening = true;
        foreach (var instance in _instances)
        {
            _loops.Add(Task.Run(() => ServeAsync(instance, _stop.Token)));
        }

        Log(BridgeLogLevel.Info, "endpoint",
            $"Privileged bridge listening (protocol {BridgeProtocol.MinimumSupportedVersion}-{BridgeProtocol.CurrentVersion}, "
            + $"{_instances.Count} instances, {(_layout == BridgeEndpointLayout.ElevatedBackend ? "elevated backend" : "unelevated backend: privileged operations unavailable")}).");
    }

    public BridgeServerSnapshot Snapshot() => new()
    {
        Listening = IsListening,
        Layout = _started == 0 ? "not started" : _layout == BridgeEndpointLayout.ElevatedBackend ? "elevated" : "unelevated",
        Instances = _instances.Count,
        ConnectionsAccepted = Interlocked.Read(ref _accepted),
        ConnectionsRejected = Interlocked.Read(ref _rejected),
        Rejections = new Dictionary<string, long>(_rejections),
        Outcomes = new Dictionary<string, long>(_outcomes),
        LastError = _lastError,
        StartedUtc = _startedUtc
    };

    /// <summary>Stops listening, waits for in-flight connections (bounded) and closes every instance.</summary>
    public async Task StopAsync(TimeSpan timeout)
    {
        if (_stop is null)
        {
            return;
        }

        IsListening = false;
        try
        {
            _stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        var all = Task.WhenAll(_loops);
        var finished = await Task.WhenAny(all, Task.Delay(timeout)).ConfigureAwait(false) == all;
        foreach (var instance in _instances)
        {
            instance.Dispose();
        }

        if (!finished)
        {
            Log(BridgeLogLevel.Warning, "endpoint", $"Privileged bridge stopped; a request was still running after {timeout.TotalSeconds:0} s.");
        }
        else
        {
            Log(BridgeLogLevel.Info, "endpoint", "Privileged bridge stopped.");
        }

        _stop.Dispose();
        _stop = null;
    }

    public async ValueTask DisposeAsync() => await StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

    /// <summary>Consecutive accept failures after which an instance is retired instead of retried.</summary>
    private const int MaxConsecutiveAcceptFailures = 50;

    private async Task ServeAsync(NamedPipeServerStream instance, CancellationToken stop)
    {
        var failures = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await instance.WaitForConnectionAsync(stop).ConfigureAwait(false);
                failures = 0;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                // Typically a client that connected and closed before the wait completed (ERROR_NO_DATA). Reset the
                // instance and wait a moment, so a persistent failure can never become a busy loop.
                if (IsClosedBeforeAccept(ex))
                {
                    // It opened a fresh instance and left before this loop waited on it (a client that refused the
                    // endpoint, under load): the same refusal as a client that closes before its preamble.
                    Reject("closed-before-preamble");
                }

                if (++failures > MaxConsecutiveAcceptFailures || !TryReset(instance, stop))
                {
                    if (!stop.IsCancellationRequested)
                    {
                        Retire("kept failing to accept");
                    }

                    return;
                }

                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(1000, 20 * failures)), stop).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            try
            {
                await HandleConnectionAsync(instance, stop).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
                // Broken pipe, timeout or shutdown: nothing more can be said to this client.
            }
            catch (Exception ex)
            {
                _lastError = ex.GetType().Name;
                Log(BridgeLogLevel.Error, "connection", "Unexpected bridge connection failure: " + ex.GetType().Name);
            }

            if (!TryReset(instance, stop))
            {
                if (!stop.IsCancellationRequested)
                {
                    Retire("could not be reset");
                }

                return;
            }
        }
    }

    /// <summary>
    /// Returns the instance to the listening state for the next client. The instance is never closed and recreated
    /// (that would reopen a slot another process could fill). .NET's Disconnect handles Connected and Broken; when a
    /// client came and went before the wait completed, .NET still thinks it is waiting and refuses, so the instance is
    /// reset in Windows directly.
    /// </summary>
    private static bool TryReset(NamedPipeServerStream instance, CancellationToken stop)
    {
        return !stop.IsCancellationRequested && BridgePipeSecurity.TryResetServerInstance(instance);
    }

    /// <summary>
    /// ConnectNamedPipe's ERROR_NO_DATA: a client connected to a newly created instance and closed its handle before
    /// the server waited on it. (After a reset, clients cannot connect until the server waits again.)
    /// </summary>
    internal static bool IsClosedBeforeAccept(Exception ex) => ex is IOException { HResult: unchecked((int)0x800700E8) };

    private void Retire(string reason)
    {
        _lastError = "instance retired: " + reason;
        Log(BridgeLogLevel.Warning, "endpoint", $"A bridge pipe instance {reason} and was retired; the remaining instances keep serving.");
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        var clock = Stopwatch.StartNew();
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        readCts.CancelAfter(_options.RequestReadTimeout);
        var preamble = new byte[BridgeProtocol.PreambleLength];
        bool gotPreamble;
        try
        {
            gotPreamble = await BridgeFraming.ReadExactlyAsync(pipe, preamble, readCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            Reject("timeout-before-preamble");
            return;
        }

        if (!gotPreamble)
        {
            Reject("closed-before-preamble");
            return;
        }

        // Identity first: the token Windows captured at connection, not anything the client wrote.
        var facts = BridgeClientAuthorization.CaptureClient(pipe.SafePipeHandle);
        var rejection = BridgeClientAuthorization.Evaluate(facts, _backend!, _options.ClientImageAllowed);
        if (rejection != BridgeClientRejection.None)
        {
            Reject(rejection.ToString());
            Log(BridgeLogLevel.Warning, "authorization", $"Bridge client refused: {rejection}" + (facts.Token is null ? "." : $" ({facts.Token.Describe()})."));
            await RespondAsync(pipe, Guid.Empty, null, BridgeStatus.Unauthorized, BridgeClientAuthorization.Describe(rejection), false, null, clock, stop).ConfigureAwait(false);
            return;
        }

        if (!BridgeProtocol.TryParsePreamble(preamble, out var version))
        {
            Reject("bad-preamble");
            await RespondAsync(pipe, Guid.Empty, null, BridgeStatus.InvalidRequest, "Not a bridge client.", false, null, clock, stop).ConfigureAwait(false);
            return;
        }

        if (!BridgeProtocol.IsSupported(version))
        {
            Reject("incompatible-protocol");
            await RespondAsync(pipe, Guid.Empty, null, BridgeStatus.IncompatibleProtocol,
                $"This backend speaks protocol {BridgeProtocol.MinimumSupportedVersion}-{BridgeProtocol.CurrentVersion}; the client asked for {version}.",
                false, null, clock, stop).ConfigureAwait(false);
            return;
        }

        Interlocked.Increment(ref _accepted);
        var (frameError, frame) = await BridgeFraming.ReadFrameAsync(pipe, BridgeProtocol.MaxRequestBytes, _options.RequestReadTimeout, stop).ConfigureAwait(false);
        switch (frameError)
        {
            case FrameReadError.TooLarge:
                Count(BridgeStatus.MessageTooLarge);
                await RespondAsync(pipe, Guid.Empty, null, BridgeStatus.MessageTooLarge,
                    $"Requests are limited to {BridgeProtocol.MaxRequestBytes} bytes.", false, null, clock, stop).ConfigureAwait(false);
                return;
            case FrameReadError.Empty:
                Count(BridgeStatus.InvalidRequest);
                await RespondAsync(pipe, Guid.Empty, null, BridgeStatus.InvalidRequest, "The request was empty.", false, null, clock, stop).ConfigureAwait(false);
                return;
            case FrameReadError.EndOfStream:
            case FrameReadError.TimedOut:
                _outcomes.AddOrUpdate("Abandoned", 1, (_, count) => count + 1);
                return;
        }

        if (!BridgeJson.TryDeserialize<BridgeRequest>(frame, out var request, out var parseError) || request is null)
        {
            Count(BridgeStatus.InvalidRequest);
            await RespondAsync(pipe, Guid.Empty, null, BridgeStatus.InvalidRequest, "Invalid request: " + parseError + ".", false, null, clock, stop).ConfigureAwait(false);
            return;
        }

        var outcome = await ProcessAsync(request, version, facts, stop).ConfigureAwait(false);
        Count(outcome.Status);
        _options.Log?.Invoke(new BridgeLogEntry(
            outcome.Status == BridgeStatus.Success ? BridgeLogLevel.Info : BridgeLogLevel.Warning,
            "request",
            $"Bridge {request.Operation} {Short(request.RequestId)} → {outcome.Status}{(outcome.Executed ? " (executed)" : string.Empty)} "
            + $"in {clock.ElapsedMilliseconds} ms (client pid {facts.ProcessId}, {facts.Token!.IntegrityLevel} integrity"
            + (string.IsNullOrWhiteSpace(request.ClientName) ? ")." : $", '{Sanitize(request.ClientName)}')."))
        {
            Operation = request.Operation,
            Status = outcome.Status,
            Executed = outcome.Executed,
            Mutating = BridgeOperationCatalog.TryGet(request.Operation, out var logged) && logged.Mutates
        });
        await RespondAsync(pipe, request.RequestId, request.Operation, outcome.Status, outcome.Message, outcome.Executed, outcome.Payload, clock, stop).ConfigureAwait(false);
    }

    private async Task<HandlerOutcome> ProcessAsync(BridgeRequest request, int preambleVersion, BridgeClientFacts facts, CancellationToken stop)
    {
        if (request.ProtocolVersion != preambleVersion)
        {
            return new(BridgeStatus.IncompatibleProtocol, "The request's protocol version does not match its connection.", false, null);
        }

        if (request.RequestId == Guid.Empty)
        {
            return new(BridgeStatus.InvalidRequest, "The request needs a non-empty identifier.", false, null);
        }

        if (request.ClientName is { Length: > 64 })
        {
            return new(BridgeStatus.InvalidRequest, "The client name is too long.", false, null);
        }

        if (!BridgeOperationCatalog.TryGet(request.Operation, out var descriptor) || !_handlers.TryGetValue(request.Operation, out var handler))
        {
            return new(BridgeStatus.UnsupportedOperation, "This backend does not offer that operation.", false, null);
        }

        if (!BridgeJson.TryDeserializePayload(request.Payload, descriptor.RequestType, out var payload, out var payloadError) || payload is null)
        {
            return new(BridgeStatus.InvalidRequest, "Invalid payload: " + payloadError + ".", false, null);
        }

        if (BridgeRequestValidation.Validate(payload) is { } invalid)
        {
            return new(BridgeStatus.InvalidRequest, "Invalid request: " + invalid + ".", false, null);
        }

        // An operation or setting newer than this connection's protocol is not offered to it.
        var setting = payload switch
        {
            ReadSettingRequest read => (ApprovedSetting?)read.Setting,
            ApplySettingRequest apply => apply.Setting,
            _ => null
        };
        if (descriptor.IntroducedIn > preambleVersion || (setting is { } named && ApprovedSettingCatalog.IntroducedIn(named) > preambleVersion))
        {
            return new(BridgeStatus.UnsupportedOperation, $"That needs protocol {Math.Max(descriptor.IntroducedIn, setting is { } s ? ApprovedSettingCatalog.IntroducedIn(s) : 1)}; this connection uses {preambleVersion}.", false, null);
        }

        var context = new BridgeCallContext
        {
            RequestId = request.RequestId,
            Descriptor = descriptor,
            Client = facts.Token!,
            ClientProcessId = facts.ProcessId,
            ClientName = request.ClientName ?? string.Empty,
            ProtocolVersion = preambleVersion
        };

        if (!descriptor.Mutates)
        {
            return await RunAsync(handler, payload, context, descriptor, stop).ConfigureAwait(false);
        }

        // Retried or replayed identifier: report what happened the first time, never run it again.
        if (!_journal.TryBegin(request.RequestId, request.Operation, out var earlier))
        {
            return earlier.Pending
                ? new(BridgeStatus.DuplicateRequest, "A request with this identifier is still running; it was not started again.", false, null)
                : new(BridgeStatus.DuplicateRequest,
                    $"A request with this identifier already finished ({earlier.Status}); it was not run again.",
                    earlier.Executed, earlier.Payload);
        }

        var refusal = CheckPolicy(descriptor, payload);
        if (refusal is not null)
        {
            _journal.Complete(request.RequestId, refusal.Status, false, refusal.Message, null);
            return refusal;
        }

        if (!await _mutation.WaitAsync(0, stop).ConfigureAwait(false))
        {
            var busy = new HandlerOutcome(BridgeStatus.Busy, "Another change requested through the bridge is still running. Try again shortly.", false, null);
            _journal.Complete(request.RequestId, busy.Status, false, busy.Message, null);
            return busy;
        }

        Task<HandlerOutcome> running;
        try
        {
            running = RunAsync(handler, payload, context, descriptor, stop);
        }
        catch
        {
            _mutation.Release();
            throw;
        }

        // The lock and the journal entry are released by the operation itself, even if the client stops waiting.
        _ = running.ContinueWith(task =>
        {
            var final = task.Status == TaskStatus.RanToCompletion
                ? task.Result
                : new HandlerOutcome(BridgeStatus.InternalError, "The backend could not complete the operation.", false, null);
            _journal.Complete(request.RequestId, final.Status, final.Executed, final.Message, final.Payload);
            _mutation.Release();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await WithBudgetAsync(running, descriptor, stop).ConfigureAwait(false);
    }

    /// <summary>The generic gate every mutating operation passes, in this order, from live state.</summary>
    private HandlerOutcome? CheckPolicy(BridgeOperationDescriptor descriptor, object payload)
    {
        BridgePolicyState policy;
        try
        {
            policy = _options.Policy();
        }
        catch (Exception ex)
        {
            Log(BridgeLogLevel.Error, "policy", "Bridge policy state unavailable: " + ex.GetType().Name);
            return new(BridgeStatus.InternalError, "The backend could not read its safety state, so nothing was changed.", false, null);
        }

        if (descriptor.RequiresChangesAllowed && !policy.ChangesAllowed)
        {
            return new(BridgeStatus.ChangesNotAllowed,
                "Changes from unelevated clients are turned off. Turn on \"Allow changes\" under Service & Startup → Unelevated control in the tray. Nothing was changed.", false, null);
        }

        if (descriptor.BlockedByObserveOnly && policy.ObserveOnly)
        {
            return new(BridgeStatus.BlockedObserveOnly,
                "Troubleshooting Mode — Observe Only is on, so the tray makes no changes requested through the bridge. Nothing was changed.", false, null);
        }

        if (descriptor.Privilege == BridgePrivilege.Administrator && !policy.BackendElevated)
        {
            return new(BridgeStatus.AdministratorRequired,
                "The tray is not running as Administrator, so it cannot do this. Use Restart as Administrator… in the tray. Nothing was changed.", false, null);
        }

        if (BridgeConfirmation.IsRequired(descriptor, payload) && !BridgeConfirmation.IsConfirmed(payload))
        {
            return new(BridgeStatus.ConfirmationRequired,
                descriptor.Kind == BridgeOperationKind.Disruptive
                    ? "This change interrupts VR sessions and needs your confirmation. Nothing was changed."
                    : "This change needs your confirmation. Nothing was changed.", false, null);
        }

        return null;
    }

    private async Task<HandlerOutcome> RunAsync(Handler handler, object payload, BridgeCallContext context, BridgeOperationDescriptor descriptor, CancellationToken stop)
    {
        try
        {
            // On the thread pool, so a handler that blocks before its first await cannot hold the budget timer.
            var task = Task.Run(() => handler(payload, context, stop), CancellationToken.None);
            return descriptor.Mutates ? await task.ConfigureAwait(false) : await WithBudgetAsync(task, descriptor, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return new(BridgeStatus.Cancelled, "The tray is shutting down.", false, null);
        }
        catch (Exception ex)
        {
            Log(BridgeLogLevel.Error, "handler", $"Bridge {descriptor.Operation} failed: {ex.GetType().Name}.");
            return new(BridgeStatus.InternalError, "The backend could not complete the operation.", false, null);
        }
    }

    private async Task<HandlerOutcome> WithBudgetAsync(Task<HandlerOutcome> task, BridgeOperationDescriptor descriptor, CancellationToken stop)
    {
        var budget = _options.ExecutionBudget?.Invoke(descriptor) ?? descriptor.ExecutionBudget;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var finished = await Task.WhenAny(task, Task.Delay(budget, cts.Token)).ConfigureAwait(false);
        if (finished == task)
        {
            cts.Cancel();
            return await task.ConfigureAwait(false);
        }

        // A mutation that passed the policy gate has started: report it as begun (Executed), never as rolled back.
        return descriptor.Mutates
            ? new(BridgeStatus.Timeout,
                $"The operation started but did not finish within {budget.TotalSeconds:0} s. It may still complete and was not rolled back: "
                + "ask for its result with QueryOperationResult.",
                true, null)
            : new(BridgeStatus.Timeout, $"The query did not finish within {budget.TotalSeconds:0} s.", false, null);
    }

    private Task<BridgeResult<OperationResultResponse>> RecallAsync(OperationResultRequest request, BridgeCallContext context, CancellationToken token)
    {
        if (!_journal.TryGet(request.RequestId, out var entry))
        {
            return Task.FromResult(BridgeResult<OperationResultResponse>.Ok(new OperationResultResponse { Known = false, Pending = false },
                "No change with this identifier is recorded (reads are not recorded; records are kept 15 minutes)."));
        }

        return Task.FromResult(BridgeResult<OperationResultResponse>.Ok(new OperationResultResponse
        {
            Known = true,
            Pending = entry.Pending,
            Operation = entry.Operation,
            Status = entry.Status,
            Executed = entry.Executed,
            Message = entry.Message,
            CompletedUtc = entry.CompletedUtc
        }));
    }

    private async Task RespondAsync(
        NamedPipeServerStream pipe,
        Guid requestId,
        BridgeOperation? operation,
        BridgeStatus status,
        string message,
        bool executed,
        JsonElement? payload,
        Stopwatch clock,
        CancellationToken stop)
    {
        var response = new BridgeResponse
        {
            ProtocolVersion = BridgeProtocol.CurrentVersion,
            RequestId = requestId,
            Operation = operation,
            Status = status,
            Message = Truncate(message),
            Executed = executed,
            Payload = payload,
            DurationMilliseconds = clock.ElapsedMilliseconds
        };
        var bytes = BridgeJson.SerializeToUtf8(response);
        if (bytes.Length > BridgeProtocol.MaxResponseBytes)
        {
            bytes = BridgeJson.SerializeToUtf8(response with
            {
                Status = BridgeStatus.InternalError,
                Message = "The backend's response was too large to send.",
                Payload = null
            });
        }

        await BridgeFraming.WriteFrameAsync(pipe, bytes, BridgeProtocol.MaxResponseBytes, _options.ResponseWriteTimeout, stop).ConfigureAwait(false);

        // Unread data is discarded by DisconnectNamedPipe, so wait (bounded) for the client to close its end first.
        using var drain = CancellationTokenSource.CreateLinkedTokenSource(stop);
        drain.CancelAfter(_options.ResponseWriteTimeout);
        try
        {
            var sink = new byte[1];
            while (await pipe.ReadAsync(sink, drain.Token).ConfigureAwait(false) > 0)
            {
                // A client that keeps writing after its one request is ignored until it closes or the wait ends.
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Reject(string reason)
    {
        Interlocked.Increment(ref _rejected);
        _rejections.AddOrUpdate(reason, 1, (_, count) => count + 1);
    }

    private void Count(BridgeStatus status) => _outcomes.AddOrUpdate(status.ToString(), 1, (_, count) => count + 1);

    private void Log(BridgeLogLevel level, string category, string message) => _options.Log?.Invoke(new BridgeLogEntry(level, category, message));

    private static string Short(Guid id) => id.ToString("N")[..8];

    /// <summary>Client-chosen text in a log line: printable ASCII letters, digits and a few separators only.</summary>
    internal static string Sanitize(string text) =>
        new(text.Take(32).Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' or ' ').ToArray());

    private static string Truncate(string? text)
    {
        text ??= string.Empty;
        return text.Length <= BridgeProtocol.MaxTextLength ? text : text[..(BridgeProtocol.MaxTextLength - 1)] + "…";
    }
}
