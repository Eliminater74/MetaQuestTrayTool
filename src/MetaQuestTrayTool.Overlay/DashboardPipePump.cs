#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

/// <summary>One bounded IPC worker. Pipe verification and slow replies never block OpenVR input or rendering.</summary>
internal sealed class DashboardPipePump : IDisposable
{
    private const int FrameQueueCapacity = 12;
    private readonly Func<string, CancellationToken, OverlayPipeResult> _send;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Queue<string> _frames = new();
    private readonly Task _worker;
    private DashboardDemand _demand;
    private DashboardLibraryQuery? _libraryQuery;
    private DesktopRequest? _desktopRequest;
    private DesktopLease? _desktopLease;
    private DesktopWorkspaceRequest? _workspaceRequest;
    private DesktopWorkspaceCommand? _workspaceCommand;
    private WorkspaceLease? _workspaceLease;
    private bool _workspaceSending;
    private DashboardLibraryCommand? _libraryCommand;
    private bool _librarySending;
    private string? _libraryFeedback;
    private long _demandVersion;
    private DashboardSteamScene? _scene;
    private DashboardSteamSceneState _sceneState;
    private DashboardSnapshot? _latest;
    private Guid? _cancelBenchmark;
    private long _sequence;

    public DashboardPipePump(string token) : this(CreateSender(token))
    {
    }

    internal DashboardPipePump(Func<string, CancellationToken, OverlayPipeResult> send)
    {
        _send = send;
        _worker = Task.Run(RunAsync);
    }

