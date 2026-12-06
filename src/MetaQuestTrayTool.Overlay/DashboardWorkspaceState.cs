#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

internal enum WorkspaceScreen { Panels, Windows, Monitors, Layouts, Placement }

internal sealed class DashboardWorkspaceState
{
    private static readonly string[] PlacementFields = ["HORIZONTAL", "VERTICAL", "DISTANCE", "WIDTH", "HEIGHT", "YAW", "PITCH", "ANCHOR"];
    private DesktopWorkspaceCommand? _pending;
    private int _fields;
    private int _layoutPage;
    private bool _keyboard;
    private bool _monitorRequested;
    public bool Enabled { get; set; }
    public DesktopWorkspaceSnapshot? Snapshot { get; private set; }
    public WorkspaceScreen Screen { get; private set; }
    public DesktopWorkspacePanel? Selected => Snapshot?.Panels.FirstOrDefault(panel => panel.Id == Snapshot.Selected);
    public DesktopMonitorConsent? MonitorPrompt => _monitorRequested && Screen == WorkspaceScreen.Monitors
        ? Snapshot?.MonitorConsent : null;

    public static DashboardRect Bounds(DashboardControl control) => control switch
    {
        DashboardControl.WsPanels => new(225, 113, 117, 35),
        DashboardControl.WsWindows => new(348, 113, 119, 35),
        DashboardControl.WsMonitors => new(473, 113, 119, 35),
        DashboardControl.WsLayouts => new(598, 113, 136, 35),
        >= DashboardControl.WsRow1 and <= DashboardControl.WsRow4 =>
            new(225, 155 + (control - DashboardControl.WsRow1) * 41, 509, 38),
        DashboardControl.WsLeft => new(225, 326, 121, 34),
        DashboardControl.WsMidLeft => new(352, 326, 121, 34),
        DashboardControl.WsMidRight => new(479, 326, 121, 34),
        DashboardControl.WsRight => new(606, 326, 128, 34),
        DashboardControl.WsBottomLeft => new(225, 367, 161, 38),
        DashboardControl.WsBottomMid => new(392, 367, 164, 38),
        DashboardControl.WsBottomRight => new(562, 367, 172, 38),
        _ => default
    };

    public static IEnumerable<DashboardControl> Controls()
    {
        for (var control = DashboardControl.WsPanels; control <= DashboardControl.WsBottomRight; control++)
            yield return control;
    }

    public bool Set(DesktopWorkspaceSnapshot? snapshot, out bool targetsChanged)
    {
        var old = Snapshot;
        if (ReferenceEquals(old, snapshot))
        {
            targetsChanged = false;
            return false;
        }
        targetsChanged = !VisibleIdentities(old).SequenceEqual(VisibleIdentities(snapshot))
            || Screen is WorkspaceScreen.Panels or WorkspaceScreen.Placement && SelectionAction(old) != SelectionAction(snapshot)
            || Screen == WorkspaceScreen.Layouts && old?.Options != snapshot?.Options;
        Snapshot = snapshot;
        if (Screen == WorkspaceScreen.Placement && Selected is null)
            Screen = WorkspaceScreen.Panels;
        _layoutPage = Math.Min(_layoutPage, Math.Max(0, ((snapshot?.Layouts.Length ?? 1) - 1) / 4));
        return true;
    }

    private static (bool Visible, Guid? Grant, Guid? Interaction, DesktopQuality Quality, DesktopPlacement? Placement) SelectionAction(
        DesktopWorkspaceSnapshot? model)
    {
        var item = model?.Panels.FirstOrDefault(panel => panel.Id == model.Selected);
        return item is null ? default : (item.Visible, item.Capture?.Id, item.Capture?.Interaction, item.Quality, item.Placement);
    }

    private IEnumerable<Guid> VisibleIdentities(DesktopWorkspaceSnapshot? model) => model is null ? [] : Screen switch
    {
        WorkspaceScreen.Panels => model.Panels.Select(panel => panel.Id).Append(model.Selected ?? Guid.Empty),
        WorkspaceScreen.Windows => model.Candidates.Select(candidate => candidate.Id),
        WorkspaceScreen.Monitors => (model.Monitors ?? []).Select(monitor => monitor.Id)
            .Append(model.MonitorConsent?.Id ?? Guid.Empty),
        WorkspaceScreen.Layouts => model.Layouts.Skip(_layoutPage * 4).Take(4).Select(layout => layout.Id),
        _ => [model.Selected ?? Guid.Empty]
    };

