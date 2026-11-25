# Implementation Plan: Exclude Polux Tree Radii from Pollution Cleaning

## 1. Goal and Player Problem

When detoxifying a heavily polluted colony or expanding a Polux grove, players naturally drag the vanilla **Pollution removal area** (`Area_PollutionClear`) across large swaths of the map. Today, colonists (and `Mech_Cleansweeper` mechanoids) running `ClearPollution` walk straight into active Polux tree footprints:

1. They waste thousands of ticks manually bagging ground pollution that Polux trees were already going to delete for free without creating wastepacks.
2. When a tree has a **Polux Terraformer** (`BRW_PoluxTerraformer`), stealing ground pollution directly starves the terraformer of fertilizer cycles and slows soil/biome restoration.
3. Newly bagged wastepacks get dropped right inside the grove, creating extra hauling churn while the player constantly erases circular holes out of the green `Pollution removal area` every time new Polux seeds are planted.

**Goal:** Automatically prevent `ClearPollution` jobs from targeting or radially siphoning polluted cells inside active or newly planted Polux tree cleaning radii, without destructively erasing the player's `Area_PollutionClear` designations.

---

## 2. Verified RimWorld 1.6 & 1.7 Mechanics

Inspection of `RimWorld.WorkGiver_ClearPollution`, `RimWorld.JobDriver_ClearPollution`, `RimWorld.CompPollutionPump`, `RimWorld.CompPlantable`, and `RimWorld.JobDriver_PlantSeed` across RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) shows three distinct code paths that must be coordinated:

### 2.1 Job Acquisition (`WorkGiver_ClearPollution`)
- `PotentialWorkCellsGlobal(Pawn pawn)` returns `pawn.Map.areaManager.PollutionClear.ActiveCells`.
- `JobGiver_Work` checks distance and forbidden status first, then calls `scanner.HasJobOnCell(pawn, c, forced)` **before** running expensive pathfinding (`pawn.CanReach(...)`).
- Returning `false` from `HasJobOnCell` with an $O(1)$ cell-index mask check skips protected Polux grove cells before pathfinding runs.
- When right-clicking a cell (`FloatMenuOptionProvider_WorkGivers`), RimWorld calls `HasJobOnCell(pawn, c, forced: true)` and displays `JobFailReason.Reason` if set.

### 2.2 Secondary 10-Tile Radial Siphoning (`JobDriver_ClearPollution.ClearPollutionAt`)
- A single `ClearPollution` job requires `5600f` work (`WorkAmount = 5600f`) and clears up to **6 polluted cells** (`PollutionCellsToClearPerJob = 6`) within **10 tiles** (`MaxDistanceToClear = 10`, `DistanceToSquared <= 100`) of `TargetLocA`:
  1. First, it sorts `PollutionClear.ActiveCells` with `DistanceToSquared(root) < 100` and calls `CanUnpollute(root, map, cell)`.
  2. If fewer than 6 cells were cleared, `UnpolluteRadially(root, map, remaining)` walks `GenRadial.RadialCellsAround(root, 10f, useCenter: true)`—**including cells outside `PollutionClear`**—and calls `CanUnpollute(root, map, item)`.
- **Why this matters:** Blocking `WorkGiver_ClearPollution` alone is not enough. Without also guarding `CanUnpollute`, a colonist cleaning a cell 1 tile *outside* a Polux tree's `7.9`-tile radius would reach up to 9 tiles *inside* the tree's footprint on job completion and strip up to 5 polluted tiles away from the tree/terraformer.

### 2.3 Mid-Job Grove Expansion (`JobDriver_ClearPollution.MakeNewToils`)
- `MakeNewToils()` only fails when `!TargetLocA.IsPolluted(Map)` or `!Map.areaManager.PollutionClear[TargetLocA]`.
- If a colonist is already walking to or scrubbing `TargetLocA` when the player stakes out a new `PoluxSeed` planting spot or a grower plants a `Plant_TreePolux` nearby, adding a `FailOn` check aborts the redundant job cleanly before a wastepack is created.

---

## 3. Protected Footprint Definition

Keep `Area_PollutionClear` **non-destructive**: never mutate `map.areaManager.PollutionClear[c] = false`. If a Polux tree later burns down, is removed, or becomes blocked by an artificial wall, the underlying `PollutionClear` designation remains intact and colonists automatically resume cleaning there.

A map cell `c` is marked protected in the Polux exclusion mask when **any** of the following sources covers `c` within `Plant_TreePolux`'s `CompProperties_PollutionPump.radius` (`7.9` tiles = `197` radial cells via `GenRadial.NumCellsInRadius(props.radius)`):

