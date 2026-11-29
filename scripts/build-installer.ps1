#Requires -Version 5.1
<#
.SYNOPSIS
  Publishes Meta Quest Tray Tool (self-contained win-x64) and builds the Inno Setup installer.

.DESCRIPTION
  The version comes from Directory.Build.props and must be a supported release version: X.Y.Z (Stable),
  X.Y.Z-beta.N (Beta) or X.Y.Z-experimental.N (Experimental) - see scripts\Resolve-ReleaseChannel.ps1.

  Without -OfficialRelease the result is a development build: the product version of every executable carries
  "+dev" (or -DevelopmentBuildLabel), the installer is named MetaQuestTrayTool-Setup-<version>-dev.exe, and Setup
  shows "(development build)", so it cannot pass for a published installer. Only the Release workflow passes
  -OfficialRelease (docs/RELEASE-CHECKLIST.md).

.EXAMPLE
  .\scripts\build-installer.ps1
  .\scripts\build-installer.ps1 -DevelopmentBuildLabel dev.experimental.abc1234
#>
[CmdletBinding()]
param(
    [string] $Version = "",
    [switch] $SkipPublish,
    [string] $Configuration = "Release",
    # Release workflow only: official build (no build metadata, canonical installer name).
    [switch] $OfficialRelease,
    [string] $DevelopmentBuildLabel = "dev"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Get-ProjectVersion {
    $props = Join-Path $root "Directory.Build.props"
    if (-not (Test-Path $props)) { return "1.0.0" }
    [xml] $xml = Get-Content $props
    $node = $xml.SelectSingleNode("//Version")
    if ($node -and $node.InnerText.Trim()) { return $node.InnerText.Trim() }
    return "1.0.0"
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

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = Get-ProjectVersion
}

$projectVersion = Get-ProjectVersion
# Stable, Beta or Experimental only; anything else (rc, alpha, leading zeros) throws here.
$release = & (Join-Path $PSScriptRoot "Resolve-ReleaseChannel.ps1") -Version $Version
$fileVersion = $release.FileVersion
if ($Version -ne $projectVersion) {
    throw "Version $Version does not match Directory.Build.props version $projectVersion."
}

[xml] $propsXml = Get-Content (Join-Path $root "Directory.Build.props")
foreach ($numeric in "AssemblyVersion", "FileVersion") {
    $node = $propsXml.SelectSingleNode("//$numeric")
    if (-not $node -or $node.InnerText.Trim() -ne $fileVersion) {
        throw "Directory.Build.props $numeric must be $fileVersion for version $Version (use scripts\Set-ReleaseVersion.ps1)."
    }
}

if ($DevelopmentBuildLabel -notmatch '^[0-9A-Za-z][0-9A-Za-z.-]{0,63}\z') {
    throw "DevelopmentBuildLabel may contain only letters, digits, dots and hyphens."
}

# What every published executable must report as its product version.
$expectedProductVersion = if ($OfficialRelease) { $Version } else { "$Version+$DevelopmentBuildLabel" }
$setupSuffix = if ($OfficialRelease) { "" } else { "-dev" }
$buildKind = if ($OfficialRelease) { "official release build" } else { "development build" }

$publishDir = Join-Path $root "publish\win-x64"
$iss = Join-Path $root "installer\MetaQuestTrayTool.iss"
$csproj = Join-Path $root "src\MetaQuestTrayTool\MetaQuestTrayTool.csproj"
$distDir = Join-Path $root "dist"

Write-Host "Meta Quest Tray Tool installer build" -ForegroundColor Cyan
Write-Host "  Version : $Version ($($release.Channel) channel, $buildKind)"
Write-Host "  Product : $expectedProductVersion"
Write-Host "  Publish : $publishDir"
Write-Host ""

if (-not $SkipPublish) {
    Write-Host "Publishing self-contained win-x64 ($Configuration)..." -ForegroundColor Yellow
    if (Test-Path $publishDir) {
        Remove-Item $publishDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

    & dotnet restore $csproj -r win-x64 --locked-mode
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet restore failed with exit code $LASTEXITCODE"
    }

    $official = if ($OfficialRelease) { "true" } else { "false" }
    & dotnet publish $csproj `
        -c $Configuration `
        -r win-x64 `
        --self-contained true `
        --no-restore `
        -p:PublishReadyToRun=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -p:Version=$Version `
        -p:OfficialRelease=$official `
        -p:DevelopmentBuildLabel=$DevelopmentBuildLabel `
        -o $publishDir

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }

    $adb = Join-Path $publishDir "platform-tools\adb.exe"
    if (-not (Test-Path $adb)) { throw "Publish missing platform-tools\adb.exe" }
    Write-Host "Publish OK." -ForegroundColor Green
}
else {
    if (-not (Test-Path (Join-Path $publishDir "MetaQuestTrayTool.exe"))) {
        throw "SkipPublish set but $publishDir is empty. Run without -SkipPublish first."
    }

    Write-Host "Skipping publish (using the existing folder; its versions are checked next)." -ForegroundColor DarkYellow
}

