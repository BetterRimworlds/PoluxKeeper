# Persistent Per-Map Ecological Restoration Quest & Letter

## Goal Description

Modeled on the persistent `CR_RoyaltyRegenesisQuestChain` quest in `/code/Rimworld/CryoRegenesis`, each player home map (`map.IsPlayerHome`) that reaches **at least 5.0% terraforming completed** receives:

1. **A one-time Positive Event Letter** (`LetterDefOf.PositiveEvent`) announcing the map's ecological restoration log, summarizing all tracked metrics, and linking directly to that map's persistent quest (`letter.quest = quest` so RimWorld renders the built-in **View Quest** button on the letter).
2. **A persistent Ongoing `Quest` in the Quests tab** (`PoluxKeeper_PersistentEcoQuest`, one per qualifying map, e.g. `Ecological Restoration: <Map Label>`) created programmatically via `Quest.MakeRaw()` with a custom `QuestPart` (`QuestPart_PersistentEcoStatus`) whose `DescriptionPart` renders **live, up-to-the-tick telemetry** whenever the player opens the Quests tab.

Because **when the next meal delivery will be** is the primary operational question during a cleanup/terraforming run, **Next Meal Delivery** is placed right at the top of both the activation letter and the live Quest description, followed by structured sections for **Given Meals**, **Terraforming**, **Pollution**, **Civic Center Progress**, and **Wastepacks Disposed Of**.

---

## Reference Pattern from `CryoRegenesis`

In `/code/Rimworld/CryoRegenesis`, the persistent quest pattern consists of four small pieces:

1. **`QuestScriptDef` (`CryoRegenesis/Defs/QuestScriptDefs/RoyaltyRegenesisQuestChain.xml`)**:
   - Sets `<autoAccept>true</autoAccept>` and `<isRootSpecial>true</isRootSpecial>` so vanilla's random incident/quest storyteller never rolls it on its own.
   - Points `<root>` at a minimal no-op `QuestNode` (`QuestNode_StartRoyaltyRegenesisChain` in `Source/Quests/Nodes.cs`, where `TestRunInt` returns `true` and `RunInt` is empty).
2. **Custom `QuestPart` (`Source/Quests/QuestParts.cs`)**:
   - Overrides `string DescriptionPart { get; }` to compute live status text on demand whenever RimWorld draws the selected quest in `MainTabWindow_Quests` (zero per-tick string allocation while the Quests tab is closed).
   - Overrides `IEnumerable<GlobalTargetInfo> QuestLookTargets { get; }` so the Quests tab displays clickable **Jump to location** targets.
3. **Programmatic Quest Factory (`RoyaltyRegenesisQuestFactory.MakeChainQuest`)**:
   - Calls `Quest.MakeRaw()`, sets `quest.name`, `quest.description`, `quest.root`, and `quest.challengeRating`, attaches the custom `QuestPart`, registers with `Find.QuestManager.Add(quest)`, and immediately marks it Ongoing via `quest.Accept(null)`.
4. **Idempotent Recovery (`EnsureChainQuest` in `Source/Quests/System/Completion.cs`)**:
   - Persists a `Scribe_References.Look(ref quest, ...)` reference and falls back to scanning `Find.QuestManager.QuestsListForReading` for an existing non-historical quest with matching `root.defName` (and here, matching `mapUniqueId` on `QuestPart_PersistentEcoStatus`) so save/load never spawns duplicates.

### Adaptation for Multi-Map `PoluxKeeper`

| Aspect | `CryoRegenesis` | `PoluxKeeper` Adaptation |
| --- | --- | --- |
| Scope | Single global campaign `GameComponent` (`1` persistent chain quest) | Per-map `EcoQuestMapComponent` (`1` persistent quest + `1` activation letter per qualifying `IsPlayerHome` map) |
| Trigger | Player builds a `Building_CryoRegenesis` casket + `500` Uranium | Map reaches **`>= 5.0%` terraforming done** (`0.05` of generation terraforming potential completed) |
| Letter link | Separate `ReceiveLetter` notices | Activation `ChoiceLetter` created with `quest` attached (`LetterMaker.MakeLetter(..., quest: mapQuest)`) so **View Quest** opens the live quest directly |
| Map abandonment | N/A (campaign outlives maps) | In `MapRemoved()`, `QuestPart_PersistentEcoStatus` freezes the final formatted report string and calls `quest.End(QuestEndOutcome.Success, sendLetter: false)` so abandoned temp camps move cleanly to **Historical** quests with all final stats intact |

---

## Key Design Decisions

### 1. Defining "At Least 5% Terraforming Done" (Zero False Positives on Lush Maps)

