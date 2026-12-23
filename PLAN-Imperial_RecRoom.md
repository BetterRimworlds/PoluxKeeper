# Imperial Civic Center: Mess Hall & Rec Room Compound

> Status: this plan has been reconciled with the implementation on the `eco-quest`
> branch. The original two-room, one-time grant design grew into a five-tier Civic
> Center with expansion, engineer QoL, zero-pollution reclamation/buyout, and
> several hard-won safeguards documented under **Lessons Learned**.

## Goal Description

When a polluted settlement ships enough toxic wastepacks through its Imperial
Waste Dispatch Terminal, the Empire awards the settlement an **Imperial Civic
Grant** in the form of a **Civic Charter Marker** drop-podded near the terminal.
Placing the charter reserves a permanent multi-wing footprint and starts the
Imperial construction crew on the currently unlocked **Civic Center tier**:

| Tier | Name | Unlock (% of map area) | Contents |
| --- | --- | ---: | --- |
| 1 | **Mess Hall** | 15% | Steel tables/chairs sized for the colony, steel walls/doors, metal tile floor, constructed roof |
| 2 | **Toxifier & Lighting** | 22% | Outdoor ToxifierGenerator, perimeter HiddenConduit spine, WallLamps on both interior walls of the Mess Hall |
| 3 | **Library** | 30% | North-west Library room, 2 stocked bookcases, 2 Devilstrand armchairs, wall lamps |
| 4 | **Game Room** | 50% | South-east recreation room: billiards, poker with 8 Devilstrand armchairs, horseshoes, wall lamps |
| 5 | **Movie Room** | 66% | North-east room: MegascreenTelevision, 10 Devilstrand armchairs, wall lamps |

The completed compound is a **four-room, two-wing building** (Mess Hall and Game
Room in the south wing; Library and Movie Room in the north wing), fully enclosed
with steel walls/doors, metal tile flooring, constructed roofs, hidden conduits,
and wall lamps powered by an outdoor **Toxifier Generator**. Later tiers do not
need a new charter: once the site is commissioned, it watches cumulative shipped
wastepacks and automatically begins an expansion when the next tier unlocks.

The original plan's one-time **2,605 packs / 25% map** trigger has been replaced
by the tiered 15/22/30/50/66% schedule below.

---

## Lessons Learned (Actual Code vs Original Plan)

These are the concrete divergences discovered while implementing and playtesting;
future edits should not regress them.

1. **One grant became a five-tier Civic Center.** The plan described a one-time
   two-room Mess Hall + Rec Room. The code now defines `CivicTier` (None, MessHall,
   PowerAndLighting, Library, GameRoom, MovieRoom) and a single permanent footprint
   reserved for all five tiers at placement. The charter drops once at Tier 1;
   `Building_ImperialCivicSite` enters `Commissioned` after each tier and calls
   `BeginTierExpansion(unlockedTier)` when more packs are shipped.
2. **Thresholds are map-area percentages, capped at the 250×250 reference map.**
   The plan's 25% / 2,605 formula is gone. Tiers use 15/22/30/50/66% of map area
   (cells per wastepack = 6, rounded up per step). For a 250×250 map the five
   thresholds are 1,563 / 2,292 / 3,125 / 5,209 / 6,875 packs. Maps larger than
   62,500 tiles are capped at the same numbers; smaller maps scale down. Both
   `ComputeTierThreshold` and `ComputeMilestoneThreshold` route through the same
   integer ceiling math.
3. **Seating rounds up to complete tables.** The plan said
   `clamp(ceil(colonists / 2), 4, 24)`. The code computes `ceil(colonists / 2)`
   but then rounds to full table capacities: 4 (one `Table2x2c`), 8, 16, or 24
   (one to three `Table2x4c`), so no dining table sits half empty. Examples:
   8 colonists → 4 seats, 9 → 8, 17 → 16, 33 → 24.
4. **Colonists must clear the site before Imperial arrival.** The plan had the
   site drop supplies/crew immediately and only relocated leftovers. The code adds
   `ImperialConstructionState.AwaitingSiteClear`: the site counts plants, loose
   items/chunks, and blocking structures on the active footprint, issues vanilla
   CutPlant/Haul/Deconstruct/Uninstall/Mine/CancelBlueprint designations, and
   withholds supplies and engineers until the footprint is clear. Two dedicated
   scanners support this: `WorkGiver_ClearImperialCivicSite` (Hauling) and
   `WorkGiver_CutPlantsImperialCivicSite` (PlantCutting), both priority 55.
