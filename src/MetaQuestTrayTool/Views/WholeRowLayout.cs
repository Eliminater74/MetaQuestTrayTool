namespace MetaQuestTrayTool.Views;

/// <summary>
/// One row of a vertically scrolling list, in content coordinates (DIPs): its layout slot including margins and the
/// element's own bounds.
/// </summary>
internal readonly record struct WholeRow(double SlotTop, double Top, double Bottom);

/// <summary>Row-aligned scroll positions for one content height and viewport.</summary>
internal sealed record WholeRowPlan(double[] SnapPoints, double MaxOffset, double TrailingSpace, bool Scrolls);

/// <summary>
/// Pure layout rules behind <see cref="WholeRowScrolling"/>: a row is either wholly visible or hidden, the first
/// visible row starts at a row boundary, and enough trailing space exists for the last row to be shown whole. All
/// values are device-independent pixels, so the rules hold at any display scale; <see cref="Tolerance"/> absorbs
/// layout rounding to device pixels.
/// </summary>
internal static class WholeRowLayout
{
    internal const double Tolerance = 0.5;

    /// <param name="rows">Rows in order, top to bottom.</param>
    /// <param name="contentHeight">Content height without any trailing space added by the plan.</param>
    /// <param name="viewportHeight">Visible height of the scrolling area.</param>
    internal static WholeRowPlan Plan(IReadOnlyList<WholeRow> rows, double contentHeight, double viewportHeight)
    {
        if (rows.Count == 0 || viewportHeight <= 0 || contentHeight <= viewportHeight + Tolerance)
            return new([0], 0, 0, false);

        var snaps = new List<double>(rows.Count + 1) { 0 };
        foreach (var row in rows)
        {
            var top = Math.Max(0, row.SlotTop);
            if (top > snaps[^1] + Tolerance)
                snaps.Add(top);
        }

        // The smallest row-aligned offset that shows the last row whole. A last row taller than the viewport can
        // never be whole, so it is reached at its own top instead and stays visible (never hidden).
        var last = rows[^1];
        var maxOffset = snaps[^1];
        foreach (var snap in snaps)
        {
            if (last.Bottom - snap <= viewportHeight + Tolerance)
            {
                maxOffset = snap;
                break;
            }
        }

        var trailing = Math.Max(0, maxOffset - (contentHeight - viewportHeight));
        return new(snaps.Where(snap => snap <= maxOffset + Tolerance).ToArray(), maxOffset, trailing, true);
    }

    /// <summary>
    /// The row-aligned offset for a raw offset. Scrolling down (<paramref name="direction"/> &gt; 0) moves to the next row
    /// boundary, scrolling up to the previous one, and 0 picks the nearest.
    /// </summary>
    internal static double Snap(WholeRowPlan plan, double offset, int direction)
    {
        var snaps = plan.SnapPoints;
        if (!plan.Scrolls || snaps.Length == 0)
            return 0;
        if (offset >= plan.MaxOffset - Tolerance)
            return plan.MaxOffset;
        if (offset <= Tolerance)
            return 0;

        var index = Array.FindIndex(snaps, snap => snap > offset + Tolerance);
        var below = index < 0 ? snaps[^1] : snaps[Math.Max(0, index - 1)];
        if (Math.Abs(below - offset) <= Tolerance)
            return below;
        var above = index < 0 ? plan.MaxOffset : snaps[index];
        return direction switch
        {
            > 0 => above,
            < 0 => below,
            _ => offset - below <= above - offset ? below : above
        };
    }

    /// <summary>The offset after scrolling <paramref name="rows"/> whole rows (negative scrolls up) from a row boundary.</summary>
    internal static double Step(WholeRowPlan plan, double offset, int rows)
    {
        var snaps = plan.SnapPoints;
        if (!plan.Scrolls || snaps.Length == 0 || rows == 0)
            return Snap(plan, offset, 0);

        var current = Snap(plan, offset, 0);
        var index = Array.FindIndex(snaps, snap => Math.Abs(snap - current) <= Tolerance);
        if (index < 0)
            index = snaps.Length - 1;
        return snaps[Math.Clamp(index + rows, 0, snaps.Length - 1)];
    }

    /// <summary>True when the row's own bounds lie inside the viewport.</summary>
    internal static bool IsWhollyVisible(WholeRow row, double offset, double viewportHeight) =>
        row.Top >= offset - Tolerance && row.Bottom <= offset + viewportHeight + Tolerance;

    /// <summary>
    /// Whether a row is drawn. A row that cannot fit the viewport at all stays visible so it is never unreachable.
    /// </summary>
    internal static bool ShouldShow(WholeRow row, double offset, double viewportHeight) =>
        IsWhollyVisible(row, offset, viewportHeight) || row.Bottom - row.Top > viewportHeight + Tolerance
            && row.Bottom > offset && row.Top < offset + viewportHeight;
}
