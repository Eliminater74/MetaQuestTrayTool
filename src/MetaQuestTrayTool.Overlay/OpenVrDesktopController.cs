#nullable enable
using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using Valve.VR;

namespace MetaQuestTrayTool.Overlay;

internal sealed partial class OpenVrDashboardSession
{
    private readonly DesktopInputRouter _desktopInput = new(new WindowsDesktopActions().Execute);
    private readonly WorkspaceStopFence _workspaceStops = new();
    private Guid _workspaceVisit;
    private bool _workspaceHadLease;
    private DesktopKeyboardIntent _keyboard;
    private Guid? _interactivePanel;
    private long _interactionEpoch;

    private void UpdateWorkspace(DashboardState state, DashboardPipePump pipe, long now)
    {
        if (state.TakeDesktopLeave() || !state.Active || state.Page != DashboardPage.Desktop)
        {
            if (_workspaceVisit != Guid.Empty)
            {
                CancelDesktopControl();
                _workspace.Tick(null, now);
                _workspaceStops.Filter(null, null);
                _workspaceVisit = Guid.Empty;
                _workspaceHadLease = false;
                state.SetWorkspace(null);
            }
            if (!state.Active || state.Page != DashboardPage.Desktop)
            {
                state.SetDesktopInput(false, false);
                pipe.SetDemand(state.Demand, state.Library.Query);
                return;
            }
        }

        if (_workspaceVisit == Guid.Empty)
            _workspaceVisit = Guid.NewGuid();

        var lease = pipe.CurrentWorkspace;
        var model = lease?.IsCurrent(_workspaceVisit, Environment.TickCount64) == true ? lease.Snapshot : null;
        if (model is null && _workspaceHadLease)
        {
            CancelDesktopControl();
            _workspaceVisit = Guid.NewGuid();
        }
        _workspaceHadLease = model is not null;

        var command = state.Workspace.TakeCommand();
        if (command is not null)
        {
            if (command.Operation == DesktopWorkspaceOperation.Select && command.Target != model?.Selected
                || command.Operation is DesktopWorkspaceOperation.Add or DesktopWorkspaceOperation.ConfirmMonitor or DesktopWorkspaceOperation.Hide
                or DesktopWorkspaceOperation.Close or DesktopWorkspaceOperation.CloseAll or DesktopWorkspaceOperation.HideAll
                or DesktopWorkspaceOperation.Place or DesktopWorkspaceOperation.ResetPlacement or DesktopWorkspaceOperation.Switch
                or DesktopWorkspaceOperation.Reset or DesktopWorkspaceOperation.Quality or DesktopWorkspaceOperation.Options)
                CancelDesktopControl();
            _workspaceStops.Stop(command, model, lease?.RequestedAt ?? 0);
            if (command.Operation is DesktopWorkspaceOperation.Hide or DesktopWorkspaceOperation.Close)
                _workspace.StopPanel(command.Target, DesktopCaptureState.Stopped);
            else if (command.Operation is DesktopWorkspaceOperation.HideAll or DesktopWorkspaceOperation.CloseAll)
                _workspace.Stop(DesktopCaptureState.Stopped);
            pipe.QueueWorkspaceCommand(command);
        }
        model = _workspaceStops.Filter(model, command is null ? lease?.CompletedOperation : null, lease?.RequestedAt ?? 0);
        _workspace.Tick(model, now, lease is null ? 0 : lease.RequestedAt + DashboardWire.DesktopLeaseMilliseconds);
        if (model is not null && lease?.IsCurrent(_workspaceVisit, Environment.TickCount64) != true)
        {
            CancelDesktopControl();
            _workspace.Tick(null, Environment.TickCount64);
            _workspaceStops.Filter(null, null);
            _workspaceVisit = Guid.NewGuid();
            _workspaceHadLease = false;
            model = null;
        }
        state.SetWorkspace(model);
        var reports = model is null ? [] : _workspace.Reports;
        pipe.SetDemand(DashboardDemand.Desktop, workspace: new(_workspaceVisit, reports, Pressure: _workspace.Pressure));

        var panel = model?.Panels.FirstOrDefault(candidate => candidate.Id == model.Selected);
        var current = panel is { Source: DesktopSourceKind.Application, Capture: { Interaction: not null, Monitor: null } grant }
            && reports.Any(report => report.Grant == grant.Id && report.State == DesktopCaptureState.Viewing)
            && WindowsDesktopActions.IsForeground(grant.Window) ? grant : null;
        var selected = current is not null ? panel?.Id : null;
        var epoch = selected is { } identity ? _workspace.GetInteractionEpoch(identity) : 0;
        if (_interactivePanel != selected || _interactionEpoch != epoch)
            CancelDesktopControl();
        _interactivePanel = selected;
        _interactionEpoch = epoch;
        _desktopInput.Select(current, lease is null ? 0 : lease.RequestedAt + DashboardWire.DesktopLeaseMilliseconds);
        if (!_desktopInput.Authorized)
            StopDesktopKeyboard();
        state.SetDesktopInput(_desktopInput.Authorized, _desktopInput.Failure);

        foreach (var ev in _workspace.ReadInput(_desktopInput.Authorized ? selected : null))
        {
            if (ev.IsKeyboard)
                DispatchDesktopKeyboard(ev.KeyboardNonce, ev.KeyboardDone);
            else if (ev.Input.Kind is DashboardInputKind.Reset or DashboardInputKind.Disconnect)
                CancelDesktopControl();
            else if (!_keyboard.Active)
                _desktopInput.Apply(ev.Input, ev.Source, ev.Width, ev.Height);
        }

        if (state.Workspace.TakeKeyboard())
            _desktopInput.Submit(new(DesktopActionKind.BeginText));
        if (_desktopInput.TakeKeyboardReady() && selected is { } id && _workspace.TryGetPanelHandle(id, out var handle))
            StartDesktopKeyboard(handle);
    }

    private void StartDesktopKeyboard(ulong handle)
    {
        if (!_desktopInput.Authorized || _keyboard.Active)
            return;
        var id = _keyboard.Next();
        if (_overlay.ShowKeyboardForOverlay(handle, (int)EGamepadTextInputMode.k_EGamepadTextInputModeNormal,
                (int)EGamepadTextInputLineMode.k_EGamepadTextInputLineModeSingleLine, 0,
                "Replace the focused text field", DesktopInputRouter.MaximumTextLength, "", id) == EVROverlayError.None)
            _keyboard.Open(id);
    }

    private void DispatchDesktopKeyboard(ulong nonce, bool done)
    {
        if (!_keyboard.Complete(nonce, done) || !_desktopInput.Authorized)
            return;

        var text = new StringBuilder(DesktopInputRouter.MaximumTextLength + 1);
        _overlay.GetKeyboardText(text, (uint)text.Capacity);
        _desktopInput.Submit(new(DesktopActionKind.ReplaceText, Text: text.ToString()));
        text.Clear();
    }

    private void StopDesktopKeyboard()
    {
        if (!_keyboard.Active)
            return;
        _keyboard.Cancel();
        _overlay.HideKeyboard();
    }

    private void CancelDesktopControl()
    {
        _desktopInput.Cancel();
        StopDesktopKeyboard();
    }
}
