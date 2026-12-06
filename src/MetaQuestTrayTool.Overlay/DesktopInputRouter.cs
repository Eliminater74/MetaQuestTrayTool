#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

internal enum DesktopActionKind { Invoke, ScrollUp, ScrollDown, BeginText, ReplaceText }

internal readonly record struct DesktopAction(DesktopActionKind Kind, int X = 0, int Y = 0,
    int Width = 0, int Height = 0, string? Text = null, long ExpiresAt = long.MaxValue)
{
    public bool IsFresh => Environment.TickCount64 < ExpiresAt;
}

internal struct DesktopKeyboardIntent
{
    private ulong _serial;
    private ulong _active;
    public readonly bool Active => _active != 0;
    public ulong Next() => ++_serial;
    public void Open(ulong nonce) => _active = nonce;
    public void Cancel() => _active = 0;

    public bool Complete(ulong nonce, bool done)
    {
        if (_active == 0 || nonce != _active && (done || nonce != 0))
            return false;
        Cancel();
        return done;
    }
}

/// <summary>Owns one foreground-only authorization and one worker action. Queued or held intents never cross a grant.</summary>
internal sealed class DesktopInputRouter(Func<DesktopWindowKey, DesktopAction, CancellationToken, bool> execute) : IDisposable
{
    public const int MaximumTextLength = 120;
    private DesktopGrant? _grant;
    private Guid? _spent;
    private CancellationTokenSource? _scope;
    private PendingPress? _pressed;
    private Task<Outcome>? _work;
    private bool _failed;
    private bool _keyboardReady;
    private long _expiresAt = long.MaxValue;
    private readonly record struct PendingPress(uint Cursor, uint Device, DesktopPoint Point);
    private readonly record struct Outcome(bool Success, DesktopActionKind Kind, CancellationTokenSource Scope);

    public bool Authorized => _scope is not null && Environment.TickCount64 < _expiresAt;
    public bool Failure => _failed;

    public void Select(DesktopGrant? grant, long expiresAt = long.MaxValue)
    {
        _expiresAt = expiresAt;
        if (_work is { IsCompleted: true } work)
        {
            _work = null;
            var outcome = work.GetAwaiter().GetResult();
            if (ReferenceEquals(_scope, outcome.Scope))
            {
                _failed = !outcome.Success;
                _keyboardReady = outcome.Success && outcome.Kind == DesktopActionKind.BeginText;
            }
        }
        if (_grant == grant)
            return;

        // Selection is identity + per-window authorization. Presentation-only settings may change independently.
        if (_grant is { } current && grant is { } next && current.Id == next.Id
            && current.Window == next.Window && current.Interaction == next.Interaction)
        {
            _grant = grant;
            return;
        }
        Cancel();
        _grant = grant;
        _failed = false;
        if (grant is { IsValid: true, Interaction: { } token } && token != _spent)
            _scope = new();
    }

    public bool Apply(DashboardInput input, DesktopPoint? point, int width, int height)
    {
        if (input.Kind is DashboardInputKind.Leave or DashboardInputKind.Reset)
        {
            CancelPending();
            return false;
        }
        if (input.Kind == DashboardInputKind.Disconnect)
        {
            Cancel();
            return false;
        }
        if (!Authorized)
            return false;
        if (input.Kind == DashboardInputKind.Down)
        {
            _pressed = point is { } down && input.Cursor < 2 ? new(input.Cursor, input.Device, down) : null;
            return false;
        }
        if (input.Kind == DashboardInputKind.Up)
        {
            var press = _pressed;
            _pressed = null;
            return point is { } up && press is { } p && p.Cursor == input.Cursor && p.Device == input.Device
                && Math.Abs(p.Point.X - up.X) <= Math.Max(6, width / 100)
                && Math.Abs(p.Point.Y - up.Y) <= Math.Max(6, height / 100)
                && Submit(new(DesktopActionKind.Invoke, up.X, up.Y, width, height));
        }
        return input.Kind == DashboardInputKind.Scroll && point is { } hover && float.IsFinite(input.Scroll) && input.Scroll != 0
            && Submit(new(input.Scroll > 0 ? DesktopActionKind.ScrollUp : DesktopActionKind.ScrollDown,
                hover.X, hover.Y, width, height));
    }

    public bool Submit(DesktopAction action)
    {
        if (!Authorized || _scope is not { } scope || _grant is not { } grant || _work is not null || !IsValid(action))
            return false;
        action = action with { ExpiresAt = Math.Min(action.ExpiresAt, _expiresAt) };
        if (!action.IsFresh)
            return false;
        var token = scope.Token;
        // No action is serialized or sent to the tray. The worker carries only the selected target and one intent.
        _work = Task.Run(() =>
        {
            try
            {
                return new Outcome(action.IsFresh && !token.IsCancellationRequested && execute(grant.Window, action, token),
                    action.Kind, scope);
            }
            catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or UnauthorizedAccessException
                or ArgumentException or System.Runtime.InteropServices.COMException) { return new Outcome(false, action.Kind, scope); }
        });
        return true;
    }

    private static bool IsValid(DesktopAction action) => action.Kind switch
    {
        DesktopActionKind.BeginText => action.Text is null,
        DesktopActionKind.ReplaceText => action.Text is { Length: > 0 and <= MaximumTextLength } text && !text.Any(char.IsControl),
        DesktopActionKind.Invoke or DesktopActionKind.ScrollUp or DesktopActionKind.ScrollDown =>
            DesktopReport.FitsWindowSource(action.Width, action.Height)
            && action.X >= 0 && action.X < action.Width && action.Y >= 0 && action.Y < action.Height,
        _ => false
    };

    public bool TakeKeyboardReady()
    {
        var ready = _keyboardReady;
        _keyboardReady = false;
        return ready && Authorized;
    }

    public void Cancel()
        => CancelScope(spend: true);

    public void CancelPending()
    {
        var authorized = Authorized;
        CancelScope(spend: false);
        if (authorized)
            _scope = new();
    }

    private void CancelScope(bool spend)
    {
        _pressed = null;
        _keyboardReady = false;
        if (_scope is not { } scope)
            return;
        if (spend)
            _spent = _grant?.Interaction;
        _scope = null;
        scope.Cancel();
        // The sole worker may still read its token. Defer disposal to completion without blocking rendering.
        if (_work is { IsCompleted: false } work)
            _ = work.ContinueWith(_ => scope.Dispose(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        else
            scope.Dispose();
    }

    public void Dispose() => Cancel();
}
