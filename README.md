# Straftat Tournaments

Tournament lobbies for STRAFTAT: the tournament map pool, captain map bans and spectator slots.

Press **F6** for the panel. A lobby where the host doesn't use it plays like the game's own.

![The panel](https://raw.githubusercontent.com/dorsth/StraftatTournaments/main/screenshots/panel.png)

## Features

- **Map pool.** The tournament playlist and weapon swapper for 1v1 and 2v2, updated from strafth.com.
- **Match rules.** Matches from the panel play first to 6, with enemy outlines on and friendly fire off.
- **Map bans.** Captains ban maps in turns, with map pictures.
- **Spectators.** 0 to 6 spectator slots on top of the 4 team slots. Spectators see each team in its own outline color, and follow a player or fly freely.
- **Match logs.** For the tournament admins, only while a tournament is on.

Players without the mod can play in a team slot. A spectator slot needs the mod.

![Map bans](https://raw.githubusercontent.com/dorsth/StraftatTournaments/main/screenshots/bans.png)

## Using it

1. The host opens the panel with **F6** and picks 1v1 or 2v2 with the arrows.
2. The host sets the bans per captain. At 0 bans the match plays the whole pool.
3. Once everyone is ready, the host presses start map bans. The captain of each team is its first player, unless the host picks another.
4. Spectators take a seat with the join button, or the host drags players in and out.

## Keys

| Key | Action |
|---|---|
| F6 | Open the panel |
| Esc | Close the panel |
| Drag the top bar | Move the panel |
| Mouse buttons | Switch player, as a spectator |
| Interact key | Free camera, as a spectator |
| H | Hide the text, as a spectator |

The panel key can be changed in Mod Menu or [MONOLITH](https://thunderstore.io/c/straftat/p/Dorsth/MONOLITH/).

## Install

Install with a mod manager, [r2modman](https://thunderstore.io/c/straftat/p/ebkr/r2modman/) or the Thunderstore Mod Manager, and start the game through it. BepInEx is installed for you.

Manual: install [BepInExPack](https://thunderstore.io/c/straftat/p/BepInEx/BepInExPack/), then extract the zip into the game folder.

## Match logs

While a tournament is on (the admins switch this on strafth.com), the mod logs every match you play in a lobby, except as a spectator. It sends the log to strafth.com when the match ends, for the tournament admins only. Outside tournaments it logs nothing. A log holds:

- the match: lobby, host, map pool, bans, maps played and how each ended
- you: Steam id and name, a hashed id for this game install and one for this PC (to tell when two accounts play from one computer), and the account that owns the game when it's played through Steam family sharing
- timing: game time against real time, frame rate, game speed, time paused
- your sensitivity and field of view
- your loaded mods and their versions, mods that change aiming or shooting, and any code in the game that isn't the game's or a mod's own; for code from outside the BepInEx folders, the names of what's in it and which parts run
- your hits, kills, deaths and spawns, and 25 times a second while you're alive: how far your view turned from your mouse and from anything else (and when in the frame), whether you fired, and whether your crosshair was on a player
- when you press and release the left and right mouse buttons while alive, to a tenth of a millisecond, to catch auto clickers and click macros

The log holds nothing else from your computer: no files, paths or other hardware details. If strafth.com can't be reached, the log waits in `BepInEx/config/StraftatTournaments-unsent` and goes out the next time the game starts.
