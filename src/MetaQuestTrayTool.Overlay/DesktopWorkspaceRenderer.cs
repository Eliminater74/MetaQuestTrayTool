#nullable enable
using System.Runtime.Versioning;
using MetaQuestTrayTool.Bridge.Dashboard;
using Valve.VR;

namespace MetaQuestTrayTool.Overlay;

internal readonly record struct WorkspacePanelInput(DashboardInput Input, DesktopPoint? Source, int Width, int Height,
    ulong KeyboardNonce = 0, bool KeyboardDone = false, bool IsKeyboard = false);

/// <summary>One render-thread owner for up to four pane identities, independent capture sessions and one graphics device.</summary>
internal sealed class DesktopWorkspaceRenderer(CVRSystem system, CVROverlay overlay) : IDisposable
{
    private const int MaxPanels = 4;
    private readonly Dictionary<Guid, Slot> _slots = new(MaxPanels);
    private readonly Slot?[] _ordered = new Slot?[MaxPanels];
    private readonly DesktopTextureBudget _budget = new(0);
    private readonly WorkspaceFrameLimiter _frameLimiter = new();
    private DesktopGraphicsDevice? _device;
    private DesktopWorkspaceSnapshot? _workspace;
    private DesktopReport[] _reports = [];
    private long _nextTelemetry;
    private bool _dxgiPressure;
    private int _count;

    public DesktopReport[] Reports => _reports;
    public bool HasActiveSessions => _budget.UsedBytes > 0;
    public long TextureBytes => _budget.UsedBytes;
    public bool Pressure { get; private set; }

    public void Tick(DesktopWorkspaceSnapshot? workspace, long now)
    {
        if (workspace is null)
        {
            if (_workspace is not null)
                Stop(DesktopCaptureState.Disconnected);
            _workspace = null;
            return;
        }
        if (!ReferenceEquals(workspace, _workspace))
        {
            Reconcile(workspace);
            _workspace = workspace;
        }

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            TickSupported(workspace, now);
        else
            foreach (var slot in _slots.Values)
                slot.Player.Tick(slot.Panel.Visible, slot.Panel.Capture, now);

        UpdateReports();
    }

    private void Reconcile(DesktopWorkspaceSnapshot workspace)
    {
        Span<Guid> removed = stackalloc Guid[MaxPanels];
        var count = 0;
        foreach (var pair in _slots)
        {
            var present = false;
            foreach (var panel in workspace.Panels)
                present |= panel.Id == pair.Key;
            if (!present)
                removed[count++] = pair.Key;
        }
        foreach (var id in removed[..count])
        {
            _slots[id].Dispose();
            _slots.Remove(id);
        }

        _count = 0;
        Array.Clear(_ordered);
        foreach (var panel in workspace.Panels)
        {
            if (!_slots.TryGetValue(panel.Id, out var slot))
                _slots[panel.Id] = slot = new(panel, Open);
            if (slot.Panel.Placement != panel.Placement || slot.Panel.Capture?.Id != panel.Capture?.Id
                || slot.Panel.Capture?.Interaction != panel.Capture?.Interaction)
                slot.ResetInput();
            slot.Panel = panel;
            if (panel is not { Visible: true, Capture: not null })
                slot.Player.Stop(DesktopCaptureState.Stopped);
            else if (panel.Id == workspace.Selected)
                _ordered[_count++] = slot;
        }
        foreach (var panel in workspace.Panels)
            if (panel is { Visible: true, Capture: not null } && panel.Id != workspace.Selected)
                _ordered[_count++] = _slots[panel.Id];
    }

    [SupportedOSPlatform("windows10.0.18362")]
    private void TickSupported(DesktopWorkspaceSnapshot workspace, long now)
    {
        if (_device?.IsCurrent == false)
            Stop(DesktopCaptureState.GraphicsChanged);

        var profile = DesktopWorkspacePerformance.For(workspace.Options.Preset);
        _budget.CapacityBytes = profile.MemoryMiB * 1048576L;
        _frameLimiter.Update(now, profile.AggregateFps);
        for (var i = _count - 1; i >= 0 && _budget.UsedBytes > _budget.CapacityBytes; i--)
            _ordered[i]!.Player.Stop(DesktopCaptureState.ResourceLimited);

        if (_device is { } device && now >= _nextTelemetry)
        {
            var data = device.LocalMemory();
            _dxgiPressure = data is { Budget: > 0 } stats && stats.CurrentUsage > stats.Budget * .80;
            _nextTelemetry = now + 2000;
        }
        Pressure = _dxgiPressure || _budget.UsedBytes > _budget.CapacityBytes * (Pressure ? .68 : .78)
            || _reports.Any(r => r.State == DesktopCaptureState.ResourceLimited);

        Span<DesktopQuality> qualities = stackalloc DesktopQuality[_count];
        Span<DesktopPreset> schedule = stackalloc DesktopPreset[_count];
        for (var i = 0; i < _count; i++)
            qualities[i] = _ordered[i]!.Panel.Quality;
        DesktopWorkspacePerformance.Fill(workspace.Options, qualities, schedule, Pressure);

        for (var i = 0; i < _count; i++)
        {
            var slot = _ordered[i]!;
            if (slot.Panel.Id != workspace.Selected || slot.Panel.Capture?.Interaction is null)
                slot.ResetInputIfEnabled();
            TickSlot(slot, schedule[i], now);
        }
        if (!HasActiveSessions)
            ReleaseDevice();
    }

