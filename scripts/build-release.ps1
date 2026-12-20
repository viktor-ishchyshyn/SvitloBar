<#
.SYNOPSIS
    Builds release artifacts for SvitloBar (Portable single-file EXE and Inno Setup installer).
.DESCRIPTION
    Runs unit tests, publishes a self-contained single-file win-x64 release build of SvitloBar,
    copies the standalone portable executable into release/, and compiles the Inno Setup installer.
.PARAMETER Version
    Release version. Defaults to the version declared in the project.
.EXAMPLE
    .\scripts\build-release.ps1 -Version 1.0.2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+([-+][0-9A-Za-z.-]+)?$')]
    [string]$Version
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$solutionPath = Join-Path $repoRoot "SvitloBar.sln"
$projectPath = Join-Path $repoRoot "SvitloBar\SvitloBar.csproj"
$publishDir = Join-Path $repoRoot "SvitloBar\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish"
$publishedExe = Join-Path $publishDir "SvitloBar.exe"
$releaseDir = Join-Path $repoRoot "release"
$issPath = Join-Path $repoRoot "installer\SvitloBar.iss"

if (-not $Version) {
    $project = [xml](Get-Content -LiteralPath $projectPath -Raw)
    $Version = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
}
if ($Version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+([-+][0-9A-Za-z.-]+)?$') {
    throw "Invalid release version."
}
if ($Version -match '[-+]') {
    Write-Warning "Only stable vX.Y.Z releases are eligible for in-app updates."
}
elseif (([Version]$Version).ToString(3) -cne $Version) {
    throw "Use a stable version in major.minor.patch format without leading zeros."
}

$portableName = "SvitloBar-Portable-v$Version.exe"
$setupBaseName = "SvitloBar-Setup-v$Version"
$setupName = "$setupBaseName.exe"
$portableOutput = Join-Path $releaseDir $portableName
$setupOutput = Join-Path $releaseDir $setupName

Write-Host "=== SvitloBar Release Build v$Version ===" -ForegroundColor Cyan

# 1. Run test suite
Write-Host "`n[1/4] Running unit tests..." -ForegroundColor Yellow
& dotnet test $solutionPath -c Release -warnaserror
if ($LASTEXITCODE -ne 0) {
    throw "dotnet test failed with exit code $LASTEXITCODE."
}

# 2. Publish single-file self-contained win-x64 executable
Write-Host "`n[2/4] Publishing single-file Release executable..." -ForegroundColor Yellow
& dotnet publish $projectPath -c Release -r win-x64 /p:PublishProfile=WinX64SingleFile "-p:Version=$Version" -warnaserror
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path -LiteralPath $publishedExe)) {
    throw "Published executable not found at: $publishedExe"
}

# 3. Copy standalone Portable artifact
Write-Host "`n[3/4] Staging portable executable..." -ForegroundColor Yellow
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null
Copy-Item -LiteralPath $publishedExe -Destination $portableOutput -Force

# 4. Locate Inno Setup Compiler (ISCC.exe) and build installer
Write-Host "`n[4/4] Building Inno Setup installer..." -ForegroundColor Yellow
$isccCandidates = New-Object System.Collections.Generic.List[string]
$isccFromPath = Get-Command ISCC.exe -ErrorAction SilentlyContinue
if ($isccFromPath) {
    $isccCandidates.Add($isccFromPath.Source)
}
if ($env:LOCALAPPDATA) {
    $isccCandidates.Add((Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"))
}
if (${env:ProgramFiles(x86)}) {
    $isccCandidates.Add((Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"))
}
if ($env:ProgramFiles) {
    $isccCandidates.Add((Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe"))
}

$isccPath = $isccCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $isccPath) {
    throw "Inno Setup 6 (ISCC.exe) was not found in PATH or standard installation folders. Install it via 'winget install JRSoftware.InnoSetup' and re-run."
}

Write-Host "Using Inno Setup Compiler: $isccPath"
# Retry one transient resource lock without changing the machine's security settings.
$isccArguments = @("/DAppVersion=$Version", "/DPublishDir=$publishDir", "/DOutputDir=$releaseDir", "/DOutputBaseName=$setupBaseName", $issPath)
for ($attempt = 1; $attempt -le 2; $attempt++) {
    $compilerLog = & $isccPath @isccArguments 2>&1
    $compilerExit = $LASTEXITCODE
    $compilerLog | ForEach-Object { Write-Host $_ }
    if ($compilerExit -eq 0) { break }
    if ($attempt -eq 2 -or -not ($compilerLog -match 'EndUpdateResource failed.*\(110\)')) {
        throw "ISCC.exe failed with exit code $compilerExit."
    }
    Write-Warning "Installer resources are temporarily locked. Retrying in two seconds."
    Start-Sleep -Seconds 2
}

if (-not (Test-Path -LiteralPath $setupOutput)) {
    throw "Installer executable was not produced at: $setupOutput"
}

Write-Host "`n=== Release Artifacts Ready ===" -ForegroundColor Green
$assets = foreach ($artifact in @($portableOutput, $setupOutput)) {
    $item = Get-Item -LiteralPath $artifact
    $productVersion = $item.VersionInfo.ProductVersion.Trim().Split('+')[0]
    if ($productVersion -cne $Version.Split('+')[0]) {
        throw "Unexpected product version in $($item.Name): $productVersion"
    }
    $sizeMb = [Math]::Round($item.Length / 1MB, 2)
    $hash = (Get-FileHash -LiteralPath $artifact -Algorithm SHA256).Hash
    Write-Host ("  {0} ({1} MB)" -f $item.Name, $sizeMb)
    Write-Host ("    Path:   {0}" -f $item.FullName)
    Write-Host ("    SHA256: {0}" -f $hash)
    [ordered]@{ name = $item.Name; size = $item.Length; digest = "sha256:$($hash.ToLowerInvariant())" }
}

# Keep the manifest on the same immutable version path as its two executables.
$manifestPath = Join-Path $releaseDir "SvitloBar-update-v$Version.json"
$manifest = [ordered]@{ tag_name = "v$Version"; assets = @($assets) } | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText($manifestPath, $manifest, [Text.UTF8Encoding]::new($false))
Write-Host "  Upload both EXEs and $manifestPath to the matching GitHub release."
