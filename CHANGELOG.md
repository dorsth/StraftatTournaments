# Straftat Tournaments changelog

## 1.6.0 - 2026-12-08
- Lobbies of more than 4 players with STRAFTH: STRAFTH places the player rows and the 3D players itself, and this mod only hides the spectators. Before, both moved them, and players 5 to 8 sat on top of the 4th place.
- A spectator who leaves the lobby is taken off the spectators. Before, coming back they got a seat but never played.
- A captain who leaves during the map bans: the turn goes to the first player of their team still in the lobby. The host can also make someone else captain in their place.
- A rematch of a match started from the panel is logged as one from the panel too.
- The panel and the spectator box read the lobby a few times a second, not every frame. Nothing you see changes.
- The update notice in the main menu has an x that hides it until you restart the game. Under the mouse the notice and its x light up as one.

## 1.5.9
- README: the line about the panel key reads "Press F6 to open the panel, in a lobby." The key table says F6 opens or closes the panel. Nothing in the mod changed.

## 1.5.8
- README: the line about a lobby where the host does not use the panel is gone. Such a lobby still plays like the game's own. Nothing in the mod changed.

## 1.5.7
- The README has no pictures for now. Nothing in the mod changed.

## 1.5.6
- New README with pictures of the panel and of map bans, how to use it in four steps, and a table of the keys. Nothing in the mod changed.

## 1.5.5
- Code cleanup: code that was there two or more times has one place now. Nothing you see changes.

## 1.5.4
- The line that says a new version is out no longer lies across the Leave, Start and Maps buttons of the main menu. It is under the play box now (Training Ground, Tutorial, BABBDI), in white with an underlined green link. Under the mouse it is lit and makes the game's button sound. Only the notice itself can be clicked: before, a click anywhere on its strip, also on Start, opened Thunderstore. It hides while the menu of Straftat Tournaments, STRAFTH or MONOLITH is open.

## 1.5.3
- Code cleanup: the old map ban layout inside the main window, which could no longer show, is gone, with a second font nothing used and other code that could not run or was there twice. Nothing you see changes.

## 1.5.2
- In a lobby where nobody spectates, the game places the player rows and the 3D players again. The mod only does it when someone spectates or a player has a number past the 4 places. Before, the mod closed gaps in the rows in every lobby, also during a match, while the 3D players stayed where they were: on the tab screen a name could stand over another player's model or over an empty place.
- With spectators, the 3D players on the tab screen move with their rows during a match too, not only in the lobby.

## 1.5.1
- A problem is written to the log, once for each place. Before, 26 places skipped it without a word.
- The map tiles of the ban screens use one piece of code where there were two copies. So does the list of loaded code in the match log. Nothing works differently.

## 1.5.0
- Only players with Straftat Tournaments get a spectator seat. Someone without it who joins past the team slots is sent away ("Spectating this lobby needs the Straftat Tournaments mod") and the host is told, so strangers in a public lobby no longer sit in the seats and break the lobby.
- A lobby you make starts with 0 spectator slots. Open them again when you want them.

## 1.4.9
- The note that a player can't spectate without the mod says so in full, on two lines, and has no "open" button: there was nothing to open.

## 1.4.8
- In a lobby with spectators, a player no longer wears the first player's hat on top of their own.

## 1.4.7
- Match log: the host says whether a tournament is on, so everyone in the lobby logs the match. Before, each game went by its own last answer from strafth.com, and a player could be left without a log.
- Match log: a log is kept on disk until strafth.com has it. Closing the game right after a match no longer loses it.
- Match log: a log that could not be sent is tried again every 3 minutes, not only at the next start of the game.

## 1.4.6
- Match log: kills are counted. Every log said 0 kills before. A kill is now the game's own record: a player's health reaches 0 with you as their killer.
- Match log: a teleporter that turns you about 180 degrees is no longer logged as a full turn without the mouse.
- Match log: a teleporter's turn is left out of the "when in the frame" numbers too.

## 1.4.5
- With spectators in the lobby, the end of round screen shows the players the same as in a match without spectators. A player could be left off it, and a player could get no screen at all, when a spectator had joined before them.

## 1.4.4
- The host no longer shows "no mod" to everyone else in the player list. The host now tells the lobby its version too.

## 1.4.3
- The panel shows its version next to its name. The name is a bit bigger and lined up with the close button.
- In the player list, someone on another version shows "old 1.4.1" or "newer 1.4.4", and someone without the mod shows "no mod".
- When someone without the mod tries to take a spectator seat, the host is told, also when their game already left the lobby.
- Spectators: the winners' names on the end of round screen stay on one line and shrink to fit, instead of a tower of big words.
- The BepInEx console shows one line at start: its name, version and "Dorsth was here.". The dll's description says what it does.
- Removed code that was no longer used. Nothing you see changes.

## 1.4.2
- Shorter README: what it does, how to install it and how to use it.

## 1.4.1
- A match started from the panel is always first to 6, along with enemy outlines on and friendly fire off. The lobby's own rounds box shows it.

