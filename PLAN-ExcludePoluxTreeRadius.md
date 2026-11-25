# Implementation Plan: Clear Pollution-Removal Areas Inside Polux Tree Radii

## 1. Goal and Player Problem

When detoxifying a polluted colony or expanding a Polux grove, players drag the vanilla **Pollution removal area** (`Area_PollutionClear`) across large sections of the map. Without automation, colonists and `Mech_Cleansweeper` mechanoids walk inside Polux tree footprints, manually bagging pollution that the trees would have absorbed for free (and starving any fitted **Polux Terraformer** of fertilizer cycles), forcing the player to manually carve circular holes out of the green `Pollution removal area` every time new trees are planted.

**Goal:** Periodically (on a Long-tick cadence, `2,000` ticks, plus on tree spawn) check each operational Polux tree's cleaning radius and remove any `Pollution removal area` (`Area_PollutionClear`) cells inside it—zero Harmony patches required.

---

## 2. Verified RimWorld 1.6 & 1.7 Mechanics

Inspecting `Verse.Area`, `RimWorld.Area_PollutionClear`, `RimWorld.WorkGiver_ClearPollution`, `RimWorld.JobDriver_ClearPollution`, and `Plant_TreePolux` across RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) confirms how cleanly vanilla reacts when `map.areaManager.PollutionClear[cell] = false` is set:

1. **Automatic WorkGiver exclusion (`WorkGiver_ClearPollution`):**
   - `ShouldSkip` checks `PollutionClear.TrueCount == 0`, and `PotentialWorkCellsGlobal` yields `PollutionClear.ActiveCells`. Removing cells from `PollutionClear` immediately stops colonists and `Mech_Cleansweeper` mechanoids from taking jobs on those tiles.
2. **Automatic in-progress job cancellation (`JobDriver_ClearPollution`):**
   - `MakeNewToils()` already registers `this.FailOn(() => !Map.areaManager.PollutionClear[TargetLocA]);`. Clearing `PollutionClear` under a newly planted tree (or after a player drags `Pollution removal area` across an existing grove) automatically aborts any in-flight cleaning job targeting those tiles.
3. **Visual overlay feedback (`Area.Set`):**
   - `Area[IntVec3 c] = false` checks `if (innerGrid[index] != val)` first—so already-clear cells are a zero-cost no-op—and only calls `MarkDirty(c)` (`Drawer.SetDirty()`, region/path notifications) when a designated cell actually changes from `true` to `false`. Players see crisp circular cutouts around their Polux trees whenever the `Pollution removal area` overlay is shown.
4. **Important ticker-type detail on `Plant_TreePolux`:**
   - Although most RimWorld plants use `TickerType.Long`, `Plant_TreePolux` explicitly defines `<tickerType>Normal</tickerType>` in Biotech's `Plants_Special.xml` (so `CompTick()` runs, **not** `CompTickLong()`).
   - Therefore, `CompPoluxTree.CompTick()` should gate the check with `parent.IsHashIntervalTick(GenTicks.TickLongInterval)` (`2,000` ticks ≈ 33.3 seconds), which gives exact Long-tick cadence while naturally hash-staggering checks across trees by `thingIDNumber` so 50+ trees never scan on the same tick.

---

## 3. Exact Behavior & Operational Rules

1. **Cadence:**
   - Run once in `CompPoluxTree.PostSpawnSetup(bool respawningAfterLoad)` so newly planted or spawned Polux trees punch out their radius immediately instead of waiting up to 33 seconds.
   - Run periodically in `CompPoluxTree.CompTick()` whenever `parent.IsHashIntervalTick(GenTicks.TickLongInterval)` (`2,000` ticks).
2. **Fast early exits:**
   - Skip immediately if `!ModsConfig.BiotechActive` or `!PoluxKeeper.Settings.clearPollutionAreaInPoluxRadius`.
   - Skip in $O(1)$ if `Area_PollutionClear area = map.areaManager?.PollutionClear` is `null` or `area.TrueCount == 0` (the common case whenever the player has no active pollution-removal area on the map).
3. **Operational tree check (`PoluxWasteUtility.IsOperational`):**
   - Only clear `PollutionClear` when the Polux tree is operational (`Spawned`, not `Destroyed`/`Dying`/burning, and **not disabled by nearby artificial buildings** via `CompProperties_PollutionPump`).
   - *Why:* Both growing and mature Polux trees actively pump pollution across their full `7.9`-tile radius (`197` radial cells via `GenRadial.NumCellsInRadius(props.radius)`), so growing trees should clear `PollutionClear` right away. Conversely, a Polux tree sitting beside a colony wall (`Disabled by nearby artificial buildings`) cannot pump anything, so leaving `PollutionClear` intact around wall-disabled trees lets colonists still clean beside the base.
4. **Exact footprint match:**
   - Iterate `int count = GenRadial.NumCellsInRadius(props.radius)` (`0 .. count - 1`) using `parent.Position + GenRadial.RadialPattern[i]`, matching `CompPollutionPump.GetCellToUnpollute()` cell-for-cell. For each in-bounds cell where `area[cell]` is `true`, set `area[cell] = false`.

