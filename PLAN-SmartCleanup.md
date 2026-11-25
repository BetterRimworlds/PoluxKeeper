# Implementation Plan: Smart Pollution Cleanup (Suction Batch Claims & Inter-Cleaner Spacing)

## 1. Goal and Player Problem

When small pockets of ground pollution appear—such as 5- to 6-cell puddles from dissolved **Toxic Rain** wastepacks—or when multiple colonists clean a polluted zone at different speeds, vanilla RimWorld wastes enormous amounts of colonist labor:

1. **Single-cell reservation on a 6-cell job:** `WorkGiver_ClearPollution` and `JobDriver_ClearPollution` only reserve `TargetLocA` (`1` cell), even though completing a single `ClearPollution` job unpollutes up to **6 cells** (`PollutionCellsToClearPerJob = 6`) within **10 tiles** (`MaxDistanceToClear = 10`, `DistanceToSquared <= 100`). Five to eight colonists routinely rush adjacent cells of the exact same 5-cell puddle.
2. **Pass 3 (`ignoreOtherPawnsCleaningCell: true`) clobbers active coworkers:** When the fastest cleaner reaches `workDone >= 5600f`, `JobDriver_ClearPollution.ClearPollutionAt` fills its 6-cell quota in three passes:
   - Pass 1: `PollutionClear.ActiveCells` within `DistanceToSquared < 100` (`ignoreOtherPawnsCleaningCell: false`)
   - Pass 2: `UnpolluteRadially` within `10f` (`ignoreOtherPawnsCleaningCell: false`)
   - **Pass 3 (`JobDriver_ClearPollution.cs:84`):** `UnpolluteRadially(root, map, num, ignoreOtherPawnsCleaningCell: true)` — **deliberately ignores other pawns' active target cells** and unpollutes the ground out from under every slower coworker nearby! On the very next tick, `FailOn(() => !TargetLocA.IsPolluted(Map))` aborts all 4–7 other cleaners, discarding thousands of work ticks and round-trip walking ticks per pawn.
   - *(Bonus vanilla bug at `JobDriver_ClearPollution.cs:130`):* `AnyOtherPawnCleaning` only checks `mapPawns.FreeColonistsSpawned`, ignoring `Mech_Cleansweeper` mechanoids and slaves.
3. **Doorway clustering (`Prioritized == false`):** Every cleaner picks the nearest polluted cell to where they stand, crowding inside overlapping 10-tile suction circles instead of spreading across the map.

**Goal:**
1. **Always** predict and claim each active cleaner's exact up-to-6-cell suction batch (`S_i`) and lock those cells in `CanUnpollute` (including Pass 3) so cleaners never stampede a single small puddle or clobber a slower coworker's progress.
2. Keep cleaners **dutifully spaced at least `20` tiles apart** (`2 × MaxDistanceToClear`, completely disjoint 10-tile suction circles) whenever more than **30 cleanable polluted tiles** remain in `PollutionClear` (with graceful fallback if all remaining unclaimed tiles are closer than 20 tiles), and **suspend the 20-tile spacing rule when 30 or fewer cleanable polluted tiles remain** so cleaners can converge to finish the final pockets rapidly without clobbering each other's 6-cell claims.

---

## 2. Verified RimWorld 1.6 & 1.7 Mechanics & Performance Constraints

Inspecting `RimWorld.WorkGiver_ClearPollution`, `RimWorld.JobDriver_ClearPollution`, `RimWorld.JobGiver_Work`, and `Verse.GenRadial` across RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) highlights two critical implementation properties:

1. **Keep `WorkGiver_Scanner.Prioritized == false` to avoid pathfinding blowups:**
   - In `JobGiver_Work.cs`, setting `Prioritized = true` calls `pawn.CanReach(...)` on **every** candidate cell before comparing priorities—which would trigger 10,000+ pathfinder queries per scan on heavily polluted maps.
   - Keeping `Prioritized == false` lets `JobGiver_Work` check `distSq < closestDistSquared` first and call `HasJobOnCell` **before** `CanReach`. Filtering claimed cells and the 20-tile spacing halo via $O(1)$ flat-array lookups inside `HasJobOnCell` keeps scanning microsecond-fast even on 250×250 maps.
