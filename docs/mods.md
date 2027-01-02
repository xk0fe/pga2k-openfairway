# The included mods

OpenFairway is a platform and a set of mods that come with it. This page describes each of those mods: what it
does, which games it runs in, which kinds of play it affects, and what you can change.

| Mod | After installing | 2K25 | 2K23 | 2K21 | Where it acts |
|---|---|---|---|---|---|
| [Offline Main Menu](#offline-main-menu) | On | Yes | Yes | Yes | The main menu, and F8 anywhere |
| [Skip Intro Videos](#skip-intro-videos) | On | Yes | Yes | Yes | Starting the game |
| [Offline Career](#offline-career) | On | Yes | Yes | Yes | MyCAREER; in 2K25 also MyPLAYER and your golfer in local matches |
| [Offline Progression](#offline-progression) | On | Yes | Yes | Yes | After every round you finish |
| [Offline Pro Shop](#offline-pro-shop) | On | No | No | Yes | MyPLAYER: the clothing and golf bag shop |
| [Challenges](#challenges) | On | Yes | No | No | Its own entry on the PLAY tab |
| [Match Conditions](#match-conditions) | On | Yes | No | No | The local match screen (Quick Play) |
| [The Climb](#the-climb) | Off | Yes | Yes | Yes | Its own entry on the menu |
| [Immersive Mode](#immersive-mode) | Off | Yes | Yes | Yes | Rounds on a course, between shots |

All of them run with the game cut off from the official servers. None of them changes a game file, and none
unlocks anything that is sold: no DLC, no passes, and no currency or store items in a game whose servers are
still running.

**On and off.** Switch mods in the launcher, or with F8 in the game. A change takes effect the next time the game
starts. The Climb and Immersive Mode are optional extras and are installed switched off. The installer decides on
or off only once for each mod, so what you choose afterwards is kept through every update.

**Settings and saves.** Each mod keeps its files in `<game>\OpenFairway\mods\<Mod>\data`. Each game has its own.

## Offline Main Menu

The game's main menu is built around its online services. This mod lays it out again with only what works
offline, and adds the mod manager.

| | 2K25 | 2K23 | 2K21 |
|---|---|---|---|
| First tab | HOME: Topgolf, Quick Play, MyCAREER, MyPLAYER | HOME: MyPLAYER, MyCAREER, Mods | HOME: OpenFairway (mods), Settings, Exit |
| Playing | PLAY: Challenges, The Climb, Training | CASUAL: Local Match, Topgolf, Training, The Climb | PLAY NOW: Local Match. PGA TOUR: MyCAREER, The Climb. TRAINING. MyPLAYER has its own tab |
| Course designer | DESIGN | DESIGNER | DESIGNER |
| Mod manager | F8, or MODS on the banner | F8, or the Mods row | F8, or the OpenFairway tile |

- Entries of optional mods are shown only while those mods are switched on. In 2K25 the PLAY tab is left out when
  neither Challenges nor The Climb is on, and Training moves to DESIGN.
- The "go online" prompts are gone, and the game's offline warning becomes a short OpenFairway notice.
- **F8** opens the mod manager anywhere in the game. You can change the key in the launcher's Settings.
- It acts on the menus only. Nothing changes during a round.

## Skip Intro Videos

Skips the intro videos and the timed logo screens, so the game reaches its title screen in a few seconds. It acts
only while the game starts. All three games.

## Offline Career

The game's own MyCAREER, with the save kept on your PC instead of on the game's servers.

| | 2K25 | 2K23 | 2K21 |
|---|---|---|---|
| MyCAREER with a local save | Yes | Yes | Yes |
| MyPLAYER: create and edit a local golfer | Yes | The game's own | The game's own |
| Your MyPLAYER golfer in local matches | Yes | The game's own | The game's own |
| Season points and player level kept between sessions | In the save | In the save | Yes, kept by the mod |

- It acts in MyCAREER, and in 2K25 in MyPLAYER. Local rounds and the other modes do not need it.
- **2K25:** once you have made a golfer in MyPLAYER, Quick Play and Topgolf tee off with that golfer from the
  moment the game starts. Without one the game gives you its stock golfer, as before. CHANGE GOLFER in the
  Quick Play lobby still lets you pick somebody else.

<p align="center"><img src="images/match-golfer.jpg" alt="The Quick Play lobby with the game's stock golfer and with your MyPLAYER golfer" width="860"></p>

- In 2K21 the game expects its server to confirm every round, event and season. The mod answers those requests
  on your PC, so the career moves on after a round.
- Nothing is handed out: the local golfer starts as the game's default golfer. In 2K25 and 2K23 level rewards
  that are currency or store items are not given. In 2K21 they are what the [Offline Pro Shop](#offline-pro-shop)
  pays, and without that mod they are not given either.
- In 2K21 a Q-School that is played again is started by the game under the same name. Its old result is no
  longer carried into the new attempt (until 1.1.0 that made the game report the season as corrupted after a
  restart).
- Known limit in 2K21: a round in progress is not offered again after the game is closed. Finish a round in one
  sitting.

## Offline Progression

Online, the game's servers award experience after a round. Offline nothing would, so this mod does. It needs
Offline Career.

- **What counts:** every round you finish on your PC. That is local rounds, MyCAREER rounds and The Climb's
  finals; in 2K25 and 2K23 a Topgolf match, and in 2K25 a challenge, count as a round of one hole.
- **2K25:** your golfer earns XP and levels in MyPLAYER, and your clubs and ball earn XP. Each club level unlocks
  one of that club's upgrades in MyPLAYER > GOLF BAG.
- **2K23 and 2K21:** the XP is kept by the mod. It is what The Climb's gear is earned with, so it only shows
  while The Climb is on. It is counted either way.
- **Pace:** three times the normal rate. In `mods\OfflineProgression\data\settings.json`, `"Rate"` changes it
  and `"GolferXp": false` leaves the golfer out.
- Only experience from playing is given. No VC, store items, tokens, fittings or pass rewards.

## Offline Pro Shop

PGA TOUR 2K21 only. It needs Offline Career.

PGA TOUR 2K21's servers were shut down. The game kept your balance, the list of what you own and every purchase
on them, so the MyPLAYER shop still shows its clothing and clubs but answers "Connection Required" when you try
to buy. This mod keeps those three things on your PC instead, and the shop works again.

<p align="center"><img src="images/shop-2k21.jpg" alt="The PGA TOUR 2K21 clothing shop with owned items, prices and the balance in the header" width="760"></p>

- **How you earn:** the way the game always paid. Each golfer level pays currency (the game's own amount, 250)
  and unlocks that level's items. You level up by playing rounds. The first time the mod runs it pays for the
  levels you already have.
- **How you spend:** MyPLAYER > Clothing or Golf Bag, pick an item, PURCHASE or PURCHASE & EQUIP in the game's
  own prompt. The price comes off your balance and the item is yours. If you cannot afford it, the mod says how
  much is missing.
- **Where it shows:** the balance is in the game's header next to your level. After a round the game shows its
  own "Currency awarded" and "New item unlocked" notices.
- **What can be bought:** only what the game itself sells for currency. Items that belong to paid content, a
  sponsor, a rival or the Clubhouse Pass are left as they are.
- **Where it is kept:** `mods\OfflineShop\data\wallet.json`, on your PC. Nothing is sent anywhere, and the
  balance cannot be used outside this offline game.
- It acts in MyPLAYER's shop screens and when a golfer level is reached. It does not change rounds.
- Not in PGA TOUR 2K23 until its servers close (12 March 2027), and not in PGA TOUR 2K25.
- Known limits: after a purchase the price in the panel beside a clothing list stays until you move to another
  item. Buying club parts (shafts and grips) and logos goes through the same prompt but was not tested.

## Challenges

PGA TOUR 2K25 only.

PGA TOUR 2K25 comes with a few hundred challenges: hit the targets, save par from the bunker, ace the island
green. The game keeps them behind a map that it gets from its servers, so offline its own CHALLENGES menu is empty.
The Challenges mod lists them by course instead and starts them through the game's own lobby.

- **PLAY > CHALLENGES** opens the list. Pick a course, pick a challenge, press PLAY.
- Each challenge shows its objectives. The ones you meet are counted and kept on your PC, in
  `mods\Challenges\data\stars.json`.
- Nothing is paid out. The game's rewards for challenges are VC, which is store currency and needs its servers.
- Challenges made for a named professional are played as that golfer, as in the game.
- The game's unfinished entries and its developers' test set-ups are left out, and so are challenges on courses
  your copy of the game does not have.

It acts only in the challenges it starts. While one is running, Immersive Mode stays out of it.

## Match Conditions

PGA TOUR 2K25 only.

In PGA TOUR 2K23 you picked the time of day and the weather for a local match. PGA TOUR 2K25 still has both
settings, but it hides them on the courses that come with the game, so every round there starts at the same hour
under the same sky. This mod shows them again.

<p align="center"><img src="images/match-settings.jpg" alt="The match settings without and with Time of Day and Weather" width="860"></p>

- **QUICK PLAY > SETTINGS > CONDITIONS** has **Time of Day** (Default, Dawn, Morning, Noon, Afternoon, Dusk) and
  **Weather** (Default, Clear, Light Cloud, Overcast). Default keeps the course as it was made.
- The choices, and the light and sky of the round, are the game's own. The mod only brings the two rows back.
- There is no rain. PGA TOUR 2K25's weather setting does not offer it.
- It acts on the local match screen. MyCAREER, Topgolf and challenges keep the conditions the game gives them.

<p align="center"><img src="images/match-conditions.jpg" alt="The same tee at the course default, at dawn and at dusk" width="860"></p>

## The Climb

Optional, and off after installing. All three games. It has its own entry on the menu: the PLAY tab in 2K25,
CASUAL in 2K23 and PGA TOUR in 2K21.

The Climb is a career of our own, not one of the game's. You start as a club amateur with a day job and work your way
up six tiers to the World Tour. You train, hire a team, sign sponsors and play tournament finals on the courses in
your game.

<p align="center"><img src="images/jobs.jpg" alt="Coaching a junior clinic on foot" width="760"></p>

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

The Climb is separate from MyCAREER: it has its own save (`mods\TheClimb\data\career.json`) and does not touch
the game's career. Its finals are ordinary local rounds, so Offline Progression counts them and Immersive Mode
works in them.

## Immersive Mode

Optional, and off after installing. All three games.

After a shot you go to your ball yourself. The screen fades, your golfer is back where they hit from, and a golf cart
is parked beside them. Walk, run, or drive there. When you arrive the game takes over again for the next shot.
After you hole out, the same takes you from the green to the next tee.

<p align="center"><img src="images/immersive.jpg" alt="Driving the golf cart to the ball" width="760"></p>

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

### Where it works

| Kind of play | Immersive Mode |
|---|---|
| Local rounds (Quick Play, Local Match) | Yes |
| MyCAREER rounds | Yes |
| The Climb's finals | Yes |
| Topgolf | No: every shot is played from the same bay |
| Challenges (2K25) | No: the game places you for each shot |
| Training, lessons and the practice ground | No |
| Course designer test play | No |
| Anything online | No |

It has been tested with one player. In a round with several players on the same PC each golfer has their own
trip, but that has had little testing.
