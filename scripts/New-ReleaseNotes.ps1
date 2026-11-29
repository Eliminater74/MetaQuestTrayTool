#Requires -Version 5.1
<#
.SYNOPSIS
  Builds the release notes for one version: the GitHub release body (Markdown) or Setup's "What's new" page
  (plain text). The one implementation behind both, so the installer and the release always say the same thing.

.DESCRIPTION
  The notes come from the "## [<version>]" section of CHANGELOG.md in the commit being built (one authoritative
  changelog per branch; each version has its own section, so another version's or another channel's notes cannot be
  picked up). The channel comes from the version (scripts\Resolve-ReleaseChannel.ps1).

  Beta and Experimental sections must contain a "### Known issues" heading (it may say "None known"), so
  prerelease notes always show what is unfinished or not yet hardware-validated. Prerelease notes get a notice that
  they are prereleases and how to return to Stable; development builds get a notice that they are not releases.

.EXAMPLE
  .\scripts\New-ReleaseNotes.ps1 -Version 1.3.0-beta.1 -Format Markdown -Sha256 <hash> -Branch beta -OutFile notes.md
  .\scripts\New-ReleaseNotes.ps1 -Version 1.3.0-beta.1 -Format PlainText -OutFile WHATSNEW.txt
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Version,

    [ValidateSet('Markdown', 'PlainText')]
    [string] $Format = 'Markdown',

    [string] $ChangelogPath = "",

    # SHA-256 of the installer, shown in the Markdown body.
    [string] $Sha256 = "",

    # Branch whose CHANGELOG.md the "full history" link points to (defaults to the channel's branch).
    [string] $Branch = "",

    # Notes for a development (unofficial) build: adds a notice instead of release wording.
    [switch] $Development,

    [string] $OutFile = ""
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ChangelogPath)) {
    $ChangelogPath = Join-Path $root 'CHANGELOG.md'
}

$info = & (Join-Path $PSScriptRoot 'Resolve-ReleaseChannel.ps1') -Version $Version
if ([string]::IsNullOrWhiteSpace($Branch)) {
    $Branch = $info.Branch
}

if ($Branch -notmatch '^[0-9A-Za-z][0-9A-Za-z._/-]{0,100}\z') {
    throw "Branch name '$Branch' is not valid."
}

$extract = Join-Path $PSScriptRoot 'Extract-Changelog.ps1'
# Releases use exactly their own version's section. A development build is built from unreleased work, so it uses
# the [Unreleased] section when there is one (and its version's section otherwise).
$sectionName = $info.Version
if ($Development -and (Get-Content -LiteralPath $ChangelogPath -Encoding utf8 | Where-Object { $_ -match '^## \[Unreleased\]' })) {
    $sectionName = 'Unreleased'
}

$markdownSection = (& $extract -Version $sectionName -ChangelogPath $ChangelogPath) -join [Environment]::NewLine
if ($info.Prerelease -and -not $Development -and $markdownSection -notmatch '(?im)^###\s+Known issues\s*$') {
    throw "The CHANGELOG section for $($info.Version) needs a '### Known issues' heading: $($info.Channel) notes must list what is unfinished or not yet validated (write 'None known.' if there is nothing)."
}

if ($Format -eq 'PlainText') {
    $section = (& $extract -Version $sectionName -ChangelogPath $ChangelogPath -PlainText) -join [Environment]::NewLine
}
else {
    $section = $markdownSection
}

$history = "https://github.com/Eliminater74/MetaQuestTrayTool/blob/$Branch/CHANGELOG.md"
$channelText = switch ($info.Channel) {
    'Beta' { 'Beta builds contain completed features that are still being validated by the community and may have unresolved issues.' }
    'Experimental' { 'Experimental builds contain early implementations that may be incomplete, unstable or changed before release.' }
    default { '' }
}

