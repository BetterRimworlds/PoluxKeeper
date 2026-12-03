# Task 02: Preserve Regular 9-Phase Schedule When a Claimed Tile Is Stolen

## Goal
Fix a scheduling bug in `Source/PoluxCleaningCoordinator.cs`: currently `RingEntry.IsPrimedAt(now)` only checks `now >= NextAllowedCleanTick - PrimeTicks`. If a ring is on sustained pollution waiting for its regular turn (e.g. `+15h`) and a pawn or bare tree cleans its claimed tile at `+10h`, `IsPrimedAt(+10h)` is `true` (because `+10h >= +8h55m`), so `AssignClaim` schedules it in 300 ticks (`+10h + 5s`) instead of its `+15h` regular turn—breaking the 9-phase stagger.

## Target File
- `Source/PoluxCleaningCoordinator.cs`

## Required Changes

### 1. Track priming eligibility explicitly on `RingEntry` and `SavedRingState`
Add a `bool PrimingPath = true;` field to `RingEntry` (and `public bool primingPath = true;` to `SavedRingState`, serialized via `Scribe_Values.Look(ref primingPath, "primingPath", true);` in `SavedRingState.ExposeData()`).

Update `RingEntry.IsPrimedAt(int tick)`:
```csharp
public bool IsPrimedAt(int tick) => PrimingPath && tick >= PrimeReadyTick;
```

### 2. Maintain `PrimingPath` across all state transitions
Apply these exact rules in `PoluxCleaningCoordinator`:
1. **Newly created ring (`CreateOrGetRingEntry`)**: `PrimingPath = true` (default).
2. **Save/Load (`ExposeData` & `InitializeOnMapReady`)**:
   - In `ExposeData()` when saving: copy `primingPath = entry.PrimingPath` into `SavedRingState`.
   - In `InitializeOnMapReady()` when loading saved state: restore `entry.PrimingPath = saved.primingPath`.
   - In `InitializeOnMapReady()` when migrating an existing save with no coordinated data (`!hasCoordinatedSaveData`): after `IndexFootprint(entry)`, set `entry.PrimingPath = entry.PollutedCount == 0;`.
   - In `InitializeOnMapReady()` when restoring a valid saved claim: if `entry.PollutedCount == 0` isn't true (it has a claim), leave `entry.PrimingPath` as restored (`false` for sustained turns, `true` if it was a 300-tick wake-up).
3. **Footprint becomes clean**:
   - In `ProcessQueuedPollutionChanges` (when `nowPolluted` is `false` and `rings[r].PollutedCount` reaches `0`): set `rings[r].PrimingPath = true;`.
   - In `ExecuteDueClean` (when `covering[i].PollutedCount` reaches `0`): set `covering[i].PrimingPath = true;`.
4. **After a successful clean (`ExecuteDueClean`)**:
   - After updating `PollutedCount` and setting `ring.NextAllowedCleanTick = now + CooldownTicks`:
     - If `ring.PollutedCount == 0`, set `ring.PrimingPath = true;` (empty footprint enters the priming path immediately, parking at 300 ticks remaining at `T + 9h - 300`).
     - If `ring.PollutedCount > 0`, set `ring.PrimingPath = false;` (sustained cleanup stays on the regular 9-phase schedule).
5. **When claiming a tile (`AssignClaim`)**:
   - Keep:
     ```csharp
     int minAllowed = Math.Max(now + PrimeTicks, ring.NextAllowedCleanTick);
     int dueTick = ring.IsPrimedAt(now)
         ? minAllowed
         : NextRegularTurnAtOrAfter(ring, minAllowed);
     ```
   - After scheduling a **regular** turn (`!ring.IsPrimedAt(now)`), ensure `ring.PrimingPath = false;`.
   - After scheduling a **primed burst** turn (`ring.IsPrimedAt(now)`), set `ring.PrimingPath = false;` once claimed? **Careful!** Think through what happens if a pawn steals a primed ring's tile during the 300-tick wake-up vs. during a regular turn:
     - If a ring is in a 300-tick burst (`now < NextAllowedCleanTick` is false and it was primed) and a pawn cleans its tile 100 ticks later, it hasn't cleaned yet (`NextAllowedCleanTick` was not advanced) — keeping `ring.PrimingPath = true` until `ExecuteDueClean` runs (or until it takes a regular turn) lets it still burst-clean another tile in 300 ticks without waiting up to 9 hours, while a ring on sustained cleanup has `PrimingPath == false` so a stolen tile keeps its regular phase turn!
     - Therefore: set `ring.PrimingPath = false` in `AssignClaim` **only** when `!wasPrimed` (i.e. when taking a regular turn), and in `ExecuteDueClean` when `ring.PollutedCount > 0`.
6. **When `GetInspectLine` formats a dormant clean ring**:
   - No change needed to the inspect keys: when `entry.PollutedCount == 0`, `entry.PrimingPath` is `true`, so `entry.IsPrimedAt(now)` is `true` once `now >= PrimeReadyTick`, showing `PoluxKeeper_CoordinatedPrimed`, and `PoluxKeeper_CoordinatedPriming` before `PrimeReadyTick`.

## Guardrails
- Do NOT edit any file other than `Source/PoluxCleaningCoordinator.cs`.
- Do NOT change `StaggeredPhase3x3` or grid-step detection from Task 01.
- Do NOT touch `CHANGELOG.md`.

## Verification
Run from `/code/Rimworld/PoluxKeeper`:
```bash
./build.sh
```
Both RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) builds must succeed with zero errors.

## Done Checklist
- [ ] `RingEntry.PrimingPath` and `SavedRingState.primingPath` are added and serialized.
- [ ] `IsPrimedAt(now)` requires `PrimingPath && tick >= PrimeReadyTick`.
- [ ] A ring on sustained pollution whose claimed tile is cleaned by a pawn/bare tree at `T + 10h` re-schedules onto `NextRegularTurnAtOrAfter` (its regular phase), NOT `now + 300`.
- [ ] A ring whose footprint drops to `PollutedCount == 0` sets `PrimingPath = true` and bursts in 300 ticks on the next spill once `now >= PrimeReadyTick`.
- [ ] `./build.sh` succeeds for both 1.6 and 1.7.
