param(
    [string]$Configuration = "Release",
    [string]$PluginsDir = (Join-Path $PSScriptRoot "..\out\Fm27YouthTracker"),
    [string]$Dotnet = "dotnet"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$pluginProj = Join-Path $root "src\Fm27YouthTracker.Plugin\Fm27YouthTracker.Plugin.csproj"

& $Dotnet build $pluginProj -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$binDir = Join-Path $root "src\Fm27YouthTracker.Plugin\bin\$Configuration\net6.0"
New-Item -ItemType Directory -Force -Path $PluginsDir | Out-Null
foreach ($name in @("Fm27YouthTracker.Plugin.dll", "Fm27YouthTracker.Plugin.pdb", "Fm27YouthTracker.Core.dll")) {
    Copy-Item -Force (Join-Path $binDir $name) (Join-Path $PluginsDir $name)
}
Write-Host "Copied plugin files to $PluginsDir"
Write-Host "Install by copying that folder into <FM27>\BepInEx\plugins\Fm27YouthTracker\"