    public void Reset()
    {
        Snapshot = null;
        Screen = WorkspaceScreen.Panels;
        _layoutPage = 0;
        _fields = 0;
        _pending = null;
        _keyboard = false;
        _monitorRequested = false;
    }

    public DesktopWorkspaceCommand? TakeCommand()
    {
        var action = _pending;
        _pending = null;
        return action;
    }

    public bool TakeKeyboard()
    {
        var request = _keyboard;
        _keyboard = false;
        return request;
    }

    public string? Label(DashboardControl control, bool interactive = false)
    {
        if (control == DashboardControl.WsPanels) return "PANELS";
        if (control == DashboardControl.WsWindows) return "WINDOWS";
        if (control == DashboardControl.WsMonitors) return "MONITORS";
        if (control == DashboardControl.WsLayouts) return "WORKSPACES";
        if (Snapshot is not { } model)
            return null;
        if (MonitorPrompt is not null)
            return control switch
            {
                DashboardControl.WsBottomLeft => "CANCEL",
                DashboardControl.WsBottomRight => "VIEW MONITOR",
                _ => null
            };
        if (control is >= DashboardControl.WsRow1 and <= DashboardControl.WsRow4)
        {
            var row = control - DashboardControl.WsRow1;
            return Screen switch
            {
                WorkspaceScreen.Panels when row < model.Panels.Length => model.Panels[row].Title,
                WorkspaceScreen.Windows when row < model.Candidates.Length => model.Candidates[row].Title,
                WorkspaceScreen.Monitors when model.Monitors is { } list && row < list.Length => list[row].Info.Name,
                WorkspaceScreen.Layouts when row + _layoutPage * 4 < model.Layouts.Length => model.Layouts[row + _layoutPage * 4].Name,
                _ => null
            };
        }

        return Screen switch
        {
            WorkspaceScreen.Windows => control switch
            {
                DashboardControl.WsLeft when model.CandidatePage > 0 => "PREVIOUS",
                DashboardControl.WsRight when model.CandidatePage + 1 < model.CandidatePages => "NEXT",
                DashboardControl.WsBottomLeft => "REFRESH",
                DashboardControl.WsBottomRight => "CLOSE ALL",
                _ => null
            },
            WorkspaceScreen.Monitors => control switch
            {
                DashboardControl.WsLeft when model.MonitorPage > 0 => "PREVIOUS",
                DashboardControl.WsRight when model.MonitorPage + 1 < model.MonitorPages => "NEXT",
                DashboardControl.WsBottomLeft => "REFRESH",
                DashboardControl.WsBottomRight => "CLOSE ALL",
                _ => null
            },
            WorkspaceScreen.Layouts => control switch
            {
                DashboardControl.WsLeft when _layoutPage > 0 => "PREVIOUS",
                DashboardControl.WsRight when (_layoutPage + 1) * 4 < model.Layouts.Length => "NEXT",
                DashboardControl.WsBottomLeft => "SAVE LAYOUT",
                DashboardControl.WsBottomMid => model.Options.Preset.ToString(),
                DashboardControl.WsBottomRight => "RESET LAYOUT",
                _ => null
            },
            WorkspaceScreen.Placement => control switch
            {
                DashboardControl.WsLeft => "PREV FIELD",
                DashboardControl.WsMidLeft => "DECREASE",
                DashboardControl.WsMidRight => "INCREASE",
                DashboardControl.WsRight => "NEXT FIELD",
                DashboardControl.WsBottomLeft => "RESET POSE",
                DashboardControl.WsBottomRight => "BACK",
                _ => null
            },
            _ => control switch
            {
                DashboardControl.WsLeft when Selected is { } panel => panel.Visible ? "STOP VIEW"
                    : panel.Source == DesktopSourceKind.Monitor ? "AUTHORIZE" : "SHOW",
                DashboardControl.WsMidLeft when Selected is not null => "CLOSE",
                DashboardControl.WsMidRight when Selected is { } panel => panel.Quality.ToString(),
                DashboardControl.WsRight when Selected is not null => "PLACEMENT",
                DashboardControl.WsBottomLeft => "HIDE ALL",
                DashboardControl.WsBottomMid when interactive => "KEYBOARD",
                DashboardControl.WsBottomRight => "CLOSE ALL",
                _ => null
            }
        };
    }

