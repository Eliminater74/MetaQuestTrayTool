# Installed Recovery Center and security acceptance

Use a disposable Windows desktop or VM with an interactive Explorer session and a local administrator account with UAC. Use a separate headset-capable test PC for the physical checks. Keep the owner’s working installation out of this procedure. Setup closes running tray and ADB processes, so a fresh account on the production PC does not provide isolation.

Use the exact packages below. Copy the installers to distinct guest paths such as `C:\Acceptance\previous\Setup.exe` and `C:\Acceptance\candidate\Setup.exe`. The two builds share the same numeric version and Setup identity. This checks replacement through Setup and retention of settings with the candidate payload. A future Experimental.2 release still needs its own exact-artifact upgrade check.

| Package | Source | SHA-256 |
| --- | --- | --- |
| Previous development Setup | `4a4e7fe20bb8bea890736ae09fa2a85933275587` | `D4667711D6D0E27D6DEE925285F50CC702092B06ED38A7E0BDC8BFBF4C9EEC65` |
| Candidate development Setup | `50dc2ab2d5da1361e89a19f0665fe5a89152f044` | `919D5B5B065B71354D0165EB26E32B3D3C757493E0C7A3386D1A9216B6104FA5` |

## Disposable Windows desktop

1. Verify the packages with `Get-FileHash -Algorithm SHA256 -LiteralPath C:\Acceptance\previous\Setup.exe,C:\Acceptance\candidate\Setup.exe`. Install the previous build for all users using Setup. Start it under the test account, choose a nondefault update channel and create a test profile. Exit and record those values. Take a VM checkpoint if available.
2. Upgrade with candidate Setup. Verify the profile and selected channel survived. In **Service & Startup** and `%AppData%\MetaQuestTrayTool\app.log`, verify the protected installation check and note its elapsed time. Run the following to confirm the matching builds and install location.

   ```powershell
   $install = Join-Path $env:ProgramFiles 'Meta Quest Tray Tool'
   Get-Item -LiteralPath (Join-Path $install 'MetaQuestTrayTool.exe'),
       (Join-Path $install 'recovery\MetaQuestTrayTool.Recovery.exe') |
       Select-Object FullName, @{Name='Build'; Expression={$_.VersionInfo.ProductVersion}}
   (Get-Content -LiteralPath "$env:APPDATA\MetaQuestTrayTool\settings.json" -Raw |
       ConvertFrom-Json).UpdateChannel
   ```

