# Optimization 01: Terraformer Fertilizer Spread

## Key Source Files

- `Source/FertilizerMath.cs` (`FertilizerSpreadMath`, `FertilizerSpreadScratch`)
- `Source/FertilizerSpread.cs` (`MapComponent_PoluxFertilizerCharge`, `PoluxFertilizerSpread`)
- `Tests/Program.cs` (fertilizer-math parity and pruning assertions)

---

## 1. Original Behavior

Every time a `Building_PoluxRootEnricher` detected that its Polux tree's `CompPollutionPump` had fired, it called `PoluxFertilizerSpread.Rehabilitate(Map, IntVec3, int, out bool)` with `packs = 1` and `cellCount = 6` (`FertilizerSpreadMath.CellsImprovedPerPack`).

In the original implementation, each single pump fire performed the following work:

1. **Fresh 6-octave Perlin noise allocation:**
   `Rehabilitate` constructed a brand-new `new ScaleBias(0.5, 0.5, new Perlin(0.015, 2.0, 0.5, 6, map.uniqueID, QualityMode.Medium))` instance on every pump event, even though the seed (`map.uniqueID`) and parameters never change for a given map.
2. **Unbounded full-map BFS:**
   `FertilizerSpreadMath.GrowMany` allocated `bool[] visited = new bool[sizeX * sizeZ]` (62.5 KB on 250×250, 160 KB on 400×400), a fresh `Queue<int>`, and an unbounded `ScoreQueue` backed by `List<Entry>` (24 bytes per struct). It then flooded **every passable cell on the entire map**, regardless of distance from the tree.
3. **Full-map `O(M log M)` heap construction & LOH churn:**
   Every improvable cell on the entire map was scored (running 6-octave Perlin noise + `Math.Sqrt` + `TargetFor`) and pushed into `ScoreQueue`. On a 400×400 map, `List<Entry>` grew to ~1.5–4 MB per pump fire, hitting the .NET Large Object Heap (LOH) and triggering Gen2 GC pauses—only to pop **6 cells** at the end.
4. **3× redundant map-grid reads per cell:**
   For each visited cell, `isPassable`, `canImprove`, and `scoreAt` each independently called `GroundAt` (`UnderTerrainAt` + `GetTerrain`) and `HasMineableRock` (`GetEdifice`).

With a grove of 30–100 Polux Terraformers pumping asynchronously, this ran roughly every 1–2 seconds, causing severe frame hitches and multi-MB/sec GC churn.

---

## 2. Optimization

The algorithm was refactored to preserve exact cell-selection semantics while eliminating LOH allocations, redundant grid reads, and unnecessary map traversal:

1. **Bounded Top-K Min-Heap (`TopKQueue`):**
   - Because `GrowMany` can strike at most `K = cellCount * packs` distinct cells (6 cells for a normal pump), the unbounded `ScoreQueue` was replaced during BFS with a fixed-size `Entry[K]` min-heap (`TopKQueue`) where `heap[0]` holds the lowest-scoring entry among the current top `K` (using the exact same `(Score, -Seq)` tie-breaking order).
   - After BFS completes, only the `<= K` surviving candidates are transferred into `ScoreQueue` for the multi-pack strike loop.
   - Heap memory drops from ~1.5–4 MB (LOH) to ~144 bytes (6 structs).
2. **Per-Map Cached Noise & Reusable Scratch Buffers (`FertilizerSpreadScratch`):**
   - `MapComponent_PoluxFertilizerCharge` now caches `SpreadNoise` (the 6-octave `Perlin` instance) and `SpreadScratch` (`int[] VisitedStamp`, `int CurrentStamp`, `Queue<int> Bfs`).
   - Incrementing `CurrentStamp` resets visited state in `O(1)` without reallocating or even zeroing the array (only clearing on `int.MaxValue` overflow).
3. **Score Upper-Bound Pruning (Skipping 6-Octave Perlin):**
   - In `FertilizerTerrainRules.SpreadScore(dx, dz, variation, targetDefName)`, `clamped` variation is in `[0.0, 1.0]`, so `variation = 0.0` is an exact mathematical upper bound on any cell's score.
   - `GrowMany` accepts `scoreUpperBoundAt`. Once `topK.IsFull`, any cell whose upper bound is `<= topK.WorstScore` is rejected immediately without invoking `noise.GetValue(x, 0f, z)`.
4. **Minimum-Band-Penalty Radius-Bounded BFS (`boundBfsBySpreadScore` + `minBandPenalty`):**
   - Because `BandPenalty >= minBandPenalty` across all convertible terrain remaining on the map and `clamped >= 0`, no cell at Euclidean distance `r` can score higher than `1.0 / (1.0 + r + minBandPenalty)`.
   - `MapComponent_PoluxFertilizerCharge.GetMinBandPenalty()` computes the minimum convertible `BandPenalty` on the map (cached for 600 ticks, and lowered immediately if a lower-penalty cell is encountered during BFS). If no convertible terrain remains (`int.MaxValue`), `Rehabilitate` returns `0` immediately (`attempted = true`) without running a full-map flood.
   - Once `topK.IsFull`, `maxUsefulRadius = (1.0 / topK.WorstScore) - 1.0 - minBandPenalty`. On late-game maps where only `Soil` (`BandPenalty = 85`) remains, this shrinks the BFS radius from ~110 tiles (~45,000 cells) to ~20 tiles (~1,300 cells).
5. **Zero-Delegate Struct Cell Source (`IFertilizerCellSource`) & Cached `TerrainDef` Rule Table:**
   - Added a generic `GrowMany<TSource>(...) where TSource : struct, IFertilizerCellSource` overload so `PoluxFertilizerSpread.Rehabilitate` passes a `MapCellSource` struct directly instead of 5 closure delegates.
   - Cached per-`TerrainDef` passability, convertibility, `BandPenalty`, and resolved target `TerrainDef` in `terrainRuleCache` with a single-entry `ReferenceEquals` fast cache, reading `terrainGrid.UnderTerrainAt(idx)` / `TerrainAt(idx)` and `edificeGrid.InnerArray[idx]` once per visited cell (combining passability and convertibility into a single `InspectCell` lookup and eliminating `Math.Sqrt` + `Perlin` for upper-bound-pruned cells).
   - `map.GetComponent<BiomeTransitionMapComponent>()` is fetched once per `Rehabilitate` call instead of once per struck cell.

---

## 3. Complexity & Impact

| Metric (per pump, 250×250–400×400 map) | Before | After |
|---|---|---|
| Heap allocations | ~1.5–4 MB (LOH) + `Perlin` | ~0 B (reused scratch) |
| Heap size | `O(M)` (~62k–160k entries) | `O(K)` (6 entries) |
| 6-octave Perlin evaluations | Every improvable cell on map | Pruned >80–99% via squared-distance upper bound |
| Cells visited | Full map (62k–160k) | Bounded to useful radius minus `minBandPenalty` (0 when map is already Rich Soil) |
| Grid lookups & string checks per visited cell | 3× grid + string switches + 3 delegates | 1× direct array/index read + `ReferenceEquals` def cache, 0 delegates |

## 4. Verification

- The original `FertilizerSpreadMath.GrowMany(...)` overloads remain intact for backward compatibility.
- Assertions #6 and #7 in `Tests/Program.cs` verify strike-for-strike parity against unbounded `GrowMany` for both delegate and struct-source overloads, >80% reduction in `scoreAt` evaluations, and >90% reduction in inspected cells when `minBandPenalty = 85` on a Soil-only map.
