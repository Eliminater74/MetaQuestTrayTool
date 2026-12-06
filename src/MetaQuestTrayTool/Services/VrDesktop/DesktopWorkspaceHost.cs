using System.ComponentModel;
using System.IO;
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Services.VrDesktop;

/// <summary>Owns local workspace preferences and the ephemeral grants for one visible dashboard visit.</summary>
public sealed class DesktopWorkspaceHost
{
    private const int PageSize = 4;
    private const int MaximumWindows = 128;
    private const int MaximumMonitors = 64;
    private const int ConfirmationLifetimeMilliseconds = 20_000;
    private readonly object _gate = new();
    private readonly Func<long> _clock;
    private readonly Func<IReadOnlyList<DesktopWindow>> _enumerate;
    private readonly Func<DesktopWindowKey, DesktopCaptureState> _revalidate;
    private readonly Func<IReadOnlyList<(DesktopMonitorKey Key, DesktopMonitorInfo Info, bool Eligible)>> _enumerateMonitors;
    private readonly Func<DesktopMonitorKey, DesktopCaptureState> _revalidateMonitor;
    private readonly DesktopWorkspaceStore _store;
    private readonly List<LivePanel> _panels = [];
    private Candidate[] _windows = [];
    private MonitorCandidate[] _monitors = [];
    private PendingMonitor? _pendingMonitor;
    private DesktopWorkspaceDocument? _saved;
    private DesktopWorkspacePreference _draft = null!;
    private Guid _runtime;
    private long _seen;
    private Guid? _selected;
    private int _candidatePage;
    private int _monitorPage;
    private string? _notice;
    private bool _pressure;

    private sealed record Candidate(DesktopWorkspaceCandidate Label, DesktopWindowKey Key);
    private sealed record MonitorCandidate(DesktopMonitorCandidate Label, DesktopMonitorKey Key);
    private sealed record PendingMonitor(Guid Nonce, Guid Runtime, Guid? Panel, MonitorCandidate Target, bool Companion, long RequestedAt);

    private sealed class LivePanel(Guid id, int slot, Candidate? window = null, DesktopSavedMonitor? savedMonitor = null)
    {
        public Guid Id { get; } = id;
        public Candidate? Window { get; } = window;
        public DesktopSavedMonitor? SavedMonitor { get; } = savedMonitor;
        public DesktopMonitorInfo? Monitor { get; set; }
        public int Slot { get; } = slot;
        public DesktopGrant? Capture { get; set; }
        public DesktopReport Report { get; set; }
    }

    public DesktopWorkspaceHost() : this(() => Environment.TickCount64, DesktopWindowCatalog.Enumerate,
        DesktopWindowCatalog.Revalidate, Path.Combine(AppPaths.AppDataDirectory, "vr-workspaces.json"),
        DesktopDisplayCatalog.CaptureTargets, DesktopDisplayCatalog.ValidateCapture)
    {
    }

