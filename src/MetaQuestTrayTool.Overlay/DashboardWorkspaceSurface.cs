#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

public sealed partial class DashboardSurface
{
    private static void DrawWorkspace(OverlaySurface canvas, DashboardState state, uint tile)
    {
        var workspace = state.Workspace;
        var model = workspace.Snapshot;
        foreach (var control in DashboardWorkspaceState.Controls())
        {
            if (workspace.Label(control, state.DesktopInteractive) is not { } label)
                continue;
            var rect = DashboardWorkspaceState.Bounds(control);
            var selected = control == DashboardControl.WsPanels && workspace.Screen == WorkspaceScreen.Panels
                || control == DashboardControl.WsWindows && workspace.Screen == WorkspaceScreen.Windows
                || control == DashboardControl.WsLayouts && workspace.Screen == WorkspaceScreen.Layouts;
            var row = control - DashboardControl.WsRow1;
            if (control is >= DashboardControl.WsRow1 and <= DashboardControl.WsRow4 && model is not null
                && workspace.Screen == WorkspaceScreen.Panels && row < model.Panels.Length)
            {
                var panel = model.Panels[row];
                selected = panel.Id == model.Selected;
                Paint(panel.Application + " / " + label, rect, selected, state.IsHovered(control), 290);
                var text = panel.Report.State == DesktopCaptureState.Viewing ? $"{panel.Report.FpsTenths / 10.0:0.#} FPS"
                    : panel.Report.State == DesktopCaptureState.ResourceLimited ? "BUDGET LIMIT"
                    : !panel.Visible && panel.Report.State == DesktopCaptureState.Stopped ? "HIDDEN" : panel.Report.State.ToString();
                canvas.Text(530, rect.Y + 9, text, selected ? OnAccent : Muted, 2, 196);
                continue;
            }
            if (control is >= DashboardControl.WsRow1 and <= DashboardControl.WsRow4 && model is not null
                && workspace.Screen == WorkspaceScreen.Windows && row < model.Candidates.Length)
            {
                var candidate = model.Candidates[row];
                Paint(candidate.Application + " / " + label, rect, false, candidate.Eligible && state.IsHovered(control), 355);
                canvas.Text(594, rect.Y + 9, candidate.Eligible ? "ADD" : "RESTRICTED", candidate.Eligible ? Accent : Muted, 2, 128);
                continue;
            }
            Paint(label, rect, selected, state.IsHovered(control), rect.Width - 17);
        }
        if (model is null)
        {
            canvas.Text(235, 245, "WAITING FOR THE TRAY APP", Muted);
            return;
        }
        if (workspace.Screen == WorkspaceScreen.Placement)
        {
            canvas.Text(235, 209, workspace.PlacementLabel, Accent, 3, 480);
            canvas.Text(235, 252, "ADJUST FROM THE DASHBOARD", Muted);
        }
        else if (workspace.Screen == WorkspaceScreen.Windows && model.Candidates.Length == 0)
            canvas.Text(235, 245, "REFRESH TO FIND WINDOWS", Muted);
        else if (workspace.Screen == WorkspaceScreen.Panels && model.Panels.Length == 0)
            canvas.Text(235, 245, "ADD A WINDOW TO START", Muted);

        var total = model.Panels.Sum(panel => panel.Report.TextureMiB);
        var warning = model.Pressure || model.Panels.Any(panel => panel.Report.State == DesktopCaptureState.ResourceLimited);
        canvas.Text(232, 413, $"{model.Panels.Count(p => p.Visible)} / {model.Options.MaxPanels}  ~{total} MIB  {model.Options.Preset}",
            warning ? Amber : Muted, 2, 490);

        void Paint(string label, DashboardRect rect, bool selected, bool hovered, int width)
        {
            canvas.Fill(rect.X, rect.Y, rect.Width, rect.Height, selected ? Accent : tile);
            if (hovered && state.PointerHighlights)
                canvas.Fill(rect.X, rect.Y, 4, rect.Height, selected ? OnAccent : Accent);
            canvas.Text(rect.X + 8, rect.Y + (rect.Height - 14) / 2, label, selected ? OnAccent : Ink, 2, width);
        }
    }
}
