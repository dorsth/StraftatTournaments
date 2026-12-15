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

1. Install the .NET SDK (to build the mod): https://dotnet.microsoft.com/download
2. Get the code onto your PC. GitHub Desktop is the easiest way: https://desktop.github.com
   - File > Clone repository > dorsth/StraftatTournaments.
   - At the top, switch Current branch to `ranked`.
3. Do the same for dorsth/STRAFTH.com.
4. Open the folder you work on in Codex.

## Each time you work

1. In GitHub Desktop, check that the branch at the top says `ranked`, then click Fetch origin and Pull. That gets my newest changes.
2. Work with Codex on one small thing at a time.
3. Build it and test it in game.
4. In GitHub Desktop, write a short summary of the change and click Commit to ranked, then Push origin.
5. Now and then, Branch > Update from main, so `ranked` has my newest changes too.

When a part is done, talk to me first. Then: Branch > Create pull request, from `ranked` into `main`.

## Building

- The test build, for ranked: `dotnet build -c Release -p:RankedDev=true`. It talks to the ranked test site.
- The normal build, the one players get: `dotnet build -c Release`. It talks to strafth.com.
- If your game is not in `C:/Program Files (x86)/Steam/steamapps/common/STRAFTAT`, change `StraftatPath` in `StraftatTournaments.csproj`.
- The game needs BepInEx 5 and Mod Menu installed, since the build uses their files. If `ModMenu.dll` is not in `BepInEx/plugins/ModMenu`, change `ModMenuDll` in the same file.
- The built `StraftatTournaments.dll` goes in `BepInEx/plugins/StraftatTournaments` of the game to test it.
- The code, in `src`: `LobbyState.cs` (teams, captains, spectators, map bans), `Panel.cs` (the panel), `Patches.cs` (match rules), `MatchLog.cs`, `MatchLogCode.cs` and `Clicks.cs` (the match log), `Updater.cs` (the map pool from strafth.com).

## strafth.com

Ranked needs the site too: ratings, the queue and the leaderboard. The site is a Cloudflare Worker with a D1 database, in the private repo https://github.com/dorsth/STRAFTH.com. Work on its `ranked` branch too, the same way as in the mod: no pushes to `main`, a pull request only after talking to me.

### The test site

Ranked has a test site of its own: https://strafth-ranked.ts1612002.workers.dev

- It runs the `ranked` branch of STRAFTH.com. Push to `ranked` and it updates by itself.
- It has its own database, `strafth-ranked`, with no real players in it. Breaking things there is fine.
- Steam sign-in is set up. You don't need a Cloudflare account or any keys.
- To test the queue, two players both need your test build of the mod.
- If you need the error logs, or want the database emptied, ask me.

The live database holds the scores, profiles and logs of every player. Nothing for ranked runs on it until I merge.

### On your own PC

To try a change before you push it:

1. Install Node.js: https://nodejs.org
2. In the STRAFTH.com folder, run `npm install` once.
3. Make a file named `.dev.vars` in that folder with one line: `ADMIN_KEY=` and any long made-up text after it. Git ignores this file, so it never goes up.
4. Run `npx wrangler dev`. The site is now at http://127.0.0.1:8787, with its own local database.

Never:
- `wrangler deploy`, or any wrangler command with `--remote`. Pushing to `ranked` is how the test site updates.
- Changes to `wrangler.toml` (the live site), or to the name or database in `wrangler.ranked.toml` (the test site).
- Keys in GitHub, Discord or Codex.

New ranked data goes in tables that start with `ranked_`. Don't change the other tables without asking me.

## What stays with me

- Merges into `main`.
- Version numbers, releases and Thunderstore uploads.
- Deploys of strafth.com and anything on its live database.
- The keys and the Cloudflare settings of the test site.

## Rules for Codex

Codex follows these. They are the short version of everything above.

```
Project: Straftat Tournaments, a BepInEx 5 mod for STRAFTAT (Unity, C#), made and owned by Dorsth. I help with a ranked mode, on the branch "ranked".

- Work only on the branch "ranked". Never commit to, push to or merge into main. Never force push.
- A pull request from ranked into main is only opened after I have talked it over with Dorsth. Never open one on your own.
- One small change at a time. After each change: build with "dotnet build -c Release -p:RankedDev=true" and tell me what to test in game.
- Before writing new code, look at how the mod already does it (LobbyState.cs, Panel.cs, Patches.cs, MatchLog.cs) and reuse that. No duplicate code. A ranked match result goes with the match log the mod already sends.
- No dead code, no commented-out code, no stale comments. Comments say why, not what.
- It is a client mod. Everyone in a ranked match needs the mod, on the same version (the lobby already knows who has it: ModOf in LobbyState.cs). Unlike a normal tournament match, players without it cannot play ranked.
- The site works out ratings. The mod never sends a rating of its own. Assume players will try to cheat.
- Anything new the mod sends to strafth.com: list it for me. Don't change the "Match logs" part of the README yourself; I write that.
- strafth.com: work on its "ranked" branch too. Try changes with "npx wrangler dev" first, then push to "ranked". The test site, https://strafth-ranked.ts1612002.workers.dev, updates by itself. It has its own database.
- Never run "wrangler deploy", anything with "--remote", or "wrangler d1 execute" without "--local". Never change wrangler.toml, or the name or database in wrangler.ranked.toml. Never ask for, print or commit keys.
- Ranked data goes in tables that start with "ranked_". Ask before changing any other table.
- The site address is the constant Site in Plugin.cs. In the RANKED_DEV build it is the test site, in the normal build strafth.com.
- Don't change the version number. Add one line per change under "## Unreleased" at the top of CHANGELOG.md.
- Text players see (menu, README, changelog): plain, one fact per sentence, no hype words, no filler, no em dashes, no emoji. Use names players know from other games: queue, rating, rank, placement matches.
- Commit messages: short, lowercase, like a person wrote them: "add ranked queue button". No "Co-authored-by" or "Generated with" lines, and no AGENTS.md, CLAUDE.md or other AI files in the repo.
```

Questions about how something in the mod works: just ask.