2. **Exact suction prediction in 317 radial steps (`GenRadial.RadialPattern`):**
   - `GenRadial.RadialPattern` is monotonically sorted by `LengthHorizontalSquared`, and `GenRadial.NumCellsInRadius(10f)` is `317` cells.
   - Instead of iterating all map `ActiveCells` with LINQ, a cleaner's exact up-to-6-cell suction batch at `root` can be computed in two tiny allocation-free passes over `GenRadial.RadialPattern[0..316]`:
     - **Pass 1:** `PollutionClear[c] == true`, `IsPolluted(c)`, `distSq < 100`, same room as `root`, and not claimed by another active cleaner.
     - **Pass 2 (if `< 6` found):** `IsPolluted(c)`, `distSq <= 100`, same room as `root`, and not claimed by another active cleaner.

---

## 3. Core Rules & Threshold Behavior

### 3.1 Always-On Rule: 6-Cell Suction Batch Claim & Non-Clobber Lock
Regardless of total map pollution (`> 30` or `<= 30`):
- When a pawn reserves `TargetLocA` for `JobDefOf.ClearPollution`, the coordinator predicts and records the up-to-6 polluted cells (`S_i`, always starting with `TargetLocA`) that this job will absorb.
- **No other cleaner** can start an automatic `ClearPollution` job on any cell in `S_i`.
  - *Example:* A 5-cell Toxic Rain puddle (`5 <= 30`) is completely claimed by Cleaner #1 (`|S_1| = 5`). Cleaners #2–#8 see zero unclaimed cells in that puddle and immediately take other puddles or stay on other colony work.
- **Non-clobber completion lock:** In `JobDriver_ClearPollution.CanUnpollute`, any cell claimed by *another* active cleaner returns `false` **even when `ignoreOtherPawnsCleaningCell == true` (Pass 3)**. A faster cleaner finishing nearby can never unpollute a slower coworker's `TargetLocA` or steal cells from their claimed batch.

### 3.2 Conditional Rule: 20-Tile Inter-Cleaner Spacing (`> 30` Cleanable Polluted Tiles)
Count `cleanablePollutedCount`: the number of cells in `map.areaManager.PollutionClear` that are currently polluted (`map.pollutionGrid.IsPolluted(c)`).
*(Counting polluted cells inside `PollutionClear`—rather than raw `map.pollutionGrid.TotalPollution`—ensures pollution intentionally left inside Polux tree groves does not inflate the count.)*

| Cleanable Polluted Tiles (`PollutionClear` ∩ Polluted) | Spacing Rule Behavior | Batch Claim & Anti-Clobber Lock |
|---|---|---|
| **`> 30` tiles** | **Active (`20`-tile spacing halo):** New cleaners must pick an unclaimed cell at least `20` tiles (`DistanceToSquared >= 400`, `2 × MaxDistanceToClear`) away from every active cleaner's target cell whenever any such cell exists on the map. *(If > 30 tiles are bunched into a single compact corner so zero cells exist outside 20 tiles, fallback allows unclaimed cells outside existing 6-cell claims.)* | **Active** |
| **`<= 30` tiles** (up to ~5 wastepacks left) | **Suspended:** The 20-tile spacing halo is turned off so up to 5 cleaners can work side-by-side on the remaining pockets without artificial distance blocking. | **Active** (still max 1 cleaner per 5-cell puddle; zero cross-cleaner theft!) |

---

## 4. Proposed Architecture and Files

### 4.1 Pure Testable Rules — `Source/PollutionCleanSpacingRules.cs`
Dependency-free C# class linked into `Tests/AttractorFlow.Tests.csproj` (alongside `FertilizerMath.cs` and `PoluxWasteBatchRules.cs`):
- Constants:
  - `MaxCellsPerJob = 6`
  - `SuctionRadius = 10`, `SuctionRadiusSquared = 100`
  - `PreferredSpacingRadius = 20`, `PreferredSpacingRadiusSquared = 400`
  - `SuspendSpacingThreshold = 30`
- Pure methods:
  - `PredictSuctionBatch(...)`: computes up to 6 claimed cell indices around `root` using the two-pass radial rule while skipping cells owned by other active jobs or across room boundaries.
  - `ShouldEnforceSpacing(int cleanablePollutedCount, bool anyUnclaimedOutsideSpacingHalo)`: returns `cleanablePollutedCount > SuspendSpacingThreshold && anyUnclaimedOutsideSpacingHalo`.
  - `IsWithinSpacingHalo(int cellX, int cellZ, IReadOnlyList<(int x, int z)> activeRoots, int spacingRadiusSquared = PreferredSpacingRadiusSquared)`.
  - `CanAssignCell(bool isClaimedByOther, bool isWithinSpacingHalo, int cleanablePollutedCount, bool anyUnclaimedOutsideSpacingHalo)`.

