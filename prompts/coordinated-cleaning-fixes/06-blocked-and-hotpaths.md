# Task 06: Clear Stale `Blocked` State and Use Cached `TryGetForMap` on Hot Paths

## Goal
Fix two small issues from commit `4cb02b4`:
1. **Stale `Blocked` inspect status:** In `RetryBlockedRings` (`Source/PoluxCleaningCoordinator.cs`), when a ring's `PollutedCount` drops to `0`, it is removed from `blockedRings` without clearing `ring.Blocked = false`. Likewise on save load, if `saved.blocked == true` and `entry.PollutedCount == 0`, `entry.Blocked` stays stuck `true` indefinitely in the inspect string even after the artificial building is removed.
2. **Avoid `Map.GetComponent<T>()` on hot paths:** `Plant_Polux.GrowthRate`, `Building_PoluxRootEnricher.Tick`, and `Building_PoluxRootEnricher.TryGetTendrilPumpState` (called every frame per visible terraformer) linearly scan `map.components` via `Map.GetComponent<PoluxTreeMapComponent>()` instead of using the already-cached `PoluxCleaningCoordinator.TryGetForMap(Map)`.

## Target Files
- `Source/PoluxCleaningCoordinator.cs`
- `Source/Plant_Polux.cs`
- `Source/PoluxTerraformer.cs`

## Required Changes

### 1. Fix stale `Blocked` state in `Source/PoluxCleaningCoordinator.cs`
- In `RetryBlockedRings()` (around lines 890–897), clear `ring.Blocked = false;` unconditionally when removing from `blockedRings` because `!ring.IsPairActive || ring.PollutedCount <= 0`:
  ```csharp
  if (!ring.IsPairActive || ring.PollutedCount <= 0)
  {
      blockedRings.RemoveAt(i);
      blockedRingIds.Remove(ring.RingId);
      ring.Blocked = false;
      continue;
  }
  ```
- In `InitializeOnMapReady()` (around lines 402–460), after `IndexFootprint(entry)`, if `entry.PollutedCount == 0`, set `entry.Blocked = false;` so a clean ring loaded from save never stays stuck showing "blocked".
- In `FormatInspectLine(RingEntry entry, int now)` (or `GetInspectLine`), if `entry.Blocked` is true, verify live operational status before returning the blocked message:
  ```csharp
  if (entry.Blocked)
  {
      if (PoluxWasteUtility.IsOperational(map, entry.Tree, entry.PumpProps))
      {
          entry.Blocked = false;
          RemoveBlockedRing(entry);
          if (entry.PollutedCount > 0)
              MarkNeedsTarget(entry);
      }
      else
      {
          return "PoluxKeeper_CoordinatedBlocked".Translate();
      }
  }
  ```

### 2. Use `PoluxCleaningCoordinator.TryGetForMap(Map)` on hot paths
- In `Source/Plant_Polux.cs` (`GrowthRate` property):
  Replace `Map.GetComponent<PoluxTreeMapComponent>()?.Cleaning.IsTreeDormant(this)` with:
  ```csharp
  PoluxCleaningCoordinator cleaning = PoluxCleaningCoordinator.TryGetForMap(Map);
  if (cleaning != null && cleaning.IsTreeDormant(this))
      return 0f;
  ```
- In `Source/PoluxTerraformer.cs`:
  - In `TryGetTendrilPumpState`: replace `Map.GetComponent<PoluxTreeMapComponent>()?.Cleaning` with `PoluxCleaningCoordinator.TryGetForMap(Map)`.
  - In `Tick()`: replace `Map.GetComponent<PoluxTreeMapComponent>()?.Cleaning.IsEnrolled(this) == true` with `PoluxCleaningCoordinator.TryGetForMap(Map)?.IsEnrolled(this) == true`.

## Guardrails
- Do NOT edit any files other than `Source/PoluxCleaningCoordinator.cs`, `Source/Plant_Polux.cs`, and `Source/PoluxTerraformer.cs`.
- Do NOT touch `CHANGELOG.md`.

## Verification
Run from `/code/Rimworld/PoluxKeeper`:
```bash
./build.sh
```
Both RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) builds must succeed with zero errors.

## Done Checklist
- [ ] `RetryBlockedRings` clears `ring.Blocked = false` when `PollutedCount <= 0`.
- [ ] `InitializeOnMapReady` clears `entry.Blocked = false` when `PollutedCount == 0`.
- [ ] Inspecting an unblocked ring clears `entry.Blocked` immediately if operational.
- [ ] `Plant_Polux.GrowthRate`, `Building_PoluxRootEnricher.TryGetTendrilPumpState`, and `Building_PoluxRootEnricher.Tick` use `PoluxCleaningCoordinator.TryGetForMap(Map)`.
- [ ] `./build.sh` succeeds for both 1.6 and 1.7.