    [SupportedOSPlatform("windows10.0.18362")]
    private void TickSlot(Slot slot, DesktopPreset preset, long now)
    {
        try
        {
            if (slot.Presentation?.WasHidden == true)
            {
                slot.Player.Stop(DesktopCaptureState.Stopped);
                return;
            }
            if (slot.Player.Session is WindowsDesktopSession existing)
            {
                var applied = existing.Configure(preset, slot.Blank);
                Pressure |= applied != preset;
                preset = applied;
            }
            slot.Player.Tick(true, slot.Panel.Capture, now, preset, _frameLimiter.Take);
            if (slot.Player.Session is not WindowsDesktopSession capture)
            {
                slot.DestroyPresentation();
                return;
            }
            if (slot.Player.Report.State != DesktopCaptureState.Viewing)
                return;
            var report = slot.Player.Report;
            if (slot.Presentation is null)
                slot.Presentation = OpenVrFloatingDesktop.TryCreate(overlay, slot.Panel.Id)
                    ?? throw new DesktopCaptureException(DesktopCaptureState.Failed);

            var changed = slot.Placed != slot.Panel.Placement;
            if (!slot.Presentation.Place(system, slot.Panel.Placement))
                throw new DesktopCaptureException(DesktopCaptureState.Failed);
            slot.Placed = slot.Panel.Placement;
            if (slot.Player.FreshFrame || changed || capture.CanvasTexture == 0)
            {
                var image = OpenVrFloatingDesktop.Fit(report.SourceWidth, report.SourceHeight, slot.Panel.Placement);
                var handle = capture.Compose(image, null, true);
                var texture = new Texture_t { handle = handle, eType = ETextureType.DirectX, eColorSpace = EColorSpace.Gamma };
                if (handle == 0 || !slot.Presentation.Submit(ref texture))
                    throw new DesktopCaptureException(DesktopCaptureState.Failed);
                slot.Image = image;
            }
        }
        catch (Exception ex) when (DesktopGraphicsError.Classify(ex) is { } state)
        {
            slot.Player.Stop(state);
            slot.DestroyPresentation();
        }
    }

    public bool TryGetPanelHandle(Guid panel, out ulong handle)
    {
        handle = _slots.TryGetValue(panel, out var slot) && slot.InputEnabled
            ? slot.Presentation?.Handle ?? 0 : 0;
        return handle != 0;
    }

    public long GetInteractionEpoch(Guid panel) => _slots.TryGetValue(panel, out var slot) ? slot.InteractionEpoch : 0;

    public IEnumerable<WorkspacePanelInput> ReadInput(Guid? selected)
    {
        // The controller owns live foreground and local authorization decisions, not the cached host snapshot.
        foreach (var candidate in _slots.Values)
            if (candidate.Panel.Id != selected && candidate.InputEnabled)
                candidate.DisableInput();
        if (_workspace?.Selected != selected || selected is not { } id || !_slots.TryGetValue(id, out var slot)
            || slot.Panel.Capture?.Interaction is null || slot.Presentation is not { } panel
            || slot.Player.Report is not { State: DesktopCaptureState.Viewing } report)
            yield break;
        slot.InputEnabled = panel.SetInput(true);
        if (!slot.InputEnabled)
            yield break;
        var native = default(VREvent_t);
        for (var i = 0; i < 32 && panel.ReadEvent(ref native); i++)
        {
            if (native.eventType is (uint)EVREventType.VREvent_KeyboardDone or (uint)EVREventType.VREvent_KeyboardClosed)
            {
                yield return new(default, null, report.SourceWidth, report.SourceHeight,
                    native.data.keyboard.uUserValue, native.eventType == (uint)EVREventType.VREvent_KeyboardDone, true);
            }
            else if (native.eventType == (uint)EVREventType.VREvent_OverlayGamepadFocusLost)
                yield return new(new(DashboardInputKind.Reset, 0, 0), null, report.SourceWidth, report.SourceHeight);
            else if (OpenVrDashboardInput.TryTranslate(native, out var input) && input.Cursor < 2)
            {
                var source = DesktopGeometry.Map(slot.Image, input.X, input.Y, report.SourceWidth, report.SourceHeight);
                if (input.Kind == DashboardInputKind.Scroll)
                {
                    var prior = slot.Hovers[input.Cursor];
                    source = prior is { } hit && hit.Device == input.Device ? hit.Point : null;
                }
                else if (input.Kind is DashboardInputKind.Move or DashboardInputKind.Down or DashboardInputKind.Up)
                    slot.Hovers[input.Cursor] = source is { } point ? new(input.Device, point) : null;
                else
                    Array.Clear(slot.Hovers);
                yield return new(input, source, report.SourceWidth, report.SourceHeight);
            }
        }
    }

