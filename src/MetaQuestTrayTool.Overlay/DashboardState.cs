#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

public enum DashboardPage { Home, Performance, QuickSettings, System, GameLibrary }

public enum DashboardControl
{
    None, Home, Performance, QuickSettings, System, PcMetrics, PointerHighlights, Brightness, CancelBenchmark, More,
    GameLibrary, LibraryAll, LibraryFavorites, LibraryRecent, LibraryGame1, LibraryGame2, LibraryGame3, LibraryGame4,
    LibraryPrevious, LibraryNext, LibraryBack, LibraryLaunch, LibraryFavorite, LibraryProfiles, LibraryClearProfile,
    LibraryProfile1, LibraryProfile2, LibraryProfile3, LibraryProfile4, LibraryProfilePrevious, LibraryProfileNext,
    LibraryConfirmPrimary, LibraryConfirmSecondary, LibraryCancelLaunch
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
        [DashboardControl.Home, DashboardControl.Performance, DashboardControl.QuickSettings, DashboardControl.System, DashboardControl.GameLibrary];

    internal static readonly DashboardControl[] Settings =
        [DashboardControl.PcMetrics, DashboardControl.PointerHighlights, DashboardControl.Brightness, DashboardControl.CancelBenchmark];

    public static DashboardRect Bounds(DashboardControl control) => control switch
    {
        DashboardControl.Home => new(24, 126, 184, 46),
        DashboardControl.Performance => new(24, 181, 184, 46),
        DashboardControl.QuickSettings => new(24, 236, 184, 46),
        DashboardControl.System => new(24, 291, 184, 46),
        DashboardControl.GameLibrary => new(24, 346, 184, 46),
        DashboardControl.PcMetrics => new(234, 130, 510, 47),
        DashboardControl.PointerHighlights => new(234, 189, 510, 47),
        DashboardControl.Brightness => new(234, 248, 510, 47),
        DashboardControl.CancelBenchmark => new(234, 316, 510, 47),
        DashboardControl.More => new(234, 381, 244, 47),
        DashboardControl.LibraryAll => new(234, 117, 153, 42),
        DashboardControl.LibraryFavorites => new(393, 117, 167, 42),
        DashboardControl.LibraryRecent => new(566, 117, 166, 42),
        >= DashboardControl.LibraryGame1 and <= DashboardControl.LibraryGame4 =>
            new(234, 166 + (control - DashboardControl.LibraryGame1) * 42, 498, 39),
        DashboardControl.LibraryPrevious or DashboardControl.LibraryProfilePrevious => new(234, 336, 100, 42),
        DashboardControl.LibraryNext or DashboardControl.LibraryProfileNext => new(632, 336, 100, 42),
        DashboardControl.LibraryBack => new(234, 117, 102, 42),
        DashboardControl.LibraryLaunch => new(234, 336, 160, 42),
        DashboardControl.LibraryFavorite => new(400, 336, 163, 42),
        DashboardControl.LibraryProfiles => new(569, 336, 163, 42),
        DashboardControl.LibraryClearProfile => new(234, 383, 214, 43),
        >= DashboardControl.LibraryProfile1 and <= DashboardControl.LibraryProfile4 =>
            new(234, 166 + (control - DashboardControl.LibraryProfile1) * 42, 498, 39),
        DashboardControl.LibraryConfirmPrimary => new(234, 290, 242, 51),
        DashboardControl.LibraryConfirmSecondary => new(484, 290, 248, 51),
        DashboardControl.LibraryCancelLaunch => new(544, 383, 188, 43),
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
    public DashboardLibraryState Library { get; } = new();
    public long Revision { get; private set; }

    public DashboardDemand Demand => !Active ? DashboardDemand.Hidden : Page switch
    {
        DashboardPage.Home => DashboardDemand.Home,
        DashboardPage.Performance => LivePcMetrics ? DashboardDemand.Performance : DashboardDemand.PerformancePaused,
        DashboardPage.QuickSettings => DashboardDemand.QuickSettings,
        DashboardPage.System => DashboardDemand.System,
        DashboardPage.GameLibrary => DashboardDemand.Library,
        _ => DashboardDemand.Hidden
    };

    public void SetActive(bool active)
    {
        if (Active == active)
            return;

        Active = active;
        if (!active)
            Library.Reset();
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

    public void SetLibrary(DashboardLibrarySnapshot? snapshot)
    {
        if (Page != DashboardPage.GameLibrary || !Active || !Library.SetSnapshot(snapshot, out var controlsChanged))
            return;
        if (controlsChanged)
            ResetPointers();
        Revision++;
    }

    public void SetLibraryFeedback(string? feedback)
    {
        if (Active && Page == DashboardPage.GameLibrary && Library.SetFeedback(feedback))
            Revision++;
    }

    /// <returns>True only when the user confirms cancellation of an active desktop PC benchmark.</returns>
    public bool Apply(DashboardInput input)
    {
        if (!Active)
            return false;

        if (input.Kind is DashboardInputKind.Disconnect or DashboardInputKind.Leave or DashboardInputKind.Reset)
        {
            if (input.Kind == DashboardInputKind.Reset && Page == DashboardPage.GameLibrary)
            {
                Library.Reset();
                Revision++;
            }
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
        if (Page == DashboardPage.GameLibrary)
        {
            for (var control = DashboardControl.LibraryAll; control <= DashboardControl.LibraryCancelLaunch; control++)
            {
                if (Library.IsAvailable(control) && DashboardLayout.Bounds(control).Contains(x, y))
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
            case DashboardControl.GameLibrary:
                Navigate(DashboardPage.GameLibrary);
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
            case >= DashboardControl.LibraryAll and <= DashboardControl.LibraryCancelLaunch:
                if (Library.Activate(control))
                {
                    ResetPointers();
                    Revision++;
                }
                break;
        }

        return false;
    }

    private void Navigate(DashboardPage page)
    {
        if (Page == page)
            return;
        if (Page == DashboardPage.GameLibrary)
            Library.Reset();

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