### 4.2 Map-Level Coordinator & Harmony Patches — `Source/PollutionCleanCoordinator.cs`
Attached to `PoluxTreeMapComponent` (`public PollutionCleanCoordinator CleanSpacing { get; }`), using transient in-memory claims rebuilt automatically from live jobs on load (matching `PoluxWasteCoordinator.cs`—zero extra save-file serialization or risk of persisted stale locks):

1. **Data structures:**
   - `Dictionary<int, CleanerClaim> claimsByJobId` (`JobLoadId`, `Pawn`, `Job`, `IntVec3 Root`, `int[] Cells`, `int Count`).
   - `int[] cellOwnerJobId` (length `map.cellIndices.NumGridCells`, initialized to `-1` for $O(1)$ ownership checks).
   - `bool[] spacingHaloGrid` (length `map.cellIndices.NumGridCells`, stamped around active `Root` cells when `cleanablePollutedCount > 30`).
   - Per-tick snapshot (`snapshotTick`, `cleanablePollutedCount`, `unclaimedCleanableCount`, `anyUnclaimedOutsideHalo`) recomputed at most once per tick when queried, and invalidated immediately whenever a job starts or ends.
2. **Lifecycle & Reconciliation:**
   - `NotifyJobStarted(Pawn pawn, Job job)`: invoked when `JobDriver_ClearPollution.TryMakePreToilReservations` returns `true`; predicts and marks up to 6 cells in `cellOwnerJobId` and invalidates `snapshotTick` so other idle cleaners scanning on the **same tick** immediately see the claim and spacing halo.
   - `NotifyJobEnded(int jobLoadId)`: invoked via `AddFinishAction` on `JobDriver_ClearPollution` when a job completes, fails, or is interrupted.
   - `EnsureSynchronized()`: scans `map.mapPawns.AllPawnsSpawned` (covering colonists, slaves, and `Mech_Cleansweeper` mechanoids) after load (`ResetForLoad()`) and every `60` ticks to purge stale claims and reconstruct claims for mid-progress loaded jobs in deterministic `job.loadID` order.