5. **Clear only what actually blocks the pending steps.** The first clearing pass
   treated the whole footprint as needing to be empty, which broke tier expansion
   over already-built walls and hidden conduits. `BuildingDefBlocksSiteClear` /
   `StepRequiresClearingExisting` now ignore existing `HiddenConduit` cells, let
   roofs be placed over existing cells, and allow a planned `Door` to replace an
   existing `Wall` during expansion. Planned placement also ignores existing
   HiddenConduits (`IsIgnoredPlacementBuilding`), so a compound can be placed over
   existing conduit runs.
6. **Hidden conduits are built under existing walls.** Because conduits are
   installed into wall cells after the structure exists, expansion clearance must
   not demand those walls be deconstructed. Conversely, mineable rock still blocks
   a conduit step and must be mined.
7. **Wall lamps must attach to a wall, never a door.** A `WallLamp` facing a door
   has no wall support; vanilla's delayed power reconnect then throws inside
   `PowerConnectionMaker.TryConnectToAnyPowerNet` during `Map.MapUpdate`, leaving
   the map black on every frame. Three layers of protection now exist:
   - layout tests assert every lamp faces a wall cell that also carries a conduit;
   - `TryResolveAttachmentCell` slides a lamp along the wall (using
     `AttachmentSpawnCandidates`) to a real support, and skips/destroys the lamp
     with a warning if none exists;
   - `CivicPowerConnectGuard` is a Harmony prefix on
     `PowerConnectionMaker.TryConnectToAnyPowerNet` that returns false for any
     attachment whose parent has no wall attached.
8. **The compound geometry changed substantially.**
   - The ToxifierGenerator is now flush against the **west** wall of the Mess Hall
     (`x = -2..-1, z = 4..5`), not the north wall, and stays unroofed for all tiers.
   - Conduits run as a connected perimeter spine in existing walls (west/north/south
     of the Mess Hall, then Library and Game/Movie walls), feeding lamps mounted on
     **both** north and south interior walls.
   - The compound is 19 tiles tall (z = 0..18): south wing Mess Hall + Game Room
     (z = 0..9), north wing Library + Movie Room (z = 10..18). Width is 20, 25, or
     30 depending on the 1/2/3-table Mess Hall; the Library stays 6×8 and shifts
     east with the dividing wall for wider buildings.
   - The site marker anchor is fixed at relative `(2, 2)`, an open interior
     walkway cell roofed in every tier, so placing/rotating the site never puts the
     marker under furniture or a wall and 4-way rotation pivots cleanly in place.
9. **Poker seating and recreation furniture changed.** The plan called for a poker
   table with 4 steel dining chairs. Actual Tier 4 builds a BilliardsTable, a
   PokerTable with **8 inward-facing Devilstrand Armchairs**, a HorseshoesPin, and
   4 wall lamps. Tier 3 adds 2 stocked WoodLog bookcases (10 novels each), 2
   Devilstrand armchairs, and 2 lamps. Tier 5 adds a MegascreenTelevision and 10
   Devilstrand armchairs in two rows facing it, plus 4 lamps. All 20 Devilstrand
   armchairs cost 110 Devilstrand each and require a level-20 Master Craftsman.
10. **The crew is 4 regular engineers plus up to 6 Master Craftsmen.** The plan
    said 4 engineers (`Empire_Common_Laborer`, Construction ≥ 10). The code keeps
    those 4, and additionally dispatches **6 level-20 Master Craftsmen** (major
    Construction passion, titled "master craftsman") whenever the plan contains
    pending Master Craftsman steps; they are replaced while such steps remain
    (bounded by `MaxCrewDispatches = 4`). Disassembly uses 6 regular engineers.
    Engineer generation must not call `SetFaction` on an item def such as the
    charter; the charter is dropped/refunded without a faction.