1. **Operational `Plant_TreePolux` trees (all growth stages)**
   - Vanilla `CompPollutionPump` pumps at full `7.9` radius while growing as well as mature.
   - Reuse `PoluxWasteUtility.IsOperational(map, tree, props)`: the tree must be spawned, not dying/burning, and **not disabled by nearby artificial buildings** (`listerArtificialBuildingsForMeditation.GetForCell(pos, radius).Count == 0`).
   - *Important edge case:* If a decorative or wild Polux tree next to colony walls is disabled by artificial buildings (`CannotAbsorbPollution`), it cannot clean anything—so colonists **are** still allowed to clean around wall-disabled trees.
2. **Active `Building_PoluxRootEnricher` (`BRW_PoluxTerraformer`) harnesses**
   - Covers the `7.9`-tile radius around any spawned, non-wall-blocked Polux Terraformer even during the brief window between harvesting a mature tree (e.g., on a `0`-seed roll) and a grower planting the replacement seed.
3. **Pending `PoluxSeed` planting sites ("growing the fields")**
   - Covers the `7.9`-tile radius around any in-bounds, non-wall-blocked target cell in `CompPlantable.PlantCells` for spawned non-forbidden `PoluxSeed` stacks, plus carried seeds / active player `JobDefOf.PlantSeed` (`job.plantDefToSow == Plant_TreePolux`, `targetB.Cell`).
   - The moment a player stakes out new Polux seed markers across a polluted field, colonists stop cleaning inside those future tree circles immediately.

---

## 4. Proposed Architecture and Files

### 4.1 Pure Testable Geometry Rules — `Source/PoluxCleanZoneRules.cs`
Dependency-free C# helper linked into `Tests/AttractorFlow.Tests.csproj` (matching `FertilizerMath.cs` and `PoluxWasteBatchRules.cs`):
- `MarkProtectedRadius(bool[] mask, int mapWidth, int mapHeight, int centerX, int centerZ, IReadOnlyList<(int dx, int dz)> radialOffsets)`: stamps radial offsets into a flat cell-index `bool[]` with bounds checks.
- `ShouldBlockJobOnCell(bool settingEnabled, bool isCellProtected)`: pure predicate for `WorkGiver_ClearPollution.HasJobOnCell`.
- `ShouldBlockUnpollute(bool settingEnabled, int rootIndex, int candidateIndex, bool isCandidateProtected)`: allows `root` only if somehow already committed, while blocking secondary radial spread (`candidateIndex != rootIndex`) into any protected cell.

### 4.2 Map Mask Cache — `Source/PoluxTreeComp.cs` & `Source/PoluxCleanExclusion.cs`
Extend `PoluxTreeMapComponent` (which already tracks live Polux trees on the map) with a lightweight cached `PoluxCleanExclusionGrid`:
- `bool[] protectedCells` sized to `map.cellIndices.NumGridCells`.
- Rebuilt lazily on demand when dirty, and refreshed at most once every `60` ticks (matching `CompPollutionPump.CheckInterval = 60` for artificial-building changes and `PoluxSeed` target changes), plus immediate invalidation in:
  - `PoluxTreeMapComponent.Register(Plant)` / `Deregister(Plant)`
  - `Building_PoluxRootEnricher.SpawnSetup` / `DeSpawn`
- `public static bool IsProtectedByPolux(Map map, IntVec3 cell)`:
  - Returns `false` if `!ModsConfig.BiotechActive`, `!PoluxKeeper.Settings.skipCleaningInPoluxRadius`, `map == null`, or `!cell.InBounds(map)`.
  - Otherwise ensures the map's `PoluxCleanExclusionGrid` is fresh for the current 60-tick window and performs a single `protectedCells[map.cellIndices.CellToIndex(cell)]` lookup ($O(1)$, zero GC allocations).

### 4.3 Per-Type Harmony Patches — `Source/PoluxCleanExclusion.cs` & `Source/PoluxKeeper.cs`
Register each patch class individually via `ApplyPatch(harmony, typeof(...))` in `PoluxKeeper.cs` (never `PatchAll`):

1. **`WorkGiverClearPollutionPatch`**
   - Target: `[HarmonyPatch(typeof(WorkGiver_ClearPollution), nameof(WorkGiver_ClearPollution.HasJobOnCell))]`
   - `Postfix(Pawn pawn, IntVec3 c, bool forced, ref bool __result)`:
     - If `!__result` or `pawn?.Map == null`, return.
     - If `PoluxCleanExclusion.IsProtectedByPolux(pawn.Map, c)`:
       - If `forced`, call `JobFailReason.Is("PoluxKeeper_InPoluxTreeRadius".Translate())` so right-clicking explains *"Cannot clean pollution (area): Inside Polux tree cleaning radius"*.
       - Set `__result = false`.

2. **`JobDriverClearPollutionToilsPatch`**
   - Target: `[HarmonyPatch(typeof(JobDriver_ClearPollution), "MakeNewToils")]`
   - `Postfix(JobDriver_ClearPollution __instance, ref IEnumerable<Toil> __result)`:
     - Registers `__instance.FailOn(() => PoluxCleanExclusion.IsProtectedByPolux(__instance.Map, __instance.job.GetTarget(TargetIndex.A).Cell))` before yielding the original toils so newly planted trees or newly staked seed spots cancel obsolete in-flight `ClearPollution` jobs cleanly.

