#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

internal readonly record struct DesktopPreset(int CanvasWidth, int CanvasHeight, int FramesPerSecond)
{
    public static DesktopPreset For(DesktopQuality quality) => quality switch
    {
        DesktopQuality.Low => new(768, 480, 12),
        DesktopQuality.Balanced => new(1152, 720, 20),
        DesktopQuality.High => new(1536, 960, 30),
        _ => throw new ArgumentOutOfRangeException(nameof(quality))
    };
}

internal struct DesktopFramePacer
{
    private long? _start;
    public long Due { get; private set; }

    public void Advance(long now, int fps)
    {
        var start = _start ??= now;
        var nextSlot = (now - start) * fps / 1000 + 1;
        Due = start + (nextSlot * 1000 + fps - 1) / fps;
    }
}

internal readonly record struct DesktopSample(DesktopCaptureState State, int Width = 0, int Height = 0, int TextureMiB = 0);

internal interface IDesktopWindowSession : IDisposable
{
    DesktopCaptureState Validate();
    DesktopSample? ReadLatest();
}

internal sealed class DesktopCaptureException(DesktopCaptureState state) : Exception
{
    public DesktopCaptureState State { get; } = state;
}

/// <summary>Single-threaded capture owner. A spent grant never reopens from a cached heartbeat.</summary>
internal sealed class DesktopPlayer(Func<DesktopGrant, DesktopPreset, IDesktopWindowSession> open, Action clear) : IDisposable
{
    private Guid _used;
    private DesktopWindowKey _window;
    private DesktopMonitorKey? _monitor;
    private DesktopPreset _preset;
    private DesktopFramePacer _pacer;
    private long _fpsTime;
    private long _initialFrameDue;
    private int _frames;
    private int _fps;

    public IDesktopWindowSession? Session { get; private set; }
    public DesktopReport Report { get; private set; }
    public bool FreshFrame { get; private set; }

    public void Tick(bool visible, DesktopGrant? grant, long now, DesktopPreset? preset = null, Func<bool>? permitFrame = null)
    {
        FreshFrame = false;
        if (!visible || grant is not { IsValid: true })
        {
            Stop(DesktopCaptureState.Stopped);
            return;
        }

        try
        {
            if (_used != grant.Id)
            {
                Stop(DesktopCaptureState.Stopped);
                _used = grant.Id;
                _window = grant.Window;
                _monitor = grant.Monitor;
                _preset = preset ?? DesktopPreset.For(grant.Quality);
                Report = new(_used, DesktopCaptureState.Waiting);
                Session = open(grant, _preset);
                _pacer = default;
                _fpsTime = now;
                _initialFrameDue = now + 4000;
                _frames = 0;
                _fps = 0;
            }
            if (_window != grant.Window || _monitor != grant.Monitor)
            {
                Stop(DesktopCaptureState.Restricted);
                return;
            }
            if (Session is not { } session)
                return;

            if (preset is { } effective && effective != _preset)
            {
                if (_preset.FramesPerSecond != effective.FramesPerSecond)
                    _pacer = default;
                _preset = effective;
            }

            var validation = session.Validate();
            if (validation != DesktopCaptureState.Waiting)
            {
                Stop(validation);
                return;
            }
            if (now < _pacer.Due || permitFrame?.Invoke() == false)
                return;

            // Skip missed intervals without issuing a burst. The deadline retains the fractional cadence.
            _pacer.Advance(now, _preset.FramesPerSecond);
            if (session.ReadLatest() is { } sample)
            {
                if (sample.State == DesktopCaptureState.Viewing)
                {
                    _frames++;
                    FreshFrame = true;
                    Report = new(_used, sample.State, sample.Width, sample.Height, _fps, sample.TextureMiB);
                }
                else if (sample.State == DesktopCaptureState.Waiting)
                {
                    if (Report.State == DesktopCaptureState.Viewing)
                        clear();
                    Report = new(_used, sample.State);
                    _initialFrameDue = now + 4000;
                }
                else
                {
                    Stop(sample.State);
                }
            }
            if (Report.State == DesktopCaptureState.Waiting && now >= _initialFrameDue)
                Stop(DesktopCaptureState.Failed);
            if (Session is not null && now - _fpsTime >= 1000)
            {
                _fps = Math.Min(_preset.FramesPerSecond * 10, (int)(_frames * 10000L / (now - _fpsTime)));
                _fpsTime = now;
                _frames = 0;
                if (Report.State == DesktopCaptureState.Viewing)
                    Report = Report with { FpsTenths = _fps };
            }
        }
        catch (Exception ex) when (DesktopGraphicsError.Classify(ex) is { } state)
        {
            Stop(state);
        }
    }

    public void Stop(DesktopCaptureState state, DesktopGrant? retired = null)
    {
        var session = Session;
        Session = null;
        FreshFrame = false;
        if (retired is { IsValid: true } grant && grant.Id != _used)
        {
            _used = grant.Id;
            _window = grant.Window;
            _monitor = grant.Monitor;
            Report = new(_used, state);
        }
        else if (_used != Guid.Empty && !Report.IsTerminal)
            Report = new(_used, state);
        if (session is null)
            return;
        try { clear(); }
        finally { session.Dispose(); }
    }

    public void Dispose() => Stop(DesktopCaptureState.Stopped);
}
