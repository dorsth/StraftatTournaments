# Straftat Tournaments

Tournament lobbies for STRAFTAT with map bans and spectator slots.

Press F6 in game to open the panel.

The host, captains and spectators need it. Other players can join a team without it.

## Features

- **Map pool:** the 1v1 or 2v2 playlist and weapon swapper of the tournament come from strafth.com and stay up to date. They show in the game's own lists as "Straftat Tournaments: <name>".
- **Match rules:** a match the host starts from the panel plays the map pool, first to 6, enemy outlines on, friendly fire off. After the match, the playlist and swapper of the host go back to what they were.
- **Map bans:** the two captains ban maps in turns, or pick None to skip a turn. At 0 bans per captain the whole pool plays.
- **Captain:** the first player with the mod on each team, unless the host picks another in the panel.
- **Spectators:** 0 to 6 slots on top of the team slots. Each team shows in its own outline color, and a spectator follows a player or flies freely.

## How to use

| Key | Does |
|---|---|
| F6 | Opens or closes the panel |
| Esc | Closes the panel |
| Left or right mouse button | Next or previous player, as a spectator |
| Interact key | Free camera on or off, as a spectator |
| H | Hides the spectator text |

- **Settings:** in the panel or the config file. [MONOLITH](https://thunderstore.io/c/straftat/p/Dorsth/MONOLITH/) and [Mod Menu](https://thunderstore.io/c/straftat/p/kestrel/Mod_Menu/) only have the panel key.
- The host picks 1v1 or 2v2 and the bans per captain, then presses Start map bans once everyone is ready. At 0 bans the button is Start match.
- To spectate, press Join in the spectators box of the lobby. A new lobby has 0 spectator slots until the host adds some.

## Installation

1. Mod manager: install it with [r2modman](https://thunderstore.io/c/straftat/p/ebkr/r2modman/) or the Thunderstore Mod Manager and start the game through it. BepInEx is installed for you.
2. Manual: install [BepInExPack](https://thunderstore.io/c/straftat/p/BepInEx/BepInExPack/), then put the files from the zip in the game folder.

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