Raw ground-cover score (`BiomeTransitionMapComponent`'s `lastGroundScore`) cannot be compared directly against `0.05`, because an untouched `AridShrubland` (~45% fertile) or `TemperateForest` (~85% fertile) map already starts well above `5%` at tick 0 without any terraforming, whereas converting `5%` of an `AridShrubland` map's `Soil` (`0.90`) into `SoilRich` (`1.00`) only shifts `lastGroundScore` by `+0.5%`.

Instead, we measure **actual fertilizer step progress toward full Rich Soil** across all convertible land cells on the map:

- Each convertible land cell (same land eligibility filter as `BiomeProgressionRules.TerrainGroundScore`: natural or rough-stone ground, excluding water, mineable rock walls, foundations, and floors, reading `PoluxFertilizerSpread.GroundAt(map, cell)` so floors laid over enriched soil do not erase underlying ground) has a **Fertilizer Step Index** $s \in [0..6]$ matching `FertilizerTerrainRules.TargetDefNameFor`:

| Ground Terrain | Step Index $s$ | Remaining Steps to `SoilRich` ($6 - s$) |
| --- | ---: | ---: |
| `SoftSand` | `0` | `6` |
| `Sand`, `Ice`, Rough/Hewn Stone, other barren (`score == 0`) | `1` | `5` |
| `Gravel` (and `0.7 <= fertility < 1.0` natural ground) | `2` | `4` |
| `MossyTerrain` | `3` | `3` |
| `MarshyTerrain`, `Mud` | `4` | `2` |
| `Soil` (and `1.0 <= fertility < 1.4` natural ground) | `5` | `1` |
| `SoilRich`, `Riverbank` (and `fertility >= 1.4` natural ground) | `6` | `0` |

- Let $R_{\text{gen}} = \sum_{i \in \text{land}} (6 - s_{\text{gen}}(i))$ be the map's remaining steps at generation and $R_{\text{now}} = \sum_{i \in \text{land}} (6 - s_{\text{now}}(i))$ be remaining steps right now:

$$\text{TerraformingDoneFraction} = \begin{cases} 1.0 & \text{if } R_{\text{gen}} = 0 \text{ and restoration work occurred} \\ \operatorname{clamp}_{[0, 1]}\!\left(\dfrac{R_{\text{gen}} - R_{\text{now}}}{R_{\text{gen}}}\right) & \text{if } R_{\text{gen}} > 0 \end{cases}$$

- **Why this formula works cleanly on every biome:**
  - **Untouched newly generated map (any biome):** $R_{\text{now}} = R_{\text{gen}} \implies 0.0\%$ (never false-triggers on `AridShrubland` or `TemperateForest`).
  - **Barren maps (`ExtremeDesert`, `IceSheet`):** Turning 5% of `Sand`/`Ice` into `SoilRich` (or spreading the equivalent `15,000` cell-steps radially across concentric `Gravel`/`Mossy`/`Marshy`/`Soil`/`SoilRich` rings) yields **exact `5.0%`**.
  - **Partially fertile maps (`AridShrubland`, `Tundra`, `TemperateForest`):** Advancing 5% of the map's remaining potential to `SoilRich` yields **`5.0%`**, and fully enriching every land cell to `SoilRich` yields **`100.0%`**.
  - **Linear in actual fertilizer work:** Because `FertilizerSpreadMath.CellsImprovedPerPack = 6` and `FertilizerChargeMath.PacksToTransform = 3`, every applied fertilizer pack advances `6 / 3 = 2` terrain steps anywhere on the map.
- **Baseline $R_{\text{gen}}$ capture & existing-save backfill:**
  1. **New maps (`MapGenerated`)**: `EcoQuestMapComponent.MapGenerated()` scans the initial terrain grid once and persists `baselineRemainingSteps`, `baselineGroundScore`, `baselineFertileCells`, `baselineRichSoilCells`, and `baselineLandCells`.
  2. **Existing saves loaded mid-playthrough (`baselineRemainingSteps < 0`)**:
     - First tries `TerrainRebuild.Analyze(...)` using `(worldSeed, map.Tile)` and `GenerationBiome` (`OriginalBiomeDefName ?? map.Biome.defName`), which deterministically reconstructs the exact `atGen` terrain mix on `ExtremeDesert`, `Desert`, and `AridShrubland` (even if the map has already transitioned to `TemperateForest`!).
     - If `TerrainRebuild.Analyze` returns `null` (e.g. `IceSheet`, `Tundra`, `Scarlands`, or modded biomes), reconstructs completed steps conservatively from on-map evidence:
       - `enricherSteps = 2 * sum(enricher.TotalPacksApplied)` across spawned `Building_PoluxRootEnricher` buildings on the map, compared against `fertilizerOnlyTerrainSteps` counted on cells matching `BiomeProgressionRules.TerrainShowsFertilizerWork(generationBiome, defName)` (taking `max(enricherSteps, fertilizerOnlyTerrainSteps)` so dismantled enrichers and manual/CBC fertilizer packs still count).
       - If `BiomeTransitionMapComponent.TransitionsApplied > 0`, ensures `reconstructedSteps` is at least `ceil(0.25 * R_now / 0.75)` (since at least one biome milestone was already earned).
       - Sets `baselineRemainingSteps = R_now + reconstructedSteps` once and persists it. Untouched existing maps with zero restoration activity get `reconstructedSteps = 0` (`0.0%`), while active mid-game maps with `>= 5%` work immediately qualify and send their letter/quest on load.

---

### 2. Primary Focus: Exact "Next Meal Delivery" Resolution

`EcoQuestRules.EvaluateNextMealDelivery(...)` resolves the map's meal-delivery schedule in priority order so the top of the quest and letter always gives a concrete, unambiguous answer:

1. **Active Scheduled Biome Stipend Queue (`SurvivalMealsRemaining > 0` or `LavishMealsRemaining > 0` in `BiomeMealRewardMapComponent`)**:
   - Computes upcoming batch sizes using snapped settings:
     - `nextSurvivalBatch = min(SurvivalMealsRemaining, SnapSurvivalBatch(settings.biomeSurvivalMealBatch))` at `NextSurvivalDropTick`
     - `nextLavishBatch = min(LavishMealsRemaining, SnapLavishBatch(settings.biomeLavishMealBatch))` at `NextLavishDropTick`
   - Picks the **earliest due track** (or combines both if `NextSurvivalDropTick == NextLavishDropTick` or both are currently due `<= nowTick`):
     - **Settings disabled (`!settings.enableBiomeMealRewards`)**:
       `Paused (biome meal rewards are disabled in mod settings; {batch} {mealLabel} queued)`
     - **Empire hostile (`empire != null && empire.HostileTo(Faction.OfPlayer)`)**:
       `On hold — Empire is hostile ({batch} {mealLabel} queued until hostility ends)`
     - **Due now (`dueTick <= nowTick`) but blocked by Toxic Rain / Saturation Storm (`IsToxicRainActive()`)**:
       - Reads remaining weather duration when a timed `ToxicRain` `GameCondition` is active (`condition.TicksLeft` when not permanent):
         `Delayed by toxic rain (~{rainTicksLeft.ToStringTicksToPeriod()} left) — {batch} {mealLabel} drop as soon as skies clear`
       - Or during an attractor `SaturationStorm` / un-timed toxic weather:
         `Delayed while {weatherLabel} is active — {batch} {mealLabel} drop as soon as skies clear`
     - **Due now (`dueTick <= nowTick`) and clear**:
       `Imminent (within moments) — {batch} {mealLabel}`
     - **Scheduled in the future (`dueTick > nowTick`)**:
       - Shows **both relative countdown and local calendar date/time** (converting `TicksGame` to `TicksAbs` via `Find.TickManager.TicksAbs + (dueTick - nowTick)` and `GenDate.DateReadoutStringAt(absTick, Find.WorldGrid.LongLatOf(tile))`, matching `CryoRegenesis`'s `FormatGameTickDate`):
       - **`in {ticksUntil.ToStringTicksToPeriod()} ({calendarDate}) — {batch:N0} {mealLabel}`** (appending `(will hold if toxic rain is still active)` if toxic weather is currently active on the map).
   - Also lists **both individual stipend tracks** directly beneath the headline whenever either has remaining meals:
     - `• Survival meals: next {nextSurvivalBatch:N0} in {countdown} ({date}) · {SurvivalMealsRemaining:N0} remaining (every {cadenceDays}d)`
     - `• Lavish meals: next {nextLavishBatch:N0} in {countdown} ({date}) · {LavishMealsRemaining:N0} remaining (every {cadenceDays}d)`

2. **Inbound Imperial Waste-Freight Meal Reward (Receiving Beacon Hub)**:
   - When the map has a commissioned `Building_ImperialReceivingBeacon`, `settings.wastepacksPerSurvivalMeal > 0`, and `ImperialLogisticsWorldComponent.Ledger` has active `InTransit` shipments targeting this settlement (`entry.DestinationSettlementId == settlementId`):
   - Finds the earliest `entry.ArrivalTick` with `expectedMeals = entry.PackCount / settings.wastepacksPerSurvivalMeal > 0` and displays:
     `• Inbound freight meal reward: in {eta} ({date}) — +{expectedMeals:N0} packaged survival meals on delivery of shipment #{entry.ShipmentId} ({entry.PackCount:N0} wastepacks)`
   - (If no biome stipend is queued, this inbound freight delivery is promoted to the primary `Next meal delivery:` headline!)

3. **No Queued Drop Right Now — Next Biome Stipend Milestone Preview**:
   - When `!HasPendingDrops` (for example, a map at `5%–24%` terraforming that has not hit its first `25%` biome transition yet, or a map between transitions):
   - Looks up `BiomeProgressionRules.NextStepFor(currentBiome.defName, tile.temperature)` and `BiomeMealRewardRules.RewardForStep(currentBiome.defName)`:
     - If a next biome reward exists (e.g., `ExtremeDesert -> Desert` queues `2,000` survival + `100` lavish meals at `25%` ground cover and `<= 50%` pollution):
       `None queued yet — unlocks at {nextBiome.LabelCap} ({groundPct:0.0}% / {reqGroundPct:0}% ground cover{pollutionGateNote}), queuing {reward.SurvivalMeals:N0} survival + {reward.LavishMeals:N0} lavish meals (first {firstBatch:N0} survival drop immediately; first {firstLavish:N0} lavish 1 day later)`
     - Else (final lush biome reached and all stipends exhausted):
       `All biome restoration meal stipends delivered`

---

### 3. Complete Breakdown of the Five Logged Categories

1. **Given Meals (and Next Meal Delivery)**:
   - Persists cumulative counters on `EcoQuestMapComponent`:
     - `biomeSurvivalMealsDelivered` and `biomeLavishMealsDelivered` (incremented inside `BiomeMealRewardMapComponent.DeliverMeals` right after `DropPodUtility.DropThingsNear`).
     - `freightSurvivalMealsDelivered` (incremented inside `ImperialLogisticsWorldComponent.AwardSurvivalMealsForDelivery` when `spawned > 0` at a Receiving Beacon).
   - **Existing-save backfill**: On `PostLoadInit` / first check, if `biomeSurvivalMealsDelivered == 0 && biomeLavishMealsDelivered == 0` and `BiomeTransitionMapComponent.TransitionsApplied > 0` with a known `OriginalBiomeDefName`, computes `earned = BiomeMealRewardRules.RewardForTransition(originalBiome, currentBiome, tile.temperature)` and sets `delivered = max(0, earned - remaining)` for both survival and lavish tracks so already-dropped stipends on existing saves are accurately credited.

2. **Terraforming**:
   - Overall terraforming completion: `{terraformingPct:0.0}%` toward full Rich Soil (`{completedSteps:N0} / {baselineSteps:N0}` enrichment steps).
   - Ground composition: `{fertilePct:0.0}%` fertile ground (`{fertileCells:N0} / {landCells:N0}` land cells; `{richPct:0.0}%` Rich Soil, `{richCells:N0}` cells), plus `at generation: {genFertilePct:0.0}% fertile ({genRichPct:0.0}% Rich Soil)` when baseline is known.
   - Biome status:
     - Shows `OriginalBiome → CurrentBiome ({transitionsApplied} transition(s))` if transformed, or `CurrentBiome` otherwise.
     - Live next-biome target from `BiomeProgressionRules.NextStepFor`: `{groundCoverPct:0.0}% / {requiredPct:0}% ground cover toward {NextBiome}` (with pollution gate warning if `pollutionPct > maxPollutionPct`), or `Lush target biome reached`.
   - Active Polux network: `{poluxTrees}` Polux tree(s), `{enrichers}` Root Enricher(s) (`{packsApplied:N0}` fertilizer packs applied to soil, `{packsEjected:N0}` surplus packs ejected/piped).

3. **Pollution**:
   - Live map ground pollution: `{pollutedPct:0.00}% ({pollutedCells:N0} / {mapArea:N0} cells)` (using `map.Area` to match `PollutionHudMapComponent` and `MainTabWindow_CleanupRecord`).
   - Map generation comparison (from `RestorationMapComponent`): `At generation: {atGenPct:0.1}% ({atGenCells:N0} cells) · Net change: {netRemovedOrAdded}` (notes when Toxic Rain / Saturation Storm has pulled extra neighboring pollution onto the map).
   - World tile ledger (from `PlanetRestoration`): `World tile #{tileId}: {tilePollutionPct:0.1}% current pollution · {removedTileUnitsPct:0.1}% tile-units cleaned by colony`.
   - Active toxic weather indicator when `ToxicRain` or `SaturationStorm` is running on the map.

4. **Civic Center Progress**:
   - Queries `ImperialLogisticsWorldComponent.GetCivicProgress(settlementId)`, `ImperialCivicRules.ComputeUnlockedTier`, `Building_ImperialCivicSite` (if active on map), `Thing_ImperialCivicCharter` (if unplaced on map), and `ImperialCivicReclamationMapComponent`:
     - **Tier unlock status**: `Unlocked Tier {unlocked}/5 ({tierName}) · Built Tier {built}/5` (across Tier 1 Mess Hall 15%, Tier 2 Toxifier & Lighting 22%, Tier 3 Library 30%, Tier 4 Game Room 50%, Tier 5 Movie Room 66%).
     - **Next tier threshold**: `{shipped:N0} / {nextTierThreshold:N0} wastepacks shipped ({pct:0.1}%) toward Tier {next} ({nextName})` (plus `+{inTransit:N0} in transit, +{buffered:N0} buffered` when `> 0`).
     - **Active site / charter state**:
       - Unplaced charter on map: `Civic Charter on map — ready for placement`.
       - Active `Building_ImperialCivicSite`: `Constructing Tier {activeTargetTier} ({tierName}): {workPct:0}% work complete ({completedSteps}/{totalSteps} steps, phase: {phaseLabel})`.
       - Reclamation state (`0.00%` pollution): reports `OfferPending`, `PaidToKeep` (permanent buyout), `Disassembling`, or `Disassembled`.
     - **Receiving Hub / Non-dispatch colony**: cleanly reports `Imperial Waste Receiving Hub` (when a Receiving Beacon is present) or `No Imperial Dispatch Terminal commissioned` (when neither facility nor shipped packs exist).

5. **Wastepacks Disposed Of (Zero Double-Counting)**:
   - Tracks every disposal channel without double-counting packs that are ruptured onto Polux roots and subsequently absorbed by Polux trees:
     - **Polux tree absorption (`poluxCellsCleaned`)**: Incremented whenever *any* Polux tree (with or without a Root Enricher) unpollutes a cell in `CompPollutionPump.Pump()`, reported in wastepack-equivalents (`poluxCellsCleaned / 6.0`, at `PoluxWasteUtility.CellsPerDissolution = 6` cells/pack) alongside `{packsRupturedAtPolux:N0} wastepacks delivered & ruptured at trees` (recorded in `JobDriver_DeliverWastepack`). Backfilled on existing saves from `sum(enricher.TotalPollutionProcessed)` when `poluxCellsCleaned == 0`.
     - **Atomized on-site (`packsAtomized`)**: Incremented in `CompAtomizerDoAtomizePatch.Postfix` whenever a `CompAtomizer` destroys a `Wastepack` on the map.
     - **Shipped off-map via Empire (`cumulativeShippedPacks`)**: Read from `ImperialCivicProgressRecord.cumulativeShippedPacks` (credited on confirmed delivery in `TryDeliverShipment`), plus live `{inTransit:N0} in transit` and `{buffered:N0} buffered in Dispatch Terminal`.
     - **Total eliminated / shipped**: `poluxPackEquivalents + packsAtomized + cumulativeShippedPacks`, plus a live readout of **Wastepacks currently on map**: `{spawnedWastepacks:N0}` (via `map.listerThings.ThingsOfDef(WastepackDef)`).

---

## Sample Live Quest & Activation Letter Output

```text
Next Meal Delivery
• Next delivery: in 4.2 days (6th of Aprimay, 5504) — 1,000 packaged survival meals
• Survival stipend queue: next 1,000 in 4.2 days (6th of Aprimay, 5504) · 2,000 remaining (every 10 days)
• Lavish stipend queue: next 100 in 9.2 days (11th of Aprimay, 5504) · 100 remaining (every 15 days)

Given Meals
• Total meals given on this map: 1,180
• Biome restoration stipends delivered: 1,000 packaged survival, 0 lavish (2,100 still queued)
• Imperial waste-freight rewards delivered: 180 packaged survival

Terraforming
• Terraforming completed: 31.4% toward full Rich Soil (94,200 / 300,000 steps)
• Ground fertility: 29.8% fertile (17,880 / 60,000 land cells; 14.2% Rich Soil) — at generation: 0.0% fertile
• Biome progression: Extreme Desert → Desert (1 transition) · 27.6% / 50% ground cover toward Arid Shrubland
• Polux network: 12 Polux trees, 12 Root Enrichers (47,100 fertilizer packs applied, 0 ejected)

Pollution
• Map ground pollution: 38.40% (24,000 / 62,500 cells)
• Since map generation: 99.2% (62,000 cells) → net removed 38,000 cells
• World tile #18422: 38.4% current pollution · 161.6% tile-units cleaned (including neighboring toxic rain)

Civic Center Progress
• Milestone status: Unlocked Tier 2/5 (Toxifier & Lighting) · Built Tier 1/5 (Mess Hall)
• Active construction: Tier 2 (Toxifier & Lighting) — 64% complete (phase: Structure)
• Next expansion: Tier 3 (Library) — 2,450 / 3,125 wastepacks shipped (78.4%) (+200 in transit, +85 buffered)

Wastepacks Disposed Of
• Total eliminated or shipped: 10,337 wastepack eq. (420 packs currently stored on map)
• Absorbed by Polux trees: 7,850.0 wastepack eq. (47,100 polluted cells cleaned; 900 packs fed to trees)
• Atomized on-site: 37 wastepacks
• Shipped via Imperial Dispatch: 2,450 delivered (+200 in transit, +85 buffered)
```

---

## Lifecycle Flow

```mermaid
flowchart TD
    A["Map Tick (every 2,500 ticks)\nor PostLoadInit / Terrain Improved"] --> B["EcoQuestMapComponent\nSamples Ground Steps & Metrics"]
    B --> C{"IsPlayerHome AND\nTerraformingDone >= 5.0%?"}
    C -- No --> Z["Wait for Next Sample"]
    C -- Yes --> D{"ecoQuestCreated\none-time flag set?"}
    D -- Yes --> E["Ensure Persistent Quest Exists\n(Recover by mapUniqueId if needed)"]
    D -- No --> F["Create Persistent Ongoing Quest\n(Quest.MakeRaw + QuestPart_PersistentEcoStatus)"]
    F --> G["Mark ecoQuestCreated = true"]
    G --> H["Send PositiveEvent ChoiceLetter\n(Full Snapshot + View Quest Button)"]
    E --> I["Player Views Quests Tab:\nQuestPart.DescriptionPart Renders Live Data\n(Next Meal Delivery at Top)"]
    H --> I
    I --> J{"Map Abandoned /\nMapRemoved()?"}
    J -- No --> I
    J -- Yes --> K["Freeze Final Eco Snapshot String on QuestPart\n& EndQuestSafe(Success, sendLetter: false)"]
```

---

## Proposed Changes

### 1. Pure Rules, Terraforming Step Math & Meal ETA Formatter (Zero RimWorld Dependencies)

#### [NEW] `Source/EcoQuestRules.cs`
- Pure C# module (no `Verse` / `RimWorld` references) compiled into both `Source/PoluxKeeper.csproj` and `Tests/AttractorFlow.Tests.csproj`.
- **`EcoQuestConstants`**:
  - `QualificationThreshold = 0.05` (`5.0%` terraforming done)
  - `MaxTerrainStepIndex = 6` (`SoilRich` / `Riverbank`)
  - `CheckIntervalTicks = 2500`
  - `DefaultCellsPerWastepack = 6`
- **Terrain step classification & progress math**:
  - `int TerrainStepIndex(string defName, float fertility, bool isNatural, bool isWater, bool isFoundation, bool isFloor, bool hasMineableRock, out bool countsTowardLand)`:
    - Uses the exact same land-exclusion predicate as `BiomeProgressionRules.TerrainGroundScore`.
    - Maps `SoftSand -> 0`, `Sand`/`Ice`/rough stone/barren -> `1`, `Gravel` -> `2`, `MossyTerrain` -> `3`, `MarshyTerrain`/`Mud` -> `4`, `Soil` -> `5`, `SoilRich`/`Riverbank` -> `6`.
  - `long RemainingStepsFromTerrainMix(TerrainMix mix)` for reconstructing $R_{\text{gen}}$ from `TerrainRebuild.Analyze` (`atGen`).
  - `long EstimateFallbackCompletedSteps(int totalEnricherPacksApplied, long fertilizerOnlyTerrainSteps, int transitionsApplied, long currentRemainingSteps)` for existing saves on biomes outside `TerrainRebuild`.
  - `double ComputeTerraformingFraction(long baselineRemainingSteps, long currentRemainingSteps, bool anyRestorationActivity)` and `bool MeetsQualificationThreshold(double terraformingFraction)`.
- **Meal delivery ETA state machine (`MealDeliveryScheduleKind` & `NextMealDeliveryInfo`)**:
  - `enum MealDeliveryScheduleKind`:
    - `ImminentBiomeDrop`
    - `ScheduledBiomeDrop`
    - `WeatherDelayedBiomeDrop`
    - `HostileHoldBiomeDrop`
    - `DisabledSettingsHold`
    - `InboundFreightReward`
    - `AwaitingNextBiomeMilestone`
    - `AllBiomeStipendsComplete`
  - `EcoQuestRules.ResolveNextMealDelivery(...)`:
    - Pure, deterministic resolver accepting current tick, survival/lavish remaining counts, next survival/lavish drop ticks, snapped batch sizes & cadences, `enableBiomeMealRewards`, `empireHostile`, `weatherBlocked`, `weatherTicksRemaining`, earliest inbound freight `(arrivalTick, packCount, packsPerMeal)`, and next biome step `(hasNextStep, rewardSurvival, rewardLavish)`.
    - Returns `NextMealDeliveryInfo` containing `Kind`, `PrimaryDueTick`, `TicksUntilDue`, `NextSurvivalBatch`, `NextLavishBatch`, `PrimaryIncludesSurvival`, `PrimaryIncludesLavish`, and `ExpectedFreightMeals`.
- **Wastepack disposal summary math**:
  - `double ComputePoluxWastepackEquivalents(long poluxCellsCleaned, int cellsPerPack = 6)`
  - `double ComputeTotalDisposedWastepackEquivalents(long poluxCellsCleaned, int packsAtomized, int packsShippedDelivered, int cellsPerPack = 6)` (explicitly excluding `packsRupturedAtPolux` from the sum so ruptured packs absorbed by trees are never double-counted).

---

### 2. Persistent `QuestPart`, Stub `QuestNode` & Quest Factory

#### [NEW] `Source/EcoQuestParts.cs`
- **`QuestNode_PersistentEcoQuest : QuestNode`**:
  - Minimal root node mirroring `CryoRegenesis`'s `QuestNode_StartRoyaltyRegenesisChain` (`TestRunInt => true`, `RunInt() { }`).
- **`QuestPart_PersistentEcoStatus : QuestPart`**:
  - Fields persisted via `ExposeData()`:
    - `int mapUniqueId = -1`
    - `int tileId = -1`
    - `int layerId = 0`
    - `string mapLabel = string.Empty`
    - `string frozenDescription = string.Empty` (populated on `MapRemoved()` so historical quests retain their complete final report)
  - `override string DescriptionPart`:
    - Resolves live `Map` by `mapUniqueId` from `Find.Maps`.
    - If live, delegates to `map.GetComponent<EcoQuestMapComponent>()?.BuildLiveReportDescription()`; otherwise returns `frozenDescription`.
  - `override IEnumerable<GlobalTargetInfo> QuestLookTargets`:
    - Yields `map.Parent` (world settlement/camp target), plus the map's `Building_ImperialCivicSite`, `Thing_ImperialCivicCharter`, `Building_ImperialDispatchTerminal`, `Building_ImperialReceivingBeacon`, or first `Building_PoluxRootEnricher` / Polux tree when spawned.
- **`PersistentEcoQuestFactory`**:
  - `public const string QuestDefName = "PoluxKeeper_PersistentEcoQuest";`
  - `Quest MakeOrRecoverMapQuest(Map map, out bool createdNew)`:
    - Searches `Find.QuestManager.QuestsListForReading` for a non-historical quest with `root.defName == QuestDefName` whose `QuestPart_PersistentEcoStatus.mapUniqueId == map.uniqueID`.
    - When none exists, creates one via `Quest.MakeRaw()`, sets localized title `"PoluxKeeper_EcoQuest_Title".Translate(MapDisplayName(map))`, static header description `"PoluxKeeper_EcoQuest_Intro".Translate(MapDisplayName(map))`, `challengeRating = 1`, adds `QuestPart_PersistentEcoStatus`, calls `Find.QuestManager.Add(quest)` and `quest.Accept(null)`.
  - `void SendActivationLetter(Map map, Quest quest, string liveSummary)`:
    - Builds a `ChoiceLetter` via `LetterMaker.MakeLetter(label, body, LetterDefOf.PositiveEvent, new LookTargets(map.Parent), relatedFaction: ImperialLogisticsUtility.GetEmpireFaction(), quest: quest)` and delivers it through `Find.LetterStack.ReceiveLetter(letter)`.
  - `void FinalizeQuestOnMapRemoved(Quest quest, QuestPart_PersistentEcoStatus part, string finalSummary)`:
    - Stores `part.frozenDescription = finalSummary` and ends the quest cleanly with `quest.End(QuestEndOutcome.Success, sendLetter: false)`.
  - `string FormatGameTickDate(int targetTicksGame, PlanetTile tile)`:
    - Converts `targetTicksGame` to absolute ticks (`Find.TickManager.TicksAbs + (targetTicksGame - Find.TickManager.TicksGame)`) and formats with `GenDate.DateReadoutStringAt(absTick, Find.WorldGrid.LongLatOf(tile))`.

---

### 3. Per-Map Tracking Component & Live Report Builder

#### [NEW] `Source/EcoQuestMapComponent.cs`
- **`EcoQuestMapComponent : MapComponent`**:
  - **Persisted fields (`ExposeData`)**:
    - `bool ecoQuestCreated` (one-time flag recording that this map's persistent quest and initial letter have been issued)
    - `Quest mapQuest` (`Scribe_References.Look`)
    - `long baselineRemainingSteps = -1`
    - `double baselineGroundScore = -1.0`
    - `int baselineFertileCells = -1`
    - `int baselineRichSoilCells = -1`
    - `int baselineLandCells = -1`
    - `int biomeSurvivalMealsDelivered`
    - `int biomeLavishMealsDelivered`
    - `int freightSurvivalMealsDelivered`
    - `long poluxCellsCleaned`
    - `int packsRupturedAtPolux`
    - `int packsAtomized`
  - **Cached terrain sample (recomputed at most every `2,500` ticks, on terrain-change dirty flag, or when the Quests tab queries `BuildLiveReportDescription` while dirty)**:
    - `long currentRemainingSteps`, `double currentGroundScore`, `int currentFertileCells`, `int currentRichSoilCells`, `int currentLandCells`, `long fertilizerOnlySteps`, `bool terrainDirty = true`.
  - **Event Recording Methods**:
    - `NotifyTerrainImproved()` -> sets `terrainDirty = true`
    - `NoteBiomeMealsDelivered(bool isLavish, int count)`
    - `NoteFreightMealsDelivered(int count)`
    - `NotePoluxCellCleaned()` -> `poluxCellsCleaned++`
    - `NotePackRupturedAtPolux(int count = 1)` -> `packsRupturedAtPolux += count`
    - `NotePackAtomized(int count = 1)` -> `packsAtomized += count`
  - **Lifecycle Hooks**:
    - `MapGenerated()`: Captures exact generation terrain baseline (`baselineRemainingSteps`, `baselineGroundScore`, `baselineFertileCells`, `baselineRichSoilCells`, `baselineLandCells`).
    - `FinalizeInit()`:
      - Backfills `baselineRemainingSteps` on pre-existing saves (via `TerrainRebuild.Analyze` when `GenerationBiome` is supported, or fallback step reconstruction otherwise).
      - Backfills `biomeSurvivalMealsDelivered` / `biomeLavishMealsDelivered` if both are `0` and `BiomeTransitionMapComponent.TransitionsApplied > 0`.
      - Backfills `poluxCellsCleaned` if `0` from `sum(enricher.TotalPollutionProcessed)` on the map.
      - Runs `EvaluateQuestEligibility()` so an existing save already at `>= 5%` terraforming immediately creates its quest and sends its letter upon load.
    - `MapComponentTick()`: Every `2500` ticks (`map.IsHashIntervalTick(2500)`), runs `EvaluateQuestEligibility()`.
    - `MapRemoved()`: Captures `BuildLiveReportDescription(isFinalSnapshot: true)` and calls `PersistentEcoQuestFactory.FinalizeQuestOnMapRemoved(...)`.
  - **`BuildLiveReportDescription(bool isFinalSnapshot = false)`**:
    - Formats the six crisp sections in priority order:
      1. **Next Meal Delivery** (headline + per-track countdowns/dates/remaining + weather/hostility hold status + inbound freight reward ETA or next-biome unlock preview)
      2. **Given Meals**
      3. **Terraforming**
      4. **Pollution**
      5. **Civic Center Progress**
      6. **Wastepacks Disposed Of**

---

### 4. Lightweight Hooks in Existing Components

#### [MODIFY] `Source/BiomeMealRewardMapComponent.cs`
- Expose read-only inspection properties needed for the live **Next Meal Delivery** readout:
  - `public int NextSurvivalDropTick => queue.NextSurvivalDropTick;`
  - `public int NextLavishDropTick => queue.NextLavishDropTick;`
  - `public bool IsWeatherBlocked()` (wraps existing `IsToxicRainActive()`) and `public bool TryGetBlockingWeatherInfo(out string weatherLabel, out int ticksRemaining)` (reads active `GameCondition` remaining ticks when finite, e.g., `ToxicRain` incident).
- In `DeliverMeals(ThingDef mealDef, int count, int remainingAfterDrop, Faction empire)`:
  - Notify `map.GetComponent<EcoQuestMapComponent>()?.NoteBiomeMealsDelivered(isLavish: mealDef != ThingDefOf.MealSurvivalPack, count)`.

#### [MODIFY] `Source/BiomeTransitionMapComponent.cs`
- Expose read-only getters for live quest reporting without duplicating grid scans:
  - `public double LastGroundScore` (ensuring a sample exists if `!hasSample`)
  - `public double LastPollutionFraction`
  - `public bool HasRestorationActivity => hasTerraformerActivity || fertilizerWorkSeen;`
- In `NotifyTerrainImproved()`:
  - Also forward `map.GetComponent<EcoQuestMapComponent>()?.NotifyTerrainImproved()` so the quest's terrain sample refreshes promptly when fertilizer advances a cell.

#### [MODIFY] `Source/PlanetRestoration.cs`
- On `RestorationMapComponent`:
  - Expose `public int PollutionAtGenCells => atGenCells >= 0 ? atGenCells : ReadPollutionAtGen(map);` so the **Pollution** section reads the exact generation cell count already maintained by `RestorationMapComponent`.
- On `CompAtomizerDoAtomizePatch.Postfix`:
  - Add `parent.MapHeld?.GetComponent<EcoQuestMapComponent>()?.NotePackAtomized(1);` right alongside `NoteAtomizedCells(cells)`.

#### [MODIFY] `Source/PoluxTeamworkService.cs`
- On `CompPollutionPumpSuccessPatch`:
  - Allow `Prefix`/`Postfix` to detect a Polux tree cleaning a polluted cell even when `ring == null` (a bare Polux tree without a `Building_PoluxRootEnricher`), calling `tree.Map.GetComponent<EcoQuestMapComponent>()?.NotePoluxCellCleaned()` on every confirmed cell unpolluted by a Polux tree, while preserving the `ring != null` guard around `Teamwork.AfterSuccessfulClean` and `ring.HandleSuccessfulClean()`.

#### [MODIFY] `Source/PoluxTerraformer.cs`
- On `Building_PoluxRootEnricher`:
  - Expose `public int TotalPollutionProcessed => totalPollutionProcessed;` and `public int TotalPacksEjected => totalPacksEjected;` alongside existing `public int TotalPacksApplied => totalPacksApplied;` for existing-save backfill and live enricher totals.

#### [MODIFY] `Source/JobDriver_DeliverWastepack.cs`
- In `ConfigureRuptureOnePackToil`, immediately after `dissolution.TriggerDissolutionEvent(1)` succeeds:
  - Call `pawn.Map?.GetComponent<EcoQuestMapComponent>()?.NotePackRupturedAtPolux(1);`.

#### [MODIFY] `Source/ImperialLogisticsWorldComponent.cs`
- In `AwardSurvivalMealsForDelivery(Building_ImperialReceivingBeacon beacon, Settlement dest, int deliveredPacks)`:
  - When `spawned > 0`, call `beacon.Map?.GetComponent<EcoQuestMapComponent>()?.NoteFreightMealsDelivered(spawned);`.
- Add helper `TryGetNextInboundShipmentFor(int destinationSettlementId, out ImperialShipmentEntry earliestInTransit)` scanning `ledger.Entries` for the earliest `InTransit` shipment to `destinationSettlementId` so Receiving Beacon maps can report exact inbound freight meal reward ETAs.

#### [MODIFY] `Source/ImperialCivicConstruction.cs`
- On `Building_ImperialCivicSite`:
  - Expose read-only progress helpers (`int CompletedStepCount`, `int TotalStepCount`, `float WorkCompletionFraction`, `string CurrentPhaseSummaryLabel`) using the existing `steps` list so the **Civic Center Progress** section displays live construction percentage and phase without duplicating internal step loops.

---

### 5. XML Definitions, Localization & Unit Test Project

#### [NEW] `PoluxKeeper/Defs/QuestScriptDefs/Quests_PersistentEco.xml`
```xml
<?xml version="1.0" encoding="utf-8"?>
<Defs>
  <!-- Persistent per-map ecological restoration quest. Created in code once a map reaches 5% terraforming. -->
  <QuestScriptDef>
    <defName>PoluxKeeper_PersistentEcoQuest</defName>
    <autoAccept>true</autoAccept>
    <defaultChallengeRating>1</defaultChallengeRating>
    <isRootSpecial>true</isRootSpecial>
    <questDescriptionAndNameRules>
      <rulesStrings>
        <li>questName->Ecological Restoration</li>
        <li>questDescription->Live ecological restoration, meal stipend schedule, pollution cleanup, Imperial Civic Center milestones, and wastepack disposal telemetry for this settlement.</li>
      </rulesStrings>
    </questDescriptionAndNameRules>
    <root Class="BetterRimworlds.PoluxKeeper.QuestNode_PersistentEcoQuest" />
  </QuestScriptDef>
</Defs>
```

#### [NEW] `PoluxKeeper/Languages/English/Keyed/EcoQuest.xml`
- Keyed English strings (`PoluxKeeper_EcoQuest_*`) for:
  - Activation letter title (`Ecological restoration: {0} ({1}% terraformed)`) and intro note
  - Quest title (`Ecological Restoration: {0}`) and static header description
  - All `Next Meal Delivery` state lines (scheduled countdown + calendar date, imminent, toxic-weather delayed with time left, Empire hostility hold, settings-disabled hold, inbound freight reward ETA, next-biome milestone unlock preview, all stipends complete)
  - All `Given Meals`, `Terraforming`, `Pollution`, `Civic Center Progress`, and `Wastepacks Disposed Of` lines (plus final archived header when a map is abandoned).

#### [MODIFY] `Tests/AttractorFlow.Tests.csproj` & [NEW] `Tests/EcoQuestRulesTests.cs`
- Link `../Source/EcoQuestRules.cs` into `Tests/AttractorFlow.Tests.csproj` and register `EcoQuestRulesTests.Run()` in `Tests/Program.cs`.

---

## Verification Plan

### Automated Tests (`dotnet run --project Tests/AttractorFlow.Tests.csproj`)
1. **5% Terraforming Qualification Math (`EcoQuestRulesTests`)**:
   - Untouched `ExtremeDesert`, `Desert`, `AridShrubland`, and `TemperateForest` baselines all compute `0.0%` (`MeetsQualificationThreshold == false`), proving zero false positives on naturally lush maps.
   - Advancing `5.0%` of `ExtremeDesert` `Sand` (`s = 1 -> 6`) or the equivalent radial ring step sum (`15,000` steps out of `300,000`) reaches `0.05` (`MeetsQualificationThreshold == true`), while `4.9%` stays below threshold.
   - Advancing `5.0%` of `TemperateForest` `Soil` (`s = 5 -> 6`) reaches `0.05`, and converting all land cells to `SoilRich` reaches `1.0` (`100.0%`).
   - Existing-save fallback step estimator (`EstimateFallbackCompletedSteps`) returns `0` when no enricher packs, fertilizer-only terrain, or transitions exist, and reconstructs accurate `>= 5%` progress from `TotalPacksApplied` (`2` steps/pack) or transitioned biomes.
2. **Next Meal Delivery Resolver (`EcoQuestRulesTests`)**:
   - Selects survival when `NextSurvivalDropTick < NextLavishDropTick`, lavish when `NextLavishDropTick < NextSurvivalDropTick`, and combines both when equal or both overdue.
   - Clamps final batch size to remaining meals when `Remaining < SnappedBatch` (e.g., `350` remaining with `1,000` batch -> reports `350`).
   - Correctly transitions through `WeatherDelayedBiomeDrop`, `HostileHoldBiomeDrop`, `DisabledSettingsHold`, `InboundFreightReward`, `AwaitingNextBiomeMilestone`, and `AllBiomeStipendsComplete`.
3. **Wastepack Disposal Accounting (`EcoQuestRulesTests`)**:
   - Verifies `poluxCellsCleaned = 600` (`100.0` pack eq.) with `packsRupturedAtPolux = 100`, `packsAtomized = 25`, `packsShippedDelivered = 500` reports `625.0` total disposed wastepack-equivalents (never `725.0` double-counted).

### Multi-Version Build Verification
- Run `./build.sh` from `/code/Rimworld/PoluxKeeper` to verify regression tests pass and both **RimWorld 1.6 (`net48`)** and **RimWorld 1.7 (`net10.0` / Waylith)** assemblies compile cleanly.

### Manual In-Game Verification
1. **Existing Save Qualification**: Load a save with an active desert/polluted colony that already has `>= 5%` terraforming done; verify the `PositiveEvent` letter arrives once, its **View Quest** button opens `Ecological Restoration: <Settlement>` in the Quests tab, and **Next Meal Delivery** appears at the top with exact countdown + calendar date.
2. **Fresh Colony 0% -> 5% Threshold**: Start or test on an untouched `AridShrubland` or `TemperateForest` colony and verify no letter/quest fires at `0%`; fertilize terrain past `5.0%` and verify the letter + Ongoing quest fire once and do not duplicate across save/reload.
3. **Multi-Map Support & Camp Abandonment**: Run both a polluted Dispatch camp (tracking Civic Center tier milestones & shipped wastepacks) and a Polux Receiving hub (tracking Polux absorption & inbound freight meal rewards) past `5%` terraforming; verify each map gets its own independent quest entry, and abandoning the temp camp moves its quest to **Historical** with its final stats preserved.
