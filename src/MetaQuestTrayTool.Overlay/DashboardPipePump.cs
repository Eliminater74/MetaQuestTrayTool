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

    public void SetDemand(DashboardDemand demand)
    {
        lock (_gate)
        {
            if (_demand == demand)
                return;
            _demand = demand;
            if (demand != DashboardDemand.QuickSettings)
                _cancelBenchmark = null;
            Signal();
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
        DashboardDemand? previous = null;
        var nextStatus = 0L;
        OverlayPipeOutcome? lastProblem = null;

        OverlayPipeResult Send(string command)
        {
            var result = _send(command, token);
            backoff.Record(result.Outcome);
            if (result.Outcome != OverlayPipeOutcome.Ok)
            {
                Volatile.Write(ref _latest, null);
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
                    previous = null;
                    await _wake.WaitAsync(backoff.RetryIn, token).ConfigureAwait(false);
                    continue;
                }

                DashboardDemand demand;
                lock (_gate)
                    demand = _demand;

                var now = Environment.TickCount64;
                if (demand != previous || now >= nextStatus)
                {
                    var reply = Send(DashboardWire.WriteRequest(demand));
                    var snapshot = reply.Outcome == OverlayPipeOutcome.Ok ? DashboardWire.ReadReply(reply.Reply) : null;
                    lock (_gate)
                    {
                        if (_demand == demand)
                            Volatile.Write(ref _latest, snapshot);
                        if (snapshot?.CaptureDesktopFrames != true)
                            _frames.Clear();
                    }

                    previous = demand;
                    nextStatus = Environment.TickCount64 + (demand == DashboardDemand.Hidden ? 2000 : 1000);
                    continue;
                }

                string? command = null;
                lock (_gate)
                {
                    if (_demand == demand)
                    {
                        if (_cancelBenchmark is { } run)
                        {
                            _cancelBenchmark = null;
                            if (Latest?.BenchmarkId == run)
                                command = DashboardWire.WriteBenchmarkCancellation(run);
                        }
                        else if (_frames.TryDequeue(out var frame))
                        {
                            command = frame;
                        }
                    }
                }

                if (command is not null)
                    Send(command);
                else
                    await _wake.WaitAsync(TimeSpan.FromMilliseconds(nextStatus - now), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }
}
