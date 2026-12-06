#nullable enable
using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using Valve.VR;

namespace MetaQuestTrayTool.Overlay;

internal sealed partial class OpenVrDashboardSession
{
    private readonly DesktopInputRouter _desktopInput = new(new WindowsDesktopActions().Execute);
    private ulong _keyboardSerial;
    private ulong _openKeyboard;
    private (uint Cursor, uint Device, DesktopPoint Position)? _scrollPoint;

    private void SyncDesktopControl(DashboardState state, DashboardPipePump pipe)
    {
        var lease = pipe.ViewingLease;
        var canUse = state.Active && state.Page == DashboardPage.Desktop && !state.DesktopFloating
            && _desktop.Report.State == DesktopCaptureState.Viewing
            && lease?.IsCurrent(_desktopVisit, Environment.TickCount64) == true
            && lease.Grant is { Interaction: not null } grant && grant.Id == _desktop.Report.Grant
            && WindowsDesktopActions.IsForeground(grant.Window);
        _desktopInput.Select(canUse ? lease!.Grant : null);
        if (!_desktopInput.Authorized)
            StopDesktopKeyboard();
        state.SetDesktopInput(_desktopInput.Authorized, _desktopInput.Failure);
    }

    private void RouteDesktopInput(DashboardState state, DashboardInput input)
    {
        if (input.Kind == DashboardInputKind.Leave && _openKeyboard != 0)
            return; // OpenVR moves its laser to the keyboard overlay during an authorized text edit.
        if (input.Kind is DashboardInputKind.Leave or DashboardInputKind.Disconnect or DashboardInputKind.Reset)
        {
            CancelDesktopControl();
            return;
        }
        if (!_desktopInput.Authorized || state.Page != DashboardPage.Desktop || state.DesktopFloating)
            return;

        DesktopPoint? point = input.Kind == DashboardInputKind.Scroll
            ? _scrollPoint is { } last && last.Cursor == input.Cursor && last.Device == input.Device ? last.Position : null
            : state.MapDesktopPointer(input.X, input.Y);
        if (input.Kind != DashboardInputKind.Scroll)
            _scrollPoint = point is { } position ? (input.Cursor, input.Device, position) : null;
        if (_openKeyboard == 0)
            _desktopInput.Apply(input, point, state.DesktopWidth, state.DesktopHeight);
    }

    private void StartDesktopKeyboard()
    {
        if (!_desktopInput.Authorized || _openKeyboard != 0)
            return;
        var id = ++_keyboardSerial;
        if (_overlay.ShowKeyboardForOverlay(_main, (int)EGamepadTextInputMode.k_EGamepadTextInputModeNormal,
                (int)EGamepadTextInputLineMode.k_EGamepadTextInputLineModeSingleLine, 0,
                "Replace the focused text field", DesktopInputRouter.MaximumTextLength, "", id) == EVROverlayError.None)
            _openKeyboard = id;
    }

    private void DispatchDesktopKeyboard(VREvent_t ev)
    {
        var id = _openKeyboard;
        if (id == 0 || ev.data.keyboard.uUserValue != id)
            return;
        _openKeyboard = 0;
        if (!_desktopInput.Authorized || ev.eventType != (uint)EVREventType.VREvent_KeyboardDone)
            return;

        var text = new StringBuilder(DesktopInputRouter.MaximumTextLength + 1);
        _overlay.GetKeyboardText(text, (uint)text.Capacity);
        _desktopInput.Submit(new(DesktopActionKind.ReplaceText, Text: text.ToString()));
        text.Clear();
    }

    private void StopDesktopKeyboard()
    {
        if (_openKeyboard == 0)
            return;
        _openKeyboard = 0;
        _overlay.HideKeyboard();
    }

    private void CancelDesktopControl()
    {
        _scrollPoint = null;
        _desktopInput.Cancel();
        StopDesktopKeyboard();
    }
}
