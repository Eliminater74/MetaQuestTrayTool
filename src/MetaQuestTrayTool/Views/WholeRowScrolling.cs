using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;

namespace MetaQuestTrayTool.Views;

/// <summary>
/// Makes a vertical <see cref="ScrollViewer"/> whose content is a <see cref="Panel"/> show only whole rows: every child
/// is either fully visible or not drawn, the first visible row always starts at a row boundary, the mouse wheel
/// scrolls by whole rows, and trailing space is added so the last row can be shown whole. Used by the main window's
/// navigation sidebar so no entry is ever cut off above the fixed Donate / About footer.
/// <para>
/// Works for mouse wheel, scroll bar arrows and paging (snapped in the scroll direction), thumb dragging (rows are
/// hidden while partially visible and the position snaps when the drag ends), keyboard focus (WPF brings the focused
/// row into view, then it snaps without leaving it), window resizing and any display scale (all values are DIPs).
/// Hidden rows stay focusable, so keyboard navigation reaches every entry and scrolls it into view.
/// </para>
/// </summary>
public static class WholeRowScrolling
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(WholeRowScrolling), new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(ScrollState), typeof(WholeRowScrolling));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer)
            return;

        if (e.NewValue is true)
        {
            var state = new ScrollState(viewer);
            viewer.SetValue(StateProperty, state);
            state.Attach();
        }
        else if (viewer.GetValue(StateProperty) is ScrollState state)
        {
            state.Detach();
            viewer.ClearValue(StateProperty);
        }
    }

    /// <summary>Recomputes the row plan and visibility now (tests and screenshot capture call this after layout).</summary>
    internal static void Update(ScrollViewer viewer)
    {
        if (viewer.GetValue(StateProperty) is ScrollState state)
            state.Update(direction: 0, snap: true);
    }

    /// <summary>The current row plan for a viewer, or null when the behavior is not attached.</summary>
    internal static WholeRowPlan? CurrentPlan(ScrollViewer viewer) => (viewer.GetValue(StateProperty) as ScrollState)?.Plan;

    /// <summary>Rows of the viewer's panel in content coordinates, in child order, skipping collapsed children.</summary>
    internal static IReadOnlyList<(FrameworkElement Element, WholeRow Row)> Rows(ScrollViewer viewer)
    {
        var rows = new List<(FrameworkElement, WholeRow)>();
        if (viewer.Content is not Panel panel)
            return rows;

        foreach (var child in panel.Children.OfType<FrameworkElement>())
        {
            if (child.Visibility == Visibility.Collapsed || !child.IsArrangeValid)
                continue;
            var top = child.TranslatePoint(new Point(0, 0), panel).Y + panel.Margin.Top;
            rows.Add((child, new WholeRow(top - child.Margin.Top, top, top + child.ActualHeight)));
        }

        return rows;
    }

    private sealed class ScrollState(ScrollViewer viewer)
    {
        private Thickness? _baseMargin;
        private bool _dragging;
        private bool _snapping;
        private int _wheelDelta;

        public WholeRowPlan? Plan { get; private set; }

        public void Attach()
        {
            viewer.ScrollChanged += OnScrollChanged;
            viewer.PreviewMouseWheel += OnPreviewMouseWheel;
            viewer.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(OnDragStarted), handledEventsToo: true);
            viewer.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnDragCompleted), handledEventsToo: true);
            viewer.Loaded += OnLoaded;
        }

        public void Detach()
        {
            viewer.ScrollChanged -= OnScrollChanged;
            viewer.PreviewMouseWheel -= OnPreviewMouseWheel;
            viewer.RemoveHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(OnDragStarted));
            viewer.RemoveHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnDragCompleted));
            viewer.Loaded -= OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e) => Update(direction: 0, snap: true);

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange == 0 && e.ViewportHeightChange == 0 && e.ExtentHeightChange == 0)
                return;
            Update(Math.Sign(e.VerticalChange), snap: !_dragging);
        }

        private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Plan is not { Scrolls: true } plan)
                return;

            e.Handled = true;
            _wheelDelta += e.Delta;
            var notches = _wheelDelta / Mouse.MouseWheelDeltaForOneLine;
            if (notches == 0)
                return;

            _wheelDelta -= notches * Mouse.MouseWheelDeltaForOneLine;
            viewer.ScrollToVerticalOffset(WholeRowLayout.Step(plan, viewer.VerticalOffset, -notches));
        }

        private void OnDragStarted(object sender, DragStartedEventArgs e) => _dragging = true;

        private void OnDragCompleted(object sender, DragCompletedEventArgs e)
        {
            _dragging = false;
            Update(direction: 0, snap: true);
        }

        public void Update(int direction, bool snap)
        {
            if (viewer.Content is not FrameworkElement content)
                return;

            var rows = Rows(viewer);
            _baseMargin ??= content.Margin;
            var baseMargin = _baseMargin.Value;
            var contentHeight = content.ActualHeight + baseMargin.Top + baseMargin.Bottom;
            var plan = Plan = WholeRowLayout.Plan(rows.Select(row => row.Row).ToArray(), contentHeight, viewer.ViewportHeight);

            if (Math.Abs(content.Margin.Bottom - (baseMargin.Bottom + plan.TrailingSpace)) > WholeRowLayout.Tolerance)
                content.Margin = new Thickness(baseMargin.Left, baseMargin.Top, baseMargin.Right, baseMargin.Bottom + plan.TrailingSpace);

            var offset = viewer.VerticalOffset;
            if (snap && !_snapping)
            {
                var target = WholeRowLayout.Snap(plan, offset, direction);
                if (Math.Abs(target - offset) > WholeRowLayout.Tolerance && target <= viewer.ScrollableHeight + WholeRowLayout.Tolerance)
                {
                    _snapping = true;
                    try { viewer.ScrollToVerticalOffset(target); }
                    finally { _snapping = false; }
                    offset = target;
                }
            }

            foreach (var (element, row) in rows)
            {
                var show = WholeRowLayout.ShouldShow(row, offset, viewer.ViewportHeight);
                element.Opacity = show ? 1 : 0;
                element.IsHitTestVisible = show;
            }
        }
    }
}
