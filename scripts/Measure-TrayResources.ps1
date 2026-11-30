<#
.SYNOPSIS
    Read-only resource sampler for Meta Quest Tray Tool processes (docs/RESOURCE-EFFICIENCY.md).

.DESCRIPTION
    Samples already-running processes at a fixed interval and reports CPU (as a share of the whole machine and of
    one core), private memory, working set, threads, handles, GDI/USER objects, I/O and child processes. It never
    starts, stops, elevates or changes anything; start the scenario you want to measure yourself (see the measurement
    procedure in docs/RESOURCE-EFFICIENCY.md) and point this script at it.

    An elevated tray's command line and path cannot be read from an unelevated shell; CPU, memory, thread and handle
    counts can. Run from an elevated PowerShell only if you also want I/O counters of an elevated tray.

.PARAMETER ProcessName
    Process name(s) without .exe. Default: the tray (also the session helper) and the overlay companion.

.PARAMETER Id
    Measure only these process IDs instead of names.

.PARAMETER DurationSeconds
    Total sampling time. At least 60 s is recommended for idle CPU; 30 minutes for RES-001.

.PARAMETER IntervalSeconds
    Time between samples.

.PARAMETER OutputCsv
    Optional CSV of every sample (per process). The JSON summary always goes to the pipeline.

.EXAMPLE
    .\scripts\Measure-TrayResources.ps1 -DurationSeconds 120 -IntervalSeconds 5
#>
[CmdletBinding()]
param(
    [string[]] $ProcessName = @('MetaQuestTrayTool', 'MetaQuestTrayTool.Overlay'),
    [int[]] $Id,
    [ValidateRange(5, 86400)] [int] $DurationSeconds = 120,
    [ValidateRange(1, 3600)] [int] $IntervalSeconds = 5,
    [string] $OutputCsv
)
$ErrorActionPreference = 'Stop'

Add-Type -Namespace MqttMeasure -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetGuiResources(System.IntPtr hProcess, uint uiFlags);
'@

function Get-Targets {
    if ($Id) { return @($Id | ForEach-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue } | Where-Object { $_ }) }
    return @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue)
}

function Get-ChildCount([int] $parentId) {
    @(Get-CimInstance Win32_Process -Filter "ParentProcessId = $parentId" -ErrorAction SilentlyContinue).Count
}

$logical = [Environment]::ProcessorCount
$targets = Get-Targets
if ($targets.Count -eq 0) { throw "No matching process is running. Start the scenario first; this script never starts anything." }

$first = @{}
foreach ($p in $targets) { $first[$p.Id] = [pscustomobject]@{ Cpu = $p.TotalProcessorTime; At = Get-Date } }
$rows = New-Object System.Collections.Generic.List[object]
$deadline = (Get-Date).AddSeconds($DurationSeconds)
$previous = @{}
foreach ($p in $targets) { $previous[$p.Id] = $first[$p.Id] }

while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds $IntervalSeconds
    foreach ($p in $targets) {
        $now = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
        if (-not $now) { continue }
        $at = Get-Date
        $prev = $previous[$p.Id]
        $cpuSeconds = ($now.TotalProcessorTime - $prev.Cpu).TotalSeconds
        $elapsed = ($at - $prev.At).TotalSeconds
        $previous[$p.Id] = [pscustomobject]@{ Cpu = $now.TotalProcessorTime; At = $at }
        $gdi = $null; $user = $null
        try { $gdi = [MqttMeasure.Native]::GetGuiResources($now.Handle, 0); $user = [MqttMeasure.Native]::GetGuiResources($now.Handle, 1) } catch { }
        $rows.Add([pscustomobject]@{
            Time              = $at.ToString('o')
            Name              = $now.ProcessName
            Id                = $now.Id
            CpuPercentMachine = [math]::Round(100 * $cpuSeconds / $elapsed / $logical, 3)
            CpuPercentOneCore = [math]::Round(100 * $cpuSeconds / $elapsed, 2)
            PrivateMB         = [math]::Round($now.PrivateMemorySize64 / 1MB, 1)
            WorkingSetMB      = [math]::Round($now.WorkingSet64 / 1MB, 1)
            Threads           = $now.Threads.Count
            Handles           = $now.HandleCount
            GdiObjects        = $gdi
            UserObjects       = $user
            ChildProcesses    = Get-ChildCount $now.Id
        })
    }
}

if ($OutputCsv) { $rows | Export-Csv -LiteralPath $OutputCsv -NoTypeInformation -Encoding UTF8 }

$summary = foreach ($group in ($rows | Group-Object Id)) {
    $s = $group.Group
    $p = Get-Process -Id ([int]$group.Name) -ErrorAction SilentlyContinue
    $cpuTotal = if ($p) { ($p.TotalProcessorTime - $first[[int]$group.Name].Cpu).TotalSeconds } else { $null }
    [pscustomobject]@{
        Name                  = $s[0].Name
        Id                    = [int]$group.Name
        Samples               = $s.Count
        DurationSeconds       = $DurationSeconds
        LogicalProcessors     = $logical
        CpuSecondsUsed        = if ($null -ne $cpuTotal) { [math]::Round($cpuTotal, 2) } else { $null }
        AvgCpuPercentMachine  = [math]::Round(($s | Measure-Object CpuPercentMachine -Average).Average, 3)
        PeakCpuPercentMachine = ($s | Measure-Object CpuPercentMachine -Maximum).Maximum
        AvgCpuPercentOneCore  = [math]::Round(($s | Measure-Object CpuPercentOneCore -Average).Average, 2)
        PrivateMBFirst        = $s[0].PrivateMB
        PrivateMBLast         = $s[-1].PrivateMB
        PrivateMBMax          = ($s | Measure-Object PrivateMB -Maximum).Maximum
        WorkingSetMBLast      = $s[-1].WorkingSetMB
        ThreadsMax            = ($s | Measure-Object Threads -Maximum).Maximum
        HandlesFirst          = $s[0].Handles
        HandlesLast           = $s[-1].Handles
        GdiObjectsLast        = $s[-1].GdiObjects
        UserObjectsLast       = $s[-1].UserObjects
        ChildProcessesMax     = ($s | Measure-Object ChildProcesses -Maximum).Maximum
    }
}
$summary | ConvertTo-Json -Depth 3
