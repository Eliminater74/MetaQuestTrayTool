using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

public enum DashboardPage { Home, Performance, QuickSettings, System }

public enum DashboardControl
{
    None, Home, Performance, QuickSettings, System, PcMetrics, PointerHighlights, Brightness, CancelBenchmark, More
}

public enum DashboardInputKind { Move, Down, Up, Scroll, Leave, Disconnect, Reset }

public readonly record struct DashboardInput(
    DashboardInputKind Kind, uint Cursor, uint Device, float X = 0, float Y = 0, float Scroll = 0);

public readonly record struct DashboardRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public bool Contains(float x, float y) => x >= X && x < Right && y >= Y && y < Y + Height;
}

public static class DashboardLayout
{
    public const int Width = 768;
    public const int Height = 480;

    internal static readonly DashboardControl[] Navigation =
        [DashboardControl.Home, DashboardControl.Performance, DashboardControl.QuickSettings, DashboardControl.System];

    internal static readonly DashboardControl[] Settings =
        [DashboardControl.PcMetrics, DashboardControl.PointerHighlights, DashboardControl.Brightness, DashboardControl.CancelBenchmark];

    public static DashboardRect Bounds(DashboardControl control) => control switch
    {
        DashboardControl.Home => new(24, 126, 184, 46),
        DashboardControl.Performance => new(24, 181, 184, 46),
        DashboardControl.QuickSettings => new(24, 236, 184, 46),
        DashboardControl.System => new(24, 291, 184, 46),
        DashboardControl.PcMetrics => new(234, 130, 510, 47),
        DashboardControl.PointerHighlights => new(234, 189, 510, 47),
        DashboardControl.Brightness => new(234, 248, 510, 47),
        DashboardControl.CancelBenchmark => new(234, 316, 510, 47),
        DashboardControl.More => new(234, 381, 244, 47),
        _ => default
    };
}

/// <summary>Interaction state belongs to the active dashboard. Each SteamVR cursor keeps its own hover and press.</summary>
public sealed class DashboardState
{
    private readonly Pointer[] _pointers = new Pointer[2];

    private struct Pointer
    {
        public uint Device;
        public DashboardControl Hover;
        public DashboardControl Pressed;
    }

    public bool Active { get; private set; }
    public DashboardPage Page { get; private set; }
    public bool LivePcMetrics { get; private set; } = true;
    public bool PointerHighlights { get; private set; } = true;
    public int Brightness { get; private set; } = 55;
    public bool ShowFrameDetails { get; private set; }
    public Guid? BenchmarkId { get; private set; }
    public long Revision { get; private set; }

    public DashboardDemand Demand => !Active ? DashboardDemand.Hidden : Page switch
    {
        DashboardPage.Home => DashboardDemand.Home,
        DashboardPage.Performance => LivePcMetrics ? DashboardDemand.Performance : DashboardDemand.PerformancePaused,
        DashboardPage.QuickSettings => DashboardDemand.QuickSettings,
        DashboardPage.System => DashboardDemand.System,
        _ => DashboardDemand.Hidden
    };

    public void SetActive(bool active)
    {
        if (Active == active)
            return;

        Active = active;
        ResetPointers();
        Revision++;
    }

    public void SetBenchmark(Guid? run)
    {
        if (BenchmarkId == run)
            return;

        BenchmarkId = run;
        for (var i = 0; i < _pointers.Length; i++)
        {
            if (_pointers[i].Pressed == DashboardControl.CancelBenchmark)
                _pointers[i].Pressed = DashboardControl.None;
        }

        Revision++;
    }

    public bool IsHovered(DashboardControl control) => _pointers.Any(pointer => pointer.Hover == control);

