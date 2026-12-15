# Straftat Tournaments changelog

## Unreleased
- Ranked development builds use a short Steam ticket identity unique to each sign-in attempt.
- The ranked test server logs why Steam ticket verification failed.
- Ranked development builds log which request failed when the test server rejects a sign-in or session.
- Ranked development builds require both Steam leaderboard protections before matchmaking.
- Ranked development builds keep their tournament playlists and presets separate from regular tournament entries.
- Closing a notification now lets the background blur stop when no other windows are open.
- Ranked development builds show a timed match offer and reserve the match when both players accept.
- Ranked development builds identify each other in the lobby.
- Ranked development builds keep test tournament status separate from live tournaments.
- Ranked development builds only log panel matches with a live test tournament and matching development clients.
- Ranked development builds block Steam leaderboard score uploads.
- The Join lobby browser has a Ranked 1v1 panel. Only development builds can search on the test server.
- Ranked development builds use the test server and keep unsent match logs separate. They skip mod update checks.
- Fixed an error when a tournament map pool has no playlist or swapper.

## 1.6.1
Captains who can ban, and a plainer README.
- The captain of a team is now its first player with the mod, so a player without it no longer holds up the map bans.
- README and changelog: shorter and plainer.

## 1.6.0
Steadier captains and spectators, and fixes.
- With [STRAFTH](https://thunderstore.io/c/straftat/p/Dorsth/STRAFTH/) in a lobby of more than 4 players, players 5 to 8 no longer stand on top of the 4th place.
- A spectator who leaves the lobby loses their seat, so coming back they play (they got a seat but never played).
- If a captain leaves during map bans, the turn goes to the first player of their team still in the lobby.
- During map bans, the host can make someone else captain in place of one who left.
- A rematch of a match from the panel is logged as one from the panel.
- The update notice in the main menu has an x that hides it until the game restarts. The notice and the x light up together.

## 1.5.9
README: the line about the panel key. Nothing changes in game.

## 1.5.8
README: a line about lobbies without the panel is gone. Nothing changes in game.

## 1.5.7
README: no pictures for now. Nothing changes in game.

## 1.5.6
README: pictures, four steps and a key table. Nothing changes in game.

## 1.5.5
Cleanup. Nothing changes in game.

## 1.5.4
The update notice has a new place.
- The update notice sits under the play box (Training Ground, Tutorial, BABBDI), no longer across Leave, Start and Maps.
- The update notice is white with an underlined green link, and lights up with the button sound under the mouse.
- Only the update notice itself can be clicked (a click on Start opened Thunderstore).
- The update notice hides while the menu of Straftat Tournaments, STRAFTH or [MONOLITH](https://thunderstore.io/c/straftat/p/Dorsth/MONOLITH/) is open.

## 1.5.3
Cleanup. Nothing changes in game.

## 1.5.2
Player rows in the lobby are fixed.
- Without spectators, the game places the player rows and 3D players itself again.
- On the tab screen, a name no longer stands over another player or an empty place.
- With spectators, the 3D players on the tab screen move with their rows during a match too.

## 1.5.1
Problems are written to the log, each kind once (26 kinds were silent).

## 1.5.0
Spectator slots need the mod.
- Someone without the mod who joins past the team slots is sent away, and the host is told.
- Strangers in a public lobby no longer fill the spectator slots and break the lobby.
- A lobby you make starts with 0 spectator slots.

## 1.4.9
The note that spectating needs the mod says so in full, with no open button.

## 1.4.8
With spectators, a player no longer wears the hat of the first player on top of their own.

## 1.4.7
Match logs no longer go missing.
- The host tells the lobby whether a tournament is on, so everyone with the mod logs the match.
- A match log stays on your PC until strafth.com has it, so closing the game right after a match is fine.
- A match log that could not be sent is sent again every 3 minutes (was only at the next start).

## 1.4.6
Match logs count kills and teleporters right.
- Match logs count kills: a player whose health reaches 0 with you as their killer (every log said 0).
- A teleporter that turns you about 180 degrees is no longer logged as a turn without the mouse.
- Teleporter turns are left out of the "when in the frame" numbers.

## 1.4.5
With spectators, the end of round screen shows every player, as it does without spectators.

## 1.4.4
The host no longer shows "no mod" in the player list of everyone else.

## 1.4.3
The player list shows mod versions.
- The panel shows its version next to its name, a bit bigger and lined up with close.
- The player list shows "old 1.4.1" or "newer 1.4.4" for another version, and "no mod" without it.
- The host is told when someone without the mod tries a spectator slot, also after they left.
- For spectators, the names of the winners stay on one line and shrink to fit.
- The BepInEx console shows one line at start: name, version and "Dorsth was here.".

## 1.4.2
README: shorter, with install and use. Nothing changes in game.

## 1.4.1
A match from the panel is always first to 6, with enemy outlines on and friendly fire off, and the rounds box of the lobby shows it.

## 1.4.0
Team check and hats are fixed.
- A spectator who took a team slot counts for teams, so the host no longer gets "All Players are in the same Team" when the teams are fine.
- A spectator no longer sees the hat or cigarette of the host on their own lobby model.

## 1.3.9
The update notice says to close the game first, as a mod manager can't update while the game runs.

## 1.3.8
A click on the update notice opens the Thunderstore page. With a mod manager, the update notice says to update there.

## 1.3.7
The main menu has an update notice when a newer version is on Thunderstore.
- A click updates, a second click restarts the game.
- With a mod manager ([r2modman](https://thunderstore.io/c/straftat/p/ebkr/r2modman/), Thunderstore Mod Manager, [Gale](https://thunderstore.io/c/straftat/p/Kesomannen/GaleModManager/)), the update notice says to update there.

## 1.3.6
Fewer stutters in a match.

## 1.3.5
The mod is renamed on Thunderstore.
- [Mod Menu](https://thunderstore.io/c/straftat/p/kestrel/Mod_Menu/) shows it as "Straftat Tournaments".
- Thunderstore has it as Straftat_Tournaments. StraftatTournaments is deprecated: remove the old one.
- README: shorter.

## 1.3.4
After a match from the panel, or when you leave the lobby, your own playlist and swapper come back. A tournament pick left by an older version is put back once at start.

## 1.3.3
Map bans can be skipped.
- The maps in the ban window are sorted by name.
- None: a captain bans nothing on their turn.
- At 0 bans per captain, the button starts the match right away. The separate start match without bans button is gone.

## 1.3.2
The team boxes in the lobby always show the teams the match plays with.

## 1.3.1
A start button that can't be pressed yet no longer flickers.

## 1.3.0
The panel plays its own map pool.
- Use the map pool is gone. A match from the panel plays the map pool picked there.
- A match from the game's own start button plays as the host set it up.
- The host can start a match from the panel without bans, as soon as everyone is ready.
- A match from the panel always has enemy outlines on and friendly fire off.

## 1.2.7
Map bans get one wide window, and fixes.
- With STRAFTH installed, the panel uses your STRAFTH menu colors, like [ezCrosshair](https://thunderstore.io/c/straftat/p/Dorsth/ezCrosshair/).
- The spectators box no longer shows over a loading screen or in a match.
- Map bans are one wide window: match, bans and maps left on top, whose turn under it, and the maps in six columns.
- The panel closes for everyone when the match starts (it could keep the game of other players paused all match).

## 1.2.6
The panel and its key work without Mod Menu (they stopped working in a lobby).

## 1.2.5
Map bans are fixed.
- Starting after map bans closes the panel for everyone, so the map loads and the countdown runs.
- A rematch plays the maps left in the same order, the ones not played yet first (was shuffled again).
- The ban window says "map bans" once, names both captains, and shows every map as the same tile on one line.

## 1.2.4
The spectators box has a join button next to its heading, and leave once you spectate.

## 1.2.3
In the spectators box every seat looks the same. An open seat has spectate, your own has leave.

## 1.2.2
Spectating is simpler.
- Click an open seat to spectate, or your own seat to leave it.
- The spectator camera speed setting is gone.
- The free camera turns at your sensitivity.

## 1.2.1
The PC ID in match logs comes from the saved settings of the game, shared with STRAFTH. The hardware ID could be the same for different players on Linux.

## 1.2.0
Match logs only hold the PC ID. The file dorsth.straftat.straftattournaments.install is no longer used and can be deleted.

## 1.1.0
Spectators work as they should.
- Spectators are on no team: no round wins, ready, rematch vote or HUD.
- Spectators are always ready, and see the countdown and the end of round screen with the winners.
- A spectator sees each team in its own outline color: team 1 cyan, 2 red, 3 green, 4 yellow.
- The host can spectate a 1v1 or 2v2, and anyone can take a spectator slot with the button under the spectators. Slots are locked during a match.
- Map bans need everyone ready and open the panel for everyone. When they are done, the host gets start match.
- The panel is blurred glass. Esc closes it and the top bar moves it. While it is open, the mouse is free and your view stays still.
- Mod Menu only shows the panel key. Everything else is in the panel.
- Smaller fixes.

## 1.0.0
First release: the tournament map pool from strafth.com, spectator slots, captain map bans and a match log for the admins, in a panel on F6.
