using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Bridge.Serialization;
using MetaQuestTrayTool.Bridge.Transport;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Bridge.Client;

/// <summary>What the client last observed about the backend.</summary>
public enum BridgeConnectionState
{
    /// <summary>No request has been made yet.</summary>
    Unknown,

    /// <summary>Connected to a verified backend.</summary>
    Connected,

    /// <summary>The verified backend is not elevated: privileged operations need the tray to run as Administrator.</summary>
    AuthorizationRequired,

    /// <summary>No backend endpoint exists (the tray is not running, or the bridge is turned off).</summary>
    Unavailable,

    /// <summary>The tray is running but its endpoint is not listening yet.</summary>
    Starting,

    /// <summary>The backend speaks another protocol version.</summary>
    Incompatible,

    /// <summary>A connection or reply failed after the backend had been reachable.</summary>
    Disconnected,

    /// <summary>The endpoint failed the identity check; nothing was sent to it.</summary>
    Untrusted,

    /// <summary>The backend refused this client.</summary>
    Refused
}

/// <summary>One call's result. Only <see cref="BridgeStatus.Success"/> with a payload is a verified success.</summary>
public sealed record BridgeCallResult<T> where T : class
{
    public required BridgeStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool Executed { get; init; }
    public T? Payload { get; init; }
    public Guid RequestId { get; init; }
    public BridgeEndpointTrust? Trust { get; init; }
    public long RoundTripMilliseconds { get; init; }

    public bool IsSuccess => Status == BridgeStatus.Success && Payload is not null;
}

public sealed class BridgeClientOptions
{
    public string PipeName { get; init; } = BridgeProtocol.PipeName;

    /// <summary>Full path of the backend executable this client trusts (the tray's MetaQuestTrayTool.exe).</summary>
    public required string ExpectedBackendImagePath { get; init; }

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Extra time on top of the operation's budget before the client stops waiting for a reply.</summary>
    public TimeSpan ReplyMargin { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Shown in the backend log only; never used for authorization.</summary>
    public string ClientName { get; init; } = "client";

    /// <summary>
    /// Send changes only to an endpoint proven elevated (owned by Administrators or SYSTEM). An unelevated backend
    /// refuses them anyway, and a same-user process squatting the pipe name can only look unelevated, so this keeps
    /// change requests (and any fake "success" for them) away from impostors. Tests that run unelevated turn it off.
    /// </summary>
    public bool RequireElevatedBackendForChanges { get; init; } = true;

    /// <summary>
    /// Optional check for "the tray is running but not listening yet" (for example the primary-instance mutex);
    /// lets the client report <see cref="BridgeConnectionState.Starting"/> instead of Unavailable.
    /// </summary>
    public Func<bool>? BackendProcessRunning { get; init; }
}

/// <summary>
/// Unelevated client of the bridge. Runtime-independent: the desktop window uses it today and a future SteamVR or
/// Meta overlay can use it unchanged. It never starts the backend and never asks for elevation, so a failed
/// connection can never turn into a UAC prompt or a new privileged process. Each call opens one connection,
/// verifies the endpoint before writing anything but the preamble, sends one request and reads one reply.
/// Cancelling a call stops the wait only; a change the backend already started is not undone (ask with
/// <see cref="QueryOperationResultAsync"/>).
/// </summary>
public sealed class BridgeClient
{
    private readonly BridgeClientOptions _options;
    private readonly Lazy<BridgeTokenIdentity> _self = new(BridgeTokenInspector.CurrentProcess);
    private int _state = (int)BridgeConnectionState.Unknown;

    public BridgeClient(BridgeClientOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ExpectedBackendImagePath);
    }

    public BridgeConnectionState State => (BridgeConnectionState)Volatile.Read(ref _state);

    public BridgeEndpointTrust? LastTrust { get; private set; }

    public string LastTrustReason { get; private set; } = string.Empty;

    /// <summary>Raised on the calling thread's continuation when <see cref="State"/> changes.</summary>
    public event EventHandler<BridgeConnectionState>? StateChanged;

    /// <summary>This client's own token (integrity, elevation, session).</summary>
    public BridgeTokenIdentity Self => _self.Value;

    public Task<BridgeCallResult<BackendStatusResponse>> QueryBackendStatusAsync(CancellationToken cancellationToken = default) =>
        SendAsync<EmptyRequest, BackendStatusResponse>(BridgeOperation.QueryBackendStatus, new EmptyRequest(), cancellationToken);

    public Task<BridgeCallResult<CapabilitiesResponse>> QueryCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        SendAsync<EmptyRequest, CapabilitiesResponse>(BridgeOperation.QueryCapabilities, new EmptyRequest(), cancellationToken);