3. **Per-Type Harmony Patches** (applied individually via `ApplyPatch(harmony, typeof(...))` in `PoluxKeeper.cs`, never `PatchAll`):
   - `WorkGiverClearPollutionShouldSkipPatch` (`WorkGiver_ClearPollution.ShouldSkip`):
     - When `!forced`, returns `true` in $O(1)$ if `unclaimedCleanableCount == 0` (e.g., all 5 cells of a single puddle are already claimed by Cleaner #1).
   - `WorkGiverClearPollutionHasJobPatch` (`WorkGiver_ClearPollution.HasJobOnCell`):
     - If `c` is claimed by another active cleaner:
       - When `!forced`, returns `false`.
       - When `forced` (`c != claim.Root`), sets `JobFailReason.Is("PoluxKeeper_PollutionAlreadyClaimed".Translate(claim.Pawn.LabelShort))` and returns `false` (while `c == claim.Root` still permits normal vanilla forced reservation takeover).
     - When `!forced` and `ShouldEnforceSpacing(cleanablePollutedCount, anyUnclaimedOutsideHalo)` is `true`, returns `false` in $O(1)$ if `spacingHaloGrid[cellIndex]` is `true` (before `pawn.CanReach` runs).
   - `JobDriverClearPollutionClaimPatch` (`JobDriver_ClearPollution.TryMakePreToilReservations` & `MakeNewToils`):
     - Registers the 6-cell suction claim on reservation success and releases it via `AddFinishAction` when the job ends.
   - `JobDriverClearPollutionCanUnpollutePatch` (`JobDriver_ClearPollution.CanUnpollute`):
     - Postfix: if `__result && coordinator.IsCellClaimedByOther(pawn, c)`, sets `__result = false`—blocking Pass 3 (`ignoreOtherPawnsCleaningCell: true`) from ever stealing another active cleaner's `TargetLocA` or claimed cells.

### 4.3 Existing Files Modified
- `Source/PoluxTreeComp.cs`: instantiate `CleanSpacing = new PollutionCleanCoordinator(this)`, call `CleanSpacing.ResetForLoad()` in `FinalizeInit()`, and `CleanSpacing.Tick()` every `60` ticks.
- `Source/PoluxKeeper.cs`: register the four patch classes with `ApplyPatch`.
- `Source/Settings.cs`: add `public bool smartPollutionCleanup = true;` (`"brw.BetterRimworlds.PoluxKeeper.smartPollutionCleanup"`) and settings checkbox.
- `PoluxKeeper/Languages/English/Keyed/English.xml`:
  - `PoluxKeeper_SmartPollutionCleanup`: *"Coordinate pollution cleaners to prevent overlap and wasted work"*
  - `PoluxKeeper_PollutionAlreadyClaimed`: *"already covered by {0}'s cleanup"*
- `Tests/AttractorFlow.Tests.csproj` & `Tests/Program.cs`: link `Source/PollutionCleanSpacingRules.cs` and add unit tests.

---

## 5. Edge Cases & Compatibility

| Scenario | Expected Behavior |
|---|---|
| **Single 5-cell Toxic Rain puddle (`5 <= 30`) with 8 idle cleaners** | Spacing is suspended (`5 <= 30`), but Cleaner #1 claims all 5 cells (`S_1`). `unclaimedCleanableCount` drops to `0`; Cleaners #2–#8 skip `WorkGiver_ClearPollution` in $O(1)$ and waste zero ticks. |
| **Two 6-cell puddles sitting 8 tiles apart (`12 <= 30`)** | Spacing is suspended (`12 <= 30`). Cleaner #1 claims Puddle A (`6` cells); Cleaner #2 immediately claims Puddle B (`6` cells). When the faster cleaner finishes first, `CanUnpollute` blocks Pass 3 from touching the slower cleaner's puddle. |
| **31+ cleanable polluted tiles across the map** | Spacing is enforced (`> 30`). Cleaners automatically spread out at least `20` tiles apart across separate pockets so their 10-tile suction circles never overlap. |
| **300 polluted tiles inside Polux groves + 18 polluted tiles in `PollutionClear`** | Only the `18` polluted tiles inside `PollutionClear` count toward the `30`-tile threshold (`18 <= 30`), so grove pollution never artificially forces 20-tile spacing on small stray puddles. |
| **35 polluted tiles left in one tight `8×8` corner (`> 30`, but `0` cells outside 20 tiles)** | `anyUnclaimedOutsideHalo` is `false`, so spacing gracefully falls back to allowing additional cleaners onto distinct unclaimed 6-cell batches while `CanUnpollute` keeps every batch locked. |
| **`Mech_Cleansweeper` + human colonists cleaning together** | Coordinator tracks `AllPawnsSpawned` running `JobDefOf.ClearPollution`, fixing vanilla's `FreeColonistsSpawned` blind spot so mechs and colonists never clobber each other either. |
| **Save / reload mid-cleanup** | `FinalizeInit` + `EnsureSynchronized` rebuilds all active `ClearPollution` claims before the next work scan with zero save-format changes. |

---

## 6. Verification & Test Plan

1. **Unit tests (`Tests/AttractorFlow.Tests.csproj`)**:
   - Link `Source/PollutionCleanSpacingRules.cs` and verify in `Tests/Program.cs`:
     - Single 5-cell puddle claims all 5 cells and blocks Cleaners #2–#8.
     - `cleanablePollutedCount == 31` enforces the 20-tile spacing halo when distant pockets exist; `cleanablePollutedCount == 30` suspends the 20-tile spacing halo while preserving 6-cell batch claims.
     - Fast cleaner completion cannot unpollute any cell owned by a slower active cleaner.
     - Room walls prevent cross-room batch claiming.
     - Compact >30-cell cluster (`anyUnclaimedOutsideHalo == false`) falls back cleanly without deadlock.
2. **Build verification**:
   - Run `./build.sh` for RimWorld 1.6 (`net48`) and RimWorld 1.7 (`net10.0`).
   - Run `dotnet run --project Tests/AttractorFlow.Tests.csproj`.
3. **In-game verification**:
   - Spawn a 5-cell polluted pocket in `Pollution removal area` with 6+ idle cleaners; confirm **only 1 cleaner** responds and the rest continue normal colony work.
   - Spawn 60+ polluted cells across a wide `Pollution removal area`; confirm cleaners fan out `20+` tiles apart.
   - Clean down to `<= 30` polluted tiles (or spawn two 6-cell puddles 8 tiles apart); confirm cleaners work side-by-side without the 20-tile restriction and that when the fastest cleaner finishes, neighboring cleaners keep scrubbing uninterrupted to 100%.
   - Test save/reload while multiple cleaners are mid-walk and mid-scrub.
