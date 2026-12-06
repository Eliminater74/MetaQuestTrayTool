#Requires -Version 5.1
<#
.SYNOPSIS
  The one build and packaging script for every channel: publishes Meta Quest Tray Tool (self-contained win-x64,
  optimized Release build) and compiles the Inno Setup installer and its SHA-256 checksum.

.DESCRIPTION
  Stable, Beta and Experimental are distribution channels, not compiler configurations: every installer is an
  optimized Release build. The channel comes from the version (X.Y.Z, X.Y.Z-beta.N, X.Y.Z-experimental.N, see
  scripts\Resolve-ReleaseChannel.ps1); -Channel, when given, must agree with it.

  Official build (-OfficialRelease, used by the Release workflow; requires -Channel):
    - version = Directory.Build.props (AssemblyVersion / FileVersion = X.Y.Z.0)
    - run from the channel's branch (Stable: main, Beta: beta, Experimental: experimental), or a detached commit
      that is reachable from origin/<that branch> (the Release workflow's tag checkout)
    - clean working tree (no uncommitted or untracked files)
    - output: publish\<channel>\ and dist\<channel>\MetaQuestTrayTool-Setup-<version>.exe (+ .sha256.txt)

  Development build (default): any branch, uncommitted changes allowed, -Version may override the version for
  packaging tests without editing Directory.Build.props. The product version carries build metadata
  (<version>+dev.<branch>.<commit>[.dirty]), Setup says "(development build)", and the output is
  publish\development\<channel>\ and dist\development\MetaQuestTrayTool-Setup-<version>-dev.exe.

  Private candidate (-PrivateCandidate): clean experimental branch, Release, version from Directory.Build.props,
  and .NET SDK 8.0.428 or newer in the 8.0.4xx feature band for the final .NET 8 runtime security patches.
  Publishes a fresh payload with +private.<commit> metadata and a uniquely named installer under dist\private.

  Every build starts from an empty publish folder of its own, so channels and development builds never mix files,
  and the existing dist\*.exe installers and other publish folders are not touched. -OutputRoot moves publish\ and
  dist\ elsewhere (isolated test builds). -PlanOnly validates everything and prints the plan as JSON without
  building. Installers are not code-signed.

.EXAMPLE
  .\scripts\build-installer.ps1 -Channel Stable -OfficialRelease           # Release workflow, on main
  .\scripts\build-installer.ps1 -Channel Beta -OfficialRelease             # Release workflow, on beta
  .\scripts\build-installer.ps1 -Channel Experimental -OfficialRelease     # Release workflow, on experimental
  .\scripts\build-installer.ps1                                            # development build of the props version
  .\scripts\build-installer.ps1 -Version 1.3.0-beta.1 -OutputRoot artifacts\packaging-test   # test packaging
#>
[CmdletBinding()]
param(
    [ValidateSet('', 'Stable', 'Beta', 'Experimental')]
    [string] $Channel = "",

    [string] $Version = "",

    # Release workflow only: official build (no build metadata, canonical installer name, strict checks).
    [switch] $OfficialRelease,

    # Local owner testing only. Uses the checked-in Experimental version and a fresh publish directory.
    [switch] $PrivateCandidate,

    # Development builds only. Default: dev.<branch>.<short commit>[.dirty]
    [string] $DevelopmentBuildLabel = "",

    # Folder that receives publish\ and dist\ (default: the repository root).
    [string] $OutputRoot = "",

    [switch] $SkipPublish,

    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = "Release",

    # Validate and print the build plan as JSON; build nothing.
    [switch] $PlanOnly,

    # Test hooks, accepted only with -PlanOnly: pretend to be on this branch / commit / state.
    [string] $AssumeBranch = "",
    [string[]] $AssumeReachableFrom = @(),
    [string] $AssumeCommit = "",
    [switch] $AssumeDirty,
    [switch] $AssumeClean
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $PlanOnly -and ($AssumeBranch -or $AssumeReachableFrom.Count -gt 0 -or $AssumeCommit -or $AssumeDirty -or $AssumeClean)) {
    throw "The -Assume* parameters are test hooks and are accepted only with -PlanOnly."
}

function Get-PropsValue([string] $name) {
    [xml] $xml = Get-Content (Join-Path $root "Directory.Build.props")
    $node = $xml.SelectSingleNode("//$name")
    if ($node -and $node.InnerText.Trim()) { return $node.InnerText.Trim() }
    return ""
}

function Invoke-Git([string[]] $arguments) {
    $output = & git -C $root @arguments 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return ($output | Out-String).Trim()
}

function Find-ISCC {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($path in $candidates) {
        if (Test-Path $path) { return $path }
    }
    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

function Copy-PackageNotices([string] $destination) {
    New-Item -ItemType Directory -Path $destination | Out-Null
    $copied = @{}
    foreach ($project in 'MetaQuestTrayTool', 'MetaQuestTrayTool.Overlay', 'MetaQuestTrayTool.Recovery') {
        $assets = Get-Content -LiteralPath (Join-Path $root "src\$project\obj\project.assets.json") -Raw | ConvertFrom-Json
        $packages = @($assets.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' } |
            ForEach-Object { $_.Value.path })
        foreach ($framework in $assets.project.frameworks.PSObject.Properties) {
            foreach ($download in $framework.Value.downloadDependencies) {
                if ($download.name -match '^Microsoft\.(NETCore|WindowsDesktop)\.App\.Runtime\.win-x64$|^Microsoft\.Windows\.SDK\.NET\.Ref$') {
                    $version = ($download.version -split ',')[0].TrimStart('[')
                    $packages += ("$($download.name)/$version").ToLowerInvariant()
                }
            }
        }
        foreach ($package in $packages | Select-Object -Unique) {
            if ($copied.ContainsKey($package)) { continue }
            foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
                $packageDir = Join-Path $folder $package
                if (-not (Test-Path -LiteralPath $packageDir -PathType Container)) { continue }
                $name = $package.Replace('/', '-')
                foreach ($notice in Get-ChildItem -LiteralPath $packageDir -File | Where-Object {
                    $_.Name -match '^(license|third-party-notices)(\.(txt|md))?$'
                }) {
                    Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $destination "$name-$($notice.Name)")
                    $copied[$package] = $true
                }
                break
            }
        }
    }
    foreach ($requiredPackage in 'microsoft.netcore.app.runtime.win-x64', 'microsoft.windowsdesktop.app.runtime.win-x64', 'naudio') {
        if (-not ($copied.Keys -like "$requiredPackage/*")) {
            throw "No license notice was found in the restored $requiredPackage package."
        }
    }
}

