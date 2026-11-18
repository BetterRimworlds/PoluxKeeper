# Fertilizer Pack Soil-Enrichment Algorithm

Analysis of the Fertilizer Pack (`CBC_FertilizerPack`) implementation in `/code/Rimworld/ChickenBatteryCage`.

## Key Source Files

- Def: `ChickenBatteryCage/Defs/ThingDefs_Items/FertilizerPack.xml`
- Dissolution component & properties: `Source/CompFertilizerDissolution.cs`, `Source/CompProperties_FertilizerDissolution.cs`
- Spread orchestration & RimWorld map adapter: `Source/FertilizerSpread.cs`
- Verse-free spread algorithm: `Source/FertilizerSpreadMath.cs`
- Terrain eligibility & progression rules: `Source/FertilizerTerrainRules.cs`
- Multi-strike charge tracking: `Source/MapComponent_FertilizerCharge.cs`, `Source/FertilizerChargeMath.cs`
- Dissolution timing math & fast build switch: `Source/FertilizerDissolutionMath.cs`, `Source/FertilizerFastDecomposition.cs`
- Colonist spreading job: `Source/WorkGiver_SpreadFertilizer.cs`, `Source/JobDriver_SpreadFertilizer.cs`

---

## 1. High-Level Design

`CBC_FertilizerPack` is modeled as the beneficial inverse of RimWorld's vanilla toxic wastepack:

- **Stack limit:** `75`
- **Deterioration rate:** `4` HP/day (`100` max HP default)
- **Dissolution rate:** `1` pack every `8` days outdoors (`4` days in rain or snow); `1` day (`12` hours in rain/snow) when built with `CBC_FAST_DECOMPOSITION`
- **Footprint:** `6` cells struck per dissolved pack (`cellsImprovedPerPack = 6`)
- **Transformation threshold:** `3` strikes on a cell before its terrain advances one step (`FertilizerChargeMath.PacksToTransform = 3`)

---

## 2. When Enrichment Triggers

Enrichment runs through `CompFertilizerDissolution.TriggerDissolution(int amount)` or `ImproveGround(int packs)` in three situations:

1. **Passive outdoor dissolution (`CompTick`)**
   - Runs only when:
     - Not frozen (`AmbientTemperature > 0°C`)
     - Outdoors (`room.UsesOutdoorTemperature == true`)
     - On working ground (`SitsOnWorkingGround`: not held on a shelf/building with `preventDeteriorationOnTop == true`, and the cell at `PositionHeld` satisfies `IsImprovedCell || CanImproveCell`)
   - Increments `dissolveTicks` each tick until it reaches `IntervalTicks`:
     ```text
     IntervalTicks = (int)(days * TicksPerDay / (IsBeingRainedOn ? rainFactor : 1))
     ```
     where `IsBeingRainedOn` requires `IsOutdoors` and `curWeather.rainRate > 0.1f` (`rainFactor = 2f`).
   - Dissolves **1 pack** at a time and resets `dissolveTicks = 0`.

2. **Manual colonist spreading (`WorkGiver_SpreadFertilizer` / `JobDriver_SpreadFertilizer`)**
   - Automatic work is offered for outdoor packs on working ground; indoor packs are skipped unless manually ordered (`forced == true`).
   - After `300` ticks (`SpreadWorkTicks`), `TriggerDissolution(Pack.stackCount)` dissolves the **entire stack** at once.

3. **Stack damage / deterioration (`PostPreApplyDamage`)**
   - If non-absorbed health-harming damage meets or exceeds `parent.HitPoints`, `ImproveGround(parent.stackCount)` runs for all remaining packs before the stack is destroyed.

---

## 3. Terrain Eligibility & Progression

### Ground Resolution & Barriers (`FertilizerSpread`)

- **Underlying terrain (`GroundAt`):** Checks `map.terrainGrid.UnderTerrainAt(cell) ?? cell.GetTerrain(map)`. Constructed floors and foundations remain on top while the buried ground underneath is enriched.
- **Mineable rock (`HasMineableRock`):** Any cell with a `mineable` edifice (natural rock wall, ore vein, collapsed rock) blocks both enrichment and flood-fill traversal. Roofs and non-mineable buildings do not block either.
- **Convertibility (`FertilizerTerrainRules.CanConvert`):**
  - Rejects `isMineableRock`, `isWater`, `isFoundation`, `isFloor`, and already-finished terrain (`IsImproved`).
  - Accepts `natural` terrain or rough stone (`defName` ending in `_Rough` or `_RoughHewn`, since RimWorld leaves `TerrainDef.natural` unset on `*_RoughHewn` cave floors).
