#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

/// <summary>Keeps cached or in-flight grants from reopening a panel after a local headset stop.</summary>
internal sealed class WorkspaceStopFence
{
    private readonly Dictionary<Guid, Guid> _stopped = new(4);
    private bool _all;
    private long _ackFloor;
    private DesktopWorkspaceSnapshot? _last;
    private DesktopWorkspaceSnapshot? _filtered;

    public void Stop(DesktopWorkspaceCommand command, DesktopWorkspaceSnapshot? model, long lastRequest)
    {
        if (command.Operation is DesktopWorkspaceOperation.HideAll or DesktopWorkspaceOperation.CloseAll)
        {
            _all = true;
            _ackFloor = lastRequest;
        }
        else if (command.Operation is DesktopWorkspaceOperation.Hide or DesktopWorkspaceOperation.Close
            && model?.Panels.FirstOrDefault(panel => panel.Id == command.Target)?.Capture is { } capture)
            _stopped[command.Target] = capture.Id;
        else
            return;
        _last = null;
    }

    public DesktopWorkspaceSnapshot? Filter(DesktopWorkspaceSnapshot? model, DesktopWorkspaceOperation? acknowledged, long acknowledgedAt = 0)
    {
        if (model is null)
        {
            _stopped.Clear();
            _all = false;
            _last = null;
            _filtered = null;
            return null;
        }
        if (_all && acknowledgedAt > _ackFloor
            && (acknowledged is DesktopWorkspaceOperation.HideAll or DesktopWorkspaceOperation.CloseAll
                || model.Panels.All(panel => panel.Capture is null)))
        {
            _all = false;
            _last = null;
        }

        if (!_all && _stopped.Count == 0)
            return model;
        if (ReferenceEquals(_last, model))
            return _filtered;

        foreach (var entry in _stopped.ToArray())
        {
            var current = model.Panels.FirstOrDefault(panel => panel.Id == entry.Key)?.Capture;
            if (current?.Id != entry.Value)
                _stopped.Remove(entry.Key);
        }
        _last = model;
        _filtered = model with
        {
            Panels = model.Panels.Select(panel => panel.Capture is { } grant
                && (_all || _stopped.GetValueOrDefault(panel.Id) == grant.Id)
                ? panel with { Visible = false, Capture = null, Report = new(grant.Id, DesktopCaptureState.Stopped) }
                : panel).ToArray()
        };
        return _filtered;
    }
}