# ---- Version and channel ---------------------------------------------------------------------------------
$propsVersion = Get-PropsValue "Version"
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = $propsVersion
}

# Stable, Beta or Experimental only; anything else (rc, alpha, leading zeros, N = 0) throws here.
$release = & (Join-Path $PSScriptRoot "Resolve-ReleaseChannel.ps1") -Version $Version
if ($Channel -and $Channel -ne $release.Channel) {
    throw "Channel $Channel does not match version $Version, which is a $($release.Channel) version."
}

$fileVersion = $release.FileVersion
$channelFolder = $release.Channel.ToLowerInvariant()

# ---- Repository state ------------------------------------------------------------------------------------
$branch = if ($PlanOnly -and $AssumeBranch) { $AssumeBranch } else { Invoke-Git @('rev-parse', '--abbrev-ref', 'HEAD') }
$commit = if ($PlanOnly -and $AssumeCommit) { $AssumeCommit } else { Invoke-Git @('rev-parse', '--short=7', 'HEAD') }
$sourceCommit = if ($PlanOnly -and $AssumeCommit) { $AssumeCommit } else { Invoke-Git @('rev-parse', 'HEAD') }
if ($PlanOnly -and ($AssumeDirty -or $AssumeClean)) {
    $dirty = [bool] $AssumeDirty
}
else {
    $status = Invoke-Git @('status', '--porcelain', '--untracked-files=normal')
    $dirty = ($null -eq $status) -or ($status.Length -gt 0)
}

function Test-ReachableFrom([string] $target) {
    if ($PlanOnly -and ($AssumeBranch -or $AssumeReachableFrom.Count -gt 0)) {
        return $AssumeReachableFrom -contains $target
    }
    & git -C $root rev-parse --verify --quiet "refs/remotes/origin/$target" 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { return $false }
    & git -C $root merge-base --is-ancestor HEAD "refs/remotes/origin/$target" 2>$null
    return $LASTEXITCODE -eq 0
}