    public bool Activate(DashboardControl control, bool interactive)
    {
        if (control is DashboardControl.WsPanels or DashboardControl.WsWindows or DashboardControl.WsMonitors or DashboardControl.WsLayouts)
        {
            if (MonitorPrompt is { } prompt && control != DashboardControl.WsMonitors)
                _pending ??= new(DesktopWorkspaceOperation.CancelMonitor, prompt.Id);
            Screen = control switch { DashboardControl.WsPanels => WorkspaceScreen.Panels,
                DashboardControl.WsWindows => WorkspaceScreen.Windows, DashboardControl.WsMonitors => WorkspaceScreen.Monitors,
                _ => WorkspaceScreen.Layouts };
            if (Screen != WorkspaceScreen.Monitors)
                _monitorRequested = false;
            if (Screen == WorkspaceScreen.Windows && Snapshot is { Candidates.Length: 0 })
                _pending ??= new(DesktopWorkspaceOperation.RefreshWindows);
            if (Screen == WorkspaceScreen.Monitors && (Snapshot?.Monitors?.Length ?? 0) == 0)
                _pending ??= new(DesktopWorkspaceOperation.RefreshMonitors);
            return true;
        }
        if (Snapshot is not { } model || Label(control, interactive) is null)
            return false;
        if (MonitorPrompt is { } consent)
        {
            _pending ??= new(control == DashboardControl.WsBottomRight ? DesktopWorkspaceOperation.ConfirmMonitor
                : DesktopWorkspaceOperation.CancelMonitor, consent.Id);
            _monitorRequested = false;
            if (control == DashboardControl.WsBottomRight)
                Screen = WorkspaceScreen.Panels;
            return true;
        }
        if (control is >= DashboardControl.WsRow1 and <= DashboardControl.WsRow4)
        {
            var row = control - DashboardControl.WsRow1;
            _pending ??= Screen switch
            {
                WorkspaceScreen.Panels => new(DesktopWorkspaceOperation.Select, model.Panels[row].Id),
                WorkspaceScreen.Windows when model.Candidates[row].Eligible => new(DesktopWorkspaceOperation.Add, model.Candidates[row].Id),
                WorkspaceScreen.Monitors when model.Monitors![row].Eligible => RequestMonitor(model.Monitors[row].Id),
                WorkspaceScreen.Layouts => new(DesktopWorkspaceOperation.Switch, model.Layouts[_layoutPage * 4 + row].Id),
                _ => null
            };
            return true;
        }
        switch (Screen)
        {
            case WorkspaceScreen.Windows:
                _pending ??= new(control switch
                {
                    DashboardControl.WsLeft => DesktopWorkspaceOperation.PreviousWindows,
                    DashboardControl.WsRight => DesktopWorkspaceOperation.NextWindows,
                    DashboardControl.WsBottomRight => DesktopWorkspaceOperation.CloseAll,
                    _ => DesktopWorkspaceOperation.RefreshWindows
                });
                break;
            case WorkspaceScreen.Monitors:
                _pending ??= new(control switch
                {
                    DashboardControl.WsLeft => DesktopWorkspaceOperation.PreviousMonitors,
                    DashboardControl.WsRight => DesktopWorkspaceOperation.NextMonitors,
                    DashboardControl.WsBottomRight => DesktopWorkspaceOperation.CloseAll,
                    _ => DesktopWorkspaceOperation.RefreshMonitors
                });
                break;
            case WorkspaceScreen.Layouts:
                if (control == DashboardControl.WsLeft || control == DashboardControl.WsRight)
                    _layoutPage += control == DashboardControl.WsLeft ? -1 : 1;
                else
                    _pending ??= control switch
                    {
                        DashboardControl.WsBottomLeft => new(DesktopWorkspaceOperation.Save),
                        DashboardControl.WsBottomRight => new(DesktopWorkspaceOperation.Reset),
                        _ => new(DesktopWorkspaceOperation.Options, Options: model.Options with
                        {
                            Preset = (DesktopWorkspacePreset)(((int)model.Options.Preset + 1) % 3)
                        })
                    };
                break;
            case WorkspaceScreen.Placement when Selected is { } edit:
                if (control == DashboardControl.WsLeft || control == DashboardControl.WsRight)
                    _fields = (_fields + (control == DashboardControl.WsLeft ? 7 : 1)) % 8;
                else if (control == DashboardControl.WsBottomRight)
                    Screen = WorkspaceScreen.Panels;
                else
                    _pending ??= control == DashboardControl.WsBottomLeft ? new(DesktopWorkspaceOperation.ResetPlacement, edit.Id)
                        : new(DesktopWorkspaceOperation.Place, edit.Id, Placement: Adjust(edit.Placement, control == DashboardControl.WsMidLeft ? -1 : 1));
                break;
            default:
                if (control == DashboardControl.WsRight)
                {
                    _fields = 0;
                    Screen = WorkspaceScreen.Placement;
                }
                else if (control == DashboardControl.WsBottomMid)
                    _keyboard = interactive;
                else
                    _pending ??= control switch
                    {
                        DashboardControl.WsLeft when Selected is { Visible: false, Source: DesktopSourceKind.Monitor } panel => RequestMonitor(panel.Id),
                        DashboardControl.WsLeft when Selected is { } panel => new(panel.Visible ? DesktopWorkspaceOperation.Hide : DesktopWorkspaceOperation.Show, panel.Id),
                        DashboardControl.WsMidLeft when Selected is { } panel => new(DesktopWorkspaceOperation.Close, panel.Id),
                        DashboardControl.WsMidRight when Selected is { } panel => new(DesktopWorkspaceOperation.Quality, panel.Id, ((int)panel.Quality + 1) % 3),
                        DashboardControl.WsBottomLeft => new(DesktopWorkspaceOperation.HideAll),
                        DashboardControl.WsBottomRight => new(DesktopWorkspaceOperation.CloseAll),
                        _ => null
                    };
                break;
        }
        return true;
    }