    public Task<BridgeCallResult<ServiceStatusResponse>> QueryServiceStatusAsync(CancellationToken cancellationToken = default) =>
        SendAsync<EmptyRequest, ServiceStatusResponse>(BridgeOperation.QueryServiceStatus, new EmptyRequest(), cancellationToken);

    public Task<BridgeCallResult<RuntimeConfigurationResponse>> QueryRuntimeConfigurationAsync(CancellationToken cancellationToken = default) =>
        SendAsync<EmptyRequest, RuntimeConfigurationResponse>(BridgeOperation.QueryRuntimeConfiguration, new EmptyRequest(), cancellationToken);

    public Task<BridgeCallResult<ReadSettingResponse>> ReadSettingAsync(ApprovedSetting setting, CancellationToken cancellationToken = default) =>
        SendAsync<ReadSettingRequest, ReadSettingResponse>(BridgeOperation.ReadApprovedSetting, new ReadSettingRequest { Setting = setting }, cancellationToken);

    public Task<BridgeCallResult<ApplySettingResponse>> ApplySettingAsync(ApprovedSetting setting, string value, bool confirmed, Guid? requestId = null, CancellationToken cancellationToken = default) =>
        SendAsync<ApplySettingRequest, ApplySettingResponse>(BridgeOperation.ApplyApprovedSetting,
            new ApplySettingRequest { Setting = setting, Value = value, Confirmed = confirmed }, cancellationToken, requestId);

    public Task<BridgeCallResult<RestartRuntimeServiceResponse>> RestartRuntimeServiceAsync(bool confirmed, Guid? requestId = null, CancellationToken cancellationToken = default) =>
        SendAsync<RestartRuntimeServiceRequest, RestartRuntimeServiceResponse>(BridgeOperation.RestartRuntimeService,
            new RestartRuntimeServiceRequest { Confirmed = confirmed }, cancellationToken, requestId);

    public Task<BridgeCallResult<RuntimeServiceControlResponse>> StartRuntimeServiceAsync(Guid? requestId = null, CancellationToken cancellationToken = default) =>
        SendAsync<EmptyRequest, RuntimeServiceControlResponse>(BridgeOperation.StartRuntimeService, new EmptyRequest(), cancellationToken, requestId);

    public Task<BridgeCallResult<RuntimeServiceControlResponse>> StopRuntimeServiceAsync(bool confirmed, Guid? requestId = null, CancellationToken cancellationToken = default) =>
        SendAsync<StopRuntimeServiceRequest, RuntimeServiceControlResponse>(BridgeOperation.StopRuntimeService,
            new StopRuntimeServiceRequest { Confirmed = confirmed }, cancellationToken, requestId);

    public Task<BridgeCallResult<OperationResultResponse>> QueryOperationResultAsync(Guid requestId, CancellationToken cancellationToken = default) =>
        SendAsync<OperationResultRequest, OperationResultResponse>(BridgeOperation.QueryOperationResult, new OperationResultRequest { RequestId = requestId }, cancellationToken);

    /// <summary>Sends one typed request. The response is parsed as the catalog's response type for the operation.</summary>
    public async Task<BridgeCallResult<TResponse>> SendAsync<TRequest, TResponse>(
        BridgeOperation operation,
        TRequest payload,
        CancellationToken cancellationToken = default,
        Guid? requestId = null)
        where TRequest : class
        where TResponse : class
    {
        if (!BridgeOperationCatalog.TryGet(operation, out var descriptor)
            || descriptor.RequestType != typeof(TRequest)
            || descriptor.ResponseType != typeof(TResponse))
        {
            throw new ArgumentException($"{operation} does not use {typeof(TRequest).Name} / {typeof(TResponse).Name}.");
        }

        var id = requestId ?? Guid.NewGuid();
        var request = new BridgeRequest
        {
            ProtocolVersion = BridgeProtocol.CurrentVersion,
            RequestId = id,
            Operation = operation,
            Payload = BridgeJson.ToElement(payload),
            ClientName = _options.ClientName
        };
        var exchange = await ExchangeAsync(
            BridgeProtocol.BuildPreamble(BridgeProtocol.CurrentVersion),
            BridgeJson.SerializeToUtf8(request),
            descriptor.ExecutionBudget + _options.ReplyMargin,
            cancellationToken,
            requireElevated: descriptor.Mutates && _options.RequireElevatedBackendForChanges).ConfigureAwait(false);
        if (exchange.Response is not { } response)
        {
            return new BridgeCallResult<TResponse>
            {
                Status = exchange.Status,
                Message = exchange.Message,
                RequestId = id,
                Trust = LastTrust,
                RoundTripMilliseconds = exchange.Milliseconds
            };
        }

        // Answers before the request was parsed (unauthorized, incompatible) carry no identifier.
        if (response.RequestId != id && response.RequestId != Guid.Empty)
        {
            SetState(BridgeConnectionState.Disconnected);
            return Failed<TResponse>(BridgeStatus.InternalError, "The backend answered a different request.", id, exchange.Milliseconds);
        }

        TResponse? typed = null;
        if (response.Payload is { } element && element.ValueKind != System.Text.Json.JsonValueKind.Null)
        {
            if (!BridgeJson.TryDeserializePayload(element, typeof(TResponse), out var parsed, out _) || parsed is not TResponse ok)
            {
                return Failed<TResponse>(BridgeStatus.InternalError, "The backend's reply could not be read.", id, exchange.Milliseconds);
            }

            typed = ok;
        }

        UpdateStateFrom(response.Status);
        return new BridgeCallResult<TResponse>
        {
            Status = response.Status,
            Message = response.Message,
            Executed = response.Executed,
            Payload = typed,
            RequestId = id,
            Trust = LastTrust,
            RoundTripMilliseconds = exchange.Milliseconds
        };
    }

