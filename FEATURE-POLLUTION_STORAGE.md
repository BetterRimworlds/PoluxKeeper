# Feature implementation prompt: automated single-wastepack delivery

## Agent and assignment

You are DeepSeek v4.1 Flash, implementing this feature in BetterRimworlds.PoluxKeeper. Read `AGENTS.md` first and inspect the current code and installed game assemblies before choosing APIs. Implement and test the feature, not just a proposal. Do not edit `CHANGELOG.md`. Commit only your task changes with the repository's required signed, past-tense commit message; preserve unrelated user work.

## Problem and feasibility

The player currently manages 20–50+ one-cell stockpiles beside Polux trees, repeatedly changing wastepack storage settings. They want exactly **one individual toxic wastepack**, not a whole stack, delivered beside a tree after its surrounding pollution has been cleaned, then deliberately ruptured so the tree can process another batch.

**This is possible in a C# mod.** Both programmatically managed stockpile zones and a dedicated colonist hauling job are viable. Prefer the dedicated job: a one-cell stockpile limits occupied cells, not stack size, and vanilla hauling can refill or merge stacks. Merely allowing toxic wastepacks in a stockpile does not enforce a one-item delivery cycle.

**Setting HitPoints to 1 or 2 is not a destruction timer.** Low HP alone does not guarantee prompt rupture. Verify the installed game's wastepack deterioration, damage, and destruction code before selecting the rupture mechanism. Do not claim the player's efficiency premise has been measured or is optimal; preserve vanilla pollution behavior and test the outcome.

## Desired behavior

- Add an opt-in per-tree toggle, default off, to automate single-pack delivery and rupture. Explain in its description that this deliberately releases pollution and may have vanilla environmental consequences.
- When an enabled tree is actively capable of cleaning pollution and its entire effective cleaning footprint is clean, arrange one hauling job to an eligible immediately adjacent cell. Prefer cardinal adjacency, then diagonals if needed; never use the tree's occupied cell.
- A colonist obtains exactly one individual wastepack from an eligible source, carries it normally, drops it at the reserved cell, and completes the intentional rupture step through the verified game pollution-release mechanism.
- Wait until the tree's footprint is fully clean again before another delivery. Never maintain a continuous stockpile of packs beside the tree.
- Trees with overlapping footprints must not independently schedule simultaneous deliveries into the same cleaning area. Serialize overlapping cycles conservatively; distant, independent trees may work concurrently.
- Disabling automation cancels future deliveries and prevents a pending job from deliberately rupturing its pack. Never destroy a pack still carried by a pawn. Packs safely dropped after cancellation remain ordinary recoverable items.
- No teleporting, remote pack consumption, free deletion of waste, increased pollution-cleaning speed, damage to the tree, or synthetic pollution bypassing vanilla mechanics.

## Mandatory API/mechanics investigation

Use the installed game DLLs/source and XML for each supported target. Record the exact types/methods and findings in your implementation summary. Candidate names below are investigation leads, not guaranteed APIs.

1. Resolve the toxic wastepack ThingDef (commonly `Wastepack`) and its pollution-release comp, destruction callbacks, stack behavior, deterioration and HP handling. Determine which normal damage/destruction route releases pollution **once for exactly one pack**, including whether `DestroyMode` changes the outcome. Do not use a plain `Destroy()` or guessed comp method without checking its effects.
2. Trace the Polux `CompPollutionPump` and its properties: radius, actual included cells, activation conditions, blocked-by-building rules, growth requirements if any, and tick timing. Reuse authoritative rules rather than assuming maturity is required or treating a UI estimate as authoritative readiness.
3. Check pollution spread from a single ruptured pack beside the tree. Pollution may extend beyond its radius or be constrained by terrain/map edges. Reject unsafe placements where feasible; describe residual vanilla spread risks honestly. Do not guarantee containment merely because the destination is adjacent.
4. Check reservation, one-item pickup, carry/drop, and stack-merging APIs in `Verse.AI`. Check work type and WorkGiver XML conventions against the current repository.
5. Detect Biotech availability and missing defs safely. Hide/disable this feature when pollution is unavailable, without breaking unrelated mod features or saves.

If the intended rupture route cannot be verified, report that blocker rather than shipping a destructive approximation. Low-HP-only delivery may be offered as a clearly labeled alternative, but does not satisfy immediate automated rupture.

## Repository integration

Inspect these starting points:

- `Source/PoluxTreeComp.cs`: `CompPoluxTree` owns tree gizmos and persistence; `PoluxTreeMapComponent` already registers live trees and estimates local pollution. Its rounded wastepack estimate is presentation, not a readiness predicate.
- `Source/WorkGiver_HarvestPoluxTrees.cs` and `PoluxKeeper/Defs/WorkGiverDefs/`: existing work scanning and XML style.
- `Source/Settings.cs`, `Source/PoluxKeeper.cs`, and `PoluxKeeper/Languages/English/Keyed/`: settings, initialization, and translated UI conventions.
- `Source/PoluxKeeper.csproj`, `build.sh`, and the current version layout: preserve actual configured targets and existing version-specific adaptations. In particular, inspect the existing 1.7 configuration rather than blindly replacing its framework based on older guidance. Pollution-specific APIs need appropriate version/DLC guards.

