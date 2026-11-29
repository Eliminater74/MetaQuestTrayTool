using System.Windows;

namespace MetaQuestTrayTool.Tray;

/// <summary>
/// Holds the one instance of a tray-opened window (P0 fix, WIN-001).
/// <para>
/// Before: every "open" checked <c>window is null || !window.IsLoaded</c>. <c>IsLoaded</c> stays false while a window
/// is still being built and shown; building <see cref="Views.MainShellWindow"/> constructs twelve pages whose first
/// refresh runs synchronous probes and COM audio calls, which pump Windows messages. A tray click, double-click or a
/// second launch's "show" signal processed during that pump re-entered the open method, saw IsLoaded == false, and
/// built another window, orphaning the first (still alive, later hidden by close-to-tray, never reused). The old
/// <c>Closed += (_, _) =&gt; field = null</c> also let an orphan's close clear the reference to the current window, so the
/// next open built a third one. The installed v1.2.0-beta.1 tray had ten hidden main windows in one process.
/// </para>
/// Now: the slot keeps the instance from construction until that same instance closes; a request that arrives while
/// the window is being created or shown is folded into the request in progress; only the tracked instance's Closed
/// event frees the slot. Must be used from the UI thread.
/// </summary>
internal sealed class SingleWindowSlot<T> where T : Window
{
    private T? _window;
    private int _depth;

    /// <summary>The live instance (hidden or visible), or null when none exists.</summary>
    public T? Current => _window;

    /// <summary>How many instances this slot has created (diagnostics and tests).</summary>
    public int Created { get; private set; }

    /// <summary>How many requests arrived while a create or show was in progress and were folded into it.</summary>
    public int FoldedReentrantRequests { get; private set; }

    public T? ShowOrActivate(Func<T> create, Action<T>? afterShow = null)
    {
        if (_depth > 0)
        {
            // Re-entered from a nested message loop: the window in progress will be shown and activated by the
            // outer call. Never build a second instance.
            FoldedReentrantRequests++;
            return _window;
        }

        _depth++;
        try
        {
            if (_window is null)
            {
                var created = create();
                created.Closed += OnClosed;
                _window = created;
                Created++;
            }

            var window = _window;
            window.Show();
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Activate();
            afterShow?.Invoke(window);
            return window;
        }
        finally
        {
            _depth--;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (sender is T closed)
        {
            closed.Closed -= OnClosed;
        }

        if (ReferenceEquals(sender, _window))
        {
            _window = null;
        }
    }
}
