using System.ComponentModel;
using System.IO;
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Services.VrDesktop;

/// <summary>Owns local workspace preferences and the ephemeral grants for one visible dashboard visit.</summary>
public sealed class DesktopWorkspaceHost
{
    private const int PageSize = 4;
    private const int MaximumWindows = 128;
    private readonly object _gate = new();
    private readonly Func<long> _clock;
    private readonly Func<IReadOnlyList<DesktopWindow>> _enumerate;
    private readonly Func<DesktopWindowKey, DesktopCaptureState> _revalidate;
    private readonly DesktopWorkspaceStore _store;
    private readonly List<LivePanel> _panels = [];
    private Candidate[] _windows = [];
    private DesktopWorkspaceDocument? _saved;
    private DesktopWorkspacePreference _draft = null!;
    private Guid _runtime;
    private long _seen;
    private Guid? _selected;
    private int _candidatePage;
    private string? _notice;
    private bool _pressure;

    private sealed record Candidate(DesktopWorkspaceCandidate Label, DesktopWindowKey Key);

    private sealed class LivePanel(Guid id, Candidate window, int slot)
    {
        public Guid Id { get; } = id;
        public Candidate Window { get; } = window;
        public int Slot { get; } = slot;
        public DesktopGrant? Capture { get; set; }
        public DesktopReport Report { get; set; }
    }

    public DesktopWorkspaceHost() : this(() => Environment.TickCount64, DesktopWindowCatalog.Enumerate,
        DesktopWindowCatalog.Revalidate, Path.Combine(AppPaths.AppDataDirectory, "vr-workspaces.json"))
    {
    }

    internal DesktopWorkspaceHost(Func<long> clock, Func<IReadOnlyList<DesktopWindow>> enumerate,
        Func<DesktopWindowKey, DesktopCaptureState> revalidate, string path) =>
        (_clock, _enumerate, _revalidate, _store) = (clock, enumerate, revalidate, new(path));