    /// <returns>True only when the user confirms cancellation of an active desktop PC benchmark.</returns>
    public bool Apply(DashboardInput input)
    {
        if (!Active)
            return false;

        if (input.Kind is DashboardInputKind.Disconnect or DashboardInputKind.Leave or DashboardInputKind.Reset)
        {
            for (var i = 0; i < _pointers.Length; i++)
            {
                if (input.Kind == DashboardInputKind.Reset || _pointers[i].Device == input.Device
                    || (input.Kind == DashboardInputKind.Disconnect && _pointers[i].Device == uint.MaxValue))
                    ClearPointer(i);
            }

            return false;
        }

        if (input.Cursor >= _pointers.Length)
            return false;

        ref var pointer = ref _pointers[input.Cursor];
        if (pointer.Device != input.Device)
            ClearPointer((int)input.Cursor);
        pointer.Device = input.Device;

        if (input.Kind == DashboardInputKind.Scroll)
        {
            if (Page == DashboardPage.Performance && float.IsFinite(input.Scroll) && input.Scroll != 0)
                SetDetails(input.Scroll < 0);
            return false;
        }

        var hit = HitTest(input.X, input.Y);
        if (pointer.Hover != hit)
        {
            pointer.Hover = hit;
            if (PointerHighlights)
                Revision++;
        }

        switch (input.Kind)
        {
            case DashboardInputKind.Down:
                pointer.Pressed = hit;
                if (hit == DashboardControl.Brightness)
                    SetBrightness(input.X);
                break;
            case DashboardInputKind.Move when pointer.Pressed == DashboardControl.Brightness:
                SetBrightness(input.X);
                break;
            case DashboardInputKind.Up:
                var pressed = pointer.Pressed;
                pointer.Pressed = DashboardControl.None;
                if (pressed == DashboardControl.Brightness)
                    SetBrightness(input.X);
                else if (pressed != DashboardControl.None && pressed == hit)
                    return Activate(hit);
                break;
        }

        return false;
    }

    private DashboardControl HitTest(float x, float y)
    {
        foreach (var control in DashboardLayout.Navigation)
        {
            if (DashboardLayout.Bounds(control).Contains(x, y))
                return control;
        }

        if (Page == DashboardPage.QuickSettings)
        {
            foreach (var control in DashboardLayout.Settings)
            {
                if ((control != DashboardControl.CancelBenchmark || BenchmarkId is not null)
                    && DashboardLayout.Bounds(control).Contains(x, y))
                    return control;
            }
        }

        return Page == DashboardPage.Performance && DashboardLayout.Bounds(DashboardControl.More).Contains(x, y)
            ? DashboardControl.More : DashboardControl.None;
    }

    private bool Activate(DashboardControl control)
    {
        switch (control)
        {
            case DashboardControl.Home:
                Navigate(DashboardPage.Home);
                break;
            case DashboardControl.Performance:
                Navigate(DashboardPage.Performance);
                break;
            case DashboardControl.QuickSettings:
                Navigate(DashboardPage.QuickSettings);
                break;
            case DashboardControl.System:
                Navigate(DashboardPage.System);
                break;
            case DashboardControl.PcMetrics:
                LivePcMetrics = !LivePcMetrics;
                Revision++;
                break;
            case DashboardControl.PointerHighlights:
                PointerHighlights = !PointerHighlights;
                Revision++;
                break;
            case DashboardControl.More:
                SetDetails(!ShowFrameDetails);
                break;
            case DashboardControl.CancelBenchmark:
                return BenchmarkId is not null;
        }

        return false;
    }

    private void Navigate(DashboardPage page)
    {
        if (Page == page)
            return;

        Page = page;
        ShowFrameDetails = false;
        ResetPointers();
        Revision++;
    }

    private void SetDetails(bool details)
    {
        if (ShowFrameDetails == details)
            return;

        ShowFrameDetails = details;
        Revision++;
    }

    private void SetBrightness(float x)
    {
        if (!float.IsFinite(x))
            return;

        var track = DashboardLayout.Bounds(DashboardControl.Brightness);
        var value = (int)MathF.Round(Math.Clamp((x - track.X - 10) / (track.Width - 20), 0, 1) * 20) * 5;
        if (Brightness == value)
            return;

        Brightness = value;
        Revision++;
    }

    private void ClearPointer(int index)
    {
        if (_pointers[index].Hover != DashboardControl.None && PointerHighlights)
            Revision++;

        _pointers[index] = default;
    }

    private void ResetPointers() => Array.Clear(_pointers);
}
