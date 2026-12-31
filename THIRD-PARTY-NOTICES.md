# Third-party notices

OpenFairway's own code is MIT-licensed (see `LICENSE`). The release package also bundles the following programs,
unmodified.

| Component | Licence | Where | Source |
|---|---|---|---|
| Unity Doorstop 4.6.0 | GNU LGPL 2.1 | `files\payload\winhttp.dll` (installed next to the game as `version.dll`), licence in `Doorstop-LICENSE.txt` | https://github.com/NeighTools/UnityDoorstop |
| .NET 8 runtime | MIT, with third-party notices | `files\payload\dotnet\`, licences in `dotnet-LICENSE.txt` and `dotnet-ThirdPartyNotices.txt` | https://github.com/dotnet/runtime |

Unity Doorstop is used as a separate, replaceable library: it is the unmodified upstream build, loaded next to the
game, and can be swapped for any compatible build of the same version.

Tools in `tools/` use Python packages (NumPy, SciPy, Pillow, moderngl, rasterio, laspy, requests, shapely, UnityPy),
ffmpeg and the Unity editor at development time only; none of them is part of the package.

## Animation

The golfer's standing, walking and running in The Climb's jobs on foot and in Immersive Mode, and sitting down in,
driving and getting out of the golf cart in Immersive Mode, are motion from the Universal Animation Library by
Quaternius, which its author gives to the public domain.

| Work | Author | Licence | Where | Source |
|---|---|---|---|---|
| Universal Animation Library, Standard pack: the clips `Idle_Loop`, `Walk_Formal_Loop` and `Jog_Fwd_Loop` | Quaternius | CC0 1.0 (public domain) | `files\payload\mods\TheClimb\assets\openfairway-moves` and `files\payload\mods\ImmersiveMode\assets\openfairway-moves` | https://quaternius.itch.io/universal-animation-library |
| Universal Animation Library, Standard pack: the clips `Driving_Loop`, `Sitting_Idle_Loop`, `Sitting_Enter` and `Sitting_Exit` | Quaternius | CC0 1.0 (public domain) | `files\payload\mods\ImmersiveMode\assets\openfairway-seat` | https://quaternius.itch.io/universal-animation-library |

The clips are changed: `tools/make-moves.ps1` imports them as motion for any human skeleton, turns the idle into a
plain upright stand, and writes them to two Unity asset bundles. The pack itself is not in this repository.
Quaternius does not endorse OpenFairway.

The golf cart in Immersive Mode is not part of OpenFairway: it is the running game's own course prop, shown from
the game's memory.

## Data

The golf hole that turns in the launcher is a real one, rendered by `tools/render-hole.py`: the scan from two
public-domain datasets of the United States government, and the blueprint around it from OpenStreetMap. What ships
is the scene the launcher draws (`src/OpenFairway.Launcher/Assets/hole.scene`): the ground's heights on a 0.5 m grid,
the photo and the drawing of the course. The downloaded data itself is not in this repository.

| Data | Owner | Licence | Source |
|---|---|---|---|
| Lidar point cloud, FL Peninsular FDEM Orange 2018 (3D Elevation Program) | U.S. Geological Survey | Public domain | https://registry.opendata.aws/usgs-lidar/ |
| National Agriculture Imagery Program aerial photography | USDA Farm Production and Conservation Business Center | Public domain | https://planetarycomputer.microsoft.com/dataset/naip |
| Map data: the course's fairways, greens, bunkers, tees, water, paths, roads, buildings and hole routings | OpenStreetMap contributors | Open Database License (ODbL) 1.0 | https://www.openstreetmap.org/copyright |

The blueprint is a work produced from OpenStreetMap data; the launcher credits it on the sheet itself
("MAP © OPENSTREETMAP CONTRIBUTORS"). Neither agency, nor the OpenStreetMap Foundation, endorses OpenFairway.

PGA TOUR 2K25, PGA TOUR 2K23 and PGA TOUR 2K21 are trademarks of their owners. OpenFairway contains no code, assets
or data from any of the games; it reads what it needs from the running game at run time.
