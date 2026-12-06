#nullable enable
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Overlay;

/// <summary>Executes one foreground-only UI Automation action on the companion's input worker.</summary>
internal sealed class WindowsDesktopActions
{
    internal const int MaxTextLength = DesktopInputRouter.MaximumTextLength;
    private const uint RootAncestor = 2;
    private const uint ExtendedFrameBounds = 9;
    private const int MaximumParentDepth = 32;
    private static readonly nint PerMonitorAwareV2 = -4;
    // Execute is serialized by the input router. A text binding stores identity only and is consumed by ReplaceText.
    private FocusedTextBinding? _textTarget;

    public bool Execute(DesktopWindowKey target, DesktopAction action, CancellationToken cancellationToken)
    {
        var binding = _textTarget;
        _textTarget = null;
        if (cancellationToken.IsCancellationRequested || !action.IsFresh || !target.IsValid
            || action.Kind is not (DesktopActionKind.BeginText or DesktopActionKind.ReplaceText or DesktopActionKind.Invoke
                or DesktopActionKind.ScrollDown or DesktopActionKind.ScrollUp)
            || (action.Kind == DesktopActionKind.ReplaceText && !IsAllowedText(action.Text))
            || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            return false;

        var window = (nint)target.Handle;
        if (!IsForeground(target))
            return false;
        var previousDpi = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        if (previousDpi == 0)
            return false;

        try
        {
            if (!CanAct(target, action, cancellationToken))
                return false;

            var root = AutomationElement.FromHandle(window);
            if (root is null || root.Current.ProcessId != (int)target.ProcessId
                || root.Current.NativeWindowHandle != unchecked((int)target.Handle))
                return false;

            return action.Kind switch
            {
                DesktopActionKind.BeginText => BindFocusedText(target, root, action, cancellationToken),
                DesktopActionKind.ReplaceText => binding is { } confirmed
                    && ReplaceFocusedText(target, root, confirmed, action, cancellationToken),
                _ => ActAtPoint(target, root, action, cancellationToken)
            };
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or ElementNotAvailableException or ElementNotEnabledException or NotSupportedException)
        {
            // UI Automation providers may disappear, decline or deny an action. Do not log provider data.
            return false;
        }
        finally
        {
            _ = SetThreadDpiAwarenessContext(previousDpi);
        }
    }

    public static bool IsForeground(DesktopWindowKey target) =>
        target.IsValid && GetForegroundWindow() == (nint)target.Handle;

    private static bool CanAct(DesktopWindowKey target, DesktopAction action, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || !action.IsFresh || !IsForeground(target)
            || GetAncestor((nint)target.Handle, RootAncestor) != (nint)target.Handle)
            return false;

        var identity = BridgeTokenInspector.CurrentProcess();
        return !identity.Elevated && identity.IntegrityRid is >= IntegrityLevels.Medium and < IntegrityLevels.High
            && !identity.Restricted && !identity.AppContainer
            && DesktopWindowCatalog.Revalidate(target) == DesktopCaptureState.Waiting
            && !cancellationToken.IsCancellationRequested && IsForeground(target) && action.IsFresh;
    }

    private static bool ActAtPoint(DesktopWindowKey target, AutomationElement root, DesktopAction action,
        CancellationToken cancellationToken)
    {
        if (!TryResolvePoint((nint)target.Handle, action, out var point))
            return false;
        var element = AutomationElement.FromPoint(point);
        if (element is null || !BelongsToWindow(element, root, target, out var ancestors))
            return false;

        foreach (var candidate in ancestors)
        {
            var operation = PreparePointerAction(candidate, action.Kind);
            if (operation is null)
                continue;

            if (!TryResolvePoint((nint)target.Handle, action, out var currentPoint) || currentPoint != point
                || AutomationElement.FromPoint(currentPoint) is not { } currentElement
                || !Automation.Compare(currentElement, element)
                || !BelongsToWindow(currentElement, root, target, out _)
                || !CanAct(target, action, cancellationToken))
                return false;

            operation();
            return true;
        }
        return false;
    }