# Non-ASCII characters are built from code points: Windows PowerShell 5.1 reads a script without a BOM as ANSI.
$dash = [char]0x2014
$arrow = [char]0x2192
$lines = New-Object System.Collections.Generic.List[string]
if ($Format -eq 'Markdown') {
    $lines.Add("## Meta Quest Tray Tool $($info.Version) $dash $($info.Channel)")
    $lines.Add('')
    if ($Development) {
        $lines.Add("> **Development build $dash not an official release.**")
        $lines.Add('')
    }
    if ($info.Prerelease) {
        $offered = if ($info.Channel -eq 'Beta') { 'Beta or Experimental' } else { 'Experimental' }
        $lines.Add("> **$($info.Channel) prerelease $dash not for ordinary users.** Built from the ``$($info.Branch)`` branch for testing. $channelText Only installs that chose the $offered update channel are offered it in-app. It is never GitHub's Latest release; the current Stable release stays the recommended download. To return to Stable, choose **Tray Tool $arrow Update channel $arrow Stable (Recommended)**; your installed build stays until a newer Stable release is published.")
        $lines.Add('')
    }
    $lines.Add($section)
    $lines.Add('')
    $lines.Add('---')
    $lines.Add('')
    $lines.Add("**Windows Setup:** download ``$($info.InstallerName)``, run it, then launch from the Start Menu or system tray. It installs over an existing Meta Quest Tray Tool and keeps your settings and profiles.")
    $lines.Add('')
    $lines.Add('- Self-contained Windows x64 installer (includes .NET 8, no separate runtime install)')
    if (-not [string]::IsNullOrWhiteSpace($Sha256)) {
        if ($Sha256 -notmatch '^[0-9A-Fa-f]{64}\z') { throw 'Sha256 must be 64 hexadecimal characters.' }
        $lines.Add("- SHA-256: ``$Sha256`` (also in ``$($info.ChecksumName)``). The installer is not code-signed; the checksum proves the file is the one attached here, not who published it.")
    }
    $lines.Add('- Settings persist in `%AppData%\MetaQuestTrayTool\`')
    $lines.Add("- Full history: [CHANGELOG.md]($history)")
    $lines.Add('')
    $lines.Add('### Requirements')
    $lines.Add('- Windows 10 / 11 (64-bit)')
    $lines.Add('- Meta Quest PC app and/or SteamVR for the features you use')
}
else {
    $lines.Add("Meta Quest Tray Tool $($info.Version) ($($info.Channel)) - What's new")
    $lines.Add('')
    if ($Development) {
        $lines.Add('DEVELOPMENT BUILD - NOT AN OFFICIAL RELEASE. This installer was built outside the Release workflow for testing.')
        $lines.Add('')
    }
    if ($info.Prerelease) {
        $article = if ($info.Channel -eq 'Experimental') { 'AN' } else { 'A' }
        $lines.Add("THIS IS $article $($info.Channel.ToUpperInvariant()) PRERELEASE, NOT A STABLE RELEASE. $channelText")
        $lines.Add('It installs over your existing Meta Quest Tray Tool and keeps your settings and profiles. Your update channel is not changed by installing it. To return to Stable later, choose Tray Tool > Update channel > Stable (Recommended); this build stays until a newer Stable release is published.')
        $lines.Add('')
    }
    $lines.Add('Read these notes before installing. You can cancel Setup if you prefer to stay on your current version.')
    $lines.Add('')
    $lines.Add($section)
    $lines.Add('')
    $lines.Add("Full history: $history")
}

$text = ($lines -join [Environment]::NewLine).TrimEnd() + [Environment]::NewLine
if (-not [string]::IsNullOrWhiteSpace($OutFile)) {
    $dir = Split-Path -Parent $OutFile
    if ($dir -and -not (Test-Path $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    $outPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)
    # Inno Setup reads a UTF-8 text page only with a BOM; GitHub release bodies are plain UTF-8.
    $encoding = New-Object System.Text.UTF8Encoding -ArgumentList ($Format -eq 'PlainText')
    [System.IO.File]::WriteAllText($outPath, $text, $encoding)
}
else {
    Write-Output $text
}
