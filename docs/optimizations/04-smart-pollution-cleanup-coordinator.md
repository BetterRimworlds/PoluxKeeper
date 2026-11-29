# Optimization 04: Smart Pollution Cleanup Coordinator

## Key Source Files

- `Source/PollutionCleanCoordinator.cs` (`PollutionCleanCoordinator`, `WorkGiverClearPollutionShouldSkipPatch`, `WorkGiverClearPollutionHasJobPatch`, `JobDriverClearPollutionCanUnpollutePatch`)

---

## 1. Original Behavior

`PollutionCleanCoordinator` coordinates `ClearPollution` jobs so cleaners claim their predicted 6-cell suction batches and maintain a 3×3 spacing halo. Three Harmony patches hook into RimWorld's pollution-cleaning work scan:

1. **Per-cell `map.GetComponent<PoluxTreeMapComponent>()` scans:**
   `WorkGiverClearPollutionHasJobPatch.Prefix` runs for **every cell** in `Area_PollutionClear.ActiveCells` for every pawn scanning `WorkGiver_ClearPollution`. On every single cell, `PollutionCleanCoordinator.For(pawn.Map)` executed `map.GetComponent<PoluxTreeMapComponent>()` — a linear scan over `map.components` (often 30–100+ components in modded games). `JobDriverClearPollutionCanUnpollutePatch` did the same.
2. **1-tick snapshot expiration:**
   `EnsureSnapshot()` checked `if (snapshotTick == tick) return;`. Because RimWorld staggers pawn work-giver scans across different ticks, almost every pawn scan missed the 1-tick cache and re-iterated all of `area.ActiveCells` (potentially thousands to tens of thousands of cells when a large `PollutionClear` zone is painted).
3. **Full `ActiveCells` count when no cleaners are active:**
   When `claimsByJobId.Count == 0`, `EnsureSnapshot()` iterated every cell in `area.ActiveCells` to count `unclaimedCleanableCount`, even though the only consumer (`ShouldSkipAutomaticScan`) merely checks `unclaimedCleanableCount == 0`.

---

## 2. Optimization

1. **Cached `PollutionCleanCoordinator.For(Map)` Lookup:**
   - Added a 1-entry static cache `(lastForMap, lastForCoordinator)` guarded by `ReferenceEquals(map, lastForMap) && ReferenceEquals(lastForCoordinator.Map, map)`.
   - During a `WorkGiver` scan over hundreds or thousands of cells on the same map, every lookup after the first resolves in a single reference comparison instead of scanning `map.components`.
2. **15-Tick Snapshot TTL (`SnapshotIntervalTicks = 15`):**
   - Extended `EnsureSnapshot()` reuse from 1 tick to 15 ticks (0.25s at 1×).
   - Because `InvalidateSnapshot()` is already called synchronously whenever any `ClearPollution` job starts (`NotifyJobStarted`), ends (`NotifyJobEnded`), or reconciles (`ReconcileLiveJobs`), staggered pawn scans share the snapshot safely while still reacting immediately to claim changes.
3. **Early Exit When No Cleaners Are Active:**
   - In `EnsureSnapshot()`, when `claimsByJobId.Count == 0`, the loop over `area.ActiveCells` sets `unclaimedCleanableCount = 1` and `break`s on the **first** polluted, unfogged cell instead of scanning the entire zone.

---

## 3. Impact

- **CPU:** Eliminates `O(Pawns × ActiveCells × MapComponents)` component scans during pollution work-giver checks.
- **Idle-cleaner fast path:** Reduces `EnsureSnapshot()` from `O(|ActiveCells|)` to `O(1)` (1 cell) whenever any polluted cell exists in the clear zone and no cleaner is currently active.
- **Staggered scans:** Reduces full `ActiveCells` snapshot rebuilds by up to 15× across staggered pawn work scans.
