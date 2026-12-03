# Task 01: Fix 3×3 Staggered Phase Order and O(N²) Grid-Step Detection

## Goal
Fix two bugs in `Source/PoluxCleaningCoordinator.cs`:
1. `ComputePhaseForPosition` currently returns `row * 3 + col` (row-major scan order), which fires adjacent horizontal neighbors 1 hour apart instead of the staggered 3×3 pattern specified in `PLAN-CoordinatedCleaning.md`.
2. `FindGridStep` currently scans all `ringsById.Values` for every ring (`O(N²)` on load, ~1.6M iterations for 900 rings) and can pick inconsistent per-ring step sizes at farm edges, causing phase collisions and unstable phases when neighbors are added or removed.

## Target File
- `Source/PoluxCleaningCoordinator.cs`

## Required Changes

### 1. Add the 3×3 staggered phase table
Add this lookup table to `PoluxCleaningCoordinator` (near the `// --- 9-Phase Stagger & Deterministic Sub-Offset ---` section around line 1194):

```csharp
// Matches PLAN-CoordinatedCleaning.md:
//   Row 0: T1 (+9h)=0,  T7 (+15h)=6, T3 (+10h)=1
//   Row 1: T6 (+13h)=4, T5 (+11h)=2, T8 (+16h)=7
//   Row 2: T4 (+12h)=3, T9 (+17h)=8, T2 (+14h)=5
// Regular order: T1 -> T3 -> T5 -> T4 -> T6 -> T2 -> T7 -> T8 -> T9
private static readonly int[,] StaggeredPhase3x3 =
{
    { 0, 6, 1 },
    { 4, 2, 7 },
    { 3, 8, 5 }
};
```

### 2. Replace `O(N²)` per-ring `FindGridStep` with fast spatial grid-step detection
Currently `RecomputeAllPhases()`, `RecomputePhasesNear(IntVec3)`, `ComputePhaseForPosition(IntVec3)`, and `FindGridStep(IntVec3, bool)` live at lines 1214–1274.

Replace them so that:
- We detect the **map's dominant grid spacing** `(gridStepX, gridStepZ)` (two `int` fields on `PoluxCleaningCoordinator`, reset to `0` in `ClearRuntimeState()`):
  - To find `(gridStepX, gridStepZ)` in `O(N)` (instead of `O(N²)`):
    - Group ring positions by `z` (for X spacing) and by `x` (for Z spacing) using temporary lists/dictionaries, OR sort ring positions by `(z, x)` to collect adjacent `dx` deltas where `1 <= dx <= GridNeighborSearchRadius` and sort by `(x, z)` to collect adjacent `dz` deltas where `1 <= dz <= GridNeighborSearchRadius`.
    - Pick the **most frequent** positive delta (tie-break by smallest delta) as `gridStepX` / `gridStepZ`.
    - If a map has rings only on a single axis or no regular spacing (no delta in `1..GridNeighborSearchRadius`), leave the missing step as `0`.
- When `gridStepX > 0 && gridStepZ > 0`:
  ```csharp
  int col = PositiveMod(FloorDiv(pos.x, gridStepX), 3);
  int row = PositiveMod(FloorDiv(pos.z, gridStepZ), 3);
  return StaggeredPhase3x3[row, col];
  ```
- Otherwise (irregular groves), keep the deterministic position-based fallback:
  ```csharp
  int hash = Gen.HashCombineInt(pos.x, pos.z);
  return PositiveMod(hash, PhaseCount);
  ```
- In `RecomputeAllPhases()`: compute `(gridStepX, gridStepZ)` once, then assign `entry.Phase = ComputePhaseForPosition(entry.Position)` for every entry in `ringsById.Values`.
- In `NotifyTerraformerSpawned` and `NotifyTerraformerRemoved`:
  - Call `RecomputePhasesForGridChange(entry.Position)` (or re-run `RecomputeAllPhases()` ONLY if `(gridStepX, gridStepZ)` actually changes, and for a newly spawned ring simply assign `entry.Phase = ComputePhaseForPosition(entry.Position)` when the grid step did not change).
  - Do NOT mutate `entry.Phase` of existing rings when a single ring is added/removed on an already-established grid.

## Guardrails
- Do NOT edit any file other than `Source/PoluxCleaningCoordinator.cs`.
- Do NOT change `SubOffset`, `NextRegularTurnAtOrAfter`, or claim/priming logic in this task.
- Do NOT touch `CHANGELOG.md`.

## Verification
Run from `/code/Rimworld/PoluxKeeper`:
```bash
./build.sh
```
Both RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) builds must succeed with zero errors.

## Done Checklist
- [ ] `StaggeredPhase3x3` matches `{ { 0, 6, 1 }, { 4, 2, 7 }, { 3, 8, 5 } }`.
- [ ] No `O(N²)` nested loop over `ringsById.Values` remains in phase computation.
- [ ] Regular 3×3 grids assign all 9 distinct phases in the staggered order `T1→T3→T5→T4→T6→T2→T7→T8→T9`.
- [ ] Adding or removing a ring on an established grid keeps existing rings' phases stable.
- [ ] `./build.sh` succeeds for both 1.6 and 1.7.
