#Requires -Version 5.1
<#
.SYNOPSIS
  Sets the release version in Directory.Build.props, the project's only authoritative version source.

.DESCRIPTION
  Writes <Version> (with the channel label, e.g. 1.3.0-beta.1) and the numeric <AssemblyVersion> and
  <FileVersion> (1.3.0.0) together, after checking the version with Resolve-ReleaseChannel.ps1. By default it
  also refuses a version whose channel does not belong to the current branch (Stable on main or hotfix/*,
  Beta on beta, Experimental on experimental). It does not commit, tag or publish anything; releasing stays
  the owner's decision (docs/RELEASE-CHECKLIST.md).

.EXAMPLE
  .\scripts\Set-ReleaseVersion.ps1 -Version 1.3.0-beta.1
  .\scripts\Set-ReleaseVersion.ps1 -Version 1.2.3 -AllowBranchMismatch
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Version,

    [string] $PropsPath = "",

    [string] $Branch = "",

    [switch] $AllowBranchMismatch
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($PropsPath)) {
    $PropsPath = Join-Path $root 'Directory.Build.props'
}

$info = & (Join-Path $PSScriptRoot 'Resolve-ReleaseChannel.ps1') -Version $Version

if (-not $AllowBranchMismatch) {
    if ([string]::IsNullOrWhiteSpace($Branch)) {
        $Branch = (& git -C $root rev-parse --abbrev-ref HEAD 2>$null | Out-String).Trim()
    }

    $allowed = if ($info.Channel -eq 'Stable') { $Branch -eq 'main' -or $Branch -like 'hotfix/*' } else { $Branch -eq $info.Branch }
    if (-not $allowed) {
        throw "A $($info.Channel) version belongs on branch '$($info.Branch)'$(if ($info.Channel -eq 'Stable') { " (or a hotfix/* branch from main)" }), but the current branch is '$Branch'. Use -AllowBranchMismatch only if the owner asked for it."
    }
}

$text = [System.IO.File]::ReadAllText($PropsPath)
foreach ($name in 'Version', 'AssemblyVersion', 'FileVersion') {
    if ([regex]::Matches($text, "<$name>[^<]*</$name>").Count -ne 1) {
        throw "$PropsPath must contain exactly one <$name> element."
    }
}

$text = [regex]::Replace($text, '<Version>[^<]*</Version>', "<Version>$($info.Version)</Version>")
$text = [regex]::Replace($text, '<AssemblyVersion>[^<]*</AssemblyVersion>', "<AssemblyVersion>$($info.FileVersion)</AssemblyVersion>")
$text = [regex]::Replace($text, '<FileVersion>[^<]*</FileVersion>', "<FileVersion>$($info.FileVersion)</FileVersion>")
$utf8NoBom = New-Object System.Text.UTF8Encoding -ArgumentList $false
[System.IO.File]::WriteAllText($PropsPath, $text, $utf8NoBom)

Write-Host "Directory.Build.props: Version $($info.Version), AssemblyVersion/FileVersion $($info.FileVersion) ($($info.Channel), branch $($info.Branch))."
Write-Host "Next: add a '## [$($info.Version)] - <date>' section to CHANGELOG.md. Tagging and publishing need the owner's authorization."
$info
