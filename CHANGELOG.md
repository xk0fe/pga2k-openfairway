# Changelog

## 1.1.0 - 2027-01-02

### Added: the MyPLAYER shop in PGA TOUR 2K21
- **Offline Pro Shop**, a new mod for PGA TOUR 2K21, on after installing. The game's servers are shut down, and
  the balance, the list of what you own and every purchase lived on them. The mod keeps all three on your PC, so
  the shop's clothing and clubs can be bought again.
- You earn the way the game always paid: each golfer level pays 250 (the game's own amount) and unlocks that
  level's items. The levels you already have are paid the first time the mod runs.
- You spend in MyPLAYER > Clothing and Golf Bag, with the game's own PURCHASE and PURCHASE & EQUIP.
- Only what the game sells for currency can be bought. Paid content, sponsor, rival and Clubhouse Pass items are
  left alone.

### Changed: the ground rules
- **Rule 4** is now about what is sold. DLC and passes stay untouched in every game. Currency and store items stay
  untouched in a game whose servers run. Where the servers are shut down for good, the shop may work from a
  balance kept on the player's PC: PGA TOUR 2K21 now, PGA TOUR 2K23 after 12 March 2027, not PGA TOUR 2K25.
- **Rule 3** now says "never on the official servers" instead of "offline only". Players connecting to each
  other directly is allowed. Nothing for that is in this release; [docs/multiplayer.md](docs/multiplayer.md)
  says what was found and what comes next.

### Fixed
- **2K21 career: "This season failed to advance, and may be corrupted."** When Q-School is played again after it
  ended (for example because you did not get through), the game starts it under the same season name, and after the
  next restart Offline Career put the first attempt's result into the new one. The game then offered to end the
  season. A kept result is now only put back for an event the season itself marks as finished.
- **2K21: the header showed level 0** until the career had been opened. The level kept from earlier sessions is
  now shown from the first menu.

### Tested
PGA TOUR 2K21, Steam build 20239485, from the installed package on a fresh profile: no balance and the "not enough
currency" message; a career round that reached level 3, with the game's own "Currency awarded" and "New item
unlocked" notices; 500 paid; clothing bought and bought-and-equipped with the mouse; balance, owned items, level
and season points after restarts; the shop before and after the career was opened in a session; Q-School
finished, started again and the game restarted, with no alert. Also checked in a development build: buying drivers,
and the first payment for levels a player already has. Not tested: club parts (shafts, grips) and logos, and a
gamepad. PGA TOUR 2K23 and 2K25 get no new code in this release; the installed package was started in each and
reached the menu with a clean log.

## 1.0.0 - 2027-01-02

The first 1.0. It closes two of the gaps between PGA TOUR 2K25's offline play and PGA TOUR 2K23's.

### Added: time of day and weather for a local match in PGA TOUR 2K25
- **Match Conditions**, a new mod, on after installing. PGA TOUR 2K23 let you pick the time of day and the weather
  for a local match. PGA TOUR 2K25 still has both settings but hides them on the courses that come with the game,
  so every round there starts at the same hour under the same sky. The mod shows the two rows again.
- **QUICK PLAY > SETTINGS > CONDITIONS** now has **Time of Day** (Default, Dawn, Morning, Noon, Afternoon, Dusk)
  and **Weather** (Default, Clear, Light Cloud, Overcast). The choices and the light and sky of the round are the
  game's own: the mod changes nothing else, and Default keeps the course as it was made.
- There is no rain. PGA TOUR 2K25's weather setting does not offer it.

### Changed
- **2K25: your MyPLAYER golfer plays your local matches from the moment the game starts.** Until now Quick Play
  and Topgolf gave you the game's stock golfer unless you had opened MyPLAYER or MyCAREER earlier in the same
  session. Offline Career now brings the golfer you saved in when the main menu first shows. If you have never
  made one, nothing changes.

### Tested
PGA TOUR 2K25, Steam build 25894776, from the installed package: the two rows on an official course, picked with
the mouse and with the keyboard; rounds started at Dawn with Clear, at Dawn with Overcast and at Dusk with Light
Cloud; the rows after the game hides them again; the saved golfer in the Quick Play and Topgolf lobbies and on the
first tee, straight after starting the game. Not tested: a course made in the designer, a match with several
players, and a gamepad. PGA TOUR 2K23 and 2K21 get no new code in this release; the installed package was
started in each and reached the menu with a clean log.

## 0.12.0 - 2027-01-02

### Added: Topgolf and Challenges in PGA TOUR 2K25 ([#4](https://github.com/xk0fe/pga2k-openfairway/issues/4))
- **Topgolf.** The TOPGOLF tile is on the HOME tab. NEW MATCH starts a local match, solo or with guests on the
  same PC. The other three choices in its menu are online ones, and the game says so when you pick them.
- **Challenges.** A new mod, on the PLAY tab. The game ships with its challenges, but reaches them through a map it
  gets from its servers, so offline its own menu is empty. The mod lists 236 of them by course, shows each one's
  limits and objectives in the game's own words, and starts it through the game's own lobby. The objectives you
  meet are counted and kept in `mods\Challenges\data\stars.json`.
- Nothing is paid out for a challenge. The game's rewards for them are VC, which is store currency.
- Left out of the list: the developers' test and showcase set-ups, two unfinished entries, and 11 challenges on
  courses that are not in the game's files.

### Changed: what is on after installing
- **Immersive Mode and The Climb are optional and start switched off.** A new install has the offline menu, the
  intro skip, the offline career, offline progression and (in 2K25) Challenges on. Switch the other two on in the
  launcher or with F8 in the game.
- **When you update:** Immersive Mode is switched off once. The Climb is switched off once too, unless you have a
  Climb career in that game, in which case it stays on. Whatever you choose afterwards is kept through later
  updates: the installer decides on or off only once for each mod (`OpenFairway\mod-defaults.txt`).
- **The main menu only offers what is switched on.** THE CLIMB is shown when that mod runs. In 2K25 the PLAY tab
  holds Challenges, The Climb and Training; with neither mod on there is no PLAY tab and Training is under DESIGN.

### Fixed
- **The custom main menu could switch itself off during a session**, leaving the game's own menu with its online
  tiles. The menu kept looking through tabs it had taken off the menu, which the game was free to delete. They are
  now kept for as long as the menu uses them. Seen in 2K25 after backing out of a lobby.
- **2K25: the main menu sometimes came back with dimmed tiles that did nothing**, and with every tab in HOME's
  layout, until the game was restarted. About one return to the menu in ten, more often after a round. The menu
  refreshed its tiles a moment before the game had finished showing the menu; it waits for that now.
- **2K25: QUICK PLAY did nothing after a visit to the Topgolf lobby.** Coming back from a lobby the game makes
  its own tiles anew, and the menu now refreshes for them each time instead of once.
- **Esc in a mod's screen could reach the game as well**: it closed the screen and brought up the game's EXIT
  GAME question. The game got its input back the moment the screen closed, with the key still held. It now gets
  it back once the key or button is let go. Seen in 2K25 on the Challenges list after a round.
- A tile of the game's own that the game greys out while offline is usable when a mod puts it on the menu. Tiles
  moved between tabs are no longer lost when the tab they came from is laid out first.
- **The menu banner turned white after a round** (2K25). The game unloads the course photo behind the wordmark
  when a round starts; the banner now gets a new one.
- **Immersive Mode stays out of Topgolf, challenges, lessons, the practice ground and course designer test
  play.** There the game places the golfer for each shot, and there is no way to the ball to travel.
- **2K21: the MyCAREER card shrank to a thin row** once you had been anywhere and come back to the menu, and it
  showed Local Match's line of text. It keeps its card now, with its own text.
- **Immersive Mode kept the walk on screen when the round ended during it**, with the results waiting behind
  it. The walk now ends as soon as the game puts another screen in front of the round.
- In 2K23 and 2K21 the notice after a round pointed to The Climb's Pro Shop even with The Climb switched off. The
  experience is still counted; the notice is only shown while The Climb is on.
- The round notice said "1 holes".

### Documentation
- **[The included mods](docs/mods.md)** is a new page with every mod in detail: what it does, which games it
  runs in and which kinds of play it affects. The Climb and Immersive Mode moved there from the README, which now
  covers installing, what works in each game and the list of mods.

### For developers
- `"default": "off"` in a bundled mod's `mod.json` makes it optional.
- `GameTile.Topgolf` is the TOPGOLF tile in 2K25.
- `ctx.Runtime.Hold(obj)` keeps a game object alive until `Release(handle)`. Use it for objects a mod needs for
  a while; `Pin` is for those it needs until the game closes.

## 0.11.1 - 2027-01-01

### Fixed: the PGA TOUR 2K21 career ([#3](https://github.com/xk0fe/pga2k-openfairway/issues/3))
- **The career moves on after a round.** A finished round used to leave the career where it was: the home offered
  the same event again, and the game showed network errors. The game was sending the scorecard, the event and the
  season to its server and waiting for an answer. Those requests are now answered on your PC. The event is
  completed, the next one comes up, and a finished season leads to the choice of the next tour. The career is
  saved after every round, when a season ends and when a new one starts.
- **Your season points are kept.** The game asked its server for your results of the season's earlier events each
  time the career was opened. They are now kept in `mods\OfflineCareer\data\season-results.txt` and given back
  to the game, so the standings are right after a restart.
- **Your player level is kept.** The experience a round earns was only held by the server. It is now kept in
  `mods\OfflineCareer\data\level.txt` and given back at the next start, and the header shows the level that goes
  with it.
- The "unknown network error" notices (HB-RS) that the career raised offline are closed out of sight.

### Not unlocked
In 2K21 a new level pays out currency and a store item. OpenFairway does not hand those out: the project's rule is
that nothing from the store is unlocked, and that covers what the game itself would have given. The level goes up,
the reward notices are not shown, nothing is added to your wardrobe, and the balance stays at zero.

### For developers
- `ctx.Ui.ClosePopups(text)` closes any game popup whose message contains the text, through the popup's own
  cancel handler. It is for notices the game raises about something a mod already looks after.

### Known limits (2K21 career)
- A round in progress is not offered again after the game is closed: the home shows the event as not started.
  Finish a round in one sitting.
- After a season the game lets you pick any tour. It does not work out promotion from the standings, because it
  asks its server for that.
- Results of events played with 0.11.0 or earlier are not in the standings; events played from now on are.

### Testing
In 2K21, starting from a career that 0.11.0 had left on a finished Q-School round (the state in the report): the
round was played again and the career went on to the tour choice. A Korn Ferry Tour season was started and its six
events played, with the game closed and started again after most of them. Each time the next event was up, and
the level and a zero balance were in the header. The season's points were kept from the third event on, when that part
was added: after two more events and two restarts the standings showed their sum. The season ended at the tour
choice, and a PGA TOUR season was started and saved. A new career with no save was also started, its Q-School round
played and the game restarted. The installed 0.11.1 package was then run through a tour choice, a new season and
one more event. After the level-ups the game's list of unlocked items was empty. 2K23 and 2K25 were
started with the same build and their careers opened as before. The career and offline-guard test projects pass.

Not tested: a round ended by holing out on the 18th. Every round was ended with the game's debug call that
completes the course, two of them after 17 holes played stroke by stroke, because the debug hole-out never reaches
the last hole. Also not tested: events set to more than one round, sponsor contracts on the PGA TOUR, and the
career's Statistics and Records pages. The runs were driven through the developer console, so physical keyboard
and controller input was not used. If your career still does not move on, please reopen the issue with
`OpenFairway\logs\openfairway.log`.

## 0.11.0 - 2026-12-31

### New mod: Immersive Mode
- **You go to your ball yourself.** After a shot the screen fades, your golfer is back where they hit from, and
  you walk, run or drive a golf cart to the ball. When you arrive the game takes over for the next shot. After
  holing out you travel from the green to the next tee the same way. Esc or B skips the rest of the way at any time.
- **A golf cart to drive.** The cart is the game's own course prop, parked beside you. W and S drive, A and D steer.
  It is slower in the rough and in sand, cannot turn sharper than its tyres hold at speed, and stops at water,
  walls and grandstands.
- **Suspension.** The cart's body rides on springs over the ground under its four wheels: it squats when you set
  off, dives when you brake, leans out of bends, rocks over rough ground, and settles when the driver sits down.
- **Getting in, driving and getting out are animated.** The golfer walks round to the driver's side, steps on to
  the floor and sits down, takes the wheel with both hands, moves them round it as you steer, looks into the
  bends and is thrown a little by them, then lets go, stands up and steps down beside the cart.
- Water cannot be walked or driven through: go round it, or skip. The trip waits for the game's own pop-ups and
  tutorial tips. Shots under 8 metres are not walked. Online rounds are left alone.
- Settings in `mods\ImmersiveMode\data\settings.json`: `Cart`, `MinDistance`, `BetweenHoles`, `Enabled`.

### Fixed
- Screens that hide the game's interface now keep it hidden. Hints that the game showed a moment later, such as
  2K21's scouting tips, used to appear on top.

### For developers
- `tools/make-moves.ps1` now also builds the sitting and driving clips (`openfairway-seat`), from the same
  public-domain library.
- With `debug.txt` in the mod's data folder, Immersive Mode adds console actions for testing without a hand on
  the controls: `immersive.hit`, `immersive.input`, `immersive.auto`, `immersive.springs`, `immersive.state` and
  others.
- When the developer console gets no answer from the game for 30 seconds, it now says how many frames have run and
  whether the game stopped inside OpenFairway's own work or outside it.

### Known limits
- The cart is one solid model in the game, so its wheels and its steering wheel do not turn, and the wheels move
  with the body. It makes no sound.
- Spectators and bushes do not stop the golfer or the cart, and at a tee the cart may be parked among the
  spectators.

### Testing
In 2K25, 2K23 and 2K21: a shot followed by the trip to the ball by cart, getting in and out looked at frame by
frame in slow motion, holing out followed by the trip to the next tee, and the game's hints staying hidden on the
way. In 2K25 also the whole way on foot, a wall in the way, skipping with Esc, and the springs measured on a set
drive: about 2 degrees of squat setting off, 4 of dive under the brake and 4 to 6 of lean in a bend. In 2K23 also
water in the way on foot and in the cart, and the cart switched off in the settings. In 2K21 the trip waits for the
tips the game shows a new player. The Climb's walking was measured again in 2K23 and is unchanged.

One run in 2K23 stopped responding during a drive to the next tee, with no crash report. It did not happen again
in over twenty further trips there, and the cause is not known. If the game ever stops on the way to the ball,
please report it with `OpenFairway\logs\openfairway.log`.

The runs were driven through the developer console with a test auto-pilot, so physical keyboard and controller
input, rounds with more than one player, and other courses still need playtesting. The auto-pilot does not steer
round trees, water or grandstands; a player has to.

## 0.10.0 - 2026-12-31

### The Climb: movement on foot
- **Real animation.** Standing, walking and running are now animation clips played on your golfer by the game's own
  animator, in place of a stride worked out by code. The three clips come from Quaternius's Universal Animation
  Library, which is in the public domain (CC0), and ship with the mod.
- **Feet stay where they are put.** A foot on the ground is held there from the moment the heel comes down until the
  toes leave: by the heel first, then by the ball of the foot as it rolls on to the toes. On slopes too.
- **Turning on the spot.** Asked to go another way while standing, the golfer steps round a foot at a time and sets
  off when they face it. On the move the golfer goes the way they face, slows through a sharp turn and leans into a
  bend at a run.
- **A natural stand.** Upright, feet together, arms at the sides, with the small movement of somebody waiting.
- **People in the way.** The golfer walks round somebody in their path and no longer walks on the spot against them
  or against the edge of the job's area.
- **The people on a job** step round to face you instead of swivelling, and go from a practice swing back to
  standing without a jump.
- The golfer's club is put away while they are on foot.

### For developers
- `tools/make-moves.ps1` builds the animation file from the library with the Unity editor, and rewrites it so that
  all three games can load it.
- With `debug.txt` in the mod's data folder, the console action `climb.roamtrace` records the feet frame by frame
  and `tools/foot-slip.py` measures how far they move while on the ground.

### Testing
In 2K25, 2K23 and 2K21, with the release installed: standing, walking, running, turning on the spot and sharp bends
with the feet traced frame by frame, then the coaching job played from start to pay with the game forced to clear
its memory along the way, and three more jobs started one after another in the same session. On a straight walk or
run a foot on the ground moves about a millimetre a frame. In a sharp turn a planted foot turns on the spot with the
body, or is picked up and put down again, and moves two or three centimetres in a frame while it does. In 2K25 also
a slope of about 1 in 6, walking into and round a person, and tight circles (those in 2K23 too). The golfer was a
man in 2K25 and 2K23 and a woman in 2K21. The runs were driven through the developer console at a steady frame rate,
so physical keyboard and controller input, low or uneven frame rates, steeper ground and other courses still need
playtesting.

## 0.9.0 - 2026-12-30

### PGA TOUR 2K21: career rounds no longer close the game
- Finishing a MyCAREER round could close the game on the way to the experience screen (issue #2). That screen asks
  for the Club Pass season, which does not exist offline, and reads it without checking. It now gets an empty
  season: no rewards, and one tier that cannot be reached.

### The Climb: jobs on foot
- **The people on a job are their own characters.** Each one is made up by the game's character creator, with their
  own face, build, hair and clothes, instead of your golfer in other colours. They carry a club and turn their
  head to you when you walk by. The game's real players are never used.
- **Walking is rebuilt.** Each foot is planted on the ground and stays there until it steps, on slopes too. Hips,
  spine, arms, head and the club follow the stride, and the golfer turns, starts and stops smoothly.
- **Running.** Hold Shift, or the right trigger, or click the left stick. The camera pulls back a little.
- The golfer turns to face whoever they talk to instead of snapping round, and looks at people in reach.
- Fixed a crash that could close the game during a job, more likely the longer it lasted. The job kept hold of
  parts of the scene that the game was free to clear away.

### Testing
In 2K21, 2K23 and 2K25: a job played from start to pay on foot, walking and running between people, with the game
forced to clear its memory repeatedly along the way. Leaving a job halfway was checked in 2K23. The 2K21 career
fix was checked on a Q-School round finished through the developer tools: the experience screen, the results and
the career home all appear. The runs were driven through the developer console, so physical keyboard and controller
input, steep slopes, and a 2K21 career round played by hand from first shot to last still need playtesting.

## 0.8.0 - 2026-12-30

### The Climb: jobs on foot
- **Work a Shift → Play Shift** now puts you on the course on foot. On the first tee you walk your own golfer around
  the hole in third person and talk to the people there. Works in 2K21, 2K23 and 2K25.
- Range technician: collect the stray range balls for the head professional and give a member the right yardage.
- Pro shop club tester: ask three members what is wrong with their game, choose a demo club for each from the shop
  manager and deliver it.
- Short game coach: watch three juniors swing and tell each one what their tempo needs.
- Right answers earn tips on top of the wage. Finishing the job pays you, spends one day and puts you back at your
  ball with the round intact. Leaving early costs nothing.
- Walk with WASD or the left stick, look with the arrow keys or the right stick, talk with E or A, answer with 1 to 4
  or a click, leave with Esc or B.
- The other characters are made from your own golfer's model in different colours. If a course cannot be walked,
  the shift falls back to the golf task from 0.7.1. Quick Shift is unchanged.

### Other
- The README is shorter and starts with how to install.
- Developer console: struct arguments (`v:`, `x:`) and the `mem` and `hex` commands.

### Testing
Completed all three jobs in 2K21, 2K23 and 2K25, including pay, tips and returning to the round. The runs were
driven through the developer console. Physical keyboard and controller input, and leaving a job halfway, still need
playtesting in this build.

## 0.7.1 - 2026-12-29

- In 2K25 MyCAREER, ignore an old checkpoint when the same golfer's event record has already counted that round.
  This addresses Q-School continuing on the previous round's final hole. Keep legitimate mid-round resumes.
- Play The Climb's jobs on the week's native course with your golfer. Calibrate carry distances, test three clubs
  or demonstrate a green in regulation. A live HUD tracks progress, and the wage is paid once when the goal is met.
- Quick Shift and the separate Test Your Bag challenge remain available. Existing job IDs and career saves carry over.

## 0.7.0 - 2026-12-29

### PGA TOUR 2K21
- The installer and launcher now detect Steam's PGA TOUR 2K21. Use **GAME** to switch editions. Each game has its own mods and saves.
- Open **PGA TOUR → MyCAREER** for the game's offline career, or **PGA TOUR → THE CLIMB** for the story career. Q-School resolves tournament course names against the local course catalog.
- The 2K21 menu includes local matches, MyPLAYER, practice, the course designer and the F8 mod manager. Tested on Steam build 20239485 with 44 local courses.

### The Climb on all three games
- The same six-tier career now runs on 2K21, 2K23 and 2K25. Find it under CASUAL in 2K23.
- Choose **Work a Shift → Play Shift** to collect range balls, deliver club boxes or coach junior golfers on a 3D practice ground. Move with WASD or the left stick, interact with Space or A, and return to the counter to collect pay. Esc or B leaves without spending a day. Quick Shift is still available.
- Buy Kestrel Works, Copperline or Northstar Pro gear in the Pro Shop. **Test Your Bag** gives you four shots at targets. Aim with A/D or the stick, hold Space or A to set distance, then release. Upgrades affect timing, ball forgiveness and simulated events. Your best score is saved.
- In 2K21 and 2K23, completed rounds award local XP. Equipment tiers become free to claim at 1,200, 4,800 and 12,000 equipment XP. 2K25 keeps its MyPLAYER progression.

- Keep the OpenFairway wordmark visible when switching menus unloads unused textures.

### Scope and testing
The fantasy clubs belong to The Climb. Native tournament play uses the game's own bag. Store items, VC and branded equipment stay unchanged. Topgolf remains specific to 2K23.

Tested the 2K21 Q-School opening, first tee and career reload, local match setup, and the four-shot challenge. Tested the 3D scenes across all three games and completed all three job types across 2K21 and 2K25. Full seasons, end-to-end XP from a finished native round and physical controller input still need playtesting.

## 0.6.0 - 2026-11-25

### PGA TOUR 2K23
- OpenFairway runs in PGA TOUR 2K23 as well as 2K25. The installer sets it up in every supported game Steam has, each
  with its own mods. In the launcher the GAME button above SETTINGS picks the game (remembered for next time); its list
  also offers a game Steam has without OpenFairway, and a scan of the Steam libraries.
- In 2K23: the offline guard (its servers are tgc5pc and tgc4pc.hb-studios.com), the mod loader, the developer console
  and the type dump; custom screens and the in-game mod manager; Skip Intro Videos.
- The offline main menu in 2K23, four rows to a tab as the game draws them: HOME with MyPLAYER, MyCAREER and MODS under
  the wordmark, CASUAL with LOCAL MATCH, TOPGOLF and TRAINING, DESIGNER with NEW COURSE and MY COURSES, and the offline
  alerts replaced. The game's own MyPLAYER, local matches (with its course picker) and Topgolf work offline as they are.
- **Offline Career** 0.3.0 runs MyCAREER offline in 2K23 too: Q-School to the PGA TOUR, rounds, results and seasons,
  saved on this PC. The game keeps its own golfer there, so the mod leaves MyPLAYER alone, and it tells the game it is
  online only to get into the career, so finished rounds are not sent anywhere and no network errors show.
- The course list (`ctx.Ui.Courses`) in 2K23 comes from the game's own offline storage, the way its course picker
  gets it, a moment after the main menu first shows. `OpenMatch` works there too, with the round length chosen.
- Not in 2K23 yet: The Climb and Offline Progression.
- Settings, GAMES: "Find PGA TOUR games" says which games OpenFairway supports and scans the Steam libraries for them;
  under it, how each game stands. ADD sets OpenFairway up in a game installed later, from the copy the launcher runs
  from, with the mods made for that game (the installer now keeps a copy of every bundled mod for this). Updating
  from 0.5.0 in the launcher keeps 2K25 up to date; ADD (or the installer) then adds 2K23.

### Platform
- The game layer: everything that knows a game's own code is in `src/OpenFairway.Core/Games`, and what differs between
  the games is one profile each (`GameProfile.cs`): where their code is, their offline options, their menu layout,
  how they start a match. The platform, the mod loader and the mods reach the game only through it.
- `mod.json` `"games"` lists the games a mod is made for (`pga2k25`, `pga2k23`); a mod without it is taken to be for
  2K25. A mod for another game is left out and not listed. `ctx.Game` says which game is running.
- A mod can support several games from one folder: a folder per game named after it (`pga2k25`, `pga2k23`) with
  that game's DLL and files, and `shared` for what they share, so assets and libraries are not kept twice. The
  platform loads the running game's DLL and finds libraries in `shared`; `ctx.ModFile("assets/x.png")` finds a file
  the same way. Installing such a mod into a game copies only that game's folder and the shared one. A mod's games
  come from its game folders when mod.json does not list them.
- Classes asked for by 2K25's assembly names (`HB.Golf`, `HB.Golf.Plugins`) are found in 2K23 too, where the game's
  code is `Assembly-CSharp`.
- `GameTile.MyPlayer` (2K23's own MyPLAYER row) and `GameTile.Topgolf` (the local Topgolf match).
- Looking up a method of a class that was not found no longer reaches the game's runtime (which would crash it).

### Launcher
- The scene is a blueprint: the turning scan of the hole dissolves, along a ragged edge traced in ink, into a plan of
  the same course drawn on the same ground and turning with it (OpenStreetMap's fairways, greens, bunkers, water,
  paths and hole routings, the lidar's contour lines, a symbol for every tree), on a drafting sheet with a grid and a
  title block. It makes one slow turn every 40 seconds. Map data © OpenStreetMap contributors (ODbL).
- The hole is drawn live in 3D on the graphics card (OpenGL 3.3), a fresh picture every display refresh, so the turn
  is perfectly smooth on any display. Without OpenGL the launcher shows a still. The launcher is smaller for it: the
  scene it draws is 2.3 MB, where the turning pictures were 9 MB.
- The line under the name says what the launcher is: a mod manager and offline launcher for PGA TOUR 2K.
- The project is now at github.com/xk0fe/pga2k-openfairway, and the launcher looks for updates and release notes
  there. The old address forwards, so 0.5.0 still finds this update.
- The installer stops before it changes anything while the OpenFairway launcher is open from a game it would update.
  Before, it could leave that game half installed.

### Mods
- **Offline Main Menu** 0.6.0 lays out 2K23's menu as well as 2K25's.
- **Offline Career** 0.3.0 runs in 2K23 too.
- **Skip Intro Videos** 1.1.0 runs in 2K23 too.
- Offline Main Menu, Offline Career and the Course Browser example need OpenFairway 0.6.0 (`ctx.Game`,
  `ctx.ModFile`). Offline Progression and The Climb stay 2K25 only.

### Docs
- [Adding a game of the series](docs/adding-a-game.md): the game list, the game's profile, finding its code with
  the type dump and the developer console, the mods, and what to check before it ships.
- The README lists what works in each game in its own table.

## 0.5.0 - 2026-11-24

### Launcher
- Redesigned: a turning 3D scan of a real golf hole in the middle (USGS lidar for the shape and trees, a USDA aerial
  photo for the colour, both public domain, see `THIRD-PARTY-NOTICES.md`), status on the left, Settings, Mods and
  Play on the right. Titles are upright; PLAY is a strip of mowed fairway, and the status turns green when all is
  well.
- Status card: the game's Steam build, the loader, the OpenFairway version and updates at a glance, under one state
  (Ready, Update, Starting, Loaded, Action needed, Not loaded).
- Play follows the start and confirms, from the platform's log, that OpenFairway loaded inside the game. The
  launcher then steps aside and comes back when the game closes, with how the session went.
- Problems say what happened and what to do, with Retry, Open logs and Copy details (a report for an issue, with your
  user folder left out).
- Updates from GitHub releases: download, SHA-256 check against the digest GitHub lists, install through the
  package's own installer, restart. Mods, settings and saves stay.
- What's new: the release notes of every version, from GitHub or, offline, the ones that came with the launcher.
- Settings: keep the launcher open while you play, update checks and pre-releases, the in-game mod manager key, launch
  options for the game, verify game files, detailed log, developer console, type dump.
- Mods: full details for each mod (what it needs, how it did last time); drop a mod's .zip or folder on the window
  to install it. A mod that is replaced keeps its saved data.
- Starting the launcher again brings back the open one. `--play` starts the game straight away.

### Platform
- `config.json` `"LogLevel": "detailed"` adds the in-game screens' step-by-step lines to the log; they are off by
  default now.
- `mod.json` can say what a mod needs: `openfairway`, the oldest platform version it works with (an older platform
  leaves it out and says why), and `requires`, the mods it needs (a warning when one is off).

### Mods
- **Offline Main Menu** 0.5.0: F8 opens and closes the mod manager anywhere in the game; the key is set in the
  launcher.
- **Offline Progression** declares that it needs Offline Career.

## 0.4.0 - 2026-11-23

First public release.

### Platform
- Offline boot into the game's own main menu, with only what works offline.
- Launcher redesigned: the fairway wordmark, a turning 3D golf hole, mod switches, one Play button.
- In-game mod manager in the game's own style.
- Custom screens: `IUiCanvas.Slide` (fills that glide between positions), `Clickable(..., onHover)`.
- Main menu banner can show a logo image (`MenuBanner.LogoPath`).
- Modding guide and API reference (`docs/index.html`), and four example mods (`examples/`).
- Developer tools find the game through Steam or `OPENFAIRWAY_GAME`.

### Mods
- **Offline Progression** (new): rounds played offline award club, ball and golfer XP, which 2K's servers would award
  online. Club levels unlock upgrades. 3x pace by default.
- **Offline Career** 0.2.0: MyCAREER and MyPLAYER offline; an action for equipment XP.
- **Offline Main Menu** 0.4.0: the OpenFairway banner and the new mod manager.
- **The Climb** 0.3.0: redesigned in the game's own look; broadcast-style leaderboard and scorecard; the test career
  no longer gives the real golfer XP.
- **Skip Intro Videos** 1.0.0.
