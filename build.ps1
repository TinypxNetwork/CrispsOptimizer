<#
.SYNOPSIS
    Tests, publishes and packages Crisps Optimizer into the dist folder.
.DESCRIPTION
    1. Runs the unit tests (skip with -SkipTests).
    2. Publishes the WinUI app self-contained, trimmed and slimmed for the chosen architecture.
    3. Checks that every file the .NET host expects (deps.json) really is in the output.
    4. Writes to dist\ :
         CrispsOptimizer-<version>-win-<arch>.zip   opens on every Windows
         CrispsOptimizer-<version>-win-<arch>.7z    about a third smaller; Windows 11 opens it natively,
                                                    Windows 10 needs 7-Zip or a similar tool
         CrispsOptimizer-<version>-win-<arch>\      the same files, ready to run
       Skip the archives with -NoZip.

    The publish step uses its own artifacts pivot, so it does not collide with a copy of the app
    that is running from artifacts\bin. If a copy is running from the dist folder itself, the
    archives are still rebuilt and the folder is left untouched.

    This file is ASCII-only on purpose: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.
.EXAMPLE
    .\build.ps1
.EXAMPLE
    .\build.ps1 -Arch arm64 -SkipTests
#>
[CmdletBinding()]
param(
    [ValidateSet('x64', 'arm64')]
    [string]$Arch = 'x64',
    [switch]$SkipTests,
    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$rid = "win-$Arch"
$pivot = "dist_$rid"

function Invoke-Step([string]$Title, [scriptblock]$Body) {
    Write-Host ''
    Write-Host "==> $Title" -ForegroundColor Cyan
    & $Body
    if ($LASTEXITCODE -ne 0) { throw "$Title failed (exit code $LASTEXITCODE)." }
}

function Get-FolderSize([string]$Path) {
    (Get-ChildItem -LiteralPath $Path -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
}

# True when a process (possibly elevated, so its path cannot be read from here) runs from the folder:
# Windows keeps the image of a running program locked against writing.
function Test-FolderInUse([string]$Path) {
    $exe = Join-Path $Path 'CrispsOptimizer.exe'
    if (-not (Test-Path -LiteralPath $exe)) { return $false }
    try {
        $stream = [IO.File]::Open($exe, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        $stream.Dispose()
        return $false
    } catch {
        return $true
    }
}

# The .NET host refuses to start when deps.json names a file that is not there. The slimming targets in
# the project remove files from the manifest and from disk together; this makes sure they stay in step.
function Assert-DepsManifestComplete([string]$Path) {
    $deps = Get-Content -LiteralPath (Join-Path $Path 'CrispsOptimizer.deps.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $missing = @()
    foreach ($target in $deps.targets.PSObject.Properties) {
        foreach ($library in $target.Value.PSObject.Properties) {
            foreach ($kind in 'runtime', 'native') {
                $group = $library.Value.$kind
                if (-not $group) { continue }
                foreach ($file in $group.PSObject.Properties.Name) {
                    if (-not (Test-Path -LiteralPath (Join-Path $Path (Split-Path $file -Leaf)))) { $missing += $file }
                }
            }
        }
    }
    if ($missing.Count -gt 0) { throw "deps.json lists files that were not published: $($missing -join ', ')" }
}

[xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Encoding UTF8
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { throw 'Version not found in Directory.Build.props.' }

$name = "CrispsOptimizer-$version-$rid"
$distRoot = Join-Path $root 'dist'
$distDir = Join-Path $distRoot $name
$zipPath = Join-Path $distRoot "$name.zip"
$sevenZipPath = Join-Path $distRoot "$name.7z"
$publishDir = Join-Path $root "artifacts\publish\CrispsOptimizer\$pivot"

if (-not $SkipTests) {
    Invoke-Step 'Running unit tests' {
        dotnet test (Join-Path $root 'tests\CrispsOptimizer.Core.Tests\CrispsOptimizer.Core.Tests.csproj') -c Release --nologo -v:q "-p:ArtifactsPivots=$pivot"
    }
}

# Start from an empty publish folder so that nothing from an earlier build is packaged by accident.
if (Test-Path -LiteralPath $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }

Invoke-Step "Publishing ($rid, self-contained, trimmed, slimmed)" {
    dotnet publish (Join-Path $root 'src\CrispsOptimizer\CrispsOptimizer.csproj') -c Release -r $rid --nologo -v:q "-p:ArtifactsPivots=$pivot"
}

if (-not (Test-Path -LiteralPath (Join-Path $publishDir 'CrispsOptimizer.exe'))) { throw "Publish output not found: $publishDir" }
Get-ChildItem -LiteralPath $publishDir -Recurse -Filter *.pdb | Remove-Item -Force
Assert-DepsManifestComplete $publishDir

# The package carries its license and the notices for the runtimes bundled with it.
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $publishDir 'LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination (Join-Path $publishDir 'THIRD-PARTY-NOTICES.txt') -Force

New-Item -ItemType Directory -Force -Path $distRoot | Out-Null

if (-not $NoZip) {
    Write-Host ''
    Write-Host '==> Creating archives' -ForegroundColor Cyan

    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

    # 7z with LZMA2 through the tar.exe that ships with Windows (libarchive). Older builds of it cannot
    # write this format; the zip is the archive that must always exist, so a failure here only warns.
    if (Test-Path -LiteralPath $sevenZipPath) { Remove-Item -LiteralPath $sevenZipPath -Force }
    $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
    $sevenZipDone = $false
    if (Test-Path -LiteralPath $tar) {
        $entries = @(Get-ChildItem -LiteralPath $publishDir | ForEach-Object { $_.Name })
        try {
            & $tar -c -f $sevenZipPath --format 7zip --options '7zip:compression=lzma2,7zip:compression-level=9' -C $publishDir @entries
            $sevenZipDone = ($LASTEXITCODE -eq 0) -and (Test-Path -LiteralPath $sevenZipPath)
        } catch {
            $sevenZipDone = $false
        }
    }
    if (-not $sevenZipDone) {
        if (Test-Path -LiteralPath $sevenZipPath) { Remove-Item -LiteralPath $sevenZipPath -Force }
        Write-Warning 'The .7z archive was not created: this Windows does not include a tar.exe that can write 7z/LZMA2. The .zip is complete.'
    }
    $global:LASTEXITCODE = 0
}

# Refresh the ready-to-run folder. Renaming first means a folder that is in use is either replaced
# completely or not touched at all - never left half deleted under a running program.
Write-Host ''
Write-Host "==> Updating $name" -ForegroundColor Cyan
$folderUpdated = $false
$oldDir = "$distDir.old"
if (Test-FolderInUse $distDir) {
    Write-Warning "CrispsOptimizer is running from $distDir. The folder was left as it is; close the app and run the build again to refresh it."
} else {
    try {
        if (Test-Path -LiteralPath $oldDir) { Remove-Item -LiteralPath $oldDir -Recurse -Force }
        if (Test-Path -LiteralPath $distDir) { Rename-Item -LiteralPath $distDir -NewName (Split-Path $oldDir -Leaf) }
        New-Item -ItemType Directory -Force -Path $distDir | Out-Null
        Copy-Item -Path (Join-Path $publishDir '*') -Destination $distDir -Recurse -Force
        if (Test-Path -LiteralPath $oldDir) { Remove-Item -LiteralPath $oldDir -Recurse -Force }
        $folderUpdated = $true
    } catch {
        Write-Warning "Could not replace $distDir ($($_.Exception.Message)). The folder may be in use; close the app and run the build again."
    }
}

Write-Host ''
Write-Host ('Done.  {0:N1} MB in {1} files' -f (Get-FolderSize $publishDir), (Get-ChildItem -LiteralPath $publishDir -Recurse -File).Count) -ForegroundColor Green
if (-not $NoZip) {
    Write-Host ('       {0}  ({1:N1} MB)' -f $zipPath, ((Get-Item -LiteralPath $zipPath).Length / 1MB)) -ForegroundColor Green
    if (Test-Path -LiteralPath $sevenZipPath) { Write-Host ('       {0}  ({1:N1} MB)' -f $sevenZipPath, ((Get-Item -LiteralPath $sevenZipPath).Length / 1MB)) -ForegroundColor Green }
}
if ($folderUpdated) { Write-Host ('       {0}\' -f $distDir) -ForegroundColor Green }