11. **Engineers follow a daily schedule and use colony facilities.** The plan
    assumed round-the-clock vanilla work. `JobGiver_ImperialCivicConstruct` only
    assigns construction/hauling when `Map.skyManager.CurSkyGlow >= 0.5`
    (`IsDaylightForWork`). The civic duty node also includes:
    - `JobGiver_ImperialCivicGetFood`: eat colony food (including reachable Nutrient
      Paste Dispensers), sitting at colony dining tables; no spawned survival meals
      are given to the crew;
    - `JobGiver_ImperialCivicSleep`: sleep when tired or during off-hours below the
      night threshold, using an Excellent/Masterwork luxury bedroll
      (Synthread/Devilstrand/Hyperweave) unrolled on open interior Civic Center
      floor tiles, packing it up on departure/cancel;
    - `JobGiver_ImperialCivicRelax`: off-hours relax at colony gather spots,
      preferring dining tables;
    - `JobGiver_SeekSafeTemperature` and `AddFleeToil => true` so raids and weather
      are handled naturally.
12. **Vanilla work values are resolved at runtime.** `ResolveVanillaWorkToBuild`
    reads `StatDefOf.WorkToBuild` from the real `ThingDef`/`TerrainDef` with the
    planned stuff, falling back to the constants in `ImperialCivicConstants` for
    pure unit tests. No artificial WorkToBuild or ConstructionSpeed multiplier is
    applied; the Master Craftsmen are simply naturally faster through their level
    and passion.
13. **Cancellation/refund is only offered before the first tier completes.** Once
    Tier 1 is commissioned (`builtUpToTier > 0`), the Cancel & Refund gizmo is not
    shown; removal is handled by the reclamation flow instead. Before that point,
    cancelling refunds a fresh charter at the site, cleans up tracked supplies, and
    packs up engineer bedrolls. Cancelling after construction has started still
    requires a confirmation dialog.
14. **Zero-pollution reclamation and buyout were added.** When a player settlement
    with built Civic Center content reaches 0 polluted cells, the Empire offers
    `Dialog_ImperialCivicReclamation`: pay **25,000 silver**, pay the gold
    equivalent (2,500 gold at vanilla market value 10), or a combined silver+gold
    payment to keep the compound, or accept Imperial disassembly. Disassembly runs
    in reverse phase order (Furniture → Roof → Structure → Conduit → Floor) with
    `ComputeDisassemblyWork` and the 6-engineer crew. The map component persists
    compound origin, rotation, colonist count, highest built tier, and reclamation
    status.
15. **Roof handling needs guards during construction/disassembly.** Disassembly
    clears any `Area_BuildRoof` over the footprint, reopens completed roof steps if
    roof reappears, and clears stray constructed roofs near removed walls to avoid
    collapsed-roof surprises. Roof steps at enclosed wall intersections may need a
    diagonal approach cell (`TryFindRoofApproachCell`).
16. **God Mode tooling exists.** In dev mode the charter offers "Place Civic Center
    (All Tiers - Dev)" to target Tier 5 immediately, and a commissioned site offers
    "Expand All Remaining Tiers (Dev)".
17. **The Pollution HUD tracks Civic Center reachability.** `PollutionHudMapComponent`
    shows a light-blue `Civic Center: shipped / threshold (%)` readout when the
    grant is within reach from shipped, in-transit, buffered, spawned, and
    remaining ground-pollution packs, and the charter/site/terminal have matching
    inspect strings.
18. **Exact material totals are tested, not guessed.** Full five-tier plan totals
    are currently: Cloth 130, Devilstrand 2,200, Wood 95, Components 25, plus the
    per-step Steel sum. Any layout edit must update `ImperialCivicRulesTests.cs`.
19. **Terminal departure visuals must use a plain Skyfaller.** The dispatch
    terminal's departure pod originally triggered `FlyShipLeaving.LeaveMap` with
    group ID -1; it now uses the plain `PoluxKeeper_ImperialDropPodLeaving`
    Skyfaller def. This is adjacent to the grant flow and should remain separate
    from the charter drop logic.

---

## Milestone Formula (`ImperialCivicRules.cs`)

For map area $A$, tier percentage $P$ (15/22/30/50/66), and cells per wastepack
$C = 6$:

$$\text{EffectiveArea} = \min(A,\; 62{,}500)$$
$$\text{TierCells} = \left\lceil \frac{\text{EffectiveArea} \cdot P}{100} \right\rceil,
\qquad \text{ThresholdPacks} = \left\lceil \frac{\text{TierCells}}{C} \right\rceil$$

`ComputeUnlockedTier(shippedPacks, mapArea)` walks tiers 1→5 until the next
threshold is not met. `GetNextTier` turns the unlocked tier into the next
purchasable/expandable tier (or `None` after Tier 5).

