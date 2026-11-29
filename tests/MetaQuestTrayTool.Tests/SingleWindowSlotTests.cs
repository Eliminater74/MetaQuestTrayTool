using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using MetaQuestTrayTool.Tray;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// P0 WIN-001: one window per tray window type. Real WPF windows on an STA thread (off-screen, not activated) and a real
/// count of this process's top-level windows with the test title via EnumWindows — not mocks. The installed
/// v1.2.0-beta.1 tray had ten hidden main windows in one process.
/// </summary>
[Collection(WpfTestCollection.Name)]
public class SingleWindowSlotTests
{
    private sealed class ProbeWindow : Window
    {
        public ProbeWindow(string title, bool hideOnClose = false)
        {
            OpenProbeWindows.Add(this);
            Title = title;
            Left = -32000;
            Top = -32000;
            Width = 120;
            Height = 80;
            ShowActivated = false;
            ShowInTaskbar = false;
            WindowStyle = WindowStyle.ToolWindow;
            if (hideOnClose)
            {
                // Same close-to-tray behavior as MainShellWindow.
                Closing += (_, e) =>
                {
                    if (!ForceClose)
                    {
                        e.Cancel = true;
                        Hide();
                    }
                };
            }
        }

        public bool ForceClose { get; set; }
    }

    private static string NewTitle() => "MQTT-slot-test-" + Guid.NewGuid().ToString("N");

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    [Fact]
    public void RepeatedOpens_CreateOneRealWindow()
    {
        RunSta(() =>
        {
            var title = NewTitle();
            var slot = new SingleWindowSlot<ProbeWindow>();
            for (var i = 0; i < 25; i++)
            {
                slot.ShowOrActivate(() => new ProbeWindow(title));
                Pump();
            }

            Assert.Equal(1, slot.Created);
            Assert.Equal(1, WindowCounter.CountTopLevel(title));
            slot.Current!.Close();
            Pump();
            Assert.Equal(0, WindowCounter.CountTopLevel(title));
        });
    }

    /// <summary>The November 28 mechanism: a request processed while the window is still being built.</summary>
    [Fact]
    public void RequestDuringConstruction_IsFoldedIntoTheOpenInProgress()
    {
        RunSta(() =>
        {
            var title = NewTitle();
            var slot = new SingleWindowSlot<ProbeWindow>();

            slot.ShowOrActivate(() =>
            {
                // A page constructor pumps messages and a tray click / second launch is handled here.
                slot.ShowOrActivate(() => new ProbeWindow(title));
                slot.ShowOrActivate(() => new ProbeWindow(title));
                return new ProbeWindow(title);
            });
            Pump();

            Assert.Equal(1, slot.Created);
            Assert.Equal(2, slot.FoldedReentrantRequests);
            Assert.Equal(1, WindowCounter.CountTopLevel(title));
            slot.Current!.Close();
        });
    }

    /// <summary>
    /// Control: the pattern shipped in v1.2.0-beta.1 (<c>if (w is null || !w.IsLoaded) w = new ...</c>) under the same
    /// re-entrant requests creates duplicate real windows — the defect these tests guard against.
    /// </summary>
    [Fact]
    public void ShippedIsLoadedPattern_CreatesDuplicatesUnderTheSameRequests()
    {
        RunSta(() =>
        {
            var title = NewTitle();
            ProbeWindow? field = null;
            var created = 0;
            void OldShowShell(Action? duringConstruction)
            {
                if (field is null || !field.IsLoaded)
                {
                    duringConstruction?.Invoke();
                    field = new ProbeWindow(title);
                    created++;
                    field.Closed += (_, _) => field = null;
                }

                field.Show();
            }

            OldShowShell(() =>
            {
                OldShowShell(null);
                OldShowShell(null);
            });
            Pump();

            // The first nested request builds a window; the outer open then builds another and orphans it.
            Assert.Equal(2, created);
            Assert.Equal(2, WindowCounter.CountTopLevel(title));
            Assert.Same(OpenProbeWindows[^1], field);
            foreach (var window in OpenProbeWindows.ToList())
            {
                window.Close();
            }

            OpenProbeWindows.Clear();
        });
    }

