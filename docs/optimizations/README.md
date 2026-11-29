# PoluxKeeper Performance Optimizations

This directory documents the TPS, FPS, and GC-allocation optimizations applied to `BetterRimworlds.PoluxKeeper` (commit `936c1f3`). Each paper describes the original behavior, the root cause of the bottleneck, the optimization implemented, and how behavioral parity was preserved.

| # | Paper | Severity | Primary Files | Core Technique |
|---|---|---|---|---|
| 01 | [Terraformer Fertilizer Spread](01-terraformer-fertilizer-spread.md) | Critical | `FertilizerMath.cs`, `FertilizerSpread.cs` | Bounded Top-K min-heap, reusable BFS scratch buffers, cached Perlin noise, `minBandPenalty`-bounded BFS, zero-delegate struct cell source, cached `TerrainDef` rules |
| 02 | [Terraformer Per-Tick Pump Polling](02-terraformer-pump-polling.md) | Critical | `PoluxTerraformer.cs` | `FieldRefAccess` (no reflection/boxing), cached tree & pump refs, 30-tick poll interval, `ThingDef` ref checks, dirty-tracked `SyncReplantTask` |
| 03 | [Pollution Cleaning Speed Patch](03-pollution-cleaning-speed.md) | High | `PollutionCleanSpeed.cs` | `FieldRefAccess`, 60-tick per-toil stat cache, single `GeneralLaborSpeed` lookup, `HediffDef` detoxifier cache |
| 04 | [Smart Pollution Cleanup Coordinator](04-smart-pollution-cleanup-coordinator.md) | High | `PollutionCleanCoordinator.cs` | Cached `For(map)` lookup, 15-tick snapshot TTL, early-exit `ActiveCells` scan when idle |
| 05 | [Biome Transition Scanning](05-biome-transition-scanning.md) | High | `BiomeTransitionMapComponent.cs` | Early exit when no next biome exists, dirty-tracked `terrainChangedSinceSample`, `O(1)` pollution refresh |
| 06 | [Imperial Dispatch Terminal](06-imperial-dispatch-terminal.md) | High | `Building_ImperialDispatchTerminal.cs` | 60-tick `HasValidDestination()` cache, same-tick `FindBestWastepack` reuse across `HasJobOnThing`/`JobOnThing` |
| 07 | [Wastepack Delivery Coordinator](07-wastepack-delivery-coordinator.md) | Medium | `PoluxWasteUtility.cs`, `PoluxWasteCoordinator.cs`, `WorkGiver_DeliverWastepack.cs` | Cached `CoordinatorFor` & `PumpProps`, single-pass `IsCellClearForDrop`, reusable `DropCellComparer`, spawned-pack fast path, cached `PumpRadius` + `DistanceToSquared`, `CanDispatchFor` short-circuit in `ShouldSkip`, 15-tick `HasAnyWastepack` TTL |
| 08 | [Polux Tree Component & Markers](08-polux-tree-component-and-markers.md) | Medium | `PoluxTreeComp.cs`, `WorkGiver_HarvestPoluxTrees.cs` | Cached `CompPlantPreventCutting`, single + 60-tick cached `EstimatedGrowthRate()`, `EventType.Repaint` guard, precomputed percent labels |
| 09 | [Overlays & World Components](09-overlays-and-world-components.md) | Medium | `AutoPollutionCleanupMapComponent.cs`, `ImperialWasteFreight.cs`, `AttractorPollution.cs`, `ToxicRain.cs` | Camera view-rect culling, cached shipment ledger entry, zero-closure deposit lookup, cached `ToxicRainMapComponent` |