| Map Size | Tier 1 (15%) | Tier 2 (22%) | Tier 3 (30%) | Tier 4 (50%) | Tier 5 (66%) |
| --- | ---: | ---: | ---: | ---: | ---: |
| 150×150 | 563 | 825 | 1,125 | 1,875 | 2,475 |
| 200×200 | 1,000 | 1,467 | 2,000 | 3,334 | 4,400 |
| 250×250 | **1,563** | **2,292** | **3,125** | **5,209** | **6,875** |
| 275×275+ | 1,563 (cap) | 2,292 (cap) | 3,125 (cap) | 5,209 (cap) | 6,875 (cap) |

Thresholds are awarded in `ImperialLogisticsWorldComponent.TryDeliverShipment` via
`RecordOriginPacksDelivered`, only when an Imperial shipment is actually delivered
(not cancelled or still in transit). The first threshold sets `charterAwarded`
and drop-pods the charter; the same cumulative counter later drives automatic
tier expansion on the commissioned site.

---

## Compound Geometry & Tier Layout

Unrotated layout uses relative anchor `(2, 2)` as the site marker cell. The
permanent footprint reserves all five tiers plus the outdoor generator at
placement time.

- **South wing** `z = 0..9` (interior `z = 1..8`):
  - Mess Hall `x = 0..dividingWallX`
  - Game Room `x = recOffset..buildingWidth-1`
- **North wing** `z = 10..18` (interior `z = 10..17`):
  - Library `x = northMinX..dividingWallX` (always 6×8 interior; `northMinX = dividingWallX - 7`)
  - Movie Room `x = recOffset..buildingWidth-1`
- **Outdoor generator**: `ToxifierGenerator` 2×2 at `x = -2..-1, z = 4..5`,
  flush against the Mess Hall west wall, unroofed in every tier.

Scaling variables (`1 / 2 / 3` table columns):

| Quantity | 1 table | 2 tables | 3 tables |
| --- | ---: | ---: | ---: |
| `TargetSeats` | 8 | 16 | 24 |
| `messInteriorWidth` | 6 | 11 | 16 |
| `dividingWallX` | 7 | 12 | 17 |
| `recOffset` | 8 | 13 | 18 |
| `buildingWidth` | 20 | 25 | 30 |
| `northMinX` | 0 | 5 | 10 |
| `libOffset` | 1 | 6 | 11 |
| `messDoorX` | 3 | 6 | 8 |
| `recDoorX` / `movieDoorX` | 12 | 17 | 22 |
| `libDoorX` | 4 | 9 | 14 |

Schematic (one-table width):

```
        north exterior wall z=18
  +----------------+------------------+
  |   Library      |   Movie Room     |  z=10..17 interior
  |   (6x8)        |   (11x8)         |
  +----+-----------+--+---------------+
  |    | shared door / wall openings |  z=9 (mostly wall + conduit)
  |  Mess Hall     |   Game Room      |  z=1..8 interior
  |  (6x8, or      |   (11x8)         |
  |   11/16 wide)  |                  |
  +----------------+------------------+  z=0 south wall (exterior doors)
  [Toxifier 2x2] flush outside west wall at z=4..5
```

Rooms are width-scaled only in the Mess Hall / south wing; the Library remains
6×8 and the Game Room/Movie Room stay 11×8. Door count across the full plan is 6:
Mess exterior, Game exterior, Mess↔Game shared, Mess↔Library shared,
Library↔Movie shared, and Game↔Movie shared.

### Key layout invariants

- Every roofed cell is within 6 tiles of a wall (roof support holds with no
  columns).
- `BilliardsTable` (2×3) has a completely clear 1-tile standable perimeter.
- `PokerTable` (2×2) has 8 adjacent Devilstrand armchairs facing inward.
- `HorseshoesPin` has a 3-tile-wide, 5-tile-long clear interior throwing lane.
- `MegascreenTelevision` (3×1) is roofed and orthogonally adjacent to a conduit.
- Every `WallLamp` faces a wall that also has a `HiddenConduit` cell.
- The cumulative `HiddenConduit` network is one connected component, touches the
  `ToxifierGenerator`, and never duplicates conduit cells across tier deltas.
