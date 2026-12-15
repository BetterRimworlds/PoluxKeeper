# Imperial Civic Grant: Mess Hall & Rec Room Compound

## Goal Description

When a polluted settlement ships **2,605 toxic wastepacks** (or **25% of its map area in wastepack equivalents** on smaller maps, at 6 tiles per wastepack) via its Imperial Waste Dispatch Terminal, the Empire rewards the temp cleanup camp with a one-time **Imperial Civic Grant** for that settlement.

The Empire sends a letter and drop-pods a **Civic Charter Marker** (similar to Royalty's `MonumentMarker`) near the Dispatch Terminal. Whenever the player is ready, they click the marker's **Place Mess Hall & Rec Room** gizmo to get full control over **exact placement and 4-way rotation** with a live footprint preview.

Once placed, the Empire drop-pods all required materials (`Steel`, `Cloth`, `WoodLog`, `ComponentIndustrial`) and dispatches a **4-engineer Imperial construction crew** (`Empire_Common_Laborer`, Construction ≥ 10) who build the entire compound at **normal vanilla construction work rates** (no artificial speed boost; if raids happen mid-build, the crew reacts naturally).

The completed compound is a fully enclosed, self-powered **two-room building** (steel walls, steel doors, metal tile flooring, constructed roof, hidden conduits, and wall lamps powered by an Empire-built **Toxifier Generator**):

- **Mess Hall**: Steel tables (`Table2x4c` / `Table2x2c`) and steel dining chairs (`DiningChair`) sized for **half the colony's colonists** on that map.
- **Rec Room** (sharing an interior wall and doorway with the Mess Hall): A steel **Billiards Table** (with its required 1-tile standable perimeter), a steel **Poker Table** with 4 adjacent steel dining chairs, and a steel **Horseshoes Pin** (with its required 5-tile clear indoor throwing lane).
- **Self-Contained Power**: 1× **Toxifier Generator** (`ToxifierGenerator`, 1400W, no fuel needed) built flush against the exterior north wall, wired via **Hidden Conduits** (`HiddenConduit`) inside the north wall directly to the **Wall Lamps** (`WallLamp`) in both rooms.

---

## Key Design Decisions

- **Counting trigger & timing:** Cumulative shipped wastepacks are credited to the **origin settlement** when each Imperial shipment is **delivered** in `ImperialLogisticsWorldComponent.TryDeliverShipment` (matching the existing survival meal reward and ensuring cancelled/undelivered shipments do not count).
- **Colonist seating bounds:** Seating is snapshotted when the player places the charter as `ceil(FreeColonistsCount / 2)`, clamped to `[4, 24]` chairs (1 to 3 `Table2x4c` tables, or 1 `Table2x2c` for ≤ 4 seats).
- **Vanilla work rates & raids:** Every build step uses the exact vanilla `WorkToBuild` of its `ThingDef`/`TerrainDef` and each engineer's natural `StatDefOf.ConstructionSpeed`. No speed multiplier is applied. If a raid interrupts construction, engineers use standard `AddFleeToil` behavior and the site supports bounded recovery / Retry gizmo matching `Building_ImperialConstructionMarker`.
- **Charter safety:** If the player cancels an active construction site before completion, the `Civic Charter Marker` item is refunded at the site so the earned grant can be relocated and is never permanently lost. Cancelling once construction has started requires a confirmation dialog, and `PoluxKeeper_ImperialCivicSite` is non-targetable (`isTargetable=false`, `useHitPoints=false`) so raids or stray fire cannot permanently destroy the grant mid-build.
- **Footprint clearing & item preservation:** Once `Building_ImperialCivicSite` is placed, colonists proactively haul loose items and chunks out of the compound footprint (to storage outside the site or to the nearest clear edge cell, like chunks in grow zones) via `WorkGiver_ClearImperialCivicSite`. Any loose items still on a build cell when an engineer finishes a step are relocated to the edge outside the footprint rather than destroyed.

---

## Proposed Architecture & Compound Layout

### Milestone Formula (`ImperialCivicRules.cs`)

For a map of area $A$ (e.g., $250 \times 250 = 62{,}500$) and $C$ cells polluted per wastepack (vanilla Biotech: $C = 6$):

$$\text{QuarterMapCells} = \left\lceil \frac{A}{4} \right\rceil, \qquad \text{QuarterMapPacks} = \left\lceil \frac{\text{QuarterMapCells}}{C} \right\rceil$$

$$\text{ThresholdPacks} = \min(2605,\; \text{QuarterMapPacks})$$

| Map Size | Total Tiles | 25% Tiles | Wastepacks Required |
| --- | ---: | ---: | ---: |
| 150×150 | 22,500 | 5,625 | **938** |
| 200×200 | 40,000 | 10,000 | **1,667** |
| 250×250 | 62,500 | 15,625 | **2,605** |
| 275×275+ | 75,625+ | 18,907+ | **2,605** (capped) |

### Two-Room Compound Geometry (Unrotated `Rot4.North`)

Interior height = **8 tiles** (every roofed cell is ≤ 4 tiles from a wall—well within RimWorld's 6-tile roof support limit, so no columns are needed). The `ToxifierGenerator` (`2×2`) sits outdoors flush against the north wall (`z = 10..11`), feeding a `HiddenConduit` spine inside the north wall (`z = 9`) to power all interior `WallLamp`s (`z = 8`, mounted on the north wall).

```
1-table example (building 20 × 10, plus 2×2 ToxifierGenerator at north wall):
  G = ToxifierGenerator (2×2, outdoors, unroofed)
  W = Steel Wall (+ HiddenConduit along north wall z=9)
  D = Steel Door   L = WallLamp (attached to north wall)   . = MetalTile floor
  T = Table2x4c    c = DiningChair  B = BilliardsTable (2×3)
  P = PokerTable   H = HorseshoesPin

   0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9
11 . . . . . . . . . G G . . . . . . . . .   <- ToxifierGenerator (9..10, 10..11)
10 . . . . . . . . . G G . . . . . . . . .      flush with north wall conduit
 9 W W W W W W W W W W W W W W W W W W W W   <- North wall + HiddenConduit spine
 8 W . . L . . . W . . L . . . . . L . . W   <- WallLamps powered by north conduit
 7 W . . . . . . W . . . . . . . . . H . W   <- HorseshoesPin at (17, 7)
 6 W . c T T c . W . B B . . c . . . . . W   <- Billiards (9..10, 4..6)
 5 W . c T T c . D . B B . c P P c . . . W   <- Shared Door (7, 5), Poker (13..14, 4..5)
 4 W . c T T c . W . B B . . P P . . . . W   <- Poker chairs: (13,6),(12,5),(15,5),(14,3)
 3 W . c T T c . W . . . . . . c . . . . W
 2 W . . . . . . W . . . . . . . . [---] W   <- Horseshoes stand strip (16..18, 2), dist=5
 1 W . . . . . . W . . . . . . . . . . . W
 0 W W W D W W W W W W W W D W W W W W W W   <- Exterior doors into Mess Hall & Rec Room
```

- **4-Way Rotation (`Rot4.North`, `East`, `South`, `West`):** Every relative cell `(dx, dz)` and building facing (`Rot4`) is cleanly transformed around the placement origin so the player can rotate the entire compound freely with `Q`/`E`/`R` during placement.
- **Billiards Table (`2×3`)** has a guaranteed 1-tile completely clear standable ring on all 8 surrounding sides (`PlaceWorker_NeverAdjacentUnstandable`).
- **Poker Table (`2×2`)** has 4 cardinal `DiningChair`s facing inward.
- **Horseshoes Pin (`1×1`)** sits 5 tiles from a 3-tile-wide clear stand strip in the **same room** (`watchBuildingStandDistanceRange = 5~5`, `watchBuildingStandRectWidth = 3`, `watchBuildingInSameRoom = true`).
- **Power:** `ToxifierGenerator` produces 1400W; 3–4 `WallLamp`s use 90–120W total, leaving ~1280W spare if the camp ever adds a heater/cooler or turret.
- **Mess Hall scaling** (by `targetSeats = clamp(ceil(colonists / 2), 4, 24)`):
  - ≤ 4 seats: 1× `Table2x2c` (Mess Hall interior `6×8`, building `20×10`)
  - 5–8 seats: 1× `Table2x4c` (Mess Hall interior `6×8`, building `20×10`)
  - 9–16 seats: 2× `Table2x4c` (Mess Hall interior `11×8`, building `25×10`)
  - 17–24 seats: 3× `Table2x4c` (Mess Hall interior `16×8`, building `30×10`)

### Lifecycle Flow

```mermaid
flowchart TD
    A["Imperial Shipment Delivered\n(TryDeliverShipment)"] --> B["Credit Origin Settlement\ncumulativeShippedPacks += placed"]
    B --> C{"packs >= ThresholdPacks\nAND !charterDropped?"}
    C -- No --> Z["Done"]
    C -- Yes --> D["Mark charterDropped = true"]
    D --> E["Drop-Pod Civic Charter Marker\nnear Dispatch Terminal + Positive Letter"]
    E --> F["Player Clicks 'Place Mess Hall & Rec Room'\n(Live Ghost Preview + Q/E/R 4-Way Rotation)"]
    F --> G["Player Confirms Valid Location"]
    G --> H["Consume Charter Item &\nSpawn Building_ImperialCivicSite"]
    H --> I["Drop-Pod Exact Supplies\n(Steel, Cloth, WoodLog, Components; forbidden)"]
    H --> J["Drop-Pod 4 Imperial Engineers\n(LordJob_ImperialCivicConstruction)"]
    I --> K["Phase 1: Haul Supplies to Site"]
    J --> K
    K --> L["Phase 2: Lay MetalTile Floors"]
    L --> M["Phase 3: Build Steel Walls, Doors &\nHidden Conduits (vanilla WorkToBuild)"]
    M --> N["Phase 4: Apply Constructed Roof\n(Building only; Toxifier stays outdoors)"]
    N --> O["Phase 5: Build Tables, Chairs, Billiards,\nPoker, Horseshoes, WallLamps & ToxifierGenerator"]
    O --> P["Complete: Remove Site Marker,\nCleanup Surplus Supplies, Send Letter,\nEngineers Exit Map"]
```

---

## Proposed Changes

### Pure Rules & Layout Planner (Unit-Testable, Zero RimWorld Dependencies)

#### [NEW] `Source/ImperialCivicRules.cs`
- Pure C# module (no `Verse` / `RimWorld` references) so it compiles directly into `Tests/AttractorFlow.Tests.csproj`.
- `ImperialCivicConstants`:
  - `MaxMilestoneWastepacks = 2605`
  - `DefaultCellsPerWastepack = 6`
  - `MinDiningSeats = 4`, `MaxDiningSeats = 24`
  - `EngineerCount = 4`
  - `MinEngineerConstructionLevel = 10`
- `ComputeMilestoneThreshold(int mapArea, int cellsPerWastepack = 6)`: exact integer ceiling math capped at `2605`.
- `ComputeTargetDiningSeats(int colonistCount)`: `ceil(colonistCount / 2)` clamped to `[4, 24]`.
- `CivicBuildPhase` enum: `Floor = 0`, `Conduit = 1`, `Structure = 2`, `Roof = 3`, `Furniture = 4`.
- `CivicBlueprintStep` struct: `(dx, dz)`, `phase`, `defName`, `stuffDefName`, `rotationByte`, `steelCost`, `clothCost`, `woodCost`, `componentCost`, `workAmount`, `isRoofedCell`.
- `ImperialCivicLayoutPlanner.BuildPlan(int colonistCount, int rotationSteps90)`:
  - Generates the deterministic list of `CivicBlueprintStep`s for any of the 4 rotations (`0`, `1`, `2`, `3`), including:
    - `MetalTile` floors across all interior + doorway cells
    - `HiddenConduit` along the north wall spine connecting `ToxifierGenerator` to every `WallLamp`
    - Steel `Wall` perimeter + shared dividing wall + 3 Steel `Door`s (Mess exterior, Rec exterior, shared interior)
    - Roof cells (building footprint only—never over the outdoor `ToxifierGenerator`)
    - Mess Hall tables (`Table2x4c` / `Table2x2c`) + `DiningChair`s
    - Rec Room `BilliardsTable`, `PokerTable` + 4 `DiningChair`s, `HorseshoesPin`
    - `WallLamp`s attached to the north wall inside both rooms
    - `ToxifierGenerator` (`2×2`) flush outside the north wall
  - Computes exact total material requirements (`Steel`, `Cloth`, `WoodLog`, `ComponentIndustrial`).

---

### World-Level Milestone Tracking & Charter Drop

#### [MODIFY] `Source/ImperialLogisticsWorldComponent.cs`
- Add `ImperialCivicProgressRecord : IExposable`:
  - `settlementId`
  - `cumulativeShippedPacks`
  - `charterAwarded`
  - `charterDropped`
- Serialize `List<ImperialCivicProgressRecord> civicGrants` in `ExposeData()`.
- In `TryDeliverShipment`, after unloading packs and awarding survival meals, call `RecordOriginPacksDelivered(entry.OriginSettlementId, placed)`:
  - Increments `cumulativeShippedPacks` for the origin settlement.
  - Checks if `cumulativeShippedPacks >= threshold` and `!charterAwarded`.
  - Sets `charterAwarded = true` and calls `TryDropCivicCharter(record)` (drop-pods `PoluxKeeper_ImperialCivicCharter` near the origin settlement's Dispatch Terminal and sends a `LetterDefOf.PositiveEvent`).
  - If the origin settlement's map is unloaded at the exact moment of delivery, `WorldComponentTick()` drops the charter as soon as the map is loaded.
- Expose `GetCivicProgress(int settlementId)` so the Dispatch Terminal can display progress toward the grant.

#### [MODIFY] `Source/Building_ImperialDispatchTerminal.cs`
- Show Civic Grant progress in `GetInspectString()` (e.g. `Imperial Civic Grant: 1,450 / 2,605 wastepacks shipped` or `Civic Charter Awarded`).

---

### Monument-Marker-Style Charter Placement & Imperial Construction Crew

#### [NEW] `Source/ImperialCivicConstruction.cs`
- **`Thing_ImperialCivicCharter : ThingWithComps`** (or `Building`):
  - Dropped by the Empire via drop pod near the Dispatch Terminal when the milestone is reached (like Royalty's `MonumentMarker`).
  - Exposes a **"Place Mess Hall & Rec Room"** gizmo that activates `Designator_PlaceImperialCivicCompound(charter)`.
- **`Designator_PlaceImperialCivicCompound : Designator`**:
  - Supports **4-way rotation (`Rot4`)** via standard RimWorld rotation hotkeys (`Q`/`E`/`R`, `HandleRotationShortcuts()`).
  - Draws a **full live ghost preview** of the entire two-room compound (walls, doors, tables, chairs, billiards, poker, horseshoes, lamps, and outdoor Toxifier Generator) using `GenDraw.DrawFieldEdges` + `GhostDrawer.DrawGhostThing`.
  - Validates placement: all footprint cells in bounds, outside map edge border, unfogged, unroofed, `Heavy` terrain affordance for structure/generator cells, no existing buildings/blueprints/frames.
  - On click: destroys the charter item and spawns `Building_ImperialCivicSite` at `(loc, rot)` initialized with `ImperialCivicLayoutPlanner.BuildPlan(colonistCount, rot.AsInt)`.
- **`Building_ImperialCivicSite : Building, IThingHolder`**:
  - Stores the ordered `List<CivicBuildStepState>`, `materialContainer` (`ThingOwner<Thing>`), `trackedImperialSupplies`, `assignedEngineers`, and `originRotation`.
  - Draws the compound footprint outline when selected (`DrawExtraSelectionOverlays`) and displays state, phase, delivered vs. required materials (`Steel`, `Cloth`, `WoodLog`, `Components`), and overall completion % in `GetInspectString()`.
  - `TickRare()` mirrors `Building_ImperialConstructionMarker`:
    - Pauses cleanly (`Blocked`) if Empire becomes hostile.
    - Drop-pods exact `Steel`, `Cloth`, `WoodLog`, and `ComponentIndustrial` supplies (`forbid: true`, bounded resupply attempts).
    - Drop-pods **4 Imperial engineers** (`Empire_Common_Laborer`, Construction ≥ 10) under `LordJob_ImperialCivicConstruction`.
  - Engineers work through steps at **vanilla `WorkToBuild`** and natural `StatDefOf.ConstructionSpeed` (zero speed multiplier):
    - Clears blocking plants on the target cell when starting a step and relocates any remaining loose items/chunks outside the compound footprint rather than vanishing them.
    - Spawns real vanilla `MetalTile`, `HiddenConduit`, Steel `Wall`, Steel `Door`, `RoofDefOf.RoofConstructed`, Steel `Table2x4c`/`Table2x2c`, Steel `DiningChair`, Steel `BilliardsTable`, Steel `PokerTable`, Steel `HorseshoesPin`, `WallLamp`, and `ToxifierGenerator`—all owned by `Faction.OfPlayer`, with `CompQuality` rolled from the engineer's Construction skill.
  - On completion: cleans up leftover tracked supplies, sends a `LetterDefOf.PositiveEvent`, and destroys the site marker so the crew exits the map.
  - **Cancel & Refund gizmo:** Cancelling before completion cleans up tracked supplies and drops a fresh `PoluxKeeper_ImperialCivicCharter` item at the site so the player can relocate it (prompts for confirmation once construction has started).
- **`WorkGiver_ClearImperialCivicSite`**:
  - Hauling `WorkGiver_Scanner` (`priorityInType=55`) that has colonists haul loose items and chunks out of an active `Building_ImperialCivicSite` footprint to valid storage outside the site or to the nearest clear edge cell outside the compound.
- **`LordJob_ImperialCivicConstruction`**, **`LordToil_ImperialCivicConstruct`**, **`JobGiver_ImperialCivicConstruct`**, **`JobDriver_ImperialCivicHaul`**, **`JobDriver_ImperialCivicBuildStep`**:
  - Mirrors `ImperialConstruction.cs`, with per-step reservation/claiming so all 4 engineers work concurrently on different cells without colliding.

---

### Defs & Localization

#### [MODIFY] `Source/ImperialLogisticsUtility.cs`
- Add cached Def lookups for `PoluxKeeper_ImperialCivicCharter`, `PoluxKeeper_ImperialCivicSite`, `PoluxKeeper_ImperialCivicConstruct`, `PoluxKeeper_ImperialCivicHaul`, and `PoluxKeeper_ImperialCivicBuildStep`.

#### [MODIFY] `PoluxKeeper/Defs/ThingDefs/Buildings_ImperialLogistics.xml`
- Add `PoluxKeeper_ImperialCivicCharter` (dropped 1×1 charter marker item, selectable, high HP, non-flammable).
- Add `PoluxKeeper_ImperialCivicSite` (1×1 standable construction site controller, `tickerType=Rare`, `useHitPoints=false`, `isTargetable=false`, `leaveResourcesWhenKilled=false`).

#### [MODIFY] `PoluxKeeper/Defs/WorkGiverDefs/WorkGivers_ImperialLogistics.xml`
- Add `PoluxKeeper_ClearImperialCivicSite` (`WorkGiver_ClearImperialCivicSite`, `workType=Hauling`, `priorityInType=55`).

#### [MODIFY] `PoluxKeeper/Defs/DutyDefs/Duties_ImperialLogistics.xml`
- Add `PoluxKeeper_ImperialCivicConstruct` duty referencing `JobGiver_ImperialCivicConstruct` + `JobGiver_WanderNearDutyLocation`.

#### [MODIFY] `PoluxKeeper/Defs/JobDefs/Jobs_ImperialLogistics.xml`
- Add `PoluxKeeper_ImperialCivicHaul` and `PoluxKeeper_ImperialCivicBuildStep`.

#### [MODIFY] `PoluxKeeper/Languages/English/Keyed/ImperialLogistics.xml`
- Add English keyed strings for letters, messages, gizmos, placement validation errors, and inspect text.

---

## Verification Plan

### Automated Tests
1. Add unit tests in `Tests/ImperialCivicRulesTests.cs` (registered in `Tests/AttractorFlow.Tests.csproj` + `Tests/Program.cs`) verifying:
   - Milestone threshold math for 150×150 (938), 200×200 (1,667), 250×250 (2,605), and 275×275+ (capped at 2,605).
   - Dining seat calculation for 1, 4, 5, 10, 17, 30, and 100 colonists.
   - Compound layout geometry invariants across 1, 2, and 3 table sizes AND all 4 rotations (`0`, `1`, `2`, `3`):
     - Zero overlapping furniture/wall/generator cells.
     - Billiards table 1-tile perimeter is 100% clear interior floor.
     - Poker table has 4 adjacent dining chairs facing inward.
     - Horseshoes pin has a 3-tile-wide, 5-tile-long unobstructed throwing lane inside the Rec Room.
     - Every interior cell is within 6 tiles of a wall (valid roof support).
     - `ToxifierGenerator` is outdoors (unroofed) and orthogonally adjacent to the `HiddenConduit` wall spine connecting all `WallLamp`s.
     - Exact material totals (`Steel`, `Cloth`, `WoodLog`, `ComponentIndustrial`) match the sum of all steps.
2. Run unit tests:
   ```bash
   dotnet run --project Tests/AttractorFlow.Tests.csproj
   ```
3. Build the mod for all configured RimWorld versions:
   ```bash
   ./build.sh
   ```

### Manual Verification
1. Load a RimWorld save with Biotech + Royalty, a non-hostile Empire, and a polluted temp camp with an Imperial Dispatch Terminal shipping wastepacks.
2. Verify Dispatch Terminal inspect pane tracks progress toward `2,605` (or 25% map equivalent on smaller maps).
3. Reach the threshold and verify the Empire sends a positive letter and drop-pods the **Civic Charter Marker** near the Dispatch Terminal.
4. Select the charter, click **Place Mess Hall & Rec Room**, test `Q`/`E`/`R` 4-way rotation and live ghost preview, and place the compound on a clear spot.
5. Verify the Empire drop-pods forbidden `Steel`, `Cloth`, `WoodLog`, and `ComponentIndustrial` supplies plus 4 Imperial engineers.
6. Watch the engineers build floors, hidden conduits, steel walls/doors, roof, furniture, wall lamps, and the outdoor Toxifier Generator at vanilla work speeds, then exit the map.
7. Verify all `WallLamp`s immediately light up from the `ToxifierGenerator` with zero existing colony power, both rooms register as Dining Room & Recreation Room, and colonists can use all tables, chairs, billiards, poker, and horseshoes.
8. Save and reload mid-construction to verify full `Scribe` persistence.
