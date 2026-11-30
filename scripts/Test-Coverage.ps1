param(
    [string] $ResultsDirectory = 'artifacts/coverage',
    [double] $MinimumLinePercent = 8,
    # Assemblies the report must contain. Coverlet skips a module it cannot instrument with only a diagnostic message,
    # and the floor would then silently measure the remaining assemblies.
    [string[]] $RequiredPackages = @('MetaQuestTrayTool')
)
$ErrorActionPreference = 'Stop'
$reports = @(Get-ChildItem -LiteralPath $ResultsDirectory -Filter coverage.cobertura.xml -Recurse)
if ($reports.Count -eq 0) { throw 'No coverage report was produced.' }
$report = $reports | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
[xml]$coverage = Get-Content -LiteralPath $report.FullName -Raw
$percent = [double]::Parse($coverage.coverage.'line-rate', [Globalization.CultureInfo]::InvariantCulture) * 100
$packages = @($coverage.coverage.packages.package | ForEach-Object { $_.name })
"Line coverage: $($percent.ToString('F2'))% (minimum $MinimumLinePercent%)"
"Assemblies measured: $($packages -join ', ')"
"Coverage report: $($report.FullName)"
$missing = @($RequiredPackages | Where-Object { $packages -notcontains $_ })
if ($missing.Count -gt 0) {
    throw "Coverage did not measure $($missing -join ', '): coverlet could not instrument it. Run the tests with --diag and look for 'Unable to instrument module'."
}
if ($percent -lt $MinimumLinePercent) { throw 'Line coverage fell below the baseline floor.' }