- `ToxifierGenerator` cells are never roofed.
- No structure/furniture overlaps another step, and no step overlaps the site
  anchor `(0, 0)` in plan-relative coordinates (the actual marker sits at `(2, 2)`).

### Tier contents & material model

- **Tier 1 — Mess Hall**: MetalTile floor + doorway floor (7 steel per tile),
  Steel perimeter/dividing walls (5 steel, Work 135), Steel exterior door (25
  steel, Work 850), constructed roof cells, `Table2x2c` (50 steel) or
  `Table2x4c` (95 steel), Steel `DiningChair`s (45 steel each, full table
  capacity).
- **Tier 2 — Toxifier & Lighting**: HiddenConduit along west wall (`x=0, z=0..9`),
  north wall (`z=9`) and south wall (`z=0`) of the Mess Hall (2 steel each, Work
  280); WallLamps on north (`z=8`) and south (`z=1`) interior walls (15 steel each,
  Work 330); `ToxifierGenerator` (125 steel + 3 components, Work 8,000).
- **Tier 3 — Library**: 6×8 MetalTile floor, west/north conduit runs connecting to
  the Mess spine, shared door from the Mess Hall, walls/roof, 2 WoodLog `Bookcase`s
  (20 wood each, Work 500, stocked with up to 10 pure-fiction `Novel`s), 2
  Devilstrand `Armchair`s (110 Devilstrand each, requires Master Craftsman), 2
  WallLamps.
- **Tier 4 — Game Room**: 11×8 MetalTile floor, north/south conduit runs,
  shared door and exterior door, walls/roof, `BilliardsTable` (80 steel + 80 cloth
  + 30 wood), `PokerTable` (50 steel + 50 cloth + 25 wood), 8 Devilstrand
  `Armchair`s (110 each, Master Craftsman), `HorseshoesPin` (10 steel), 4
  WallLamps.
- **Tier 5 — Movie Room**: 11×8 MetalTile floor, north conduit run, shared doors
  to Library and Game Room, walls/roof, `MegascreenTelevision` (260 steel + 22
  components, Work 80,000, Master Craftsman), 10 Devilstrand `Armchair`s (110
  each, Master Craftsman), 4 WallLamps.

Build order is `Floor (0) → Conduit (1) → Structure (2) → Roof (3) → Furniture (4)`;
each step uses vanilla `WorkToBuild`/terrain work and natural pawn ConstructionSpeed.
Quality on items with `CompQuality` is rolled from the completing worker's
Construction skill.

---

## Lifecycle Flow

```mermaid
flowchart TD
    A["Imperial Shipment Delivered\n(TryDeliverShipment)"] --> B["Credit Origin Settlement\ncumulativeShippedPacks += placed"]
    B --> C{"packs >= Tier 1 threshold\nAND !charterAwarded?"}
    C -- No --> Z["Done"]
    C -- Yes --> D["charterAwarded = true"]
    D --> E["Drop-Pod Civic Charter Marker near Terminal\n+ Positive Letter + paused celebratory dialog"]
    E --> F["Player clicks 'Place Civic Center'\n(reserves all 5 tiers; Q/E/R 4-way rotation)"]
    F --> G["Valid placement: in bounds, unfogged, unroofed,\nHeavy-only structure/generator, no blocking buildings"]
    G --> H["Consume Charter,\nspawn Building_ImperialCivicSite at (loc, rot)"]
    H --> I{"Site footprint clear?"}
    I -- No --> J["state = AwaitingSiteClear\n colonists get Cut/Haul/Deconstruct/Uninstall/Mine orders"]
    J --> K["Once clear -> AwaitingSupplies"]
    I -- Yes --> K
    K --> L["Drop-pod exact materials\n(Steel, Cloth, Devilstrand, Wood, Components; forbidden)"]
    K --> M["Drop-pod 4 engineers + up to 6 Master Craftsmen\n(LordJob_ImperialCivicConstruction)"]
    L --> N["Engineers haul supplies, then build unlocked tier(s)\nat vanilla work rates, daylight only"]
    M --> N
    N --> O["Tier completes -> state = Commissioned\nletter; site persists unless Tier 5"]
    O --> P{"More packs shipped unlock next tier?"}
    P -- Yes --> Q["BeginTierExpansion(nextTier)\nclear only cells that actually block new steps"]
    Q --> N
    P -- No --> R["When map pollution reaches 0%\nReclamation offer: pay 25,000 silver / 2,500 gold\n(combined allowed) to keep, or Imperial disassembly"]
    R --> S["Disassembly reverse phase order\n6 engineers; then record cleared"]
```