---

## 4. Proposed Architecture and Files

### 4.1 Pure Testable Helper — `Source/PoluxCleanZoneRules.cs`
Dependency-free C# helper linked into `Tests/AttractorFlow.Tests.csproj`:
- `ClearRadialCells(bool[] areaGrid, int mapWidth, int mapHeight, int centerX, int centerZ, IReadOnlyList<(int dx, int dz)> radialOffsets)` returning the count of cleared cells, allowing deterministic unit testing of radius clearing, map-edge clipping, overlapping trees, and idempotence without Unity/RimWorld runtime dependencies.

### 4.2 Component Integration — `Source/PoluxTreeComp.cs`
In `CompPoluxTree` (no new `MapComponent` or Harmony patches needed):
- In `PostSpawnSetup(bool respawningAfterLoad)`: call `TryClearPollutionRemovalArea()`.
- In `CompTick()`: alongside the existing `IsHashIntervalTick(60)` harvest-gate check, add:
  ```csharp
  if (parent.IsHashIntervalTick(GenTicks.TickLongInterval))
      TryClearPollutionRemovalArea();
  ```
- `private void TryClearPollutionRemovalArea()`:
  1. Guard `ModsConfig.BiotechActive`, `PoluxKeeper.Settings.clearPollutionAreaInPoluxRadius`, `parent.Spawned`, and `Map map = parent.Map`.
  2. Fetch `Area_PollutionClear area = map?.areaManager?.PollutionClear`; return immediately if `area == null || area.TrueCount == 0`.
  3. Fetch `CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(Plant)`; return if `!PoluxWasteUtility.IsOperational(map, Plant, props)`.
  4. Loop `GenRadial.NumCellsInRadius(props.radius)` over `GenRadial.RadialPattern` and set `area[cell] = false` for any in-bounds cell currently marked `true`.

### 4.3 Settings and Localization
- `Source/Settings.cs`:
  - Add `public bool clearPollutionAreaInPoluxRadius = true;` persisted as `"brw.BetterRimworlds.PoluxKeeper.clearPollutionAreaInPoluxRadius"`.
  - Add checkbox in `DoSettingsWindowContents` (`PoluxKeeper_ClearPollutionAreaInPoluxRadius`).
- `PoluxKeeper/Languages/English/Keyed/English.xml`:
  - `PoluxKeeper_ClearPollutionAreaInPoluxRadius`: *"Remove pollution-clearing area inside Polux tree radii"*

---

## 5. Edge Cases & Performance

| Scenario | Expected Behavior |
|---|---|
| Map has no `Pollution removal area` painted (`TrueCount == 0`) | Single integer check once every `2,000` ticks per tree—essentially zero CPU cost even with 100+ trees. |
| Player drags `Pollution removal area` over an existing Polux grove | Within at most `2,000` ticks (~33s, staggered across trees), circular `7.9`-radius cutouts appear around every operational Polux tree and any colonist heading into them cancels via vanilla `FailOn`. |
| Grower plants a new `PoluxSeed` inside a `Pollution removal area` | `PostSpawnSetup` clears the `7.9`-radius circle immediately on spawn—even while the sapling is at 5% growth, since `CompPollutionPump` is already active. |
| Polux tree near colony walls is disabled by artificial buildings | `PoluxWasteUtility.IsOperational` returns `false`, leaving `Pollution removal area` untouched so colonists still clean next to the wall. |
| `JobDriver_ClearPollution` secondary radial unpolluting (`ClearPollutionAt`) | Pass 1 prioritizes `PollutionClear.ActiveCells` outside the tree's radius; only if fewer than 6 designated cells exist within 10 tiles does vanilla's final edge cleanup touch nearby polluted tiles. |

---

## 6. Verification & Test Plan

1. **Unit tests (`Tests/AttractorFlow.Tests.csproj`)**:
   - Link `Source/PoluxCleanZoneRules.cs` and test center clearing, corner/edge bounds clipping, overlapping Polux radii, and zero-change repeat passes in `Tests/Program.cs`.
2. **Build verification**:
   - Run `./build.sh` for RimWorld 1.6 (`net48`) and RimWorld 1.7 (`net10.0`).
   - Run `dotnet run --project Tests/AttractorFlow.Tests.csproj`.
3. **In-game verification**:
   - Drag **Pollution removal area** across an active Polux grove and watch each tree carve out its `7.9`-tile circle within one Long-tick window (~33s), cancelling any cleaners who started walking inside.
   - Plant a new Polux seed inside an existing **Pollution removal area** and confirm the `7.9`-tile circle clears immediately when the sapling spawns.
   - Place a wall inside a Polux tree's radius so it becomes *"Disabled by nearby artificial buildings"*, paint **Pollution removal area** over it, and confirm the area is **not** removed while the tree is disabled.
   - Toggle the mod setting off in `PoluxKeeper` settings and confirm **Pollution removal area** stays painted over Polux trees when desired.
