param(
    [string]$Configuration = "Release",
    [string]$PluginsDir = (Join-Path $PSScriptRoot "..\out\Fm27YouthTracker"),
    [string]$Dotnet = "dotnet",
    [switch]$DeployToGame,
    [string]$GamePluginsDir = "D:\STEAM\steamapps\common\Football Manager 27\BepInEx\plugins\Fm27YouthTracker"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$pluginProj = Join-Path $root "src\Fm27YouthTracker.Plugin\Fm27YouthTracker.Plugin.csproj"

if ($Dotnet -eq "dotnet" -and -not (Get-Command "dotnet" -ErrorAction SilentlyContinue)) {
    $fallback = "D:\tools\dotnet\dotnet.exe"
    if (Test-Path $fallback) { $Dotnet = $fallback }
}

& $Dotnet build $pluginProj -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$binDir = Join-Path $root "src\Fm27YouthTracker.Plugin\bin\$Configuration\net6.0"
if (Test-Path $PluginsDir) {
    Remove-Item -Path $PluginsDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $PluginsDir | Out-Null
$files = @("Fm27YouthTracker.Plugin.dll", "Fm27YouthTracker.Plugin.pdb", "Fm27YouthTracker.Core.dll")
foreach ($name in $files) {
    Copy-Item -Force (Join-Path $binDir $name) (Join-Path $PluginsDir $name)
}
Write-Host "Staged clean plugin files to $PluginsDir"

if ($DeployToGame) {
    if (-not (Test-Path $GamePluginsDir)) {
        New-Item -ItemType Directory -Force -Path $GamePluginsDir | Out-Null
    }
    foreach ($name in $files) {
        $src = Join-Path $PluginsDir $name
        $dst = Join-Path $GamePluginsDir $name
        Copy-Item -Force $src $dst
        $srcHash = (Get-FileHash -Algorithm MD5 $src).Hash
        $dstHash = (Get-FileHash -Algorithm MD5 $dst).Hash
        if ($srcHash -ne $dstHash) {
            throw "MD5 mismatch after deploy for $name ($srcHash != $dstHash)"
        }
        Write-Host "Deployed $name (MD5 verified: $dstHash)"
    }
} else {
    Write-Host "Install by copying that folder into <FM27>\BepInEx\plugins\Fm27YouthTracker\ (or re-run with -DeployToGame)"
}
