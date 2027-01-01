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
inside your own copy of the game, offline only, and unlocks nothing that is sold.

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
| ![The Climb](docs/images/the-climb.jpg) | ![Leaderboard](docs/images/leaderboard.jpg) |
| **The Climb.** A story career, from club amateur to the World Tour. | **Tournament finals.** Events are simulated and you play the last round. |

The pictures are from PGA TOUR 2K25.

## Games

| Feature | 2K25 | 2K23 | 2K21 |
|---|---|---|---|
| Tested Steam build | 25894776 | 20239775 | 20239485 |
| Offline menu, mod manager, intro skip | Yes | Yes | Yes |
| MyPLAYER and MyCAREER | Yes | Yes | Yes |
| Local rounds, training, course designer | Yes | Yes | Yes |
| Offline progression | MyPLAYER and equipment | Local XP | Local XP |
| The Climb | Yes | Yes, in CASUAL | Yes, in PGA TOUR |
| Immersive Mode | Yes | Yes | Yes |
| Topgolf | Not yet | Yes | Not in this game |

## The Climb

The Climb is a new career that comes with OpenFairway. You start as a club amateur with a day job and work your way
up six tiers to the World Tour. You train, hire a team, sign sponsors and play tournament finals on the courses in
your game.

<p align="center"><img src="docs/images/jobs.jpg" alt="Coaching a junior clinic on foot" width="760"></p>

### Jobs

Jobs are played on foot. Choose **Work a Shift → Play Shift** and start a solo round on the selected course. On the
first tee you walk your own golfer around the hole and talk to the people working and playing there. Each of them is a
made-up character from the game's own character creator, so nobody looks like your golfer.

Standing, walking and running are real animation clips played on your golfer, with each foot held on the ground
while it carries weight. The golfer steps round to turn on the spot, leans into bends at a run and puts
the club away while on foot.

| Job | What you do |
|---|---|
| Range technician | Collect the stray range balls for the head professional. Members may ask you for yardages. |
| Pro shop club tester | Ask three members what is wrong with their game, choose a demo club for each and deliver it. |
| Short game coach | Watch three juniors swing and tell each one what to fix. |

| Action | Keyboard | Controller |
|---|---|---|
| Walk | WASD | Left stick |
| Run | Hold Shift | Hold right trigger, or click the left stick |
| Look | Arrow keys | Right stick |
| Talk | E | A |
| Answer | 1 to 4, or click | D-pad, then A |
| Leave | Esc | B |

Right answers earn tips on top of the wage. When the job is done you are paid, one day is spent, and you are back at
your ball to play on or exit the round. Leaving early costs nothing.

**Quick Shift** pays the wage without playing. If a course cannot be walked, the shift becomes a short golf task
instead. You change jobs in **Team & Sponsors** as your reputation grows.

### Gear

The **Pro Shop** sells original Kestrel Works, Copperline and Northstar Pro equipment. Better gear raises your
rating in simulated events. In 2K21 and 2K23 each tier is also free to claim at 1,200, 4,800 and 12,000 equipment XP.
**Test Your Bag** is a four-shot target game for trying it out. Rounds you play yourself use the game's own bag.

## Immersive Mode

After a shot you go to your ball yourself. The screen fades, your golfer is back where they hit from, and a golf cart
is parked beside them. Walk, run, or drive there. When you arrive the game takes over again for the next shot.
After you hole out, the same takes you from the green to the next tee.

<p align="center"><img src="docs/images/immersive.jpg" alt="Driving the golf cart to the ball" width="760"></p>

The cart is the one from the game's own course props. It rides on springs: it squats when you set off, dives when
you brake, leans in bends and rocks over rough ground, and it is slower in the rough and in sand. Your golfer walks
round to the driver's side, steps in and sits down, steers with both hands on the wheel, and steps out again.

| Action | Keyboard | Controller |
|---|---|---|
| Walk, or drive and steer | WASD | Left stick |
| Run | Hold Shift | Hold right trigger |
| Look | Arrow keys | Right stick |
| Get in or out of the cart | E | A |
| Skip to the ball | Esc | B |

Water stops you: go round it, or skip. Shots that end closer than 8 metres are not walked. Online rounds are left
alone. In `mods\ImmersiveMode\data\settings.json` you can go on foot only (`"Cart": false`), change the 8 metres
(`"MinDistance"`), leave out the trip to the next tee (`"BetweenHoles": false`) or switch the mod off.

The cart is one solid model in the game, so its wheels and steering wheel do not turn, and it makes no sound.
Walls, grandstands and water stop it; spectators and bushes do not.

## Mods

| Mod | What it does |
|---|---|
| Offline Main Menu | The offline menu and the in-game mod manager (F8). |
| Skip Intro Videos | Gets you to the title screen in seconds. |
| Offline Career | MyCAREER with a local save. In 2K25 also MyPLAYER with a local golfer. In 2K21 it also keeps your season points and player level. |
| Offline Progression | Rounds earn XP at 3x pace. Change it in `mods\OfflineProgression\data\settings.json`. |
| The Climb | The story career described above. |
| Immersive Mode | Walk or drive a golf cart to your ball after each shot. |

Switch mods on and off in the launcher or with F8 in the game. To install a mod, drop its `.zip` on the launcher.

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
3. **Offline only.** The platform first blocks the game's connection to the official servers and checks that it
   worked. If it did not, the platform stays inactive. Mods never run in an official online mode.
4. **Nothing paid is unlocked.** No currency, store items, passes or DLC. Mods that do this will not be accepted.
5. **Original code only.** This repository holds no game code, assets, decompiled output or server files.

Using mods may still breach the game's terms of service and can put an online account at risk. Use OpenFairway
offline and at your own risk. Nothing here is legal advice. PGA TOUR, 2K and the game's names and images belong to
their owners. The screenshots show the game running with OpenFairway.

## Licence

OpenFairway is released under the [MIT licence](LICENSE). The release package also contains Unity Doorstop
(LGPL-2.1), the .NET runtime (MIT) and three public-domain (CC0) animation clips by Quaternius. See
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