if ($PrivateCandidate) {
    if ($OfficialRelease -or $SkipPublish -or $DevelopmentBuildLabel -or $Configuration -ne 'Release') {
        throw '-PrivateCandidate requires a fresh Release publish and its own build label. It cannot be an official release.'
    }
    if ($branch -cne 'experimental' -or $dirty -or $commit -notmatch '^[0-9a-f]{7,40}\z') {
        throw '-PrivateCandidate requires a clean experimental checkout with a committed source revision.'
    }
    if ($Version -cne $propsVersion -or $release.Channel -ne 'Experimental') {
        throw '-PrivateCandidate requires the Experimental version checked into Directory.Build.props.'
    }
    foreach ($numeric in 'AssemblyVersion', 'FileVersion') {
        if ((Get-PropsValue $numeric) -ne $fileVersion) {
            throw "Directory.Build.props $numeric must be $fileVersion for version $Version."
        }
    }
    $kind = 'private'
    $label = "private.$commit"
    $expectedProductVersion = "$Version+$label"
    $setupSuffix = "-$label"
    $folder = Join-Path 'private' $commit
}
elseif ($OfficialRelease) {
    if (-not $Channel) {
        throw "-OfficialRelease requires -Channel (Stable, Beta or Experimental) as an explicit cross-check."
    }
    if ($Configuration -ne "Release") {
        throw "Official installers are optimized Release builds; -Configuration $Configuration is not allowed."
    }
    if ($Version -cne $propsVersion) {
        throw "Official version $Version must equal Directory.Build.props Version $propsVersion (use scripts\Set-ReleaseVersion.ps1)."
    }
    foreach ($numeric in "AssemblyVersion", "FileVersion") {
        if ((Get-PropsValue $numeric) -ne $fileVersion) {
            throw "Directory.Build.props $numeric must be $fileVersion for version $Version (use scripts\Set-ReleaseVersion.ps1)."
        }
    }
    if ($null -eq $branch -or $null -eq $commit) {
        throw "Official builds need a Git checkout (branch and commit could not be read)."
    }
    $onBranch = $branch -ceq $release.Branch
    if (-not $onBranch -and -not ($branch -eq 'HEAD' -and (Test-ReachableFrom $release.Branch))) {
        throw "A $($release.Channel) release must be built from branch '$($release.Branch)' (or a tag commit reachable from origin/$($release.Branch)); the current branch is '$branch'."
    }
    if ($dirty) {
        throw "Official builds need a clean working tree: commit or remove the uncommitted / untracked changes first (git status)."
    }
    if ($DevelopmentBuildLabel) {
        throw "-DevelopmentBuildLabel is for development builds; official builds carry no build metadata."
    }
    $kind = "official"
    $label = ""
    $expectedProductVersion = $Version
    $setupSuffix = ""
    $folder = $channelFolder
}
else {
    if (-not $DevelopmentBuildLabel) {
        $slug = if ($branch) { ($branch -replace '[^0-9A-Za-z-]', '-').Trim('-') } else { "" }
        $parts = @("dev")
        if ($slug) { $parts += $slug }
        if ($commit) { $parts += $commit }
        if ($dirty) { $parts += "dirty" }
        $DevelopmentBuildLabel = ($parts -join '.')
    }
    if ($DevelopmentBuildLabel -notmatch '^[0-9A-Za-z][0-9A-Za-z.-]{0,63}\z' -or $DevelopmentBuildLabel -match '\.\.') {
        throw "DevelopmentBuildLabel may contain only letters, digits, single dots and hyphens (64 characters at most)."
    }
    $kind = "development"
    $label = $DevelopmentBuildLabel
    $expectedProductVersion = "$Version+$DevelopmentBuildLabel"
    $setupSuffix = "-dev"
    $folder = Join-Path "development" $channelFolder
}

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = $root
}
$OutputRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)
$publishDir = Join-Path $OutputRoot (Join-Path "publish" $folder)
$distFolder = if ($OfficialRelease) { $channelFolder } else { $kind }
$distDir = Join-Path $OutputRoot (Join-Path "dist" $distFolder)
$notesDir = Join-Path $OutputRoot (Join-Path "artifacts\installer-notes" $folder)
$setupName = "MetaQuestTrayTool-Setup-$Version$setupSuffix.exe"
$setup = Join-Path $distDir $setupName
$checksumPath = "$setup.sha256.txt"