When the origin settlement's map is unloaded at delivery time, the world component
ticks and drops the charter as soon as that origin map is loaded and eligible
(service operational, player-owned settlement).

---

## Architecture (Actual Implementation)

### Pure rules and planner — `Source/ImperialCivicRules.cs`

No Verse/RimWorld references; compiled directly into the test project.

- `CivicTier` enum (None, MessHall, PowerAndLighting, Library, GameRoom, MovieRoom)
  and `CivicReclamationStatus` enum (None, OfferPending, PaidToKeep, Disassembling,
  Disassembled).
- `ImperialCivicConstants`: tier percentages, reference map area 62,500, max
  wastepack cap 1,563 (Tier 1), 6 cells/wastepack, seats 4..24, crew sizes
  (4 engineers, 6 Master Craftsmen, 6 disassembly engineers), skill floors 10/20,
  dispatch/retry bounds, buyout 25,000 silver / default gold value 10, schedule
  thresholds, luxury bedroll fabrics, fallback vanilla work values.
- `CivicBuildPhase`, `CivicBlueprintStep` (relative cell, phase, def, stuff,
  rotation, size, per-material costs including Devilstrand, work, roofed flag,
  `RequiresMasterCraftsman`, `Tier`), `CivicCompoundPlan` (steps, footprint cells,
  heavy-affordance cells, totals).
- `ImperialCivicRules`: tier thresholds/unlocks, dining seat rounding, HUD
  reachability, daylight/eat/sleep/bedroll rules, site-clearance rules
  (`IsSiteClearForImperialArrival`, `BuildingDefBlocksSiteClear`,
  `StepRequiresClearingExisting`, roof/door/conduit exceptions), attachment slide
  candidates, gold/combined buyout math, reclamation trigger, disassembly work.
- `ImperialCivicLayoutPlanner.BuildPlan(colonists, rotationSteps90, minTier,
  maxTier)` builds the rotated, tier-filtered step list; helpers `RotateCell`,
  `ComputeRimWorldCenterForRect`, `GetOccupiedCells`, `CardinalOffset`.

### Charter, site, crew, and work givers — `Source/ImperialCivicConstruction.cs`

- `Thing_ImperialCivicCharter`: inspect shows the colony's current seating target;
  gizmos start placement (normal target = currently unlocked tier, minimum Tier 1)
  and in God Mode "Place Civic Center (All Tiers - Dev)".
- `Designator_PlaceImperialCivicCompound`: caches preview per colonist count /
  rotation / target tier; draws footprint field edges plus ghost previews of
  structural/furniture steps; validates bounds, no-build edge, fog, roofed cells,
  Heavy for wall/door/generator cells and Light otherwise, and existing
  buildings/blueprints/frames ignoring HiddenConduit.
- `Building_ImperialCivicSite : Building, IThingHolder`: serializes state,
  rotation, tier fields, counters, required/delivered materials (including
  Devilstrand), steps, material container, tracked supplies, engineers, master
  craftsman, deployed bedrolls. States include Requested, AwaitingSiteClear,
  AwaitingSupplies, UnderConstruction, Commissioned, Blocked, FailedRecoverable,
  Disassembling, Cancelled.
  - `InitializeSite` loads the requested tier range and records the compound in
    the reclamation map component; chooses AwaitingSiteClear vs AwaitingSupplies.
  - `TickRare` handles clear checks/orders, supply/crew dispatch with retry limits,
    missing-material resupply, master craftsman replacement, expansion on
    Commissioned, roof cleanup and disassembly, hostile-service `Blocked`.
  - Engineers claim steps with expiring claims so the crew works in parallel;
    `CompleteStep` spawns real vanilla terrain/roof/things owned by the player,
    stocks bookcases with novels, resolves attachment support by sliding, and rolls
    quality from the worker.
  - `CompleteCompound` clears leftover supplies, packs bedrolls, updates
    reclamation, and either expands-later (sends tier-complete letter) or destroys
    the site at Tier 5.
  - Completion/cancel protection: site def is standable, 1×1, `tickerType=Rare`,
    `useHitPoints=false`, `isTargetable=false`, `canBeDamagedByAttacks=false`,
    `leaveResourcesWhenKilled=false`; cancel gizmo appears only before
    `builtUpToTier > 0`, confirms if construction started, refunds the charter.
  - Inspect text shows state, active tier, clearance counts, phase/materials
    (Steel, Cloth, Devilstrand, Wood, Components), and work completion percent.
  - Retry gizmo appears for `Blocked` / `FailedRecoverable`.
