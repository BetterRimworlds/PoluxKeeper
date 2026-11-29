# Optimization 02: Terraformer Per-Tick Pump Polling & Def Comparisons

## Key Source Files

- `Source/PoluxTerraformer.cs` (`Building_PoluxRootEnricher`, `PoluxTerraformerConstructionPatch`, `PoluxTerraformerSpawnPatch`)

---

## 1. Original Behavior

### Per-Tick Reflection & Lookups in `Building_PoluxRootEnricher.Tick()`
`Building_PoluxRootEnricher` overrides `Tick()` (60 Hz per terraformer on every active map). On **every single tick**, every terraformer executed:

1. `PoluxTerraformerUtility.FindPoluxTreeAt(Map, Position)` — scanned `map.thingGrid.ThingsListAtFast(Position)` and compared `plant.def.defName == PoluxWasteUtility.TreeDefName`.
2. `tree.GetComp<CompPollutionPump>()` — linearly scanned the tree's `AllComps` list.
3. `(int)TicksUntilPumpField.GetValue(pump)` — invoked `System.Reflection.FieldInfo.GetValue` and boxed the returned `int` on the managed heap.

All of this ran 60 times per second per terraformer solely to detect when `ticksUntilPump` wrapped upward after a pump cycle (an event that occurs only once every several thousand ticks). With 50 terraformers at 3× speed, this generated ~9,000 reflection calls, ~9,000 boxed `int` allocations, ~9,000 `GetComp` loops, and ~9,000 thing-grid scans every second.

### String `defName` Comparisons in Construction/Spawn Patches
`PoluxTerraformerConstructionPatch` (`GenConstruct.BlocksConstruction`) and `PoluxTerraformerSpawnPatch` (`GenSpawn.SpawningWipes`) compared `t.def.defName != PoluxWasteUtility.TreeDefName` and `oldEntDef?.defName != PoluxWasteUtility.TreeDefName` on every construction/spawn check in the game.

---

## 2. Optimization

1. **Zero-Allocation Delegate Field Access (`AccessTools.FieldRefAccess`):**
   - Replaced `FieldInfo.GetValue(pump)` with a static `AccessTools.FieldRef<CompPollutionPump, int>` compiled once at type initialization (`CreateTicksUntilPumpRef()`). Reading `TicksUntilPumpRef(pump)` compiles to a direct field load with zero reflection overhead and zero `int` boxing.
2. **Cached Tree & Pump References:**
   - Added `cachedTree` and `cachedPump` instance fields on `Building_PoluxRootEnricher`.
   - On poll ticks, the cached references are reused as long as `!tree.Destroyed && tree.Spawned && tree.Map == Map && tree.Position == Position`, skipping both `FindPoluxTreeAt` and `GetComp<CompPollutionPump>()`.
3. **30-Tick Poll Interval (`PumpPollInterval = 30`):**
   - Gated pump-countdown checks behind `this.IsHashIntervalTick(PumpPollInterval)` (0.5 in-game seconds at 1×).
   - Because `CompPollutionPump` resets `ticksUntilPump` to several thousand ticks on each pump, checking every 30 ticks still detects 100% of pump events (`currentTicks > lastTicksUntilPump`) while cutting polling frequency by 30×.
4. **Reference Equality in Construction/Spawn Patches:**
   - Updated `PoluxTerraformerConstructionPatch` and `PoluxTerraformerSpawnPatch` to compare `t.def != PoluxWasteUtility.TreeDef` and `oldEntDef != PoluxWasteUtility.TreeDef` (single pointer comparison instead of string comparison).
5. **Dirty-Tracked `SyncReplantTask()`:**
   - Added a `replantTaskDirty` flag (initialized `true` on spawn/load) and reused `cachedTree` inside `SyncReplantTask()`. Once a standing Polux tree clears any pending replant mark, subsequent 250-tick checks no longer iterate every `PoluxSeed` stack on the map calling `ClearReplantTask`.

---

## 3. Impact

- **Allocations:** Eliminates 100% of per-tick boxed `int` allocations on terraformers.
- **CPU:** Reduces per-terraformer pump-tracking work by ~30× in frequency and removes reflection, thing-grid scanning, and `GetComp` linear scans from the steady-state path.
- **Behavioral parity:** Pump detection still triggers once per pump cycle with at most 30 ticks (0.5s at 1×) delay; `MechaniteInterval` (250 ticks) and `ExposeData` save format are unchanged.
