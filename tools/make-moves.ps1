<#
Builds the animation bundles the mods play on the golfer:
  openfairway-moves  walking and running, for The Climb and Immersive Mode (each mod carries a copy)
  openfairway-seat   sitting at the wheel of a golf cart, for Immersive Mode

The motion is the Universal Animation Library by Quaternius (public domain, CC0). Download the free "Standard"
pack from https://quaternius.itch.io/universal-animation-library, unpack it, and pass its Unity\UAL1_Standard_RM.fbx
as -Model. The pack is not kept in this repository; the bundle built from it is.

Needs a Unity editor (any recent version, with a licence) and Python with UnityPy. The bundle is rewritten in the
format of Unity 2019.4, which all three games read.
#>
param(
    [Parameter(Mandatory)] [string]$Model,
    [string]$Unity = (Get-ChildItem 'C:\Program Files\Unity\Hub\Editor\*\Editor\Unity.exe' | Sort-Object FullName | Select-Object -Last 1).FullName
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'build\moves'
New-Item -ItemType Directory -Force (Join-Path $project 'Assets\Editor'), (Join-Path $project 'Packages') | Out-Null
Copy-Item $Model (Join-Path $project 'Assets\UAL1_Standard_RM.fbx') -Force
Copy-Item (Join-Path $PSScriptRoot 'moves\BuildMoves.cs') (Join-Path $project 'Assets\Editor') -Force
Set-Content (Join-Path $project 'Packages\manifest.json') '{ "dependencies": { "com.unity.modules.animation": "1.0.0", "com.unity.modules.assetbundle": "1.0.0" } }'
$log = Join-Path $project 'unity.log'
$run = Start-Process $Unity -Wait -PassThru -ArgumentList '-batchmode', '-nographics', '-quit', '-projectPath', "`"$project`"",
    '-buildTarget', 'StandaloneWindows64', '-executeMethod', 'BuildMoves.Run', '-logFile', "`"$log`""
if ($run.ExitCode -ne 0) { throw "Unity failed ($($run.ExitCode)); see $log" }
# The editor is newer than the games: bring the bundles down to the format their players read.
$bundles = @{ 'openfairway-moves' = 'TheClimb', 'ImmersiveMode'; 'openfairway-seat' = @('ImmersiveMode') }
foreach ($bundle in $bundles.Keys) {
    $lowered = Join-Path $project "Bundle\$bundle.games"
    python (Join-Path $PSScriptRoot 'moves\repack.py') (Join-Path $project "Bundle\$bundle") $lowered
    if ($LASTEXITCODE -ne 0) { throw 'A bundle could not be rewritten for the games (pip install UnityPy).' }
    foreach ($mod in $bundles[$bundle]) {
        $assets = Join-Path $repo "mods\$mod\assets"
        New-Item -ItemType Directory -Force $assets | Out-Null
        Copy-Item $lowered (Join-Path $assets $bundle) -Force
        Copy-Item (Join-Path $project "Bundle\$bundle.txt") $assets -Force
    }
    Get-Content (Join-Path $project "Bundle\$bundle.txt")
}