$plan = [pscustomobject]@{
    Kind                   = $kind
    Channel                = $release.Channel
    Version                = $Version
    FileVersion            = $fileVersion
    ProductVersion         = $expectedProductVersion
    DevelopmentBuildLabel  = $label
    Configuration          = $Configuration
    Branch                 = $branch
    Commit                 = $commit
    SourceCommit           = $sourceCommit
    Dirty                  = $dirty
    PublishDir             = $publishDir
    DistDir                = $distDir
    InstallerName          = $setupName
    ChecksumName           = "$setupName.sha256.txt"
    WhatsNewFile           = Join-Path $notesDir "WHATSNEW.txt"
}

if ($PlanOnly) {
    $plan | ConvertTo-Json -Compress
    return
}

if ($PrivateCandidate -and ((Test-Path -LiteralPath $publishDir) -or (Test-Path -LiteralPath $setup) -or
        (Test-Path -LiteralPath $checksumPath))) {
    throw 'The private build output already exists. Use a fresh -OutputRoot to preserve the existing files.'
}
if ($PrivateCandidate) {
    $sdkVersion = & dotnet --version
    if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^8\.0\.4\d{2}$' -or
        [version]$sdkVersion -lt [version]'8.0.428') {
        throw 'The private build requires .NET SDK 8.0.428 or later in the 8.0.4xx feature band.'
    }
}

Write-Host "Meta Quest Tray Tool installer build" -ForegroundColor Cyan
Write-Host "  Version : $Version ($($release.Channel) channel, $kind build, $Configuration)"
Write-Host "  Product : $expectedProductVersion"
Write-Host "  Source  : $branch @ $commit$(if ($dirty) { ' (uncommitted changes)' })"
Write-Host "  Publish : $publishDir"
Write-Host "  Output  : $setup"
Write-Host ""

# ---- Publish ---------------------------------------------------------------------------------------------
$csproj = Join-Path $root "src\MetaQuestTrayTool\MetaQuestTrayTool.csproj"
if (-not $SkipPublish) {
    Write-Host "Publishing self-contained win-x64 ($Configuration)..." -ForegroundColor Yellow
    if ($PrivateCandidate) {
        New-Item -ItemType Directory -Path $publishDir | Out-Null
    }
    else {
        if (Test-Path -LiteralPath $publishDir) {
            Remove-Item -LiteralPath $publishDir -Recurse -Force
        }
        New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
    }

    & dotnet restore $csproj -r win-x64 --locked-mode
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet restore failed with exit code $LASTEXITCODE"
    }

    $official = if ($kind -eq "official") { "true" } else { "false" }
    $publishArgs = @(
        $csproj,
        "-c", $Configuration,
        "-r", "win-x64",
        "--self-contained", "true",
        "--no-restore",
        "-p:PublishReadyToRun=true",
        "-p:DebugType=None",
        "-p:DebugSymbols=false",
        "-p:Version=$Version",
        "-p:AssemblyVersion=$fileVersion",
        "-p:FileVersion=$fileVersion",
        "-p:OfficialRelease=$official",
        "-o", $publishDir
    )
    if (-not $OfficialRelease) {
        $publishArgs += "-p:DevelopmentBuildLabel=$label"
    }
    & dotnet publish @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
    # Bind the supported shutdown protocol to this exact installed executable. A rollback can leave unrelated files.
    $trayHash = (Get-FileHash -LiteralPath (Join-Path $publishDir 'MetaQuestTrayTool.exe') -Algorithm SHA256).Hash
    Set-Content -LiteralPath (Join-Path $publishDir 'shutdown-protocol.txt') -Value $trayHash -Encoding ascii

    if ($PrivateCandidate) {
        $privateDocs = Join-Path $publishDir 'docs'
        New-Item -ItemType Directory -Path $privateDocs | Out-Null
        Copy-Item -LiteralPath (Join-Path $root 'docs\PRIVATE-OWNER-TESTING.md'), (Join-Path $root 'CHANGELOG.md') -Destination $privateDocs
        Copy-Item -LiteralPath (Join-Path $root 'LICENSE.txt') -Destination $publishDir
        Copy-PackageNotices (Join-Path $privateDocs 'licenses')
    }

    Write-Host "Publish OK." -ForegroundColor Green
}
elseif (-not (Test-Path (Join-Path $publishDir "MetaQuestTrayTool.exe"))) {
    throw "SkipPublish set but $publishDir has no publish output. Run without -SkipPublish first."
}
else {
    Write-Host "Skipping publish (using $publishDir; its versions are checked next)." -ForegroundColor DarkYellow
}