    /// <summary>Result of one raw exchange (used by <see cref="SendAsync"/> and the rejection self-test).</summary>
    internal sealed record Exchange(BridgeStatus Status, string Message, BridgeResponse? Response, long Milliseconds);

    /// <summary>
    /// Connects, verifies the endpoint, writes <paramref name="preamble"/> and (if not null) <paramref name="frame"/>
    /// exactly as given, and reads one reply. The self-test uses this to send deliberately invalid requests.
    /// </summary>
    internal async Task<Exchange> ExchangeAsync(byte[] preamble, byte[]? frame, TimeSpan replyTimeout, CancellationToken cancellationToken, bool rawLengthHeader = false, bool requireElevated = false)
    {
        var clock = Stopwatch.StartNew();
        ConnectAttempt connect;
        try
        {
            connect = await Task.Run(() => Connect(cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new Exchange(BridgeStatus.Cancelled, "Cancelled before connecting. Nothing was sent.", null, clock.ElapsedMilliseconds);
        }

        if (connect.Pipe is null)
        {
            SetState(connect.State);
            return new Exchange(connect.Status, connect.Message, null, clock.ElapsedMilliseconds);
        }

        using var pipe = connect.Pipe;
        var facts = BridgeEndpointVerifier.Inspect(pipe.SafePipeHandle);
        var (trust, reason) = BridgeEndpointVerifier.Evaluate(facts, Self, _options.ExpectedBackendImagePath);
        LastTrust = trust;
        LastTrustReason = reason;
        if (trust == BridgeEndpointTrust.Untrusted)
        {
            SetState(BridgeConnectionState.Untrusted);
            return new Exchange(BridgeStatus.EndpointUntrusted, "The bridge endpoint failed its identity check (" + reason + "). Nothing was sent.", null, clock.ElapsedMilliseconds);
        }

        if (requireElevated && trust != BridgeEndpointTrust.ElevatedBackend)
        {
            SetState(BridgeConnectionState.AuthorizationRequired);
            return new Exchange(BridgeStatus.AdministratorRequired,
                "The tray is not running as Administrator, so this change was not sent. Use Restart as Administrator… in the tray.", null, clock.ElapsedMilliseconds);
        }

        try
        {
            using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            writeCts.CancelAfter(BridgeProtocol.RequestReadTimeout);
            await pipe.WriteAsync(preamble, writeCts.Token).ConfigureAwait(false);
            if (frame is not null)
            {
                if (rawLengthHeader)
                {
                    await pipe.WriteAsync(frame, writeCts.Token).ConfigureAwait(false);
                }
                else
                {
                    await BridgeFraming.WriteFrameAsync(pipe, frame, Math.Max(frame.Length, 1), BridgeProtocol.RequestReadTimeout, writeCts.Token).ConfigureAwait(false);
                }
            }

            await pipe.FlushAsync(writeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new Exchange(BridgeStatus.Cancelled, "Cancelled before the request was sent. Nothing was changed.", null, clock.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The backend may already have answered and closed (for example after refusing this client).
            var early = await TryReadReplyAsync(pipe, TimeSpan.FromSeconds(1), CancellationToken.None).ConfigureAwait(false);
            if (early is not null)
            {
                return new Exchange(early.Status, early.Message, early, clock.ElapsedMilliseconds);
            }

            SetState(BridgeConnectionState.Disconnected);
            return new Exchange(BridgeStatus.BackendUnavailable, "The request could not be sent to the backend. Nothing was changed.", null, clock.ElapsedMilliseconds);
        }

        BridgeResponse? reply;
        try
        {
            reply = await TryReadReplyAsync(pipe, replyTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new Exchange(BridgeStatus.Cancelled,
                "Stopped waiting. The request had been sent: the backend may still complete it. Ask for its result before retrying.",
                null, clock.ElapsedMilliseconds);
        }

        if (reply is null)
        {
            SetState(BridgeConnectionState.Disconnected);
            return new Exchange(BridgeStatus.Timeout,
                "No reply from the backend. The request had been sent: the backend may still complete it. Ask for its result before retrying.",
                null, clock.ElapsedMilliseconds);
        }

        return new Exchange(reply.Status, reply.Message, reply, clock.ElapsedMilliseconds);
    }

    private static async Task<BridgeResponse?> TryReadReplyAsync(NamedPipeClientStream pipe, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            var (error, frame) = await BridgeFraming.ReadFrameAsync(pipe, BridgeProtocol.MaxResponseBytes, timeout, cancellationToken).ConfigureAwait(false);
            if (error != FrameReadError.None || frame is null)
            {
                return null;
            }

            return BridgeJson.TryDeserialize<BridgeResponse>(frame, out var response, out _) ? response : null;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    private sealed record ConnectAttempt(NamedPipeClientStream? Pipe, BridgeConnectionState State, BridgeStatus Status, string Message);

    /// <summary>
    /// Opens the pipe with only the rights a client needs and identification-level impersonation (the backend can
    /// read who the client is, never act as it). Never retries beyond the connect timeout.
    /// </summary>
    private ConnectAttempt Connect(CancellationToken cancellationToken)
    {
        var path = @"\\.\pipe\" + _options.PipeName;
        var deadline = DateTime.UtcNow + _options.ConnectTimeout;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var handle = BridgeNative.CreateFile(
                path,
                BridgeNative.ClientAccess,
                0,
                IntPtr.Zero,
                BridgeNative.OpenExisting,
                BridgeNative.FileFlagOverlapped | BridgeNative.SecuritySqosPresent | BridgeNative.SecurityIdentification,
                IntPtr.Zero);
            if (!handle.IsInvalid)
            {
                return new ConnectAttempt(Wrap(handle), BridgeConnectionState.Connected, BridgeStatus.Success, string.Empty);
            }

            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            switch (error)
            {
                case BridgeNative.ErrorFileNotFound:
                    var starting = _options.BackendProcessRunning?.Invoke() == true;
                    return new ConnectAttempt(null,
                        starting ? BridgeConnectionState.Starting : BridgeConnectionState.Unavailable,
                        BridgeStatus.BackendUnavailable,
                        starting
                            ? "The tray is running but its bridge is not listening (starting, or turned off under Service & Startup)."
                            : "The tray is not running, so there is no bridge to connect to.");
                case BridgeNative.ErrorAccessDenied:
                    return new ConnectAttempt(null, BridgeConnectionState.Refused, BridgeStatus.Unauthorized,
                        "Windows refused the connection to the bridge (another user's tray, or a sandboxed client).");
                case BridgeNative.ErrorPipeBusy:
                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero
                        || !BridgeNative.WaitNamedPipe(path, (uint)Math.Clamp(remaining.TotalMilliseconds, 1, int.MaxValue)))
                    {
                        return new ConnectAttempt(null, BridgeConnectionState.Disconnected, BridgeStatus.Busy,
                            "The bridge is busy with other clients. Try again shortly.");
                    }

                    continue;
                default:
                    return new ConnectAttempt(null, BridgeConnectionState.Unavailable, BridgeStatus.BackendUnavailable,
                        "The bridge could not be reached: " + BridgeProcessInfo.Win32Message(error) + ".");
            }
        }
    }

    private static NamedPipeClientStream Wrap(SafePipeHandle handle)
    {
        try
        {
            return new NamedPipeClientStream(PipeDirection.InOut, isAsync: true, isConnected: true, handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private void UpdateStateFrom(BridgeStatus status)
    {
        switch (status)
        {
            case BridgeStatus.Unauthorized:
                SetState(BridgeConnectionState.Refused);
                break;
            case BridgeStatus.IncompatibleProtocol:
                SetState(BridgeConnectionState.Incompatible);
                break;
            default:
                SetState(LastTrust == BridgeEndpointTrust.UnelevatedBackend
                    ? BridgeConnectionState.AuthorizationRequired
                    : BridgeConnectionState.Connected);
                break;
        }
    }

    private BridgeCallResult<T> Failed<T>(BridgeStatus status, string message, Guid id, long milliseconds) where T : class => new()
    {
        Status = status,
        Message = message,
        RequestId = id,
        Trust = LastTrust,
        RoundTripMilliseconds = milliseconds
    };

    private void SetState(BridgeConnectionState state)
    {
        var previous = (BridgeConnectionState)Interlocked.Exchange(ref _state, (int)state);
        if (previous != state)
        {
            StateChanged?.Invoke(this, state);
        }
    }
}