## 1.4.0
- A player who joined as a spectator and then took a team slot counts for the team check: the host no longer gets "All Players are in the same Team" when the teams are fine.
- A spectator no longer sees the host's hat or cigarette on their own lobby model.

## 1.3.9
- The update line in the main menu now says to close the game first: a mod manager can't replace a mod's files while the game is open.

## 1.3.8
- The update line no longer updates by itself: a click opens the Thunderstore page, and installed with a mod manager it says to update there. Thunderstore leaves updating to the mod manager.

## 1.3.7
- When a newer Straftat Tournaments is on Thunderstore, a line in the game's main menu says so. A click updates it, a second click restarts the game. Installed with a mod manager (r2modman, Thunderstore Mod Manager, Gale): the line says to update there.

## 1.3.6
- Less work during a match: lobby data is checked once a second instead of five times, and the match log no longer makes garbage every frame.

## 1.3.5
- Shown as "Straftat Tournaments" in Mod Menu. Shorter readme.
- Now on Thunderstore as Straftat_Tournaments; StraftatTournaments is deprecated. Remove the old one when you install this.

## 1.3.4
- The tournament playlist and swapper no longer stay picked after a match from the panel: what you had picked before comes back when the match is over or you leave the lobby, so a new lobby starts with your own picks. A tournament pick left over from an older version is put back once when the game starts.

## 1.3.3
- The maps in the ban window are sorted by name.
- A captain can press "none" on their turn to ban nothing.
- Bans per captain can be set to 0: the button then starts the match right away. The separate "start match without bans" button is gone.

## 1.3.2
- The team boxes under the players in the lobby always show the team the match will be played with, the same as the panel. The game could leave them showing an older team.

## 1.3.1
- A start button that can't be pressed yet no longer flickers when something else in the panel changes.

## 1.3.0
- "Use the map pool" is gone. A match the host starts from the panel plays the map pool picked there (its playlist and swapper); a match started with the game's own button is left alone.
- Start match without bans: the host can start from the panel as soon as everyone is ready.
- A match started from the panel always has enemy outlines on and friendly fire off.

## 1.2.7
- In your STRAFTH menu colors when STRAFTH is installed, like ezCrosshair.
- The spectators box in the lobby no longer shows over a loading screen or in a game.
- Map bans are one wide window: the match, bans each and maps left along the top, whose turn under it, and the maps in six columns below.
- The panel closes for everyone when the match starts. On the other players' screens it could stay open over the match, keeping their game paused and their round timer behind for the whole match.

## 1.2.6
- Works without Mod Menu. Without it the game removed the object mods live on when you went into a lobby, and the panel and its key stopped working.

## 1.2.5
- The host starting the match after map bans closes the panel for everyone, so the map loads and the countdown runs. The panel stayed open on the other players' screens and kept their game paused.
- A rematch keeps playing the maps left after bans in the same order, the ones not played yet first, like the game's own playlists. Every rematch shuffled them again.
- Map bans: the window says "map bans" once, both captains are named (a name in angle brackets showed empty), and every map is the same tile with its whole name on one line.

## 1.2.4
- The spectators box has a join button next to its heading (leave once you spectate). The seats are just the list.

## 1.2.3
- The spectators box: every seat looks the same, and the seat you can take has a spectate button on it (your own has leave).

## 1.2.2
- The spectators box has no separate spectate button: click an open seat to spectate, your own seat to leave it.
- The spectator camera speed setting is gone. The free camera turns like your in-game sensitivity.

## 1.2.1
- The PC id comes from an id kept in the game's own saved settings (shared with STRAFTH) instead of the computer's hardware id, which can come out the same for different players on Linux.

## 1.2.0
- Match logs only carry the PC id. The install id file is no longer made (dorsth.straftat.straftattournaments.install can be deleted).

## 1.1.0
- Spectators are on no team: they don't count for round wins, ready, the rematch vote or anything on the HUD.
- Spectators are always ready. They see the take countdown, the end of round screen with the winners' names, and each team in its own outline color (team 1 cyan, 2 red, 3 green, 4 yellow).
- The host can spectate a 1v1 or 2v2.
- Take a spectator seat yourself in the lobby with the button under the spectators. Seats are locked during a match.
- The host is told when someone without the mod tries to take a spectator seat.
- Map bans need everyone ready and open the panel for everyone, spectators too. While they run they're all the panel shows. Once they're done the host gets a start match button.
- The panel and boxes are blurred glass. Esc closes the panel and you can drag it by its top bar. While it's open the mouse is free and your view stays still.
- Mod Menu only shows the panel key. Everything else is in the panel, the spectator camera speed too.
- Match logs: teleporters and recoil coming back after a shot don't count as turning without the mouse, a bouncing mouse switch isn't a double click, both buttons at once isn't a cancel, kills are counted, and hooks say which file they come from.

## 1.0.0
- First version: the tournament map pool from strafth.com, spectator slots on top of the team slots, and captain map bans (hover a map to see it), in a panel on F6, and a log of every match for the admins.
