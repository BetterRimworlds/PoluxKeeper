# Task 05: Seed Cooldown From Vanilla `CompPollutionPump` When Fitting a New Ring

## Goal
In `Source/PoluxCleaningCoordinator.cs`, `NotifyTerraformerSpawned` currently creates a new `RingEntry` with `NextAllowedCleanTick = 0`. If a player removes a ring from a tree that just cleaned and reinstalls a ring on that tree, `NextAllowedCleanTick` resets to `0`, bypassing cooldown and allowing an immediate 300-tick clean.

Seed `NextAllowedCleanTick` from the tree's existing vanilla `CompPollutionPump` remaining time (clamped to `[PrimeTicks, CooldownTicks]`) when a newly spawned ring attaches to an existing tree—matching the save-load handoff in `InitializeOnMapReady`.

## Target File
- `Source/PoluxCleaningCoordinator.cs`

## Required Changes

In `NotifyTerraformerSpawned(Building_PoluxRootEnricher terraformer)` (around lines 470–497):
1. Check whether the ring entry is newly created (i.e. `!ringsById.ContainsKey(terraformer.thingIDNumber)` before calling `CreateOrGetRingEntry(terraformer)`).
2. After `AttachTreeToRing(entry, tree)` succeeds (the entry has a live ring, a live tree, and a valid pump), but before `IndexFootprint(entry)`:
   - If the ring was newly created and `TicksUntilPumpRef != null`:
     ```csharp
     int now = Find.TickManager?.TicksGame ?? 0;
     int vanillaRemaining = TicksUntilPumpRef(entry.Pump);
     int clamped = Mathf.Clamp(vanillaRemaining, PrimeTicks, VanillaMaxClampTicks);
     entry.NextAllowedCleanTick = now + clamped;
     ```
   - After `IndexFootprint(entry)`, set `entry.PrimingPath = entry.PollutedCount == 0;` (if `PrimingPath` exists from Task 02) so a dirty tree retains its remaining cooldown on the regular schedule while a clean tree enters the priming path normally.

Note: Do **not** overwrite `entry.NextAllowedCleanTick` in `NotifyTreeSpawned` (replanting a harvested tree into an existing ring must continue to inherit the ring's existing cooldown per `PLAN-CoordinatedCleaning.md` item 7).

### Pump handoff on every attachment path

- Apply the same ordering when loading a map, spawning a tree under an
  existing ring, or installing a ring over an existing tree: attach the
  pair, index its footprint, then allow coordinated scheduling.
- Gate initial indexing on a live ring and tree with a valid pump.
  `IsPairActive` already requires `Indexed`, so use it only after indexing.
- Skip `CompPollutionPump.CompTick` only when the coordinator is
  initialized and the tree belongs to an active, indexed pair.
  Registration in `ringsByTreeId` alone must leave vanilla ticking.

## Guardrails
- Do NOT edit any file other than `Source/PoluxCleaningCoordinator.cs`.
- Do NOT modify `NotifyTreeRemoved`.
- Do NOT touch `CHANGELOG.md`.

## Verification
Run from `/code/Rimworld/PoluxKeeper`:
```bash
./build.sh
```
Both RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) builds must succeed with zero errors.

## Done Checklist
- [ ] `NotifyTerraformerSpawned` seeds `NextAllowedCleanTick` from `TicksUntilPumpRef(entry.Pump)` clamped to `[PrimeTicks, VanillaMaxClampTicks]` for newly created rings attached to an existing tree.
- [ ] `NotifyTreeSpawned` still preserves the existing ring's cooldown on replant.
- [ ] A fitted tree with eligible, unclaimed pollution in range gets a
      scheduled cleanup after a save reload, after spawning under an
      existing ring, and after a ring is installed over it.
- [ ] An attached but unindexed tree continues to run its vanilla pump.
- [ ] `./build.sh` succeeds for both 1.6 and 1.7.
