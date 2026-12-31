<#
Builds the animation bundle The Climb uses for walking and running: mods\TheClimb\assets\openfairway-moves.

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
# The editor is newer than the games: bring the bundle down to the format their players read.
$assets = Join-Path $repo 'mods\TheClimb\assets'
python (Join-Path $PSScriptRoot 'moves\repack.py') (Join-Path $project 'Bundle\openfairway-moves') (Join-Path $assets 'openfairway-moves')
if ($LASTEXITCODE -ne 0) { throw 'The bundle could not be rewritten for the games (pip install UnityPy).' }
Copy-Item (Join-Path $project 'Bundle\openfairway-moves.txt') $assets -Force
Get-Content (Join-Path $assets 'openfairway-moves.txt')