    public DesktopWorkspaceSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                Expire();
                return ReadSnapshot();
            }
        }
    }

    public bool Ready
    {
        get { lock (_gate) { Expire(); return _runtime != Guid.Empty; } }
    }

    public DesktopWorkspaceSnapshot Observe(DesktopWorkspaceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            Expire();
            if (!request.IsValid)
                return ReadSnapshot();

            var continuing = _runtime == request.Runtime;
            if (!continuing && _runtime != Guid.Empty)
                RevokeVisit();
            _runtime = request.Runtime;
            _seen = _clock();
            if (continuing)
            {
                _pressure = request.Pressure;
                foreach (var report in request.Reports)
                    ReceiveReport(report);
            }
            if (request.Command is { } command && (continuing || command.Operation == DesktopWorkspaceOperation.RefreshWindows))
                _ = Apply(command);
            return ReadSnapshot();
        }
    }

    public bool Dispatch(DesktopWorkspaceCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.IsValid)
            return false;
        lock (_gate)
        {
            Expire();
            return Apply(command);
        }
    }

    public void Leave()
    {
        lock (_gate)
            RevokeVisit();
    }

    private void ReceiveReport(DesktopReport report)
    {
        var panel = _panels.Find(row => row.Capture?.Id == report.Grant);
        if (panel is null)
            return;
        panel.Report = report;
        if (report.IsTerminal)
            panel.Capture = null;
        else if (report.State != DesktopCaptureState.Viewing)
            RevokeControl(panel);
    }

    private bool Apply(DesktopWorkspaceCommand command)
    {
        Load();
        _notice = null;
        switch (command.Operation)
        {
            case DesktopWorkspaceOperation.RefreshWindows:
                return RefreshWindows();
            case DesktopWorkspaceOperation.NextWindows:
                return ChangePage(1);
            case DesktopWorkspaceOperation.PreviousWindows:
                return ChangePage(-1);
            case DesktopWorkspaceOperation.Add:
                return Add(command.Target);
            case DesktopWorkspaceOperation.CloseAll:
                CloseAll();
                return true;
            case DesktopWorkspaceOperation.HideAll:
                foreach (var item in _panels)
                    Suspend(item, DesktopCaptureState.Stopped);
                return true;
            case DesktopWorkspaceOperation.Switch:
                return Switch(command.Target);
            case DesktopWorkspaceOperation.Reset:
                return Reset();
            case DesktopWorkspaceOperation.Save:
                return Save();
            case DesktopWorkspaceOperation.Create:
                return Create(command.Name!, command.Value);
            case DesktopWorkspaceOperation.Rename:
                return Rename(command.Target, command.Name!);
            case DesktopWorkspaceOperation.Options:
                ChangeOptions(command.Options!);
                return true;
            default:
                var panel = _panels.Find(row => row.Id == command.Target);
                return panel is null ? Refuse("The selected panel is unavailable.") : ApplyPanel(panel, command);
        }
    }

    private bool ApplyPanel(LivePanel panel, DesktopWorkspaceCommand command)
    {
        var slot = _draft.Slots[panel.Slot];
        switch (command.Operation)
        {
            case DesktopWorkspaceOperation.Select:
                Select(panel.Id);
                return true;
            case DesktopWorkspaceOperation.Hide:
                Suspend(panel, DesktopCaptureState.Stopped);
                return true;
            case DesktopWorkspaceOperation.Show:
                if (panel.Capture is not null)
                    return true;
                return Start(panel);
            case DesktopWorkspaceOperation.Close:
                Remove(panel);
                return true;
            case DesktopWorkspaceOperation.Quality:
                var quality = (DesktopQuality)command.Value;
                if (quality == slot.Quality)
                    return true;
                UpdateSlot(panel, slot with { Quality = quality });
                if (panel.Capture is { } capture)
                    panel.Capture = capture with { Quality = quality, Interaction = null };
                return true;
            case DesktopWorkspaceOperation.Place:
                UpdateSlot(panel, slot with { Placement = command.Placement! });
                RevokeControl(panel);
                return true;
            case DesktopWorkspaceOperation.ResetPlacement:
                UpdateSlot(panel, slot with { Placement = DesktopWorkspaceStore.Placement(_draft.Slots.Length, panel.Slot) });
                RevokeControl(panel);
                return true;
            case DesktopWorkspaceOperation.Authorize:
                return Authorize(panel);
            case DesktopWorkspaceOperation.ViewOnly:
                RevokeControl(panel);
                return true;
            default:
                return false;
        }
    }

    private bool Authorize(LivePanel panel)
    {
        if (_runtime == Guid.Empty || _selected != panel.Id || panel.Capture is not { } grant
            || panel.Report.State != DesktopCaptureState.Viewing)
            return Refuse("Select a live panel before authorizing controller input.");
        if (!CanCapture(panel.Window.Key))
            return Refuse("The application's window can no longer be verified.");
        panel.Capture = grant with { Interaction = Guid.NewGuid() };
        return true;
    }

    private bool RefreshWindows()
    {
        try
        {
            _windows = _enumerate().Take(MaximumWindows).Select(MakeCandidate).ToArray();
            _candidatePage = 0;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or Win32Exception)
        {
            _windows = [];
            _candidatePage = 0;
            return Refuse("Windows could not list the application windows.");
        }
    }

    private static Candidate MakeCandidate(DesktopWindow window) =>
        new(new(Guid.NewGuid(), Label(window.Application, 48), Label(window.Title, 96), window.Eligible && window.Key.IsValid),
            window.Key);

    private static string Label(string value, int maximum)
    {
        var title = DesktopWindowCatalog.CleanTitle(value);
        if (title.Length <= maximum)
            return title;
        var length = char.IsHighSurrogate(title[maximum - 1]) ? maximum - 1 : maximum;
        return title[..length];
    }

    private int CandidatePages => (_windows.Length + PageSize - 1) / PageSize;

    private bool ChangePage(int direction)
    {
        var next = Math.Clamp(_candidatePage + direction, 0, Math.Max(0, CandidatePages - 1));
        if (next == _candidatePage)
            return false;
        _candidatePage = next;
        return true;
    }

    private bool Add(Guid id)
    {
        var limit = Math.Min(_draft.Options.MaxPanels, _draft.Slots.Length);
        if (_panels.Count >= limit)
            return Refuse($"This workspace allows {limit} application panels.");
        var candidate = _windows.Skip(_candidatePage * PageSize).Take(PageSize).FirstOrDefault(row => row.Label.Id == id);
        if (candidate is not { Label.Eligible: true })
            return Refuse("Refresh the window list and select an eligible application.");
        if (_panels.Any(row => row.Window.Key == candidate.Key))
            return Refuse("This application window already has a panel.");
        var slot = Enumerable.Range(0, _draft.Slots.Length).First(index => _panels.All(panel => panel.Slot != index));
        var panel = new LivePanel(Guid.NewGuid(), candidate, slot);
        if (!Start(panel))
            return false;
        _panels.Add(panel);
        Select(panel.Id);
        return true;
    }

    private bool Start(LivePanel panel)
    {
        if (_runtime == Guid.Empty)
            return Refuse("Open PureFusion VR Desktop in SteamVR before starting capture.");
        if (!CanCapture(panel.Window.Key))
            return Refuse("The application's window is unavailable or restricted.");
        var grant = new DesktopGrant(Guid.NewGuid(), panel.Window.Key, _draft.Slots[panel.Slot].Quality);
        panel.Capture = grant;
        panel.Report = new(grant.Id, DesktopCaptureState.Starting);
        return true;
    }

    private bool CanCapture(DesktopWindowKey target)
    {
        if (!target.IsValid)
            return false;
        try { return _revalidate(target) == DesktopCaptureState.Waiting; }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or Win32Exception)
        {
            return false;
        }
    }

    private void Select(Guid? id)
    {
        if (_selected == id)
            return;
        foreach (var panel in _panels)
            RevokeControl(panel);
        _selected = id;
    }

    private static void RevokeControl(LivePanel panel)
    {
        if (panel.Capture is { Interaction: not null } grant)
            panel.Capture = grant with { Interaction = null };
    }

    private static void Suspend(LivePanel panel, DesktopCaptureState state)
    {
        if (panel.Capture is not { } grant)
            return;
        panel.Capture = null;
        panel.Report = new(grant.Id, state);
    }

    private void Remove(LivePanel panel)
    {
        _panels.Remove(panel);
        if (_selected == panel.Id)
            Select(_panels.OrderBy(row => row.Slot).FirstOrDefault()?.Id);
    }

    private void CloseAll()
    {
        _panels.Clear();
        _selected = null;
    }

    private void ChangeOptions(DesktopWorkspaceOptions options)
    {
        if (_draft.Options == options)
            return;
        _draft = _draft with { Options = options };
        foreach (var panel in _panels)
            RevokeControl(panel);
        foreach (var panel in _panels.OrderBy(row => row.Slot).Skip(options.MaxPanels).ToArray())
            Remove(panel);
    }

    private void UpdateSlot(LivePanel panel, DesktopWorkspaceSlot slot) => _draft.Slots[panel.Slot] = slot;

    private bool Switch(Guid id)
    {
        var layout = _saved!.Layouts.FirstOrDefault(item => item.Id == id);
        if (layout is null)
            return Refuse("The requested workspace no longer exists.");
        if (_draft.Id != id && !Persist(_saved with { Active = id }))
            return false;
        UseLayout(layout);
        return true;
    }

    private bool Reset()
    {
        var defaults = DesktopWorkspaceStore.MakeLayout(_draft.Id, _draft.Name, _draft.Slots.Length);
        UseLayout(defaults);
        return true;
    }

    private bool Save()
    {
        var next = _saved! with
        {
            Active = _draft.Id,
            Layouts = _saved.Layouts.Select(layout => layout.Id == _draft.Id ? _draft.Copy() : layout).ToArray()
        };
        return Persist(next);
    }

    private bool Create(string name, int count)
    {
        name = name.Trim();
        if (_saved!.Layouts.Length >= DesktopWorkspaceStore.MaximumLayouts)
            return Refuse("This profile has reached the saved workspace limit.");
        if (HasName(name))
            return Refuse("Choose a unique workspace name.");
        var layout = DesktopWorkspaceStore.MakeLayout(Guid.NewGuid(), name, count);
        var next = _saved with { Active = layout.Id, Layouts = [.. _saved.Layouts, layout] };
        if (!Persist(next))
            return false;
        UseLayout(layout);
        return true;
    }

    private bool Rename(Guid target, string name)
    {
        name = name.Trim();
        if (target != _draft.Id || HasName(name, target))
            return Refuse("Select the workspace and choose a unique name.");
        var next = _saved! with
        {
            Layouts = _saved.Layouts.Select(layout => layout.Id == target ? layout with { Name = name } : layout).ToArray()
        };
        if (!Persist(next))
            return false;
        _draft = _draft with { Name = name };
        return true;
    }

    private bool HasName(string name, Guid except = default) =>
        _saved!.Layouts.Any(layout => layout.Id != except && string.Equals(layout.Name, name, StringComparison.OrdinalIgnoreCase));

    private bool Persist(DesktopWorkspaceDocument next)
    {
        if (!_store.TryWrite(next))
            return Refuse("The workspace changes could not be saved.");
        _saved = next;
        return true;
    }

    private void UseLayout(DesktopWorkspacePreference layout)
    {
        CloseAll();
        _draft = layout.Copy();
    }

    private bool Refuse(string notice)
    {
        _notice = notice;
        return false;
    }

    private void Load()
    {
        if (_saved is not null)
            return;
        _saved = _store.Read();
        _draft = _saved.Layouts.First(layout => layout.Id == _saved.Active).Copy();
    }

    private DesktopWorkspaceSnapshot ReadSnapshot()
    {
        Load();
        return new(_draft.Id, _selected, _draft.Options,
            _saved!.Layouts.Select(layout => new DesktopWorkspaceLayout(layout.Id, layout.Name, layout.Slots.Length)).ToArray(),
            _windows.Skip(_candidatePage * PageSize).Take(PageSize).Select(row => row.Label).ToArray(),
            _panels.OrderBy(panel => panel.Slot).Select(ReadPanel).ToArray(), _candidatePage, CandidatePages, _notice,
            Pressure: _pressure || _panels.Any(panel => panel.Report.State == DesktopCaptureState.ResourceLimited));
    }

    private DesktopWorkspacePanel ReadPanel(LivePanel panel)
    {
        var slot = _draft.Slots[panel.Slot];
        return new(panel.Id, panel.Window.Label.Application, panel.Window.Label.Title, panel.Capture is not null, slot.Quality,
            slot.Placement, panel.Capture, panel.Report);
    }

    private void Expire()
    {
        if (_runtime != Guid.Empty && _clock() - _seen >= DashboardWire.DesktopLeaseMilliseconds)
            RevokeVisit();
    }

    private void RevokeVisit()
    {
        _runtime = Guid.Empty;
        _pressure = false;
        foreach (var panel in _panels)
            Suspend(panel, DesktopCaptureState.Disconnected);
        _windows = [];
        _candidatePage = 0;
    }
}
