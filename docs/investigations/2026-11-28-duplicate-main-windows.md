# Investigation: duplicate main windows ("~40 instances"), 2026-11-28

Status: **root cause established, fixed in `cd96c64` and `38958fd`, automated tests pass; not yet confirmed in the running
app** (HW-029). Priority P0 (release blocker) until confirmed.

## Report

After a reboot the developer saw about 40 Meta Quest Tray Tool entries, and later four separate main-window previews
in the taskbar.

## Evidence (developer's PC, read-only)

- `Win32_Process`: two tray processes only — the installed v1.2.0-beta.1 tray (elevated, started 18:45 by the
  elevation hand-off after logon) and its session helper (`--session-helper --session-helper-parent-pid <tray>`). No
  duplicate tray processes, no leaked children.
- `EnumWindows` on the tray process: ten hidden 980×820, unowned top-level WPF windows titled "Meta Quest Tray Tool" —
  ten `MainShellWindow` instances alive in one process (plus the normal hidden tray, IME and notification windows).
- `app.log`: three starts in under a minute at logon (18:44:38, 18:45:08, 18:45:14 — unelevated start, elevated
  restart); no "Could not open settings window" errors, so the windows were created without exceptions.

Task Manager lists an application's windows under its process, which is the most likely source of the "~40" count. Not
established: the exact number at the time of the screenshot.

## Root cause (confirmed from source and by measurement)

Every tray window opener used `if (w is null || !w.IsLoaded) w = new …` (`TrayIconHost.ShowShell` and seven others;
identical in v1.2.0-beta.1 and `main`). Measured on real WPF windows: `IsLoaded` is false for a window that is
constructed but not yet shown, true right after `Show()`, and stays true after `Hide()` / close-to-tray. Building
`MainShellWindow` constructs twelve pages whose first refresh runs synchronous probes and COM audio calls, which pump
Windows messages. A tray click, a double-click (which raises both a click and a double-click), or a second launch's
"show" signal handled during that pump re-entered `ShowShell` while the field was still null / not loaded, built a
second window and orphaned the first. Orphans stayed alive, were hidden by close-to-tray and were never reused. A slow
first open right after logon makes repeated clicks or launches likely. In addition, `Closed += … field = null` let an
orphan's close clear the reference to the current window.

## What it did not cause

The PCVR watchers (Link session, SteamVR exit / OVRService recovery, audio, Steam Link assist, headset ADB, power,
profiles) are application-level singletons created once in `OnStartup` after the single-instance mutex; extra windows
do not duplicate them. Pages in hidden windows stop their live refresh when hidden. The November 26 findings therefore
stand as analysed; multiple windows cost memory and a little refresh work but issued no runtime mutations.

## Process architecture (audited)

| Component | Limit | Mechanism |
| --- | --- | --- |
| Main tray | 1 per machine | `Global\MetaQuestTrayTool.SingleInstance`, taken before any watcher starts; installed and development builds share it; an unelevated launch cannot open an elevated owner's mutex and exits |
| Main window and tray-opened windows | 1 each per tray | `SingleWindowSlot<T>` (new) |
| Session helper | 1 per Windows session | `Local\MetaQuestTrayTool.SessionHelper`; duplicates exit at once; started on demand |
| Overlay companion | 1, only when enabled on the Performance page | `Local\MetaQuestTrayTool.Overlay` |
| ADB server | shared | never killed by the tray |
| Short-lived tools (adb, sc.exe, schtasks, Debug Tool CLI) | as needed | bounded waits, then killed if stuck |

Elevation hand-off: the unelevated copy starts the elevated copy with `--restart` and exits; the elevated copy waits up
to 15 s for the mutex; no recursion. Second defect found: a mutex left abandoned by a crashed owner (another handle still
open) refused every later start; `SingleInstanceGuard` now takes it over.

## Tests

`SingleWindowSlotTests` (8, real WPF windows, real HWND count), including a control that reproduces the duplicate with
the shipped pattern; `SingleInstanceGuardTests` (5, real child processes: six simultaneous launches with exactly one
owner, abandoned-mutex takeover after a child dies owning it, relaunch after shutdown).

## Remaining

HW-029: confirm in the running app (installed tray closed): repeated launches, double-clicks and tray clicks during a
slow first open leave one main window; process list shows the tray and at most one helper (plus the overlay companion
only when enabled).
