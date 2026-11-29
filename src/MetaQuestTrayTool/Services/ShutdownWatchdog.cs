using System.Diagnostics;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Bounds tray exit. Each cleanup step announces itself with a time budget; if a step overruns it, the watchdog logs
/// which step was stuck and ends the process so Exit always completes (a user once had to force-close a tray that
/// stopped in the middle of its cleanup). Steps that take longer than <see cref="SlowStepThreshold"/> are logged so a
/// slow exit can be traced without a dump. The watchdog runs on a background thread and never keeps the process alive.
/// </summary>
internal sealed class ShutdownWatchdog : IDisposable
{
    internal static readonly TimeSpan SlowStepThreshold = TimeSpan.FromSeconds(3);

    private readonly object _gate = new();
    private readonly Action<string> _log;
    private readonly Action<string> _logSlowStep;
    private readonly Action _terminate;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _slowStepThreshold;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ManualResetEventSlim _stopped = new(false);
    private readonly Thread _thread;
    private string _step = "starting";
    private TimeSpan _stepStarted;
    private TimeSpan _deadline;
    private bool _fired;

    /// <param name="log">Receives the overrun message (a warning: the process is about to end).</param>
    /// <param name="logSlowStep">
    /// Receives "step took N s" lines for steps that finished but were slow (informational). Defaults to <paramref name="log"/>.
    /// </param>
    public ShutdownWatchdog(
        Action<string> log,
        Action terminate,
        TimeSpan? pollInterval = null,
        TimeSpan? slowStepThreshold = null,
        Action<string>? logSlowStep = null)
    {
        _log = log;
        _logSlowStep = logSlowStep ?? log;
        _terminate = terminate;
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(250);
        _slowStepThreshold = slowStepThreshold ?? SlowStepThreshold;
        _deadline = TimeSpan.MaxValue;
        _thread = new Thread(Watch) { IsBackground = true, Name = "Shutdown watchdog" };
        _thread.Start();
    }

    /// <summary>The step currently running, for diagnostics and tests.</summary>
    public string CurrentStep
    {
        get
        {
            lock (_gate)
            {
                return _step;
            }
        }
    }

    public bool Fired
    {
        get
        {
            lock (_gate)
            {
                return _fired;
            }
        }
    }

    /// <summary>Starts the next step; it must finish within <paramref name="budget"/>.</summary>
    public void Step(string name, TimeSpan budget)
    {
        string? slow = null;
        lock (_gate)
        {
            var now = _clock.Elapsed;
            var took = now - _stepStarted;
            if (took >= _slowStepThreshold && _step != "starting")
            {
                slow = $"Shutdown step '{_step}' took {took.TotalSeconds:0.0}s.";
            }

            _step = name;
            _stepStarted = now;
            _deadline = now + budget;
        }

        if (slow is not null)
        {
            _logSlowStep(slow);
        }
    }

    /// <summary>Stops watching (for callers that finish normally and stay alive, such as tests).</summary>
    public void Dispose()
    {
        _stopped.Set();
    }

    private void Watch()
    {
        while (!_stopped.Wait(_pollInterval))
        {
            string message;
            lock (_gate)
            {
                if (_fired || _clock.Elapsed <= _deadline)
                {
                    continue;
                }

                _fired = true;
                var budget = _deadline - _stepStarted;
                message = $"Shutdown step '{_step}' did not finish within {budget.TotalSeconds:0}s; ending the tray process so Exit "
                          + "completes. Cleanup that already ran is kept; Windows releases the single-instance lock.";
            }

            try
            {
                _log(message);
            }
            catch
            {
                // Logging must not stop the forced exit.
            }

            _terminate();
            return;
        }
    }
}
