param(
    [string] $OutputRoot = (Join-Path $PSScriptRoot '../../artifacts/installer-shutdown-probe'),
    [string] $Compiler = 'iscc.exe',
    [switch] $RequireElevated
)

$ErrorActionPreference = 'Stop'
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
$elevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($RequireElevated -and -not $elevated) { throw 'Run this probe from an elevated Windows terminal.' }
"Running the disposable probe with an elevated token: $elevated"

$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../installer/UpgradeShutdown.iss') -Raw
$suffix = [Guid]::NewGuid().ToString('N')
$fixture = New-Item -Path (Join-Path $OutputRoot $suffix) -ItemType Directory
$fixture = $fixture.FullName
$source = $source.Replace('Global\MetaQuestTrayTool.', "Local\DisposableSetupFixture.$suffix.")
$source = $source.Replace('ShutdownWaitMs = 90000;', 'ShutdownWaitMs = 6000;')
$fixtureScript = Join-Path $fixture "Shutdown-$suffix.iss"
$fixtureExe = Join-Path $fixture "Shutdown-$suffix.exe"
$script = @"
#define MyAppExeName "Probe.exe"
[Setup]
AppId=DisposableSetupFixture-$suffix
AppName=Disposable Shutdown Probe
AppVersion=1.0
DefaultDirName={tmp}\DisposableShutdownProbe
OutputDir=$fixture
OutputBaseFilename=Shutdown-$suffix
PrivilegesRequired=lowest
Uninstallable=no
CreateUninstallRegKey=no
DisableStartupPrompt=yes
[Code]
$source

function InitializeSetup(): Boolean;
var
  TrayPath, Data, Companion: String;
  SawLock, Closed, FilesFree: Boolean;
begin
  // The fixture exits before entering Setup. All paths and mutexes belong to this disposable fixture.
  Result := False;
  Data := GetEnv('METAQUESTTRAYTOOL_DATA_DIR');
  TrayPath := ExpandConstant('{param:TRAY}');
  Companion := AddBackslash(Data) + 'companion.exe';
  SawLock := not InstalledFileFree(Companion);
  Closed := TryCloseInstalledTray(TrayPath);
  FilesFree := InstalledFileFree(Companion);
  SaveStringToFile(AddBackslash(Data) + 'result.txt',
    IntToStr(Ord(SawLock)) + ',' + IntToStr(Ord(Closed)) + ',' + IntToStr(Ord(FilesFree)), False);
end;
"@
[IO.File]::WriteAllText($fixtureScript, $script)
& $Compiler /Q $fixtureScript
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the disposable shutdown probe.' }
$msbuildScratch = Join-Path $fixture 'source'
New-Item -ItemType Directory -Path $msbuildScratch | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Probe.csproj'), (Join-Path $PSScriptRoot 'Program.cs') -Destination $msbuildScratch
& dotnet build (Join-Path $msbuildScratch 'Probe.csproj') -c Release -o (Join-Path $fixture 'run')
if ($LASTEXITCODE -ne 0) { throw 'Could not build the disposable tray.' }
$probeTray = (Resolve-Path (Join-Path $fixture 'run/Probe.exe')).Path
$previousDataPath = [Environment]::GetEnvironmentVariable('METAQUESTTRAYTOOL_DATA_DIR')
foreach ($mode in 'normal', 'veto', 'wrong-path') {
    $data = Join-Path $fixture "$mode-$suffix"
    New-Item -ItemType Directory -Path $data | Out-Null
    $settings = Join-Path $data 'settings.json'
    [IO.File]::WriteAllText($settings, '{"profile":"keep"}')
    $initialHash = (Get-FileHash -LiteralPath $settings).Hash
    $arguments = @(('"{0}"' -f $data))
    if ($mode -eq 'veto') { $arguments += 'veto' }
    $tray = Start-Process -FilePath $probeTray -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        $deadline = [datetime]::UtcNow.AddSeconds(8)
        while (-not (Test-Path -LiteralPath (Join-Path $data 'instance.pid'))) {
            if ($tray.HasExited -or [datetime]::UtcNow -ge $deadline) { throw 'Probe tray did not start.' }
            Start-Sleep -Milliseconds 100
        }
        $requestedPath = if ($mode -eq 'wrong-path') { Join-Path $data 'AnotherApp.exe' } else { $probeTray }
        $env:METAQUESTTRAYTOOL_DATA_DIR = $data
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $setup = Start-Process -FilePath $fixtureExe -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/SP-',('/TRAY="{0}"' -f $requestedPath),('/LOG="{0}\inno.log"' -f $data) -WindowStyle Hidden -PassThru
        if (-not $setup.WaitForExit(24000)) {
            $setup.Kill()
            throw 'The no-install probe did not return within its test deadline.'
        }
        if ($setup.ExitCode -ne 1) { throw 'The probe should exit before the installer enters setup.' }
        $result = Get-Content -LiteralPath (Join-Path $data 'result.txt') -Raw
        $eventsFile = Join-Path $data 'events'
        $events = if (Test-Path -LiteralPath $eventsFile) { (Get-Content -LiteralPath $eventsFile -Raw).Trim() } else { '(none)' }
        $tray.Refresh()
        $expectedSettings = (Get-FileHash -LiteralPath $settings).Hash -eq $initialHash
        "$mode => in-use,closed,file-free = $result; trayExited=$($tray.HasExited); settingsPreserved=$expectedSettings; elapsed=$($timer.Elapsed.TotalSeconds.ToString('F2'))s; events=$events"
        if (-not $expectedSettings) { throw 'The settings fixture changed.' }
        if ($mode -eq 'normal' -and ($result -ne '1,1,1' -or -not $tray.HasExited -or $events -notmatch 'restored')) {
            Get-Content -LiteralPath (Join-Path $data 'inno.log') -Tail 30
            throw 'Expected a graceful exit and release of the fixture companion file.'
        }
        if ($mode -eq 'veto' -and ($result -ne '1,0,0' -or $tray.HasExited -or $events -notmatch 'query' -or
                $timer.Elapsed.TotalSeconds -lt 5)) {
            throw 'Expected a bounded veto with the tray and locked companion still alive.'
        }
        if ($mode -eq 'wrong-path' -and ($result -ne '1,0,0' -or $tray.HasExited -or $events -ne '(none)')) {
            throw 'A process at a different image path must receive no shutdown message.'
        }
    }
    finally {
        [Environment]::SetEnvironmentVariable('METAQUESTTRAYTOOL_DATA_DIR', $previousDataPath)
        if (-not $tray.HasExited) { $tray.Kill() }
        $tray.Dispose()
    }
}
