# Optimization 05: Biome Transition Ground-Cover Scanning

## Key Source Files

- `Source/BiomeTransitionMapComponent.cs` (`BiomeTransitionMapComponent`)

---

## 1. Original Behavior

`BiomeTransitionMapComponent.MapComponentTick()` runs `EvaluateAndApply()` every `2500` ticks (1 in-game hour) on every map.

Once `hasTerraformerActivity` became `true` on a map, `EvaluateAndApply()` unconditionally called `SampleGroundCover()` **before** checking whether the map's current biome had any remaining transition step in `BiomeProgressionRules.NextStepFor(...)`.

`SampleGroundCover()` synchronously iterated every cell on the map (`sizeX * sizeZ` = 62,500 cells on 250×250; 160,000 cells on 400×400), calling `PoluxFertilizerSpread.GroundAt`, `PoluxFertilizerSpread.HasMineableRock`, and `BiomeProgressionRules.TerrainGroundScore` on each cell.

This caused two avoidable periodic hitches:
1. On maps that had already reached their final biome (or started in a biome with no progression path), the full-map scan still ran every 2500 ticks forever.
2. On maps with an eligible biome transition, the full-map scan still ran every 2500 ticks even when no terraformer had modified any terrain since the previous sample.

---

## 2. Optimization

1. **Early Exit When No Biome Transition Exists:**
   - Moved `BiomeProgressionRules.NextStepFor(currentBiome.defName, tile.temperature)` to the top of `EvaluateAndApply()`, immediately after `TryGetSurfaceTile(out Tile tile)`.
   - Maps without a remaining progression step now return in `O(1)` without scanning terraformers or terrain.
2. **Dirty-Tracked Ground-Cover Sampling (`terrainChangedSinceSample`):**
   - Added a `terrainChangedSinceSample` flag (initialized to `true`, set to `true` in `NotifyTerrainImproved()`, and cleared to `false` in `SampleGroundCover()`).
   - Extracted `RefreshPollutionFraction()` (an `O(1)` division using `map.pollutionGrid.TotalPollution` and `AllPollutableCells.Count`).
   - When `hasSample && !terrainChangedSinceSample`, `EvaluateAndApply()` calls only `RefreshPollutionFraction()`, skipping the 62k–160k cell terrain scan completely while still detecting when pollution drops below `step.MaxPollutionFraction`.

---

## 3. Impact

- **CPU:** Eliminates periodic 62k–160k cell synchronous scans every in-game hour on finished/non-progressing maps and during quiet periods between terrain improvements.
- **Behavioral parity:** Inspect-string progress, pollution-blocked biome transitions, and transition triggers behave identically.