    private DesktopWorkspaceCommand RequestMonitor(Guid target)
    {
        Screen = WorkspaceScreen.Monitors;
        _monitorRequested = true;
        return new(DesktopWorkspaceOperation.RequestMonitor, target);
    }

    public string PlacementLabel
    {
        get
        {
            if (Selected is not { } panel)
                return "";
            var p = panel.Placement;
            var value = _fields switch
            {
                0 => $"{p.X} CM", 1 => $"{p.Y} CM", 2 => $"{p.Distance} CM", 3 => $"{p.Width} CM",
                4 => $"{p.Height} CM", 5 => $"{p.Yaw} DEG", 6 => $"{p.Pitch} DEG", _ => p.Mode.ToString()
            };
            return PlacementFields[_fields] + "  " + value;
        }
    }

    private DesktopPlacement Adjust(DesktopPlacement p, int delta) => _fields switch
    {
        0 => p with { X = Math.Clamp(p.X + 10 * delta, -350, 350) },
        1 => p with { Y = Math.Clamp(p.Y + 10 * delta, -150, 250) },
        2 => p with { Distance = Math.Clamp(p.Distance + 10 * delta, 60, 500) },
        3 => p with { Width = Math.Clamp(p.Width + 10 * delta, 30, 220) },
        4 => p with { Height = Math.Clamp(p.Height + 10 * delta, 20, 160) },
        5 => p with { Yaw = Math.Clamp(p.Yaw + 5 * delta, -90, 90) },
        6 => p with { Pitch = Math.Clamp(p.Pitch + 5 * delta, -55, 55) },
        _ => p with { Mode = p.Mode == DesktopPlacementMode.Headset ? DesktopPlacementMode.Standing : DesktopPlacementMode.Headset }
    };
}
