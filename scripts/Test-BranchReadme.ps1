#Requires -Version 5.1
<#
.SYNOPSIS
  Checks that README.md names the branch it is on (Stable main, Beta beta, Experimental experimental).

.DESCRIPTION
  Each permanent branch's README starts with a channel banner between
    <!-- release-channel-banner: <branch> -->  and  <!-- /release-channel-banner -->
  Everything else in the README is shared. A promotion (experimental -> beta -> main) merges the source branch's
  README, so CI runs this check on pushes to, and pull requests into, main, beta and experimental: a promotion that
  would carry the Experimental banner into Beta or Stable fails until the target branch's banner is restored
  (docs/BRANCHING-STRATEGY.md). Other branches are not checked.

.EXAMPLE
  .\scripts\Test-BranchReadme.ps1 -Branch experimental
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [AllowEmptyString()]
    [string] $Branch,

    [string] $ReadmePath = ""
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ReadmePath)) {
    $ReadmePath = Join-Path (Split-Path -Parent $PSScriptRoot) 'README.md'
}

$permanent = @{ main = 'Stable'; beta = 'Beta'; experimental = 'Experimental' }
if (-not $permanent.ContainsKey($Branch)) {
    Write-Output "Branch '$Branch' is not a permanent branch; README banner not checked."
    return
}

$text = [System.IO.File]::ReadAllText($ReadmePath)
$starts = [regex]::Matches($text, '<!--\s*release-channel-banner:\s*([0-9A-Za-z-]+)\s*-->')
$ends = [regex]::Matches($text, '<!--\s*/release-channel-banner\s*-->')
if ($starts.Count -ne 1 -or $ends.Count -ne 1 -or $ends[0].Index -lt $starts[0].Index) {
    throw "README.md must contain exactly one '<!-- release-channel-banner: <branch> -->' ... '<!-- /release-channel-banner -->' block."
}

$named = $starts[0].Groups[1].Value
if ($named -cne $Branch) {
    throw "README.md carries the '$named' banner, but this is the '$Branch' branch ($($permanent[$Branch]) channel). Restore the $($permanent[$Branch]) banner after merging (docs/BRANCHING-STRATEGY.md)."
}

# The text between the markers (not the marker, which names the branch in lower case) must name the channel.
$bodyStart = $starts[0].Index + $starts[0].Length
$banner = $text.Substring($bodyStart, $ends[0].Index - $bodyStart)
if ($banner -cnotmatch [regex]::Escape($permanent[$Branch])) {
    throw "The '$Branch' banner in README.md does not mention the $($permanent[$Branch]) channel."
}

Write-Output "README.md banner matches the $Branch branch ($($permanent[$Branch]) channel)."