# ---- What gets packaged ----------------------------------------------------------------------------------
$requiredFiles = @(
    "MetaQuestTrayTool.exe", "overlay\MetaQuestTrayTool.Overlay.exe", "recovery\MetaQuestTrayTool.Recovery.exe",
    'shutdown-protocol.txt',
    'MetaQuestTrayTool.Bridge.dll', 'platform-tools\adb.exe', 'platform-tools\AdbWinApi.dll',
    'platform-tools\AdbWinUsbApi.dll', 'platform-tools\libwinpthread-1.dll', 'platform-tools\NOTICE.txt',
    'overlay\THIRD-PARTY-NOTICES.txt', 'overlay\Vortice.Direct3D11.dll', 'overlay\Vortice.D3DCompiler.dll',
    'overlay\WinRT.Runtime.dll', 'recovery\LICENSE.txt'
)
foreach ($prefix in 'MetaQuestTrayTool', 'overlay\MetaQuestTrayTool.Overlay', 'recovery\MetaQuestTrayTool.Recovery') {
    foreach ($extension in '.dll', '.deps.json', '.runtimeconfig.json') {
        $requiredFiles += "$prefix$extension"
    }
    $runtimeDir = Split-Path -Parent $prefix
    foreach ($runtimeFile in 'hostfxr.dll', 'hostpolicy.dll', 'coreclr.dll') {
        $requiredFiles += if ($runtimeDir) { "$runtimeDir\$runtimeFile" } else { $runtimeFile }
    }
}
if ($PrivateCandidate) {
    $requiredFiles += 'LICENSE.txt', 'docs\PRIVATE-OWNER-TESTING.md', 'docs\CHANGELOG.md'
}
foreach ($required in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $publishDir $required) -PathType Leaf)) {
        throw "Publish output is missing $required."
    }
}
if (Get-ChildItem -LiteralPath $publishDir -Filter "MetaQuestTrayTool.Recovery.*" -File) {
    throw "Recovery Center files must be packaged inside the recovery subdirectory."
}

# The tray and its companions must carry exactly this version and build kind.
foreach ($binary in "MetaQuestTrayTool.exe", "overlay\MetaQuestTrayTool.Overlay.exe", "recovery\MetaQuestTrayTool.Recovery.exe") {
    $info = (Get-Item (Join-Path $publishDir $binary)).VersionInfo
    if ($info.ProductVersion -cne $expectedProductVersion) {
        throw "$binary product version is '$($info.ProductVersion)', expected '$expectedProductVersion'. Publish again without -SkipPublish."
    }
    if ($info.FileVersion -ne $fileVersion) {
        throw "$binary file version is '$($info.FileVersion)', expected '$fileVersion'."
    }
}

$unexpected = @(Get-ChildItem $publishDir -Recurse -File | Where-Object { $_.Extension -in '.pdb', '.iss' -or $_.Name -like 'MetaQuestTrayTool-Setup-*' })
if ($unexpected.Count -gt 0) {
    throw "Publish output contains files that must not ship: $(($unexpected | Select-Object -First 5 | ForEach-Object Name) -join ', ')"
}
Write-Host "Package check OK: product version $expectedProductVersion, file version $fileVersion, no symbols." -ForegroundColor Green

$iscc = Find-ISCC
if (-not $iscc) {
    Write-Host ""
    Write-Host "Inno Setup 6 was not found." -ForegroundColor Red
    Write-Host "Install it, then re-run this script:" -ForegroundColor Yellow
    Write-Host '  winget install --id JRSoftware.InnoSetup -e'
    Write-Host '  # or: choco install innosetup -y'
    Write-Host ""
    Write-Host "Publish folder is ready at: $publishDir"
    exit 2
}

