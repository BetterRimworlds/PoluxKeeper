# Optimization 08: Polux Tree Component, Harvest Gate, Inspect String & Far-Zoom Markers

## Key Source Files

- `Source/PoluxTreeComp.cs` (`CompPoluxTree`, `PoluxTreeMapComponent`)
- `Source/WorkGiver_HarvestPoluxTrees.cs` (`WorkGiver_HarvestPoluxTrees`)

---

## 1. Original Behavior

1. **Repeated `GetComp<CompPlantPreventCutting>()` in `SyncHarvestGate()`:**
   `CompPoluxTree.SyncHarvestGate()` ran every 60 ticks on every Polux tree and called `parent.GetComp<CompPlantPreventCutting>()` (linear scan of `AllComps`) every time without caching.
2. **Duplicate `EstimatedGrowthRate()` (48 `CelestialSunGlow` calls/frame) in `CompInspectStringExtra()`:**
   While a Polux tree was selected, `CompInspectStringExtra()` ran every render frame and called `EstimatedGrowthRate()` **twice** (once to compute `canGrow`, and a second time to compute `days`). Each call looped over all 24 hours calling `GenCelestial.CelestialSunGlow(...)`, resulting in **48 celestial glow calculations per frame**.
3. **Unfiltered OnGUI passes & per-tree string allocations in `MapComponentOnGUI()`:**
   When zoomed out (`Far`/`Furthest`) with far-zoom markers enabled, `PoluxTreeMapComponent.MapComponentOnGUI()` ran on **every** Unity `EventType` (`Layout`, `Repaint`, `MouseMove`, etc.) instead of only `EventType.Repaint`, and allocated `$"{Mathf.RoundToInt(plant.Growth * 100f)}%"` for every visible Polux tree on every pass.
4. **Uncached `DefDatabase<ThingDef>.GetNamedSilentFail` in `WorkGiver_HarvestPoluxTrees`:**
   `PotentialWorkThingRequest` looked up `"Plant_TreePolux"` in `DefDatabase<ThingDef>` on every property access instead of using `PoluxWasteUtility.TreeDef`.

---

## 2. Optimization

1. **Cached `CompPlantPreventCutting`:**
   - Added `cachedPreventCutting` + `preventCuttingLookedUp` fields on `CompPoluxTree` so the component is looked up at most once per tree.
2. **Single Call + 60-Tick Cache for `EstimatedGrowthRate()`:**
   - `CompInspectStringExtra()` now stores `float growthRate = Plant.Spawned ? EstimatedGrowthRate() : 0f;` once and reuses it.
   - `EstimatedGrowthRate()` caches `(cachedGrowthRateTick, cachedGrowthRate)` for 60 ticks (1 second at 1×), cutting celestial glow calculations from 48/frame (~2,880/sec at 60 FPS) to 24/second.
3. **`EventType.Repaint` Guard & Precomputed Percent Labels:**
   - `PoluxTreeMapComponent.MapComponentOnGUI()` now exits immediately unless `Event.current.type == EventType.Repaint`.
   - Added `private static readonly string[] GrowthPercentLabels` (`"0%"`..`"100%"`), eliminating all per-frame string allocations for far-zoom Polux grove markers.
4. **Cached `TreeDef` in `WorkGiver_HarvestPoluxTrees`:**
   - `PotentialWorkThingRequest` now uses `PoluxWasteUtility.TreeDef`.

---

## 3. Impact

- **UI/FPS:** Eliminates per-frame string allocations when zoomed out over large Polux groves and cuts selected-tree inspect CPU cost by >95%.
- **TPS:** Removes repeated `GetComp` and `DefDatabase` lookups on every tree/harvest scan.
