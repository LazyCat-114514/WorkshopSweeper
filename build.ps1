[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$NoZip
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location -LiteralPath $root
try {
    $env:WORKSHOP_SWEEPER_TEST_DIR = Join-Path $root '.test-temp'

    if (-not $SkipTests) {
        Write-Host '== Running core tests ==' -ForegroundColor Cyan
        dotnet run --project 'tests\WorkshopSweeper.Tests\WorkshopSweeper.Tests.csproj' -c Release -m:1 /nodeReuse:false
        if ($LASTEXITCODE -ne 0) {
            throw "Core tests failed (exit code $LASTEXITCODE)."
        }
    }

    # Folder-style self-contained build. We intentionally do NOT extract native libraries from
    # a single-file bundle: on systems where %TEMP%\.net is not writable, .NET's bundle
    # extractor exits before any managed code runs. Keeping the six files together avoids
    # that failure completely.
    $version = '1.0.2'
    $appName = 'WorkshopSweeper'
    Write-Host '== Publishing self-contained folder (no temp extraction) ==' -ForegroundColor Cyan
    $dist = Join-Path $root 'dist'
    $appDir = Join-Path $dist $appName
    if (Test-Path -LiteralPath $appDir) {
        Remove-Item -LiteralPath $appDir -Recurse -Force
    }
    if (Test-Path -LiteralPath (Join-Path $dist 'publish')) {
        Remove-Item -LiteralPath (Join-Path $dist 'publish') -Recurse -Force
    }
    # Remove the old single-file exe and old archives so they cannot be launched by mistake.
    $oldSingleFile = Join-Path $dist 'WorkshopSweeper.exe'
    if (Test-Path -LiteralPath $oldSingleFile) {
        Remove-Item -LiteralPath $oldSingleFile -Force
    }
    Get-ChildItem -LiteralPath $dist -Filter 'WorkshopSweeper-v*-win-x64.zip' -ErrorAction SilentlyContinue |
        Remove-Item -Force
    New-Item -ItemType Directory -Path $dist -Force | Out-Null

    dotnet publish 'src\WorkshopSweeper.App\WorkshopSweeper.App.csproj' -c Release -r win-x64 --self-contained true `
        /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=false /p:EnableCompressionInSingleFile=true `
        /p:DebugType=None /p:DebugSymbols=false -o $appDir `
        --ignore-failed-sources -m:1 /nodeReuse:false
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed (exit code $LASTEXITCODE)."
    }

    $builtExe = Join-Path $appDir 'WorkshopSweeper.exe'
    if (-not (Test-Path -LiteralPath $builtExe)) {
        throw "Published exe not found: $builtExe"
    }

    # Launchers: one in the project root (for repository/zip extraction) and one in dist.
    $rootLauncherLines = @(
        '@echo off',
        'start "" "%~dp0dist\WorkshopSweeper\WorkshopSweeper.exe" %*'
    )
    $distLauncherLines = @(
        '@echo off',
        'start "" "%~dp0WorkshopSweeper\WorkshopSweeper.exe" %*'
    )
    Set-Content -LiteralPath (Join-Path $root 'Start.cmd') -Value $rootLauncherLines -Encoding ASCII
    Set-Content -LiteralPath (Join-Path $dist 'Start.cmd') -Value $distLauncherLines -Encoding ASCII

    if (-not $NoZip) {
        Write-Host '== Building release zip ==' -ForegroundColor Cyan
        $stage = Join-Path $root '.package-stage'
        if (Test-Path -LiteralPath $stage) {
            Remove-Item -LiteralPath $stage -Recurse -Force
        }
        New-Item -ItemType Directory -Path $stage -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $stage $appName) -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $stage 'docs') -Force | Out-Null
        Copy-Item -Path (Join-Path $appDir '*') -Destination (Join-Path $stage $appName)
        Set-Content -LiteralPath (Join-Path $stage 'Start.cmd') -Value $distLauncherLines -Encoding ASCII
        Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination $stage
        Copy-Item -Path (Join-Path $root 'docs\*') -Destination (Join-Path $stage 'docs')
        $zip = Join-Path $dist ("WorkshopSweeper-v{0}-win-x64.zip" -f $version)
        if (Test-Path -LiteralPath $zip) {
            Remove-Item -LiteralPath $zip -Force
        }
        Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
        Remove-Item -LiteralPath $stage -Recurse -Force
    }

    $finalExe = Get-Item -LiteralPath $builtExe
    $zip = Join-Path $dist ("WorkshopSweeper-v{0}-win-x64.zip" -f $version)
    Write-Host ''
    Write-Host ("Done. App folder: {0}" -f $appDir) -ForegroundColor Green
    Write-Host ("Exe: {0} ({1:N1} MB)" -f $finalExe.FullName, ($finalExe.Length / 1MB)) -ForegroundColor Green
    Write-Host ("Launcher: {0}" -f (Join-Path $dist 'Start.cmd')) -ForegroundColor Green
    if (Test-Path -LiteralPath $zip) {
        $zipInfo = Get-Item -LiteralPath $zip
        Write-Host ("Zip: {0} ({1:N1} MB)" -f $zipInfo.FullName, ($zipInfo.Length / 1MB)) -ForegroundColor Green
    }
}
finally {
    Remove-Item Env:WORKSHOP_SWEEPER_TEST_DIR -ErrorAction SilentlyContinue
    Pop-Location
}
