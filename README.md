<p align="center"><img src="docs/images/wordmark.png" alt="OpenFairway" width="420"></p>

<p align="center"><b>Play PGA TOUR 2K offline, with mods</b><br>
An offline launcher and mod manager for PGA TOUR 2K25, 2K23 and 2K21.</p>

<p align="center">
<a href="https://github.com/xk0fe/pga2k-openfairway/releases/latest">Download</a> ·
<a href="https://xk0fe.github.io/pga2k-openfairway/">Modding guide</a> ·
<a href="examples">Example mods</a> ·
<a href="CHANGELOG.md">Changelog</a>
</p>

<p align="center"><img src="docs/images/launcher.jpg" alt="The OpenFairway launcher" width="760"></p>

OpenFairway is an unofficial community project. It is not affiliated with 2K, HB Studios or the PGA TOUR. It runs
inside your own copy of the game, cut off from the official servers, and unlocks nothing that is sold.

## Install

1. Download `OpenFairway-<version>.zip` from [Releases](https://github.com/xk0fe/pga2k-openfairway/releases/latest) and unzip it anywhere.
2. Double-click **Install OpenFairway.cmd**. It finds your games through Steam and installs into each one.
3. Open **OpenFairway** from the desktop and press **Play**.

You need nothing else: no admin rights, no firewall rule, nothing to pre-install.

- **Play** starts the game through Steam with mods on. The game is cut off from the network while it runs.
- **Play without mods**, or starting the game from Steam as usual, gives you the normal online game.
- **GAME** switches between the games you own. Each game has its own mods and saves.
- **Uninstall OpenFairway.cmd** removes everything the installer added.

When a new release is out, **Play** becomes **Update**. Your mods, settings and saves stay. The launcher contacts
only GitHub and sends nothing about you. You can switch the update check off in Settings.

## What you get

| | |
|---|---|
| ![Main menu](docs/images/menu.jpg) | ![Mod manager](docs/images/mods.jpg) |
| **Offline main menu.** Only what works offline is shown. | **Mod manager.** Press F8 anywhere in the game, or use the launcher. |
| ![MyPLAYER](docs/images/myplayer.jpg) | ![Golf bag](docs/images/golf-bag.jpg) |
| **MyPLAYER.** Create and edit your golfer. | **Progression.** Rounds earn golfer, club and ball XP. |
| ![MyCAREER](docs/images/mycareer.jpg) | ![Gameplay](docs/images/gameplay.jpg) |
| **MyCAREER.** The game's own career with a local save. | **Every course.** Local rounds on all the courses in your game. |

The pictures are from PGA TOUR 2K25.

## Games

| Feature | 2K25 | 2K23 | 2K21 |
|---|---|---|---|
| Tested Steam build | 25894776 | 20239775 | 20239485 |
| Offline menu, mod manager, intro skip | Yes | Yes | Yes |
| MyPLAYER and MyCAREER | Yes | Yes | Yes |
| Local rounds, training, course designer | Yes | Yes | Yes |
| Offline progression | MyPLAYER and equipment | Local XP | Local XP |
| MyPLAYER shop | No | No | Yes, with a balance kept on your PC |
| Topgolf | Yes, local matches | Yes, local matches | Not in this game |
| Challenges | Yes | Not in this game | Not in this game |

## Mods

OpenFairway is a set of mods, and these come with it:

| Mod | After installing | What it does |
|---|---|---|
| Offline Main Menu | On | The offline menu and the in-game mod manager (F8). |
| Skip Intro Videos | On | Gets you to the title screen in seconds. |
| Offline Career | On | MyCAREER with a local save. In 2K25 also MyPLAYER with a local golfer, who plays your local matches too. |
| Offline Progression | On | Rounds earn XP at 3x pace. |
| Offline Pro Shop | On | The MyPLAYER shop, working again now that the game's servers are gone. PGA TOUR 2K21 only. |
| Challenges | On | The game's challenges, offline. PGA TOUR 2K25 only. |
| Match Conditions | On | Time of day and weather for a local match. PGA TOUR 2K25 only. |
| The Climb | Off | A custom offline career, from club amateur to the World Tour. |
| Immersive Mode | Off | Walk or drive a golf cart to your ball after each shot. |

**[The included mods in detail](docs/mods.md)** says what each one does, which games and which kinds of play it
works in, and what its settings are.

Switch mods on and off in the launcher or with F8 in the game; a change takes effect the next time the game starts.
The two that are off are optional extras. The installer decides on or off only once for each mod: what you choose
afterwards is kept through every update. To install a mod, drop its `.zip` on the launcher.

## Writing mods

A mod is a C# library for .NET 8: one DLL and a `mod.json`. The API gives you the game's menus and popups, custom
screens in the game's fonts, the course list and direct access to game objects.

```csharp
public sealed class HelloBanner : IFairwayMod
{
    public string Id => "example.hellobanner";

    public void OnLoad(IModContext ctx)
    {
        ctx.Ui.MainMenu.SetBanner(new MenuBanner
        {
            Title = "HELLO",
            OnClick = () => ctx.Ui.ShowNotice("HELLO", "This popup comes from a mod."),
        });
    }
}
```

The [modding guide and API reference](https://xk0fe.github.io/pga2k-openfairway/) covers menus, custom screens,
courses, saved data and game objects. The four [example mods](examples) are working code.

## Building from source

You need the .NET 8 SDK on Windows.

```
tools\package.ps1
```

This builds the platform, the mods and the launcher into `dist\OpenFairway`. For development, `tools\dev-cycle.ps1`
deploys your build into the game and starts it in a small window with the developer console (`tools\devcon.py`).
Add `-GameId pga2k23` or `-GameId pga2k21` for the earlier games.

| Folder | Holds |
|---|---|
| `src/OpenFairway.API` | The mod API |
| `src/OpenFairway.Core` | The platform: loader, offline guard and the game layer in `Games/` |
| `src/OpenFairway.Launcher` | The launcher |
| `src/Shared` | The list of supported games (`games.json`) |
| `mods/` | The mods above |
| `examples/` | Example mods for the guide |
| `installer/` | Install and uninstall scripts |
| `docs/` | The modding guide, [adding a game](docs/adding-a-game.md) and the design language |
| `tools/` | Packaging, the developer loop and asset generators |

### How it works

```
Steam starts the unmodified game
  └─ Unity Doorstop starts .NET 8 inside the game process
       └─ OpenFairway.Core.dll
            ├─ offline guard    cuts the game off from 2K's servers, or stays inactive
            ├─ IL2CPP bindings  the functions the running game exports
            ├─ game layer       one profile per game for where its code differs
            └─ mod loader       loads the mods made for this game
```

The three games share most of their HB Studios code, so supporting another one is mostly a new profile. See
[Adding a game of the series](docs/adding-a-game.md).

## Ground rules

1. **Memory only.** No game file is modified, replaced or redistributed. The installer only adds files and the
   uninstaller removes exactly those.
2. **No protection is touched.** The licence check, Steam wrapper and anti-tamper stay intact. OpenFairway talks to
   the game only through the runtime functions the game itself exports.
3. **Never on the official servers.** The platform first blocks the game's connection to the official servers and
   checks that it worked. If it did not, the platform stays inactive. Mods never run in an official online mode.
   Players connecting to each other directly, with the game still cut off from those servers, is allowed; see
   [Playing with others](docs/multiplayer.md) for where that stands.
4. **Nothing that is sold is unlocked.** No DLC and no passes, in any game. No currency or store items in a game
   whose servers are running. Once a game's servers are shut down for good, its shop may work again from a balance
   kept on the player's PC and earned by playing: that is PGA TOUR 2K21 now, and PGA TOUR 2K23 after its servers
   close on 12 March 2027. It is not PGA TOUR 2K25. Mods that go further will not be accepted.
5. **Original code only.** This repository holds no game code, assets, decompiled output or server files.

Using mods may still breach the game's terms of service and can put an online account at risk. Use OpenFairway
offline and at your own risk. Nothing here is legal advice. PGA TOUR, 2K and the game's names and images belong to
their owners. The screenshots show the game running with OpenFairway.

## Licence

OpenFairway is released under the [MIT licence](LICENSE). The release package also contains Unity Doorstop
(LGPL-2.1), the .NET runtime (MIT) and three public-domain (CC0) animation clips by Quaternius. See
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