# ---- Installer -------------------------------------------------------------------------------------------
Write-Host "Compiling installer with Inno Setup..." -ForegroundColor Yellow
New-Item -ItemType Directory -Path $distDir -Force | Out-Null
if (-not $PrivateCandidate) {
    if (Test-Path -LiteralPath $setup) { Remove-Item -LiteralPath $setup -Force }
    if (Test-Path -LiteralPath $checksumPath) { Remove-Item -LiteralPath $checksumPath -Force }
}

# Setup's "What's new" page: the same generator as the GitHub release notes, for exactly this version.
$notesArgs = @{ Version = $Version; Format = 'PlainText'; OutFile = $plan.WhatsNewFile; Branch = $release.Branch }
if (-not $OfficialRelease) { $notesArgs.Development = $true }
& (Join-Path $PSScriptRoot "New-ReleaseNotes.ps1") @notesArgs
if ($PrivateCandidate) {
    $notes = Get-Content -LiteralPath $plan.WhatsNewFile -Raw -Encoding utf8
    Set-Content -LiteralPath $plan.WhatsNewFile -Value "Private owner testing build $expectedProductVersion.`r`nSource: $sourceCommit`r`n`r`n$notes" -Encoding utf8
}

$iss = Join-Path $root "installer\MetaQuestTrayTool.iss"
$isccArgs = @(
    "/DMyAppVersion=$Version",
    "/DMyAppFileVersion=$fileVersion",
    "/DMyAppChannel=$($release.Channel)",
    "/DPublishDir=$publishDir",
    "/DSetupOutputDir=$distDir",
    "/DWhatsNewFile=$($plan.WhatsNewFile)"
)
if ($PrivateCandidate) {
    $isccArgs += "/DMyAppPrivateLabel=$label"
}
elseif ($kind -eq "development") {
    $isccArgs += "/DMyAppDevelopmentBuild=1"
}
& $iscc @isccArgs $iss
if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed with exit code $LASTEXITCODE"
}

if (-not (Test-Path $setup)) {
    throw "Expected installer not found: $setup"
}

# Inno Setup pads its version strings, so compare the numeric parts. Checked before the checksum is written, so a
# rejected installer never gets a checksum file.
$setupInfo = (Get-Item $setup).VersionInfo
$setupFileVersion = "$($setupInfo.FileMajorPart).$($setupInfo.FileMinorPart).$($setupInfo.FileBuildPart).$($setupInfo.FilePrivatePart)"
if ($setupFileVersion -ne $fileVersion) {
    Remove-Item $setup -Force
    throw "Setup file version is '$setupFileVersion', expected '$fileVersion'; the installer was removed."
}

$expectedSetupProduct = if ($kind -eq "official") { $Version } else { "$Version+dev" }
if ($PrivateCandidate) { $expectedSetupProduct = $expectedProductVersion }
if ($setupInfo.ProductVersion.Trim() -cne $expectedSetupProduct) {
    Remove-Item $setup -Force
    throw "Setup product version is '$($setupInfo.ProductVersion.Trim())', expected '$expectedSetupProduct'; the installer was removed."
}

$hash = Get-FileHash -Path $setup -Algorithm SHA256
Set-Content -Path $checksumPath -Value "$($hash.Hash)  $setupName" -Encoding ascii

$sizeMb = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host ""
Write-Host "Installer ready ($($release.Channel), $kind build):" -ForegroundColor Green
Write-Host "  $setup ($sizeMb MB)"
Write-Host "  SHA256: $($hash.Hash)"
Write-Host "  Checksum: $checksumPath"
Write-Host ""
if ($PrivateCandidate) {
    Write-Host "Private owner testing candidate. Keep this installer and checksum local." -ForegroundColor DarkYellow
}
elseif ($kind -eq "development") {
    Write-Host "This is a development installer (-dev). Only the Release workflow builds official installers." -ForegroundColor DarkYellow
}
Write-Host "Installers are not code-signed: the SHA-256 checksum proves integrity, not who published the file."