    internal DesktopWorkspaceHost(Func<long> clock, Func<IReadOnlyList<DesktopWindow>> enumerate,
        Func<DesktopWindowKey, DesktopCaptureState> revalidate, string path,
        Func<IReadOnlyList<(DesktopMonitorKey Key, DesktopMonitorInfo Info, bool Eligible)>>? enumerateMonitors = null,
        Func<DesktopMonitorKey, DesktopCaptureState>? revalidateMonitor = null)
    {
        (_clock, _enumerate, _revalidate, _store) = (clock, enumerate, revalidate, new(path));
        _enumerateMonitors = enumerateMonitors ?? (() => []);
        _revalidateMonitor = revalidateMonitor ?? (_ => DesktopCaptureState.Restricted);
    }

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
                return ReadSnapshot(companion: true) with { MonitorConsent = null };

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
            if (request.Command is { } command && (continuing
                || command.Operation is DesktopWorkspaceOperation.RefreshWindows or DesktopWorkspaceOperation.RefreshMonitors))
                _ = Apply(command, companion: true);
            return ReadSnapshot(companion: true);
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
        if (report.State == DesktopCaptureState.Viewing
            && (panel.Capture!.Monitor is { } display
                ? report.SourceWidth != display.Width || report.SourceHeight != display.Height
                : !DesktopReport.FitsWindowSource(report.SourceWidth, report.SourceHeight)))
        {
            Suspend(panel, panel.SavedMonitor is null ? DesktopCaptureState.Failed : DesktopCaptureState.TopologyChanged);
            return;
        }
        panel.Report = report;
        if (report.IsTerminal)
            panel.Capture = null;
        else if (report.State != DesktopCaptureState.Viewing)
            RevokeControl(panel);
    }

    private bool Apply(DesktopWorkspaceCommand command, bool companion = false)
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
            case DesktopWorkspaceOperation.RefreshMonitors:
                return RefreshMonitors();
            case DesktopWorkspaceOperation.NextMonitors:
                return ChangeMonitorPage(1);
            case DesktopWorkspaceOperation.PreviousMonitors:
                return ChangeMonitorPage(-1);
            case DesktopWorkspaceOperation.RequestMonitor:
                return RequestMonitor(command.Target, companion);
            case DesktopWorkspaceOperation.ConfirmMonitor:
                return ConfirmMonitor(command.Target, companion);
            case DesktopWorkspaceOperation.CancelMonitor:
                return CancelMonitor(command.Target, companion);
            case DesktopWorkspaceOperation.Add:
                return Add(command.Target);
            case DesktopWorkspaceOperation.CloseAll:
                ClearPanels(clearSources: true);
                return true;
            case DesktopWorkspaceOperation.HideAll:
                _pendingMonitor = null;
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
            case DesktopWorkspaceOperation.Duplicate:
                return Duplicate(command.Target, command.Name!);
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
                CancelPendingFor(panel);
                Suspend(panel, DesktopCaptureState.Stopped);
                return true;
            case DesktopWorkspaceOperation.Show:
                if (panel.SavedMonitor is not null)
                    return Refuse("Select the monitor and confirm full-monitor viewing.");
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
        if (panel.Window is not { } window)
            return Refuse("Monitor panels are view only.");
        if (_runtime == Guid.Empty || _selected != panel.Id || panel.Capture is not { } grant
            || panel.Report.State != DesktopCaptureState.Viewing)
            return Refuse("Select a live panel before authorizing controller input.");
        if (!CanCapture(window.Key))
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

    private int MonitorPages => (_monitors.Length + PageSize - 1) / PageSize;

    private bool ChangeMonitorPage(int direction)
    {
        var next = Math.Clamp(_monitorPage + direction, 0, Math.Max(0, MonitorPages - 1));
        if (next == _monitorPage)
            return false;
        _monitorPage = next;
        return true;
    }

    private bool RefreshMonitors()
    {
        _pendingMonitor = null;
        _monitorPage = 0;
        var available = TryReadMonitorCatalog();
        foreach (var panel in _panels)
            RefreshMonitorPanel(panel);
        return available || Refuse("Windows could not read the monitor layout.");
    }

    private bool TryReadMonitorCatalog()
    {
        try
        {
            _monitors = _enumerateMonitors().Take(MaximumMonitors).Where(row => row.Info is { IsValid: true })
                .Select(row => new MonitorCandidate(new(Guid.NewGuid(), row.Info,
                    row.Eligible && row.Key.IsValid && row.Key.Matches(row.Info)), row.Key)).ToArray();
            _monitorPage = Math.Clamp(_monitorPage, 0, Math.Max(0, MonitorPages - 1));
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or Win32Exception)
        {
            _monitors = [];
            _monitorPage = 0;
            return false;
        }
    }

    private MonitorCandidate? FindMonitor(Guid stableIdentity)
    {
        MonitorCandidate? result = null;
        foreach (var row in _monitors)
        {
            if (row.Key.Identity != stableIdentity || !row.Label.Eligible)
                continue;
            if (result is not null)
                return null;
            result = row;
        }
        return result;
    }

    private void RefreshMonitorPanel(LivePanel panel)
    {
        if (panel.SavedMonitor is not { } saved)
            return;
        var found = FindMonitor(saved.Identity);
        panel.Monitor = found?.Label.Info;
        if (panel.Capture?.Monitor is { } grant && found?.Key != grant)
            Suspend(panel, found is null ? DesktopCaptureState.Unavailable : DesktopCaptureState.TopologyChanged);
        else if (panel.Capture is null)
        {
            if (found is null)
                panel.Report = new(panel.Id, DesktopCaptureState.Unavailable);
            else if (panel.Report.State == DesktopCaptureState.Unavailable)
                panel.Report = new(panel.Id, DesktopCaptureState.Stopped);
        }
    }

    private bool RequestMonitor(Guid id, bool companion)
    {
        if (_runtime == Guid.Empty)
            return Refuse("Open PureFusion VR Desktop in SteamVR before starting capture.");
        var runtime = _runtime;
        if (_pendingMonitor is { } pending && pending.Companion != companion)
            return Refuse("A monitor confirmation is pending on the other interface.");
        _pendingMonitor = null;

        var panel = _panels.Find(row => row.Id == id);
        MonitorCandidate? chosen;
        if (panel is not null)
        {
            if (panel.SavedMonitor is null || panel.Capture is not null)
                return Refuse("Choose a hidden monitor panel.");
            _ = TryReadMonitorCatalog();
            foreach (var item in _panels)
                RefreshMonitorPanel(item);
            chosen = FindMonitor(panel.SavedMonitor.Identity);
        }
        else
        {
            chosen = _monitors.Skip(_monitorPage * PageSize).Take(PageSize).FirstOrDefault(row => row.Label.Id == id);
            if (chosen is { Label.Eligible: true })
                panel = _panels.Find(row => row.SavedMonitor?.Identity == chosen.Key.Identity);
        }
        if (chosen is not { Label.Eligible: true } || VerifyMonitor(chosen.Key) != DesktopCaptureState.Waiting)
            return Refuse("The selected monitor is unavailable. Refresh the monitor list and choose again.");
        Expire();
        if (_runtime != runtime)
            return Refuse("The SteamVR workspace connection expired. Open Desktop and choose again.");
        if (panel?.Capture is not null)
            return Refuse("This monitor already has a visible panel.");
        if (panel is null && _panels.Count >= PanelLimit)
            return Refuse($"This workspace allows {PanelLimit} capture panels.");

        _pendingMonitor = new(Guid.NewGuid(), _runtime, panel?.Id, chosen, companion, _clock());
        return true;
    }

    private bool ConfirmMonitor(Guid id, bool companion)
    {
        if (_pendingMonitor is not { } consent || consent.Nonce != id
            || consent.Companion != companion || consent.Runtime != _runtime)
            return Refuse("Request a new monitor confirmation.");
        _pendingMonitor = null;
        if (VerifyMonitor(consent.Target.Key) != DesktopCaptureState.Waiting)
            return Refuse("The monitor or its topology changed. Refresh the monitor list and choose again.");
        Expire();
        if (consent.Runtime != _runtime || _clock() - consent.RequestedAt >= ConfirmationLifetimeMilliseconds)
            return Refuse("The monitor confirmation expired. Select the monitor and confirm again.");

        LivePanel panel;
        var target = consent.Target;
        if (consent.Panel is { } panelId)
        {
            if (_panels.Find(row => row.Id == panelId) is not { Capture: null } existing
                || existing.SavedMonitor?.Identity != target.Key.Identity)
                return Refuse("That panel has changed. Select the monitor again.");
            panel = existing;
        }
        else
        {
            if (_panels.Any(row => row.SavedMonitor?.Identity == target.Key.Identity))
                return Refuse("This monitor already has a panel.");
            if (_panels.Count >= PanelLimit)
                return Refuse($"This workspace allows {PanelLimit} capture panels.");
            var saved = new DesktopSavedMonitor(target.Key.Identity, target.Label.Info.Name);
            var existingSlot = Array.FindIndex(_draft.Slots, slot => slot.Monitor?.Identity == saved.Identity);
            panel = new(Guid.NewGuid(), existingSlot >= 0 ? existingSlot : FreeSlot(), savedMonitor: saved);
            _panels.Add(panel);
            UpdateSlot(panel, _draft.Slots[panel.Slot] with { Monitor = saved });
        }
        panel.Monitor = target.Label.Info;
        var grant = new DesktopGrant(Guid.NewGuid(), default, _draft.Slots[panel.Slot].Quality, Monitor: target.Key);
        panel.Capture = grant;
        panel.Report = new(grant.Id, DesktopCaptureState.Starting);
        Select(panel.Id);
        return true;
    }

    private bool CancelMonitor(Guid id, bool companion)
    {
        if (_pendingMonitor is not { } pending || pending.Nonce != id || pending.Companion != companion)
            return false;
        _pendingMonitor = null;
        return true;
    }

    private void CancelPendingFor(LivePanel panel)
    {
        if (_pendingMonitor?.Panel == panel.Id)
            _pendingMonitor = null;
    }

    private DesktopCaptureState VerifyMonitor(DesktopMonitorKey target)
    {
        if (!target.IsValid)
            return DesktopCaptureState.Restricted;
        try { return _revalidateMonitor(target); }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or Win32Exception)
        {
            return DesktopCaptureState.Restricted;
        }
    }

    private int PanelLimit => Math.Min(_draft.Options.MaxPanels, _draft.Slots.Length);

    private int FreeSlot() => Enumerable.Range(0, _draft.Slots.Length).Where(index => _panels.All(panel => panel.Slot != index))
        .OrderBy(index => _draft.Slots[index].Monitor is not null).First();

    private bool Add(Guid id)
    {
        if (_panels.Count >= PanelLimit)
            return Refuse($"This workspace allows {PanelLimit} capture panels.");
        var candidate = _windows.Skip(_candidatePage * PageSize).Take(PageSize).FirstOrDefault(row => row.Label.Id == id);
        if (candidate is not { Label.Eligible: true })
            return Refuse("Refresh the window list and select an eligible application.");
        if (_panels.Any(row => row.Window?.Key == candidate.Key))
            return Refuse("This application window already has a panel.");
        var panel = new LivePanel(Guid.NewGuid(), FreeSlot(), window: candidate);
        if (!Start(panel))
            return false;
        _panels.Add(panel);
        UpdateSlot(panel, _draft.Slots[panel.Slot] with { Monitor = null });
        Select(panel.Id);
        return true;
    }

    private bool Start(LivePanel panel)
    {
        if (_runtime == Guid.Empty)
            return Refuse("Open PureFusion VR Desktop in SteamVR before starting capture.");
        if (panel.Window is not { } window || !CanCapture(window.Key))
            return Refuse("The application's window is unavailable or restricted.");
        var grant = new DesktopGrant(Guid.NewGuid(), window.Key, _draft.Slots[panel.Slot].Quality);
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

    private void Remove(LivePanel panel, bool clearSource = true)
    {
        CancelPendingFor(panel);
        _panels.Remove(panel);
        if (clearSource && panel.SavedMonitor is not null)
            UpdateSlot(panel, _draft.Slots[panel.Slot] with { Monitor = null });
        if (_selected == panel.Id)
            Select(_panels.OrderBy(row => row.Slot).FirstOrDefault()?.Id);
    }

    private void ClearPanels(bool clearSources)
    {
        _pendingMonitor = null;
        _panels.Clear();
        _selected = null;
        if (clearSources)
        {
            for (var i = 0; i < _draft.Slots.Length; i++)
                _draft.Slots[i] = _draft.Slots[i] with { Monitor = null };
        }
    }

    private void ChangeOptions(DesktopWorkspaceOptions options)
    {
        if (_draft.Options == options)
            return;
        var oldLimit = _draft.Options.MaxPanels;
        _draft = _draft with { Options = options };
        foreach (var panel in _panels)
            RevokeControl(panel);
        foreach (var panel in _panels.OrderBy(row => row.Slot).Skip(options.MaxPanels).ToArray())
            Remove(panel, clearSource: false);
        if (options.MaxPanels > oldLimit)
            RestoreMonitorPanels();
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

    private bool Duplicate(Guid target, string name)
    {
        var source = target == _draft.Id ? _draft : _saved!.Layouts.FirstOrDefault(layout => layout.Id == target);
        if (source is null)
            return Refuse("The requested workspace no longer exists.");
        name = name.Trim();
        if (_saved!.Layouts.Length >= DesktopWorkspaceStore.MaximumLayouts)
            return Refuse("This profile has reached the saved workspace limit.");
        if (HasName(name))
            return Refuse("Choose a unique workspace name.");

        var duplicate = source.Copy() with { Id = Guid.NewGuid(), Name = name };
        if (!Persist(_saved with { Active = duplicate.Id, Layouts = [.. _saved.Layouts, duplicate] }))
            return false;
        UseLayout(duplicate);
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
        ClearPanels(clearSources: false);
        _draft = layout.Copy();
        RestoreMonitorPanels();
    }

    private void RestoreMonitorPanels()
    {
        var refreshed = false;
        for (var slot = 0; slot < _draft.Slots.Length && _panels.Count < PanelLimit; slot++)
        {
            if (_draft.Slots[slot].Monitor is not { } saved || _panels.Any(panel => panel.Slot == slot))
                continue;
            if (!refreshed)
            {
                _ = TryReadMonitorCatalog();
                refreshed = true;
            }
            var panel = new LivePanel(Guid.NewGuid(), slot, savedMonitor: saved)
            {
                Monitor = FindMonitor(saved.Identity)?.Label.Info
            };
            panel.Report = new(panel.Id,
                panel.Monitor is null ? DesktopCaptureState.Unavailable : DesktopCaptureState.Stopped);
            _panels.Add(panel);
        }
        if (_selected is null && _panels.Count > 0)
            Select(_panels[0].Id);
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
        UseLayout(_saved.Layouts.First(layout => layout.Id == _saved.Active));
    }

    private DesktopWorkspaceSnapshot ReadSnapshot(bool companion = false)
    {
        Load();
        return new(_draft.Id, _selected, _draft.Options,
            _saved!.Layouts.Select(layout => new DesktopWorkspaceLayout(layout.Id, layout.Name, layout.Slots.Length)).ToArray(),
            _windows.Skip(_candidatePage * PageSize).Take(PageSize).Select(row => row.Label).ToArray(),
            _panels.OrderBy(panel => panel.Slot).Select(ReadPanel).ToArray(), _candidatePage, CandidatePages, _notice,
            Pressure: _pressure || _panels.Any(panel => panel.Report.State == DesktopCaptureState.ResourceLimited),
            Monitors: _monitors.Skip(_monitorPage * PageSize).Take(PageSize).Select(row => row.Label).ToArray(),
            MonitorPage: _monitorPage, MonitorPages: MonitorPages,
            MonitorConsent: _pendingMonitor is { } consent && consent.Companion == companion
                ? new(consent.Nonce, consent.Target.Label.Info) : null);
    }

    private DesktopWorkspacePanel ReadPanel(LivePanel panel)
    {
        var slot = _draft.Slots[panel.Slot];
        if (panel.SavedMonitor is { } saved)
            return new(panel.Id, "Monitor", panel.Monitor?.Name ?? saved.Name, panel.Capture is not null,
                slot.Quality, slot.Placement, panel.Capture, panel.Report, panel.Monitor, DesktopSourceKind.Monitor);
        var window = panel.Window!.Label;
        return new(panel.Id, window.Application, window.Title, panel.Capture is not null, slot.Quality,
            slot.Placement, panel.Capture, panel.Report);
    }

    private void Expire()
    {
        var now = _clock();
        if (_runtime != Guid.Empty && now - _seen >= DashboardWire.DesktopLeaseMilliseconds)
            RevokeVisit();
        if (_pendingMonitor is { } consent && now - consent.RequestedAt >= ConfirmationLifetimeMilliseconds)
            _pendingMonitor = null;
    }

    private void RevokeVisit()
    {
        _runtime = Guid.Empty;
        _pressure = false;
        _pendingMonitor = null;
        foreach (var panel in _panels)
            Suspend(panel, DesktopCaptureState.Disconnected);
        _windows = [];
        _candidatePage = 0;
        _monitors = [];
        _monitorPage = 0;
    }
}