3. Exit the tray and start the installed executable from a standard PowerShell with `& (Join-Path $env:ProgramFiles 'Meta Quest Tray Tool\MetaQuestTrayTool.exe') --no-elevate`. Confirm the tray is unelevated in Task Manager. Check that no **MetaQuestTrayTool.Recovery.exe** process exists before opening the main-window action. Open **Update Recovery Center…** and confirm the authenticated dashboard appears. Open it again and verify the PID stays the same. Close, reopen and exit the tray while the companion is open. Verify both the module and its process clear.
4. Use the same Windows account and approve UAC for the installed all-users tray. In Task Manager **Details**, add **Elevated** and **PID** columns. Confirm the main tray is elevated and the companion is unelevated. Reopen the dashboard and verify both checks and focus work across integrity levels. End only the candidate tray in the guest while the dashboard is open. Confirm the companion exits, and the next launch opens normally.
5. From the checkpoint, interrupt candidate Setup once while it is copying files, then reboot the guest. Record whether the interrupted install is usable or requires a clean candidate Setup run. Verify a mismatched tray and companion cannot open an authenticated session, if a mismatch occurred. Complete Setup and confirm the pair matches and the profile and channel still survive.
6. With the installed companion open, uninstall the candidate through Windows Installed Apps. Confirm there is no orphaned Recovery Center process and no remaining tray or companion executable. Confirm the test profile and channel survive a reinstall. Repeat only the remaining installation-mode and logon-task observations from the [HW-036 checklist](HARDWARE-ACCEPTANCE.md#hw-036--protected-installation-and-elevation-sec-013-p2). The per-user upgrade and hand-over use the same test account and disposable environment.

To record process presence at each transition, use `Get-Process -Name 'MetaQuestTrayTool','MetaQuestTrayTool.Recovery' -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,Path`. Record the Windows build, product build, Setup result, permission mode, PIDs, and guest test outcomes. If the disposable desktop cannot start the GUI at both integrity levels, leave that case open.

For the separate reboot check, exit the installed test tray. Restore with the locked command below and build Debug with `dotnet build .\MetaQuestTrayTool.sln -c Debug --no-restore`. In a standard PowerShell, set `$env:METAQUESTTRAYTOOL_DATA_DIR = 'C:\Acceptance\debug-data'` and launch `& '.\src\MetaQuestTrayTool\bin\Debug\net8.0-windows\MetaQuestTrayTool.exe' --no-elevate`. Run the failed synthetic rehearsal through the companion and reboot with restoration pending. Set the same environment variable in the new PowerShell, relaunch the Debug tray and use fresh consent to restore the fixture.

## Three elevated bridge tests

From an ordinary PowerShell in the trusted checkout, restore and build the Release tests. The tests use a fake bridge backend.

```powershell
dotnet restore .\MetaQuestTrayTool.sln -r win-x64 --locked-mode
if ($LASTEXITCODE) { throw 'Restore failed.' }
dotnet build .\MetaQuestTrayTool.sln -c Release --no-restore
if ($LASTEXITCODE) { throw 'Build failed.' }
```

Open **PowerShell → Run as administrator** and accept UAC. Change to the same checkout and run just these three cases. An interactive session under the same account allows the test probe to use the filtered medium token.

```powershell
$principal = [Security.Principal.WindowsPrincipal]::new(
    [Security.Principal.WindowsIdentity]::GetCurrent())
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Open an elevated PowerShell window through UAC.'
}
$filter = @(
    'FullyQualifiedName=MetaQuestTrayTool.Tests.PrivilegedBridgeSecurityReviewTests.AnElevatedBackendIsVerifiedAndAcceptsConfirmedChangesFromADefaultClient'
    'FullyQualifiedName=MetaQuestTrayTool.Tests.PrivilegedBridgeMixedIntegrityTests.AFilteredClientOfAnElevatedBackendGetsOnlyTheBridgeRights'
    'FullyQualifiedName=MetaQuestTrayTool.Tests.PrivilegedBridgeMixedIntegrityTests.AMediumIntegrityClientDrivesAnElevatedBackendAcrossProcesses'
) -join '|'
$results = '.\artifacts\recovery-installed-acceptance'
dotnet test .\tests\MetaQuestTrayTool.Tests\MetaQuestTrayTool.Tests.csproj -c Release --no-build --no-restore --filter $filter --logger 'trx;LogFileName=elevated-bridge.trx' --results-directory $results
if ($LASTEXITCODE) { throw 'Elevated bridge acceptance failed.' }
```

The required result is three passed, zero skipped, zero failed. Keep the TRX.

## Real PC with suitable hardware

1. For **SEC-015**, run the candidate on a test PC with the appropriate driver and runtime. Outside a game session, use the tray to verify the OVRService startup setting and switch a power plan, restoring their initial selections. Read a GPU sample in Performance where the supported NVIDIA driver utility is present. The disposable Setup upgrade or uninstall above also covers the installer portion of the path check. Record the actual outcomes and hardware.
2. For **HW-037**, use the existing [resource procedure](../RESOURCE-EFFICIENCY.md#measurement-procedure) on the installed candidate. Sample the tray with Recovery closed for 30 minutes at idle, then in a real active PCVR session. Verify no Recovery process during normal operation. During the desktop checks, perform repeated open/close cycles and verify the module clears each time. Follow the remaining [HW-037 telemetry cases](HARDWARE-ACCEPTANCE.md#hw-037--module-lifecycle-and-idle-resources-p2) for collector sharing, benchmarks, support bundle state and shutdown.

   ```powershell
   .\scripts\Measure-TrayResources.ps1 -ProcessName MetaQuestTrayTool,MetaQuestTrayTool.Overlay,MetaQuestTrayTool.Recovery -DurationSeconds 1800 -IntervalSeconds 5 -OutputCsv .\artifacts\hw037-idle.csv
   ```

   Use `hw037-active-pcvr.csv` for the separate session. The sampler measures PIDs present when it starts, so verify the Recovery process independently before, during and after the sample using the process command above.
3. With a real PCVR session, run Recovery Center diagnostics and close the companion. Confirm the headset session and game continue. Use the existing **Bridge Control** to verify the disruptive OVRService stop/restart controls are blocked. Live REC-001 stays disabled. A future approved recovery procedure needs its own fail-closed PCVR and service-interlock test.

## Release decisions

- **Internal installation** is limited to the disposable acceptance environment.
- **Diagnostics-only Experimental** remains pending installed launch, mixed-integrity and privileged bridge checks, upgrade and uninstall, and measured PCVR impact for this candidate. The final release package has its own smoke checks and approval. These gates are independent of live REC-001 investigation.
- **Live REC-001** requires its own approved procedure and safety evidence. [Retained original and approval requirements](../investigations/2026-12-05-rec001-retained-original.md)
