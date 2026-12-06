using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Services.VrDesktop;

/// <summary>Tray-owned consent for one visible companion runtime. No HWNDs are accepted from pipe clients.</summary>
public sealed class DesktopViewingHost(Func<long>? clock = null)
{
    internal const int LeaseMilliseconds = DashboardWire.DesktopLeaseMilliseconds;
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly object _gate = new();
    private Guid _runtime;
    private long _seen;
    private DesktopGrant? _grant;
    private DesktopReport _report;

    public DesktopReport Status
    {
        get { lock (_gate) { Expire(); return _report; } }
    }

    public bool Ready
    {
        get { lock (_gate) { Expire(); return _runtime != Guid.Empty; } }
    }

    public bool Start(DesktopWindowKey window, DesktopQuality quality)
    {
        lock (_gate)
        {
            Expire();
            if (_runtime == Guid.Empty || _grant is not null || !window.IsValid || !Enum.IsDefined(quality))
                return false;
            _grant = new(Guid.NewGuid(), window, quality);
            _report = new(_grant.Id, DesktopCaptureState.Starting);
            return true;
        }
    }

    public DesktopGrant? Observe(DesktopRequest request)
    {
        if (request.Runtime == Guid.Empty || !request.Report.IsValid)
            return null;
        lock (_gate)
        {
            Expire();
            if (_runtime != request.Runtime)
                Revoke(DesktopCaptureState.Disconnected);
            _runtime = request.Runtime;
            _seen = _clock();

            if (_grant is { } grant && request.Report.Grant == grant.Id)
            {
                _report = request.Report;
                if (_report.IsTerminal)
                    _grant = null;
            }
            return _grant;
        }
    }

    public void Stop()
    {
        lock (_gate)
            Revoke(DesktopCaptureState.Stopped);
    }

    public bool SetInteraction(Guid capture, bool allow)
    {
        lock (_gate)
        {
            Expire();
            if (_grant is not { } grant || grant.Id != capture || _report.State != DesktopCaptureState.Viewing)
                return false;
            _grant = grant with { Interaction = allow ? Guid.NewGuid() : null };
            return true;
        }
    }

    public void Leave()
    {
        lock (_gate)
        {
            _runtime = Guid.Empty;
            Revoke(DesktopCaptureState.Disconnected);
        }
    }

    private void Expire()
    {
        if (_runtime != Guid.Empty && _clock() - _seen >= LeaseMilliseconds)
        {
            _runtime = Guid.Empty;
            Revoke(DesktopCaptureState.Disconnected);
        }
    }

    private void Revoke(DesktopCaptureState reason)
    {
        if (_grant is not { } grant)
            return;
        _grant = null;
        _report = new(grant.Id, reason);
    }
}