    private static Func<string, CancellationToken, OverlayPipeResult> CreateSender(string token)
    {
        var expectedTray = OverlayPipeClient.ExpectedTrayPath(AppContext.BaseDirectory);
        return (command, cancellation) => OverlayPipeClient.Send(OverlayInteraction.PipeName, token, command, expectedTray,
            TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2), cancellation);
    }

    public DashboardSnapshot? Latest => Volatile.Read(ref _latest);

    public sealed record DesktopLease(Guid Runtime, DesktopGrant? Grant, long RequestedAt)
    {
        public bool IsCurrent(Guid runtime, long now) =>
            Runtime == runtime && now - RequestedAt is >= 0 and < DashboardWire.DesktopLeaseMilliseconds;
    }

    public DesktopLease? ViewingLease => Volatile.Read(ref _desktopLease);

    public sealed record WorkspaceLease(Guid Runtime, DesktopWorkspaceSnapshot Snapshot, long RequestedAt,
        DesktopWorkspaceOperation? CompletedOperation = null)
    {
        public bool IsCurrent(Guid runtime, long now) =>
            Runtime == runtime && now - RequestedAt is >= 0 and < DashboardWire.DesktopLeaseMilliseconds;
    }

    public WorkspaceLease? CurrentWorkspace => Volatile.Read(ref _workspaceLease);

    public void SetDemand(DashboardDemand demand, DashboardLibraryQuery? libraryQuery = null, DesktopRequest? desktop = null,
        DesktopWorkspaceRequest? workspace = null)
    {
        lock (_gate)
        {
            if (demand != DashboardDemand.Desktop)
            {
                desktop = null;
                workspace = null;
            }
            else if (desktop is null && workspace is null)
                demand = DashboardDemand.Hidden;
            var runtimeChanged = _desktopRequest?.Runtime != desktop?.Runtime;
            var workspaceChanged = _workspaceRequest?.Runtime != workspace?.Runtime;
            var ended = desktop?.Report.IsTerminal == true && _desktopRequest?.Report != desktop.Report;
            _desktopRequest = desktop;
            _workspaceRequest = workspace;
            libraryQuery = demand == DashboardDemand.Library ? libraryQuery ?? new() : null;
            if (_demand == demand && _libraryQuery == libraryQuery && !runtimeChanged && !workspaceChanged && !ended)
                return;
            if (runtimeChanged)
                Volatile.Write(ref _desktopLease, null);
            if (workspaceChanged)
            {
                Volatile.Write(ref _workspaceLease, null);
                _workspaceCommand = null;
            }
            _demand = demand;
            _libraryQuery = libraryQuery;
            _demandVersion++;
            _libraryCommand = null;
            _libraryFeedback = null;
            if (Latest is { Library: not null } latest)
                Volatile.Write(ref _latest, latest with { Library = null });
            if (demand != DashboardDemand.QuickSettings)
                _cancelBenchmark = null;
            Signal();
        }
    }

    public bool QueueWorkspaceCommand(DesktopWorkspaceCommand command)
    {
        lock (_gate)
        {
            var priority = WorkspaceStopPriority(command.Operation);
            if (_workspaceRequest is not { } request || CurrentWorkspace?.IsCurrent(request.Runtime, Environment.TickCount64) != true
                || !command.IsValid || command.LocalOnly || (_workspaceSending && priority == 0)
                || (_workspaceCommand is { } pending && priority <= WorkspaceStopPriority(pending.Operation)))
                return false;
            // Keep one bounded command. A stop takes precedence over an unsent add or confirmation.
            _workspaceCommand = command;
            _demandVersion++;
            Signal();
            return true;
        }
    }

    private static int WorkspaceStopPriority(DesktopWorkspaceOperation operation) => operation switch
    {
        DesktopWorkspaceOperation.CloseAll => 3,
        DesktopWorkspaceOperation.HideAll => 2,
        DesktopWorkspaceOperation.Hide or DesktopWorkspaceOperation.Close or DesktopWorkspaceOperation.CancelMonitor => 1,
        _ => 0
    };

    public void SetScene(DashboardSteamScene? scene, DashboardSteamSceneState state)
    {
        lock (_gate)
        {
            _scene = scene;
            _sceneState = state;
        }
    }

    public bool QueueLibraryCommand(DashboardLibraryCommand command)
    {
        lock (_gate)
        {
            if (_demand != DashboardDemand.Library || Latest?.Library?.Query != _libraryQuery ||
                _libraryCommand is not null || _librarySending)
                return false;
            _libraryCommand = command;
            Signal();
            return true;
        }
    }

    public string? TakeLibraryFeedback()
    {
        lock (_gate)
        {
            var feedback = _libraryFeedback;
            _libraryFeedback = null;
            return feedback;
        }
    }

    public void CancelBenchmark(Guid run)
    {
        lock (_gate)
        {
            if (_demand != DashboardDemand.QuickSettings || Latest?.BenchmarkId != run)
                return;
            _cancelBenchmark = run;
            Signal();
        }
    }

    public bool Forward(FrameTimingCollector.Batch batch, float displayHz, bool newRuntime)
    {
        lock (_gate)
        {
            if (Latest?.CaptureDesktopFrames != true)
                return false;

            if (newRuntime && _sequence > 0)
                batch = batch with { Reset = true };
            var lines = FrameTimingWire.Encode(_sequence, batch, displayHz);
            _sequence += lines.Count;
            foreach (var line in lines)
            {
                if (_frames.Count == FrameQueueCapacity)
                    _frames.Dequeue();
                _frames.Enqueue(line);
            }

            if (lines.Count > 0)
                Signal();
            return lines.Count > 0;
        }
    }

    public void DiscardFrames()
    {
        lock (_gate)
            _frames.Clear();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _worker.GetAwaiter().GetResult();
        _stop.Dispose();
        _wake.Dispose();
    }

    private void Signal()
    {
        // All producers hold _gate. The single consumer can only reduce the count.
        if (_wake.CurrentCount == 0)
            _wake.Release();
    }

    private async Task RunAsync()
    {
        var token = _stop.Token;
        var backoff = new OverlayPipeBackoff();
        long previousVersion = -1;
        var nextStatus = 0L;
        OverlayPipeOutcome? lastProblem = null;
        string? lastStatusReply = null;
        DashboardSnapshot? lastStatusSnapshot = null;

        OverlayPipeResult Send(string command)
        {
            var result = _send(command, token);
            backoff.Record(result.Outcome);
            if (result.Outcome != OverlayPipeOutcome.Ok)
            {
                Volatile.Write(ref _latest, null);
                Volatile.Write(ref _desktopLease, null);
                Volatile.Write(ref _workspaceLease, null);
                DiscardFrames();
                if (lastProblem != result.Outcome)
                    Console.Error.WriteLine("overlay: " + result.Outcome + ": " + result.Detail);
            }

            lastProblem = result.Outcome == OverlayPipeOutcome.Ok ? null : result.Outcome;
            return result;
        }

        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!backoff.MayTry)
                {
                    previousVersion = -1;
                    await _wake.WaitAsync(backoff.RetryIn, token).ConfigureAwait(false);
                    continue;
                }

                DashboardDemand demand;
                DashboardLibraryQuery? query;
                DesktopRequest? viewing;
                DesktopWorkspaceRequest? workspace;
                DashboardSteamScene? scene;
                DashboardSteamSceneState sceneState;
                long version;
                lock (_gate)
                {
                    demand = _demand;
                    query = _libraryQuery;
                    viewing = _desktopRequest;
                    workspace = _workspaceRequest;
                    scene = _scene;
                    sceneState = _sceneState;
                    version = _demandVersion;
                }

                var now = Environment.TickCount64;
                if (version != previousVersion || now >= nextStatus)
                {
                    if (workspace is not null)
                    {
                        lock (_gate)
                        {
                            if (_demandVersion != version)
                                continue;
                            workspace = workspace with { Command = _workspaceCommand };
                            _workspaceSending = _workspaceCommand is not null;
                            _workspaceCommand = null;
                        }
                    }
                    var request = workspace is not null ? DashboardWire.WriteWorkspaceRequest(workspace)
                        : viewing is not null ? DashboardWire.WriteDesktopRequest(viewing)
                        : query is not null ? DashboardWire.WriteLibraryRequest(query) : DashboardWire.WriteRequest(demand);
                    var reply = Send(DashboardWire.WriteStatusScene(request, scene, sceneState));
                    if (reply.Outcome != OverlayPipeOutcome.Ok)
                    {
                        lastStatusReply = null;
                        lastStatusSnapshot = null;
                    }
                    else if (reply.Reply != lastStatusReply)
                    {
                        lastStatusReply = reply.Reply;
                        lastStatusSnapshot = DashboardWire.ReadReply(reply.Reply);
                    }
                    lock (_gate)
                    {
                        if (_demandVersion == version)
                        {
                            Volatile.Write(ref _latest, lastStatusSnapshot);
                            Volatile.Write(ref _desktopLease, viewing is not null && lastStatusSnapshot is not null
                                ? new DesktopLease(viewing.Runtime, lastStatusSnapshot.Desktop, now) : null);
                            Volatile.Write(ref _workspaceLease, workspace is not null && lastStatusSnapshot?.Workspace is { } current
                                ? new WorkspaceLease(workspace.Runtime, current, now, workspace.Command?.Operation) : null);
                        }
                        _workspaceSending = false;
                        if (lastStatusSnapshot?.CaptureDesktopFrames != true)
                            _frames.Clear();
                    }

                    previousVersion = version;
                    nextStatus = Environment.TickCount64 + (demand switch
                    {
                        DashboardDemand.Desktop => 500,
                        DashboardDemand.Hidden => 2000,
                        _ => 1000
                    });
                    continue;
                }

                string? command = null;
                DashboardLibraryCommand? libraryCommand = null;
                lock (_gate)
                {
                    if (_demandVersion == version)
                    {
                        if (_cancelBenchmark is { } run)
                        {
                            _cancelBenchmark = null;
                            if (Latest?.BenchmarkId == run)
                                command = DashboardWire.WriteBenchmarkCancellation(run);
                        }
                        else if (_libraryCommand is not null)
                        {
                            libraryCommand = _libraryCommand;
                            _libraryCommand = null;
                            _librarySending = true;
                            command = DashboardWire.WriteLibraryCommand(libraryCommand);
                        }
                        else if (_frames.TryDequeue(out var frame))
                        {
                            command = frame;
                        }
                    }
                }

                if (command is not null)
                {
                    var result = Send(command);
                    if (libraryCommand is not null)
                    {
                        lock (_gate)
                        {
                            _librarySending = false;
                            if (_demandVersion == version && libraryCommand.Operation != DashboardLibraryOperation.SelectGame)
                                _libraryFeedback = LibraryFeedback(libraryCommand.Operation, result);
                        }
                        nextStatus = Environment.TickCount64;
                    }
                }
                else
                    await _wake.WaitAsync(TimeSpan.FromMilliseconds(nextStatus - now), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    private static string LibraryFeedback(DashboardLibraryOperation operation, OverlayPipeResult result)
    {
        if (result.Outcome != OverlayPipeOutcome.Ok)
            return "Tray connection lost. Check the game status before retrying.";
        if (result.Reply != "OK dashboard library action accepted")
            return "This action is unavailable. Check the game status.";
        return operation switch
        {
            DashboardLibraryOperation.Launch or DashboardLibraryOperation.LaunchWithProfile or
                DashboardLibraryOperation.LaunchWithoutProfile => "Launch requested",
            DashboardLibraryOperation.CancelLaunch => "Cancellation requested",
            DashboardLibraryOperation.SetFavorite or DashboardLibraryOperation.ClearFavorite => "Favorite updated",
            _ => "Profile association updated"
        };
    }
}