Prefer separate focused classes such as a WorkGiver, JobDriver, and coordinator, plus JobDef/WorkGiverDef XML. Reuse the tree registry or expose a small safe interface instead of rescanning all map things every tick. Avoid Harmony if ordinary comps and jobs suffice; if necessary, patch per type with independent failure handling as required by `AGENTS.md`.

## Suggested implementation structure

### Eligibility and coordination

- Persist the per-tree opt-in flag using `Scribe`; existing saves default to disabled. Add translated toggle and status text such as disabled, waiting for cleanup, blocked, waiting for a pack, delivery pending.
- Build an authoritative clean-footprint predicate: no currently polluted eligible cell in the tree's actual cleaning area, with the pump currently operational. Do not use `CeilToInt(pollutedCells / 5f)`, a rounded time estimate, or a cached UI result to authorize work.
- Use a map-level coordinator for tree/cell/in-flight ownership and overlap exclusion. Claim ownership atomically when starting a job, not as a side effect of repeatedly calling a job scanner's query methods.
- Recheck readiness at assignment, pickup, drop, and immediately before rupture. If pollution appears, the tree is removed/disabled, or conditions change, fail safely without damaging the pack.
- Use explicit states (idle/claimed/delivering/awaiting cleanup) or an equivalent robust model. Account for pollution updates that may occur after the rupture callback: do not immediately declare another clean cycle merely because the grid has not updated yet. Prevent duplicate release on resumed jobs.
- Save durable state and reconcile it with loaded jobs and real map contents on load. Rebuild transient claims safely; discard stale references after cancellation, death, map removal, or tree destruction. Avoid permanently stuck ownership.

### Colonist job

- Integrate under the ordinary Hauling work type unless game API investigation identifies a concrete reason otherwise. Respect disabled work, allowed areas, forbidden items, reachability, danger limits, and reservations. Never commandeer drafted pawns or interrupt arbitrary current jobs from a tick loop.
- Choose reachable, permitted wastepacks, preferably by practical travel cost; never take another tree's delivered/in-flight pack. Reserve the source and destination/tree cycle so two pawns cannot service it simultaneously. Shared source stacks may be conservatively reserved exclusively.
- Set the job count to one and verify the actual carry/split code takes exactly one. Source stacks larger than one must remain otherwise unchanged. Do not alter the shared source stack's HP or rot state.
- Select a standable, reachable, in-bounds destination inside the pump footprint; reject occupied item cells, existing wastepacks, fire, impassable objects, and incompatible storage/refill conflicts. Do not create or modify player stockpiles or storage settings in the primary implementation.
- Reserve and revalidate the exact drop cell. Do not allow a near-placement fallback to silently put the pack elsewhere. Inspect the dropped object and verify its identity, position, and stackCount of one before any rupture. Abort rather than damage a merged stack.
- Keep the delivered pack protected from duplicate hauling jobs during the short drop-to-rupture window using the narrowest appropriate mechanism; do not globally change wastepack hauling or leave items permanently forbidden after cancellation.
- Perform deliberate rupture only after dropping and final validation. Invoke the verified vanilla release path exactly once, preserving normal effects. Do not implement this as a weapon explosion that harms the pawn/tree. Explain the intentional gameplay shortcut in UI text if packs are ruptured immediately instead of naturally deteriorating.
- Ensure all success, failure, interruption, and exception paths release transient claims. If a pawn is interrupted while carrying a pack, preserve normal pawn carry/drop behavior; never consume it remotely.

### Performance

Throttle/cycle readiness checks and source searches; cache candidates and invalidate when relevant state changes. Do not run a full-map or all-pack search for every tree on every tick. Use deterministic tie-breaking to avoid flickering destinations. A colony with 50 enabled trees must remain responsive.

## Acceptance tests

Build all currently supported configurations and document manual in-game tests, including any you cannot run. At minimum verify:

1. A clean, operational enabled tree receives one pack from a stack of 10+: source count decreases by exactly one, exactly one vanilla pollution release occurs, and nothing else is damaged.
2. A dirty, blocked, disabled, or otherwise non-operational tree receives nothing. Cleaning completion allows the next cycle, without repeatedly scheduling during delayed pollution updates.
3. Multiple haulers cannot duplicate one tree's job. Overlapping trees serialize; independent trees can operate in parallel.
4. Full, forbidden, unreachable, dangerous, or newly obstructed destinations/sources fail safely. No pack merges, stockpile refill loops, or hauling ping-pong occur.
5. Disable the toggle, harvest/destroy the tree, interrupt/down/kill the hauler, and change pollution while work is underway. No remote destruction, duplicate pollution, lost packs, or stale claims result.
6. Save/load during travel, carrying, after drop, and while awaiting cleanup. No duplicate rupture or permanently stalled tree follows.
7. Test map edges, unusual terrain, artificial-building blocking, and pollution spreading outside the cleaning footprint. Report real limitations rather than hiding them.
8. Without Biotech, with old saves, and across configured game versions, unrelated mod behavior still works and no missing-def/type errors occur.
9. Existing growth/cleanup estimates, tree navigation, harvesting, and settings remain intact. Test approximately 50 enabled trees for excessive scanning.

## Deliverables

Provide implementation and translated UI/defs, a concise explanation of the verified rupture mechanics and compatibility decisions, build/test results with untested cases explicit, and the signed commit hash. Keep changes scoped to this feature; do not stage unrelated files or generated binaries.