    private static Action? PreparePointerAction(AutomationElement element, DesktopActionKind kind)
    {
        if (kind == DesktopActionKind.Invoke)
        {
            if (element.Current.IsKeyboardFocusable && WritableTextPattern(element) is not null)
                return element.SetFocus;
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invocation) && invocation is InvokePattern invoke)
                return invoke.Invoke;
            return null;
        }

        if (!element.TryGetCurrentPattern(ScrollPattern.Pattern, out var pattern) || pattern is not ScrollPattern scroll
            || !scroll.Current.VerticallyScrollable)
            return null;
        var direction = kind == DesktopActionKind.ScrollUp ? ScrollAmount.SmallDecrement : ScrollAmount.SmallIncrement;
        return () => scroll.Scroll(ScrollAmount.NoAmount, direction);
    }

    private bool BindFocusedText(DesktopWindowKey target, AutomationElement root, DesktopAction action,
        CancellationToken cancellationToken)
    {
        if (AutomationElement.FocusedElement is not { } element || !element.Current.HasKeyboardFocus
            || !BelongsToWindow(element, root, target, out _) || WritableTextPattern(element) is null
            || element.GetRuntimeId() is not { Length: > 0 and <= 64 } runtimeId || !CanAct(target, action, cancellationToken))
            return false;

        _textTarget = new(target, cancellationToken, runtimeId);
        return true;
    }

    private static bool ReplaceFocusedText(DesktopWindowKey target, AutomationElement root, FocusedTextBinding binding,
        DesktopAction action, CancellationToken cancellationToken)
    {
        if (AutomationElement.FocusedElement is not { } focused || !focused.Current.HasKeyboardFocus
            || !binding.Matches(target, cancellationToken, focused.GetRuntimeId())
            || !BelongsToWindow(focused, root, target, out _) || WritableTextPattern(focused) is not { } value)
            return false;
        if (AutomationElement.FocusedElement is not { } current || !Automation.Compare(current, focused)
            || !current.Current.HasKeyboardFocus || !CanAct(target, action, cancellationToken))
            return false;

        value.SetValue(action.Text!);
        return true;
    }

    private static ValuePattern? WritableTextPattern(AutomationElement element) =>
        element.Current.ControlType == ControlType.Edit
        && element.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, ignoreDefaultValue: true) is false
        && element.TryGetCurrentPattern(ValuePattern.Pattern, out var value)
        && value is ValuePattern pattern && !pattern.Current.IsReadOnly ? pattern : null;

    private static bool BelongsToWindow(AutomationElement element, AutomationElement root,
        DesktopWindowKey target, out List<AutomationElement> ancestors)
    {
        ancestors = [];
        var walker = TreeWalker.RawViewWalker;
        AutomationElement? candidate = element;
        for (var depth = 0; depth < MaximumParentDepth && candidate is not null; depth++)
        {
            var info = candidate.Current;
            if (info.ProcessId != (int)target.ProcessId || info.IsPassword || !info.IsEnabled || info.IsOffscreen)
                return false;
            if (Automation.Compare(candidate, root))
                return true;
            if (info.NativeWindowHandle != 0 && GetAncestor((nint)(uint)info.NativeWindowHandle, RootAncestor) != (nint)target.Handle)
                return false;

            ancestors.Add(candidate);
            candidate = walker.GetParent(candidate);
        }
        return false;
    }

    private static bool TryResolvePoint(nint window, DesktopAction action, out Point point)
    {
        point = default;
        return DwmGetWindowAttribute(window, ExtendedFrameBounds, out var frame, Marshal.SizeOf<ScreenRect>()) == 0
            && TryMapPoint(frame, action.X, action.Y, action.Width, action.Height, out point)
            && GetAncestor(WindowFromPoint(new ScreenPoint((int)point.X, (int)point.Y)), RootAncestor) == window;
    }

    internal static bool IsAllowedText(string? text) =>
        text is { Length: > 0 and <= MaxTextLength } && !text.Any(char.IsControl);

    internal readonly record struct FocusedTextBinding(DesktopWindowKey Window, CancellationToken Scope, int[] RuntimeId)
    {
        public bool Matches(DesktopWindowKey window, CancellationToken scope, ReadOnlySpan<int> runtimeId) =>
            !scope.IsCancellationRequested && Window == window && Scope == scope && runtimeId.SequenceEqual(RuntimeId);
    }

    internal static bool TryMapPoint(ScreenRect frame, int x, int y, int width, int height, out Point point)
    {
        point = default;
        // A stale frame must never be scaled into a changed target window.
        if (!DesktopReport.FitsWindowSource(width, height) || (uint)x >= (uint)width || (uint)y >= (uint)height
            || (long)frame.Right - frame.Left != width || (long)frame.Bottom - frame.Top != height)
            return false;
        point = new(frame.Left + x, frame.Top + y);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct ScreenPoint(int X, int Y);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetAncestor(nint window, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint WindowFromPoint(ScreenPoint point);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out ScreenRect result, int size);
}
