namespace MetaQuestTrayTool.Services.VrDesktop;

internal enum DesktopTargetKind { Display, Window }
internal enum DesktopTargetAccess { Unknown, UserDesktop, Restricted }

internal sealed record DesktopTarget(Guid Id, DesktopTargetKind Kind, string Label, DesktopTargetAccess Access);
internal readonly record struct DesktopRect(double X, double Y, double Width, double Height);
internal readonly record struct DesktopPoint(int X, int Y);
internal sealed record DesktopFrame(int Width, int Height, ReadOnlyMemory<byte> Bgra);

internal interface IDesktopTargets
{
    IReadOnlyList<DesktopTarget> Enumerate(DesktopTargetKind kind);
}

internal interface IDesktopCaptureSession : IDisposable
{
    DesktopFrame? ReadNextFrame(CancellationToken cancellationToken);
}

internal interface IDesktopCaptureSource
{
    /// <summary>The implementation must independently confirm that the selected surface is still capturable.</summary>
    IDesktopCaptureSession Open(DesktopTarget target, CancellationToken cancellationToken);
}

/// <summary>Owns a single explicitly selected capture and an in-memory, revocable pointer grant.</summary>
internal sealed class DesktopInteraction(IDesktopTargets targets, IDesktopCaptureSource capture) : IDisposable
{
    private DesktopTarget? _selected;
    private IDesktopCaptureSession? _session;
    private CancellationTokenSource? _captureStop;
    private Guid? _pointerGrant;
    private bool _disposed;

    public IReadOnlyList<DesktopTarget> Enumerate(DesktopTargetKind kind) =>
        targets.Enumerate(kind).Where(target => IsSelectable(target, kind)).ToArray();

    public bool Select(DesktopTargetKind kind, Guid target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Stop();
        var matching = Enumerate(kind).Where(surface => surface.Id == target).Take(2).ToArray();
        _selected = matching.Length == 1 ? matching[0] : null;
        return _selected is not null;
    }

    public bool StartCapture(bool userConfirmed, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!userConfirmed || _session is not null || !SelectionIsCurrent())
            return false;
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            _session = capture.Open(_selected!, stop.Token);
            _captureStop = stop;
            return true;
        }
        catch
        {
            stop.Dispose();
            throw;
        }
    }

    public DesktopFrame? ReadNextFrame(bool visible)
    {
        if (!visible || _captureStop?.IsCancellationRequested == true)
        {
            Stop();
            return null;
        }
        return _session?.ReadNextFrame(_captureStop!.Token);
    }

    public Guid? AuthorizePointer(bool userConfirmed, bool hasFocus)
    {
        _pointerGrant = null;
        if (!userConfirmed || !hasFocus || _session is null || !SelectionIsCurrent())
            return null;
        return _pointerGrant = Guid.NewGuid();
    }

    public DesktopPoint? MapPointer(Guid grant, bool hasFocus, DesktopRect imageBounds,
        double x, double y, int pixelWidth, int pixelHeight)
    {
        if (!hasFocus || _captureStop?.IsCancellationRequested == true)
            _pointerGrant = null;
        if (_pointerGrant != grant || _session is null || pixelWidth <= 0 || pixelHeight <= 0
            || !double.IsFinite(imageBounds.Width) || !double.IsFinite(imageBounds.Height)
            || imageBounds.Width <= 0 || imageBounds.Height <= 0)
            return null;
        var u = (x - imageBounds.X) / imageBounds.Width;
        var v = (y - imageBounds.Y) / imageBounds.Height;
        if (!(u >= 0 && u < 1 && v >= 0 && v < 1))
            return null;
        return new((int)(u * pixelWidth), (int)(v * pixelHeight));
    }

    public void Stop()
    {
        _pointerGrant = null;
        var stop = _captureStop;
        var session = _session;
        _captureStop = null;
        _session = null;
        try { stop?.Cancel(); }
        finally
        {
            try { session?.Dispose(); }
            finally { stop?.Dispose(); }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _selected = null;
        Stop();
    }

    private bool SelectionIsCurrent() => _selected is { } selected
        && Enumerate(selected.Kind).Count(target => target.Id == selected.Id) == 1;

    private static bool IsSelectable(DesktopTarget target, DesktopTargetKind kind) =>
        target.Id != Guid.Empty && target.Kind == kind && target.Access == DesktopTargetAccess.UserDesktop;
}