- `LordJob_ImperialCivicConstruction` (`AddFleeToil = true`),
  `LordToil_ImperialCivicConstruct`, `JobGiver_ImperialCivicConstruct` (daylight
  gate, haul or build/disassemble claim), and QoL givers
  `JobGiver_ImperialCivicGetFood`, `JobGiver_ImperialCivicSleep`,
  `JobGiver_ImperialCivicRelax`.
- Job drivers/defs: `PoluxKeeper_ImperialCivicHaul`,
  `PoluxKeeper_ImperialCivicBuildStep`, `PoluxKeeper_ImperialCivicDisassembleStep`,
  `PoluxKeeper_ImperialCivicDeployBedroll`.
- `WorkGiver_ClearImperialCivicSite` (Hauling, priority 55) and
  `WorkGiver_CutPlantsImperialCivicSite` (PlantCutting, priority 55).

### Reclamation & buyout — `Source/ImperialCivicReclamation.cs`

- `ImperialCivicReclamationMapComponent`: persists compound origin/rotation/colonist
  count/highest tier/reclamation status; syncs from an existing site after legacy
  saves; every 60 ticks checks for 0 polluted cells on a player settlement with built
  compound content and opens the offer.
- `Dialog_ImperialCivicReclamation`: shows costs and supports Silver, Gold, or
  combined payment to keep, or accepting disassembly. Currency is counted from
  spawned, unfogged map stacks and consumed from those stacks.
- `AcceptDisassembly`: finds or recreates the site at the recorded origin, calls
  `BeginDisassembly`, sends a letter.

### Power safety — `Source/CivicPowerConnectGuard.cs`

Harmony prefix registered from `PoluxKeeper.cs` to skip power connection for
orphaned wall attachments, preventing the map-update null-ref black-map failure.

### World/terminal/HUD integration

- `Source/ImperialLogisticsWorldComponent.cs`: `ImperialCivicProgressRecord`
  (`settlementId`, `cumulativeShippedPacks`, `charterAwarded`, `charterDropped`)
  serialized in `civicGrants`; `RecordOriginPacksDelivered`,
  `TryDropCivicCharter` (DropPodUtility drop near Dispatch Terminal or trade drop
  spot, PositiveEvent letter + paused `Dialog_MessageBox`), pending-drop retry in
  `WorldComponentTick`; getters `GetCivicProgress`, `GetCivicThresholdForMap`,
  `GetCivicUnlockedTierForMap`.
- `Source/Building_ImperialDispatchTerminal.cs`: inspect shows next tier name,
  shipped / threshold packs, or all-tiers-unlocked.
- `Source/PollutionHudMapComponent.cs` + rules: light-blue Civic Center progress
  readout when reachable; cached/throttled (30 ticks) to avoid OnGUI cost.

### Defs, work givers, localization, tests

- `PoluxKeeper/Defs/ThingDefs/Buildings_ImperialLogistics.xml`:
  `PoluxKeeper_ImperialCivicCharter` (item, MaxHP 300, non-flammable,
  non-deteriorating, fallback description should be kept in sync with the 5-tier
  behavior) and `PoluxKeeper_ImperialCivicSite` (1×1 site controller, Rare ticker,
  untargetable, no hit points).
- `PoluxKeeper/Defs/WorkGiverDefs/WorkGivers_ImperialLogistics.xml`: clear-items
  and cut-plants civic work givers.
- `PoluxKeeper/Defs/DutyDefs/Duties_ImperialLogistics.xml`:
  `PoluxKeeper_ImperialCivicConstruct` duty with SeekSafeTemperature, GetFood,
  Sleep, Construct, Relax, WanderNearDutyLocation.
- `PoluxKeeper/Defs/JobDefs/Jobs_ImperialLogistics.xml`: civic haul, build,
  disassemble, deploy-bedroll jobs.
- `PoluxKeeper/Defs/ShuttleSkyfallers_ImperialLogistics.xml`: plain
  `PoluxKeeper_ImperialDropPodLeaving` Skyfaller for terminal departures.