- **Finished ground (`IsImproved`):** `SoilRich` and `Riverbank`. These cannot be improved further, but the flood-fill still traverses *through* them (`Passable = CanImprove || IsImproved`) so finished soil does not wall off poorer terrain beyond it.

### Terrain Progression (`FertilizerTerrainRules.TargetForConvertible`)

```text
SoftSand ──▶ Sand ──▶ Gravel ──▶ MossyTerrain ──▶ Soil ──▶ SoilRich
MarshyTerrain ──────▶ Gravel
*_Rough / *_RoughHewn ──▶ Gravel
```

- Any other convertible natural terrain follows its own `terrain.driesTo.defName` if present (e.g., mud drying to soil), or falls back to `Gravel` to enter the main progression.

---

## 4. Multi-Strike Charge Mechanic

Cells do not change terrain on their first or second strike. `MapComponent_FertilizerCharge` maintains a per-map `Dictionary<IntVec3, int>` (saved as `"fertilizerCharges"`):

- `FertilizerChargeMath.ApplyHit(charge, out nextCharge)`:
  - **Strike 1:** `charge` becomes `1`, returns `false` (no terrain change).
  - **Strike 2:** `charge` becomes `2`, returns `false` (no terrain change).
  - **Strike 3:** `nextCharge` resets to `0` (entry removed from dictionary), returns `true`.
- When `RecordHit(cell)` returns `true`, `FertilizerSpread.ApplyImprovement` writes the target terrain via `SetUnderTerrain` (if `UnderTerrainAt != null`) or `SetTerrain`.

Advancing a cell from `SoftSand` to `SoilRich` (5 steps) therefore requires `5 × 3 = 15` strikes on that cell.

---

## 5. Cell Selection & Spread Algorithm (`FertilizerSpreadMath.GrowMany`)

When `GrowStack(root, map, cellCount: 6, packs)` runs, it executes three phases:

### Phase 1: Connected-Ground Discovery (BFS)
- Performs a single 4-way cardinal BFS (`(0,-1), (-1,0), (0,1), (1,0)`) starting from `root` (if in bounds and `Passable`).
- Flood-fills across all connected `CanImprove || IsImproved` cells.
- Every discovered cell where `CanImprove` is true is pushed into a binary max-heap (`ScoreQueue`).

### Phase 2: Scoring (`FertilizerSpread.Score` & `FertilizerTerrainRules.SpreadScore`)
- Initializes a Perlin noise field seeded with `map.uniqueID` (`frequency = 0.015`, `lacunarity = 2.0`, `persistence = 0.5`, `octaves = 6`, `ScaleBias(0.5, 0.5)`), clamped to `[0, 1]`.
- Computes each cell's score:
  ```text
  variation = clamp(noise.GetValue(x, y, z), 0, 1)
  distance  = hypot(cell.x - root.x, cell.z - root.z) + variation * 2.0
  score     = 1.0 / (1.0 + distance + stage * 6.0)
  ```
  where `stage` is:
  | Terrain | Stage | Effective Distance Penalty (`stage × 6`) |
  |---|---|---|
  | `SoftSand`, `MarshyTerrain`, `*_Rough`, `*_RoughHewn`, other | `0` | `0` |
  | `Sand` | `1` | `6` |
  | `Gravel` | `2` | `12` |
  | `MossyTerrain` | `3` | `18` |
  | `Soil` | `4` | `24` |
  | `SoilRich` | `5` | `30` |

- Higher `score` is popped first. Each completed terrain step adds `6` cells of effective distance penalty, so poorer terrain wins locally while proximity dominates globally—producing a fertile core that matures over time with progressively poorer ground toward an irregular, Perlin-perturbed edge.
- Ties in the max-heap are broken deterministically by insertion order.

### Phase 3: Per-Pack Strikes
- Iterates `pack = 0` to `packs - 1` while `queue.Count > 0`:
  1. Pops up to `6` (`cellsImprovedPerPack`) valid `CanImprove` cells from `queue`.
  2. For each popped cell, calls `ApplyImprovement(cell, map)` (1 strike) and appends the cell to a temporary `struck` list.
  3. **After** the pack finishes all `6` strikes, reinserts each cell in `struck` back into `queue` if `CanImprove(cell)` is still true.
- Holding `struck` cells out of the heap until the end of the pack guarantees:
  - A single pack strikes **at most once per cell** (up to 6 distinct cells).
  - When a cell transforms on its 3rd strike, reinserting it recomputes its `Score` using its new terrain stage so subsequent packs in the same stack rank it accurately.
