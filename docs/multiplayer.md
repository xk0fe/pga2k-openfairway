# Playing with others

OpenFairway keeps the game away from the official servers. That does not have to mean playing alone: players may
connect to each other directly, as long as the game itself stays cut off from those servers. This page says where
that stands for each game. Nothing on it is in a release yet.

| | 2K21 | 2K23 | 2K25 |
|---|---|---|---|
| How the game's own multiplayer travels | Steam lobbies, then player to player through Steam | A Photon server | A Photon server |
| Needs the game's back end for a private match | Only for things around the match | Yes, a Photon server | Yes, a Photon server |
| Plan | Host and join through the game's own private match | A server the community runs | Not while the official servers run |

## PGA TOUR 2K21

A private match in 2K21 is a Steam lobby, and the round itself is sent from player to player through Steam. The
game's own servers are only asked for things around the match: course data, the wallet for money games, and the
scorecards afterwards.

Checked on one PC, in the running game with OpenFairway 1.1.0 and the game offline:

- The game uses its Steam multiplayer back end, and its multiplayer settings have usable values without the server.
- The game's own multiplayer start-up succeeds.
- The game's own "create party" makes a real Steam lobby with the player in it.
- The host screen for a private match gets past the "Connection Required" check once the game's online flag is
  raised, the way Offline Career raises it for the career.
- It then stops on its default course, which it asks the server for. This is the next thing to answer on the PC,
  the same kind of work Offline Career did for the season's courses.

Not checked, because it needs a second player who owns the game: an invitation, joining, and a round together.

Known risks:

- Offline Career gives every player the same local user name. Two players in one match need different ones.
- Courses made in the designer are not sent by the host. Both players need the course.
- Host and guest need the same game build and the same OpenFairway version.

## PGA TOUR 2K23 and 2K25

Both use Photon, and every match goes through a Photon server. There is no player-to-player path. The game's
settings have fields for a self-hosted server, so a community server is possible in principle, but somebody has
to run one, and the game signs in to Photon with a Steam ticket that only the publisher's server can check.
2K23 comes after 2K21. 2K25 waits: its official servers are running, and a second network beside them is not
something this project wants.

## Leagues without live play

In all three games a finished round is a scorecard that the game can replay as a ghost. Two players can exchange
scorecard files and play against each other's ghost on the same course and settings, and a league table is a
folder of scorecards. This needs no connection at all and is the cheapest way to compete.
