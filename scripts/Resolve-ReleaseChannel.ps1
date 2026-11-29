#Requires -Version 5.1
<#
.SYNOPSIS
  Classifies a release tag or version for the three-tier release system and refuses anything unsupported.

.DESCRIPTION
  The single definition of the release-tag rules used by the Release workflow, build-installer.ps1 and
  Set-ReleaseVersion.ps1. It matches src/MetaQuestTrayTool/Services/Updates/ReleaseVersion.cs (the in-app
  updater) and docs/RELEASE-CHANNELS.md:

    Stable        vX.Y.Z                  branch main          GitHub release, not prerelease, may be Latest
    Beta          vX.Y.Z-beta.N           branch beta          GitHub prerelease, never Latest
    Experimental  vX.Y.Z-experimental.N   branch experimental  GitHub prerelease, never Latest

  Numbers have no leading zeros; N starts at 1. Any other suffix (alpha, rc, preview, upper case, build
  metadata) is refused, so it can never be published into a channel.

.OUTPUTS
  PSCustomObject with Version, Tag, Channel, Branch, BaseVersion, FileVersion, Iteration, Prerelease,
  MakeLatest, InstallerName and ChecksumName.

.EXAMPLE
  .\scripts\Resolve-ReleaseChannel.ps1 -Tag v1.3.0-beta.1
  .\scripts\Resolve-ReleaseChannel.ps1 -Version 1.3.0
#>
[CmdletBinding(DefaultParameterSetName = 'Tag')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Tag')]
    [string] $Tag,

    [Parameter(Mandatory = $true, ParameterSetName = 'Version')]
    [string] $Version
)

$ErrorActionPreference = 'Stop'

if ($PSCmdlet.ParameterSetName -eq 'Tag') {
    if ($null -eq $Tag -or $Tag.Length -lt 2 -or $Tag[0] -cne 'v') {
        throw "Release tag '$Tag' must be a lower-case 'v' followed by the version (v1.3.0, v1.3.0-beta.1, v1.3.0-experimental.1)."
    }

    $text = $Tag.Substring(1)
}
else {
    $text = $Version
}

# \z rather than $: $ would also accept a trailing newline.
$number = '(0|[1-9][0-9]{0,8})'
$pattern = "^$number\.$number\.$number(?:-(beta|experimental)\.([1-9][0-9]{0,8}))?\z"
if ($null -eq $text -or $text -cnotmatch $pattern) {
    throw ("'$text' is not a supported release version. Use X.Y.Z (Stable), X.Y.Z-beta.N (Beta) or " +
        "X.Y.Z-experimental.N (Experimental) with no leading zeros and N >= 1. Other labels (alpha, rc, preview) are not channels.")
}

$major = [int] $Matches[1]
$minor = [int] $Matches[2]
$patch = [int] $Matches[3]
if ($major -gt 65534 -or $minor -gt 65534 -or $patch -gt 65534) {
    throw "'$text' has a number above 65534, which a Windows file version cannot hold."
}

$label = $Matches[4]
$iteration = 0
switch ($label) {
    'beta' {
        $channel = 'Beta'
        $branch = 'beta'
        $iteration = [int] $Matches[5]
    }
    'experimental' {
        $channel = 'Experimental'
        $branch = 'experimental'
        $iteration = [int] $Matches[5]
    }
    default {
        $channel = 'Stable'
        $branch = 'main'
    }
}

$prerelease = $channel -ne 'Stable'
$installer = "MetaQuestTrayTool-Setup-$text.exe"
[pscustomobject]@{
    Version       = $text
    Tag           = "v$text"
    Channel       = $channel
    Branch        = $branch
    BaseVersion   = "$major.$minor.$patch"
    FileVersion   = "$major.$minor.$patch.0"
    Iteration     = $iteration
    Prerelease    = $prerelease
    # Only a Stable release may become GitHub's Latest release; the v1.1.37 - v1.2.2 updaters read only Latest.
    MakeLatest    = -not $prerelease
    InstallerName = $installer
    ChecksumName  = "$installer.sha256.txt"
}