3. **`JobDriverClearPollutionSplashPatch`**
   - Target: `[HarmonyPatch(typeof(JobDriver_ClearPollution), "CanUnpollute")]`
   - `Postfix(IntVec3 root, Map map, IntVec3 c, ref bool __result)`:
     - If `__result && c != root && PoluxCleanExclusion.IsProtectedByPolux(map, c)`, set `__result = false`.
     - Prevents perimeter cleaning jobs from siphoning polluted cells out of adjacent Polux tree footprints during `ClearPollutionAt` / `UnpolluteRadially`.

### 4.4 Settings and Localization
- `Source/Settings.cs`:
  - Add `public bool skipCleaningInPoluxRadius = true;` persisted as `"brw.BetterRimworlds.PoluxKeeper.skipCleaningInPoluxRadius"`.
  - Add checkbox in `DoSettingsWindowContents` (`PoluxKeeper_SkipCleaningInPoluxRadius`).
- `PoluxKeeper/Languages/English/Keyed/English.xml`:
  - `PoluxKeeper_SkipCleaningInPoluxRadius`: *"Keep pollution cleaners out of Polux tree radii"*
  - `PoluxKeeper_SkipCleaningInPoluxRadiusTooltip`: *"Colonists and cleansweepers will skip pollution removal inside active Polux tree, Polux terraformer, and marked Polux seed radii."*
  - `PoluxKeeper_InPoluxTreeRadius`: *"inside Polux tree cleaning radius"*

---

## 5. Edge Cases & Compatibility

| Scenario | Expected Behavior |
|---|---|
| Player drags `Pollution removal area` across entire 250×250 map with 50 Polux trees | Mask rebuilds at most once per 60 ticks (~`50 × 197` integer writes); `HasJobOnCell` does one `bool[]` array read before `CanReach`, keeping scanning fast and allocation-free. |
| Cleaner finishes a cell 1 tile outside a Polux tree's `7.9` radius | `CanUnpollute` blocks radial splash into the Polux circle; cleaner only unpollutes up to 6 cells *outside* the Polux radius. |
| Polux tree is harvested inside a `PoluxTerraformer` and rolls `0` seeds | The spawned `Building_PoluxRootEnricher` keeps the `7.9`-tile footprint protected while waiting for a grower to bring a replacement seed. |
| Player marks 12 `PoluxSeed` spots to expand the grove | `CompPlantable.PlantCells` + `JobDefOf.PlantSeed` immediately add those 12 circles to the mask; cleaners working inside them abort and move outside the new perimeter. |
| Wild Polux tree next to colony wall is disabled by artificial buildings | `IsOperational` returns `false`; mask omits that disabled tree so colonists can still clean pollution beside the colony wall. |
| `Mech_Cleansweeper` mechanoid assigned to Cleaning | Uses the same `WorkGiver_ClearPollution` and `JobDriver_ClearPollution`, so cleansweepers also respect Polux groves automatically. |
| Biotech inactive | Guarded by `ModsConfig.BiotechActive`; all patches no-op cleanly. |

---

## 6. Verification & Test Plan

1. **Unit tests (`Tests/AttractorFlow.Tests.csproj`)**:
   - Link `Source/PoluxCleanZoneRules.cs` and add tests in `Tests/Program.cs` verifying:
     - Radial mask stamping near map corners/edges without out-of-bounds writes.
     - Overlapping tree circles union cleanly.
     - `ShouldBlockJobOnCell` and `ShouldBlockUnpollute` respect the setting toggle and block perimeter splash into protected indices while allowing unprotected neighbors.
2. **Build verification**:
   - Run `./build.sh` to compile both RimWorld 1.6 (`net48`) and RimWorld 1.7 (`net10.0`).
   - Run `dotnet run --project Tests/AttractorFlow.Tests.csproj`.
3. **In-game verification**:
   - Drag **Pollution removal area** over an active Polux grove + surrounding wasteland. Confirm colonists and cleansweepers clean right up to the `7.9`-tile perimeter without stepping inside or siphoning interior tiles.
   - Right-click a polluted tile inside an active Polux tree's radius and verify the disabled float-menu reason reads *"Cannot clean pollution (area): Inside Polux tree cleaning radius"*.
   - While a colonist is actively cleaning a polluted patch, mark a `PoluxSeed` for planting within `7.9` tiles of them and confirm they immediately stop cleaning that tile and move outside the new tree's radius.
   - Build a wall next to an isolated Polux tree so it reads *"Disabled by nearby artificial buildings"* and confirm colonists resume cleaning inside that disabled tree's radius.
   - Toggle the mod setting off/on and confirm immediate effect without save/reload issues.
