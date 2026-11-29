<#
.SYNOPSIS
  Read-only check for HW-029: lists Meta Quest Tray Tool processes and counts main windows (visible and hidden).
.DESCRIPTION
  Changes nothing. A healthy tray shows one main tray process, at most one "--session-helper" child,
  MetaQuestTrayTool.Overlay only when the overlay pipe is enabled, and exactly one main window
  (980x820 by default, title "Meta Quest Tray Tool") once the window has been opened.
#>
$ErrorActionPreference = 'Stop'
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class TrayWindowProbe {
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    public static List<string> MainWindows(uint pid) {
        var rows = new List<string>();
        EnumWindows((h, l) => {
            uint owner; GetWindowThreadProcessId(h, out owner);
            if (owner != pid) return true;
            var t = new StringBuilder(256); GetWindowText(h, t, 256);
            if (t.ToString() != "Meta Quest Tray Tool" || GetWindow(h, 4) != IntPtr.Zero) return true;
            RECT r; GetWindowRect(h, out r);
            if (r.R - r.L < 600) return true; // the small quick-controls popup shares the title
            rows.Add(string.Format("{0}x{1} visible={2}", r.R - r.L, r.B - r.T, IsWindowVisible(h)));
            return true;
        }, IntPtr.Zero);
        return rows;
    }
}
"@

$processes = Get-CimInstance Win32_Process | Where-Object { $_.Name -like '*QuestTray*' }
$processes | Select-Object ProcessId, ParentProcessId, Name, CommandLine | Format-Table -AutoSize -Wrap | Out-String -Width 300
$main = $processes | Where-Object { $_.Name -eq 'MetaQuestTrayTool.exe' -and ($_.CommandLine -notlike '*--session-helper*') }
$helpers = @($processes | Where-Object { $_.CommandLine -like '*--session-helper*' })
"Main tray processes: {0} (expected 1)" -f @($main).Count
"Session helpers:     {0} (expected 0 or 1)" -f $helpers.Count
foreach ($tray in $main) {
    $windows = [TrayWindowProbe]::MainWindows([uint32]$tray.ProcessId)
    "Main windows in tray process {0}: {1} (expected 0 before first open, then 1)" -f $tray.ProcessId, $windows.Count
    $windows | ForEach-Object { "  $_" }
}
