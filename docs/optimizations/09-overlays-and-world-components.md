# Optimization 09: Overlay Culling, World-Map Freight DrawPos, Toxic Rain & Attractor GUI

## Key Source Files

- `Source/AutoPollutionCleanupMapComponent.cs` (`AutoPollutionCleanupMapComponent.MapComponentUpdate`)
- `Source/ImperialWasteFreight.cs` (`WorldObject_ImperialWasteFreight.DrawPos`)
- `Source/AttractorPollution.cs` (`AttractorPollution.WorldComponentOnGUI`)
- `Source/ToxicRain.cs` (`GameCondition_ToxicRain.GameConditionTick`)

---

## 1. Original Behavior

1. **Off-screen hidden-pollution mesh rendering (`AutoPollutionCleanupMapComponent.MapComponentUpdate`):**
   Whenever `revealedHiddenCellIndices.Count > 0`, `MapComponentUpdate()` converted every revealed hidden cell index to an `IntVec3`, checked `pollutionGrid.IsPolluted(cell)`, and issued `Graphics.DrawMesh(...)` + `GenDraw.DrawFieldEdges(...)` for **all** revealed hidden cells across the entire map on every render frame, even cells outside the camera viewport.
2. **Per-frame world-component & ledger scan (`WorldObject_ImperialWasteFreight.DrawPos`):**
   While a freight shuttle was in transit on the world map, `DrawPos` ran every render frame and called `ImperialLogisticsUtility.WorldLogistics?.Ledger.Find(shipmentId)` — linearly scanning `Find.World.components` and then linearly scanning `ledger.Entries` every frame.
3. **Closure allocations & double deposit scan (`AttractorPollution.WorldComponentOnGUI`):**
   While viewing the world map with the attractor overlay enabled, every OnGUI event called `deposits.Find(d => d.Tile == tile)` (allocating a closure and scanning `deposits`), and if the hovered tile wasn't a positive deposit, called `ReducedFor(tile)` which ran `deposits.Find(...)` a **second time** plus `Find.World.GetComponent<PlanetRestoration>()`.
4. **Per-tick `map.GetComponent<ToxicRainMapComponent>()` (`GameCondition_ToxicRain.GameConditionTick`):**
   While Toxic Rain was active, `GameConditionTick()` called `map?.GetComponent<ToxicRainMapComponent>()` on every single tick (60 Hz).

---

## 2. Optimization

1. **Camera Viewport Culling for Hidden-Pollution Overlays:**
   - `AutoPollutionCleanupMapComponent.MapComponentUpdate()` computes `CellRect viewRect = Find.CameraDriver.CurrentViewRect.ExpandedBy(1);` once per frame and only adds cells with `viewRect.Contains(cell)` to `visibleHiddenCellsScratch`, skipping off-screen `IsPolluted`, `Graphics.DrawMesh`, and `DrawFieldEdges` work.
2. **Cached Shipment Ledger Entry:**
   - Added `private ImperialShipmentEntry cachedEntry` and `GetEntry()` on `WorldObject_ImperialWasteFreight`, avoiding per-frame `World.GetComponent` and ledger scans while the shuttle is in flight.
3. **Zero-Closure Deposit Lookup & Cached `PlanetRestoration`:**
   - Replaced `deposits.Find(d => d.Tile == tile)` with a zero-allocation `for` loop (`FindDeposit(tile)`), reused the found `deposit` directly instead of calling `ReducedFor(tile)` for a second scan, and cached `PlanetRestoration` in `cachedRestoration`.
4. **Cached `ToxicRainMapComponent` Reference:**
   - Added `(cachedRecordMap, cachedRecord)` on `GameCondition_ToxicRain` so `GameConditionTick()` only calls `map.GetComponent<ToxicRainMapComponent>()` when the map reference changes.

---

## 3. Impact

- **FPS / World Map:** Eliminates per-frame ledger/component scans and closure allocations on the world map, and skips off-screen draw calls when zoomed in on maps with hidden pollution.
- **TPS:** Eliminates 60 Hz `map.components` scans during active Toxic Rain events.