    private IDesktopWindowSession Open(DesktopWindowKey window, DesktopPreset preset)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            throw new DesktopCaptureException(DesktopCaptureState.Unsupported);
        return WindowsDesktopSession.OpenShared(window, preset, GetDevice, _budget);
    }

    [SupportedOSPlatform("windows10.0.18362")]
    private DesktopGraphicsDevice GetDevice()
    {
        if (_device is { } existing)
            return existing;
        var index = -1;
        system.GetDXGIOutputInfo(ref index);
        return _device = DesktopGraphicsDevice.Create(index);
    }

    public void Stop(DesktopCaptureState reason)
    {
        foreach (var slot in _slots.Values)
        {
            slot.Player.Stop(reason);
            slot.DestroyPresentation();
        }
        ReleaseDevice();
        UpdateReports();
    }

    private void ReleaseDevice()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            _device?.Dispose();
        _device = null;
        _nextTelemetry = 0;
        _dxgiPressure = false;
    }

    private void UpdateReports()
    {
        Span<DesktopReport> buffer = stackalloc DesktopReport[MaxPanels];
        var count = 0;
        foreach (var slot in _slots.Values)
            if (slot.Player.Report.Grant != Guid.Empty)
                buffer[count++] = slot.Player.Report;
        var next = buffer[..count];
        if (!next.SequenceEqual(_reports))
            _reports = next.ToArray();
    }

    public void Dispose()
    {
        Stop(DesktopCaptureState.Stopped);
        _slots.Clear();
        Array.Clear(_ordered);
        _workspace = null;
    }

    private sealed class Slot : IDisposable
    {
        public DesktopWorkspacePanel Panel { get; set; }
        public DesktopPlayer Player { get; }
        public OpenVrFloatingDesktop? Presentation { get; set; }
        public DesktopPlacement? Placed { get; set; }
        public DesktopRect Image { get; set; }
        public long InteractionEpoch { get; private set; }
        public bool InputEnabled { get; set; }
        public readonly Hover?[] Hovers = new Hover?[2];
        public readonly record struct Hover(uint Device, DesktopPoint Point);

        public Slot(DesktopWorkspacePanel panel, Func<DesktopWindowKey, DesktopPreset, IDesktopWindowSession> open)
        {
            Panel = panel;
            Player = new(open, ClearContent);
        }

        private void ClearContent()
        {
            // DesktopPlayer drops the session before notifying on stop and keeps it while the source resizes.
            // A temporary blank therefore preserves the current tracked-space anchor.
            if (Player.Session is null)
                DestroyPresentation();
            else
                Blank();
        }

        public void ResetInput()
        {
            InteractionEpoch++;
            DisableInput();
        }

        public void DisableInput()
        {
            InputEnabled = false;
            Presentation?.SetInput(false);
            Array.Clear(Hovers);
        }

        public void ResetInputIfEnabled()
        {
            if (InputEnabled)
                ResetInput();
        }

        public void Blank()
        {
            ResetInput();
            Presentation?.Clear();
            Placed = null;
        }

        public void DestroyPresentation()
        {
            if (Presentation is null && !InputEnabled)
                return;
            ResetInput();
            Presentation?.Dispose();
            Presentation = null;
            Placed = null;
            Image = default;
        }

        public void Dispose()
        {
            Player.Dispose();
            DestroyPresentation();
        }
    }
}

internal sealed class WorkspaceFrameLimiter
{
    private readonly long[] _timestamps = new long[90];
    private int _head;
    private int _count;
    private int _limit;
    private long _now;
    public Func<bool> Take { get; }

    public WorkspaceFrameLimiter() => Take = TryTake;

    public void Update(long now, int limit)
    {
        _now = now;
        _limit = Math.Clamp(limit, 1, _timestamps.Length);
        while (_count > 0 && now - _timestamps[_head] >= 1000)
        {
            _head = (_head + 1) % _timestamps.Length;
            _count--;
        }
    }

    private bool TryTake()
    {
        if (_count >= _limit)
            return false;
        _timestamps[(_head + _count) % _timestamps.Length] = _now;
        _count++;
        return true;
    }
}
