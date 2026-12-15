# Working on ranked in Straftat Tournaments

Thanks for helping out. This is where you work, how to get started, and the rules Codex should follow.

Give this whole file to Codex at the start of each chat, so it knows the project and the rules.

## Who I am

I'm Dorsth (github.com/dorsth). I made Straftat Tournaments, STRAFTH, the MONOLITH mod bundle and strafth.com, and I keep them running. Straftat Tournaments is mine and so is the final say on it: what goes in, when it is released, and what goes on the site.

## The idea in short

- The mod is on GitHub: https://github.com/dorsth/StraftatTournaments
- Ranked goes in this mod, since it already has the lobby, teams, captains, map bans, the match flow and the match log that catches cheats.
- A branch is your own copy of the code inside the same repo. Yours is called `ranked`.
- You only change `ranked`. `main` is the version players get, and only I change it.
- You never push to `main`. When a part of ranked works, talk to me first. Then open a pull request from `ranked` into `main`, and I look at it and merge it.
- A clone is the copy of a repo on your PC. You need one of each repo, and Codex works in that folder. Your commits go to the `ranked` branch inside it.
- You don't need a fork (a copy under your own account): you have access to the repos themselves.
- Later, for several ranked parts at once, you can make smaller branches off `ranked`, like `ranked-queue`, and merge them into `ranked`. To start, one `ranked` branch is enough.

## Getting started

1. Accept the invites to the repos (Straftat Tournaments and strafth.com). It is in your email, or at https://github.com/dorsth/StraftatTournaments/invitations
2. Install the .NET SDK (to build the mod): https://dotnet.microsoft.com/download
3. Get the code onto your PC. GitHub Desktop is the easiest way: https://desktop.github.com
   - File > Clone repository > dorsth/StraftatTournaments.
   - At the top, switch Current branch to `ranked`.
4. Open that folder in Codex.

## Each time you work

1. In GitHub Desktop, check that the branch at the top says `ranked`, then click Fetch origin and Pull. That gets my newest changes.
2. Work with Codex on one small thing at a time.
3. Build it and test it in game.
4. In GitHub Desktop, write a short summary of the change and click Commit to ranked, then Push origin.
5. Now and then, Branch > Update from main, so `ranked` has my newest changes too.

When a part is done, talk to me first. Then: Branch > Create pull request, from `ranked` into `main`.

## Building

- In the repo folder: `dotnet build -c Release`
- If your game is not in `C:/Program Files (x86)/Steam/steamapps/common/STRAFTAT`, change `StraftatPath` in `StraftatTournaments.csproj`.
- The game needs BepInEx 5 and Mod Menu installed, since the build uses their files. If `ModMenu.dll` is not in `BepInEx/plugins/ModMenu`, change `ModMenuDll` in the same file.
- The built `StraftatTournaments.dll` goes in `BepInEx/plugins/StraftatTournaments` of the game to test it.
- The code, in `src`: `LobbyState.cs` (teams, captains, spectators, map bans), `Panel.cs` (the panel), `Patches.cs` (match rules), `MatchLog.cs`, `MatchLogCode.cs` and `Clicks.cs` (the match log), `Updater.cs` (the map pool from strafth.com).

## strafth.com

Ranked needs the site too: ratings, the queue and the leaderboard. The site is a Cloudflare Worker with a D1 database, in the private repo https://github.com/dorsth/STRAFTH.com. Work on its `ranked` branch too, the same way as in STRAFTH: no pushes to `main`, a pull request only after talking to me.

The live database holds the scores, profiles and logs of every player. You never touch it. You run the whole site on your own PC instead, with an empty database of its own:

1. Install Node.js: https://nodejs.org
2. Clone dorsth/STRAFTH.com in GitHub Desktop and switch to `ranked`.
3. In that folder, run `npm install` once.
4. Make a file named `.dev.vars` in that folder with one line: `ADMIN_KEY=` and any long made-up text after it. Git ignores this file, so it never goes up.
5. Run `npx wrangler dev`. The site is now at http://127.0.0.1:8787, with its own local database. The tables are made on the first visit. No Cloudflare login is needed.
6. For testing, point the ranked part of the mod at http://127.0.0.1:8787 instead of https://strafth.com. Keep that address in one constant, so it is one change later.

To test with someone on another PC, they need to reach your local site. `cloudflared tunnel --url http://127.0.0.1:8787` gives a temporary public address for it, without an account: https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/do-more-with-tunnels/trycloudflare/

Never:
- `wrangler deploy`, or any wrangler command with `--remote`.
- `wrangler d1 execute` without `--local`.
- Testing through a preview link of a branch. Those use the live database.

New ranked data goes in new tables of its own. Don't change the tables that are already there without asking me.

## What stays with me

- Merges into `main`.
- Version numbers, releases and Thunderstore uploads.
- Deploys of strafth.com and anything on its live database.

## Rules for Codex

Codex follows these. They are the short version of everything above.

```
Project: Straftat Tournaments, a BepInEx 5 mod for STRAFTAT (Unity, C#), made and owned by Dorsth. I help with a ranked mode, on the branch "ranked".

- Work only on the branch "ranked". Never commit to, push to or merge into main. Never force push.
- A pull request from ranked into main is only opened after I have talked it over with Dorsth. Never open one on your own.
- One small change at a time. After each change: build with "dotnet build -c Release" and tell me what to test in game.
- Before writing new code, look at how the mod already does it (LobbyState.cs, Panel.cs, Patches.cs, MatchLog.cs) and reuse that. No duplicate code. A ranked match result goes with the match log the mod already sends.
- No dead code, no commented-out code, no stale comments. Comments say why, not what.
- It is a client mod. Everyone in a ranked match needs the mod, on the same version (the lobby already knows who has it: ModOf in LobbyState.cs). Unlike a normal tournament match, players without it cannot play ranked.
- The site works out ratings. The mod never sends a rating of its own. Assume players will try to cheat.
- Anything new the mod sends to strafth.com: list it for me. Don't change the "Match logs" part of the README yourself; I write that.
- strafth.com: work on its "ranked" branch too. Only run it locally with "npx wrangler dev". Never run "wrangler deploy", anything with "--remote", or "wrangler d1 execute" without "--local". Never use a preview link to test. Ranked data goes in new tables; ask before changing existing ones.
- The site address is in MatchLog.cs (Url) and Updater.cs (Url). While testing, ranked uses one constant of its own set to http://127.0.0.1:8787.
- Don't change the version number. Add one line per change under "## Unreleased" at the top of CHANGELOG.md.
- Text players see (menu, README, changelog): plain, one fact per sentence, no hype words, no filler, no em dashes, no emoji. Use names players know from other games: queue, rating, rank, placement matches.
- Commit messages: short, lowercase, like a person wrote them: "add ranked queue button". No "Co-authored-by" or "Generated with" lines, and no AGENTS.md, CLAUDE.md or other AI files in the repo.
```

Questions about how something in the mod works: just ask.