- `PoluxKeeper/Languages/English/Keyed/ImperialLogistics.xml`: tier names, grant
  dialog/letter, terminal/site/charter inspect, placement rejection, clearing
  messages, reclamation/buyout strings. Keep argument counts aligned with
  `Translate(...)` call sites.
- `Tests/ImperialCivicRulesTests.cs` (registered in `Tests/AttractorFlow.Tests.csproj`
  and `Tests/Program.cs`).

---

## Verification Plan (Current)

### Automated

Run:

```bash
dotnet run --project Tests/AttractorFlow.Tests.csproj
./build.sh
```

`ImperialCivicRulesTests.cs` covers:

1. Tier threshold math for 150×150, 200×200, 250×250, and capped 275×275 / 325×325
   maps, plus `ComputeUnlockedTier` and `GetNextTier` boundaries.
2. Dining seat rounding: 1, 4, 8, 9, 10, 16, 17, 20, 30, 33, 100 colonists →
   4/4/4/8/8/8/16/16/16/24/24.
3. Full five-tier plan invariants across 1/2/3-table builds and all four rotations:
   roof support within 6 tiles, no structure/furniture/generator overlap, site
   anchor `(0,0)` (relative to anchor) is open roofed floor, Billiards clear ring,
   8 inward poker armchairs, 10 TV-facing movie armchairs in watch zone, Library
   bookcases on roofed floor, TV adjacent to conduit, horseshoes lane clear, lamps
   face wall+conduit, Toxifier unroofed and adjacent to a single connected conduit
   component, exact material totals and counts (6 doors, 20 Devilstrand armchairs,
   2 bookcases, lamp count formula).
4. Tier-by-tier delta assertions: every step carries its owning tier; Tier 1 has no
   conduits/Master Craftsman steps and one exterior door; Tier 2 adds conduits and
   the 2×2 Toxifier; Tier 3 adds one shared door and 2 master armchairs; Tier 4
   adds two doors and 8 master armchairs; Tier 5 adds two shared doors and 11 master
   steps; cumulative conduits stay connected with no duplicates.
5. Site-clearance rules (`IsSiteClearForImperialArrival`,
   `BuildingDefBlocksSiteClear`, `StepRequiresClearingExisting`) including
   HiddenConduit / door-over-wall expansion exceptions.
6. Gold/combined buyout math, disassembly work by phase, and lamp attachment slide
   helper behavior.

### Manual

1. Load Biotech + Royalty with non-hostile Empire, a polluted temp camp, and an
   Imperial Dispatch Terminal shipping wastepacks.
2. Verify terminal inspect shows the next tier's `shipped / threshold` progress and
   the HUD shows light-blue Civic Center progress when within reach.
3. Hit Tier 1 threshold; verify letter, paused celebratory dialog, and charter drop
   near the terminal. Verify charter gizmo and inspect seating target.
4. Place over a clogged site: verify full 5-tier footprint reservation (including
   future north wing and west-side generator), Q/E/R rotation, ghost preview, and
   placement rejection validations. Verify site enters AwaitingSiteClear with live
   plant/item/structure counts and colonists issue cut/haul/deconstruct/uninstall/
   mine/cancel orders.
5. Verify no supplies/crew arrive until clear, then forbidden Steel/Cloth/
   Devilstrand/Wood/Components and the engineer + Master Craftsman crew drop-pod.
6. Watch daylight-only work, colony food/dining use, overnight luxury bedrolls on
   interior floor tiles, vanilla work rates, roof approach near enclosed walls, and
   wall-lamp attachment/lighting with no black-map recurrence.
7. Complete Tier 1; verify cancel gizmo disappears, tier-complete letter shows the
   next tier threshold, and shipping more packs auto-starts expansion. Exercise
   expansion over existing hidden conduits/walls and verify only genuinely blocking
   things are designated for clearing.
8. Verify Library, Game Room, and Movie Room contents, stocked novels, 8+2+10
   Devilstrand armchairs, functional billiards/poker/horseshoes/TV spots, and
   connected lighting.
9. Reach 0 polluted cells with built compound: verify reclamation dialog, test
   silver / gold / combined keep payment, and test disassembly (reverse phases,
   6-engineer crew, roof/BuildRoof guards, final map component state).
10. Save/reload mid-clearance, mid-build, mid-expansion, and mid-disassembly.