# The tray and the overlay companion must both carry this exact version and build kind.
foreach ($binary in "MetaQuestTrayTool.exe", "overlay\MetaQuestTrayTool.Overlay.exe") {
    $path = Join-Path $publishDir $binary
    if (-not (Test-Path $path)) {
        throw "Publish missing $binary"
    }

    $info = (Get-Item $path).VersionInfo
    if ($info.ProductVersion -ne $expectedProductVersion) {
        throw "$binary product version is '$($info.ProductVersion)', expected '$expectedProductVersion'. Publish again without -SkipPublish."
    }

    if ($info.FileVersion -ne $fileVersion) {
        throw "$binary file version is '$($info.FileVersion)', expected '$fileVersion'."
    }
}
Write-Host "Version check OK: product version $expectedProductVersion, file version $fileVersion." -ForegroundColor Green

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

Write-Host "Compiling installer with Inno Setup..." -ForegroundColor Yellow
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

# Generate plain-text "What's new" page from CHANGELOG.md for this version.
$whatsNew = Join-Path $root "installer\WHATSNEW.txt"
& (Join-Path $PSScriptRoot "Extract-Changelog.ps1") `
    -Version $Version `
    -OutFile $whatsNew `
    -IncludeHeader `
    -PlainText

# Paths in the .iss are relative to the .iss file location (installer\).
$publishForIss = "..\publish\win-x64"
$isccArgs = @(
    "/DMyAppVersion=$Version",
    "/DMyAppFileVersion=$fileVersion",
    "/DMyAppChannel=$($release.Channel)",
    "/DPublishDir=$publishForIss"
)
if (-not $OfficialRelease) {
    $isccArgs += "/DMyAppDevelopmentBuild=1"
}
& $iscc @isccArgs $iss

if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed with exit code $LASTEXITCODE"
}

$setup = Join-Path $distDir "MetaQuestTrayTool-Setup-$Version$setupSuffix.exe"
if (-not (Test-Path $setup)) {
    throw "Expected installer not found: $setup"
}

$hash = Get-FileHash -Path $setup -Algorithm SHA256
$checksum = "$($hash.Hash)  $(Split-Path -Leaf $setup)"
$checksumPath = "$setup.sha256.txt"
Set-Content -Path $checksumPath -Value $checksum -Encoding ascii

$sizeMb = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host ""
Write-Host "Installer ready:" -ForegroundColor Green
Write-Host "  $setup ($sizeMb MB)"
Write-Host "  SHA256: $($hash.Hash)"
Write-Host "  Checksum: $checksumPath"
Write-Host ""
if (-not $OfficialRelease) {
    Write-Host "This is a development installer (-dev). Only the Release workflow builds official installers." -ForegroundColor DarkYellow
}
Write-Host "Installers are not code-signed: the SHA-256 checksum proves integrity, not who published the file."