    [ThreadStatic]
    private static List<ProbeWindow>? _open;

    private static List<ProbeWindow> OpenProbeWindows => _open ??= [];

    [Fact]
    public void RequestDuringTheFirstRefresh_IsFoldedToo()
    {
        RunSta(() =>
        {
            var title = NewTitle();
            var slot = new SingleWindowSlot<ProbeWindow>();

            slot.ShowOrActivate(() => new ProbeWindow(title), _ => slot.ShowOrActivate(() => new ProbeWindow(title)));
            Pump();

            Assert.Equal(1, slot.Created);
            Assert.Equal(1, WindowCounter.CountTopLevel(title));
            slot.Current!.Close();
        });
    }

    [Fact]
    public void CloseToTray_ThenOpenAgain_ReusesTheSameWindow()
    {
        RunSta(() =>
        {
            var title = NewTitle();
            var slot = new SingleWindowSlot<ProbeWindow>();
            var first = slot.ShowOrActivate(() => new ProbeWindow(title, hideOnClose: true))!;
            Pump();

            first.Close();
            Pump();
            Assert.False(first.IsVisible);
            var second = slot.ShowOrActivate(() => new ProbeWindow(title, hideOnClose: true))!;
            Pump();

            Assert.Same(first, second);
            Assert.True(second.IsVisible);
            Assert.Equal(1, slot.Created);
            Assert.Equal(1, WindowCounter.CountTopLevel(title));
            second.ForceClose = true;
            second.Close();
        });
    }

    [Fact]
    public void RealClose_FreesTheSlot_AndAnOldInstanceCannotClearANewOne()
    {
        RunSta(() =>
        {
            var title = NewTitle();
            var slot = new SingleWindowSlot<ProbeWindow>();
            var first = slot.ShowOrActivate(() => new ProbeWindow(title))!;
            Pump();
            first.Close();
            Pump();

            var second = slot.ShowOrActivate(() => new ProbeWindow(title))!;
            Pump();

            Assert.NotSame(first, second);
            Assert.Same(second, slot.Current);
            Assert.Equal(2, slot.Created);
            Assert.Equal(1, WindowCounter.CountTopLevel(title));
            second.Close();
            Pump();
            Assert.Null(slot.Current);
        });
    }

    [Fact]
    public void FailedConstruction_LeavesTheSlotEmptyAndRetryWorks()
    {
        RunSta(() =>
        {
            var title = NewTitle();
            var slot = new SingleWindowSlot<ProbeWindow>();

            Assert.Throws<InvalidOperationException>(() => slot.ShowOrActivate(() => throw new InvalidOperationException("page failed")));
            var window = slot.ShowOrActivate(() => new ProbeWindow(title));
            Pump();

            Assert.NotNull(window);
            Assert.Equal(1, slot.Created);
            Assert.Equal(1, WindowCounter.CountTopLevel(title));
            window!.Close();
        });
    }

    [Fact]
    public void MinimizedWindow_IsRestored()
    {
        RunSta(() =>
        {
            var slot = new SingleWindowSlot<ProbeWindow>();
            var window = slot.ShowOrActivate(() => new ProbeWindow(NewTitle()))!;
            Pump();
            window.WindowState = WindowState.Minimized;
            Pump();

            slot.ShowOrActivate(() => new ProbeWindow(NewTitle()));
            Pump();

            Assert.Equal(WindowState.Normal, window.WindowState);
            window.Close();
        });
    }
}

/// <summary>Counts this process's top-level windows with an exact title (real HWNDs).</summary>
internal static class WindowCounter
{
    private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);

    public static int CountTopLevel(string title)
    {
        var self = (uint)Environment.ProcessId;
        var count = 0;
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (pid != self)
            {
                return true;
            }

            var text = new StringBuilder(256);
            GetWindowText(handle, text, text.Capacity);
            if (text.ToString() == title)
            {
                count++;
            }

            return true;
        }, IntPtr.Zero);
        return count;
    }
}
