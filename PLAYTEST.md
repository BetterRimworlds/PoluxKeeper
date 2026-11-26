# How to ask an AI to playtest RimWorld

An AI with shell access to a machine that can run RimWorld can test a mod **inside the real game**, without clicking through menus. The approach is to load a small, temporary C# test mod alongside the target mod. The test mod sets up a scenario and records what happens; RimWorld still runs the simulation and chooses the pawns' jobs.

## Copy-paste prompt

> Run an **in-game playtest**, not just unit tests or a code review. Use RimWorld 1.7 at `/rimworld/1.7-steam/rimworld` and test **[mod and feature]**. Check whether **[specific behavior you expect]**. For example: “With three colonists assigned to Cleaning and a five-tile pollution patch, does PoluxKeeper's smart cleanup send only one cleaner while still clearing the patch?”
>
> Use a disposable game staging directory with its own `Mods/` folder and a separate profile passed via `-savedatafolder=…`. Do not modify my installed mods, normal settings, or existing saves, and do not stop any game sessions I'm already running. Tell me which build and mods you actually loaded.
>
> If I ask to watch, use a visible window on my local desktop if available. Tell me before launching and put short test-phase messages in the game. Otherwise use an isolated display. Don't assume this chat can show a live stream.
>
> Create a temporary C# probe mod outside the repository. Start with `-quicktest` or load a copy of a prepared save. Set up the test through game APIs, but **do not force the outcome**: for a job-assignment test, assign work priorities and let the normal workgivers and pawn AI take over.
>
> Compare feature on/off from the **same starting state**, using the same pawns, positions, work priorities, terrain and test patch. Record the game version, inputs, expected result, observations and game ticks elapsed. Use a tick cutoff wide enough for the slowest pawn, plus a wall-clock timeout in case the game stops advancing. Report incomplete runs as timeouts, not as proof of a bug.
>
> Leave the test colony paused, save it under a new name in the isolated profile, and give me the probe source, launch command, game log, results and save paths. Report any game errors or limitations. Do not change production code unless I separately ask you to.

## What the agent should do

1. **Verify the install and mod build.** The Linux 1.7 executable here is `rimworld`, not `RimWorldLinux`. The 1.7 build uses .NET 10; compile the probe against the actual game's `Assembly-CSharp.dll` and any required references such as `UnityStubs.dll`. Use the target mod's build for that exact game version. If you're testing a checkout rather than the installed build, stage the compiled checkout in the disposable game directory instead of running a script that overwrites installed mods.
2. **Isolate the run.** Stage the launcher and required game assets/runtimes in a scratch directory. On this machine, copying the executable and symlinking the other top-level game entries **except `Mods`** worked; create a real scratch `Mods` directory. Keep any linked files read-only from the test's perspective. Write `profile/Config/ModsConfig.xml` with the actual package IDs in load order. For PoluxKeeper, include Harmony, Core, Biotech, PoluxKeeper and the probe; include Royalty for the Attractor or Imperial Waste Logistics tests. Check the startup log to confirm what actually loaded.
3. **Build a small probe.** Give it a unique package ID in `About/About.xml` and place its DLL under the probe mod's `Assemblies/`. A `MapComponent` can wait until the map is ready and the expected pawns have spawned, then set up the scenario once. Use `MapComponentTick` for tick-level measurements (`MapComponentUpdate` can miss brief jobs at high game speed). Use `Find.TickManager.TicksGame` to time phases, `Messages.Message` to announce them, and `GameDataSaveLoader.SaveGame` to save the result. Make the probe idle when finished and guard against it rerunning on reload unless explicitly requested.
4. **Observe and report.** Write a small results file with scenario setup, measured values and a verdict for each assertion. Keep the game log separately and check it for exceptions. For wider performance claims, compare tick timing from matched runs at fixed game speed and avoid per-tick logging or expensive measurement code. A larger patch clearing successfully is a smoke test, not a performance benchmark.

Example launch from the **staged** game directory, with `$TEST` set to an absolute scratch path:

```bash
cd "$TEST/game" || exit 1
./rimworld -quicktest "-savedatafolder=$TEST/profile" \
  -screen-fullscreen 0 -screen-width 1280 -screen-height 800 \
  >"$TEST/console.log" 2>&1
```

`-quicktest` generates a fresh colony, so independent quickstarts are not matched trials. For a fair on/off comparison, save after setup but before unpausing, then load a copy of that baseline for each variant. Loading a prepared save uses the game's load flow instead of `-quicktest`. The launcher syntax above was used on this Linux installation; confirm the game version and profile in the log rather than assuming the flags took effect.

## Example: PoluxKeeper smart cleanup

- **Small patch:** Mark five adjacent, reachable, polluted tiles in `map.areaManager.PollutionClear`. To create the ground pollution, use `map.pollutionGrid.SetPolluted(cell, true, silent: true)`. Enable Cleaning work for three capable free colonists. Keep cleaning-speed settings identical in both runs.
- **Observe, don't assign jobs:** Count `pawn.CurJobDef == JobDefOf.ClearPollution` and sample remaining tiles with `map.pollutionGrid.IsPolluted(cell)`. Record peak simultaneous cleaners, first job tick, completions or interruptions if instrumented, and ticks to clear the patch. An assignment pass and a cleanup-time result are different things: fewer overlapping jobs need not make the wall-clock or in-game finish time shorter.
- **Large patch:** Try a manually designated polluted square and see whether multiple cleaners find jobs and make progress. Do not call that a test of automatic expansion: [the auto-cleaning plan](PLAN-AutoCleaning.md) is not the feature exercised by this example.

## Can I watch?

If the agent is on your machine with access to your desktop session, ask for a **visible test window** and ask it to leave the result paused. Avoid interacting with the test while measurements are running. If the agent is remote or headless, ask for screenshots or a recording **if capture is available**, along with the save and results. Desktop capture can be blocked by the compositor (as happened with GNOME Wayland in the original run); an in-game capture is another option. A visible local window does not imply a live stream into chat.
