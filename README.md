# PoluxKeeper

A RimWorld 1.6 and 1.7 planetary restoration and pollution-logistics mod built around
Polux trees, the Polux Terraformer, Toxic Rain, the Toxic Rain Attractor, and
Empire-financed inter-settlement **Imperial Waste Logistics**.
Requires Biotech (and Royalty for the Toxic Rain Attractor and Imperial Waste Logistics).

Select a Polux tree to see its existing vanilla growth percentage.
While it is growing, the inspect pane also estimates the growing time remaining at
the current rate. This estimate excludes resting time and cannot predict changes
in light, temperature, or other growing conditions.

The **Find other Polux trees** gizmo selects the next Polux tree on the current map
and centers the camera on it. Repeated clicks cycle through the trees and wrap
back to the beginning.

At far zoom, optional markers can show where Polux trees are and their growth
percentage. Markers are off by default and can be toggled from the bottom-right
HUD play-settings bar (or in the mod settings); when enabled, they scale with
zoom and disappear at normal close zoom. Markers and cycling include all Polux
trees on the map, including trees under fog.

The mod reads `Plant.Growth` and patches the tree's growth time and harvest
behavior. Pollution absorption, spawning, and the rest of the tree's vanilla
behavior are unchanged. It uses vanilla components and an XML patch instead of
Harmony patches.

## Polux Keeper Terraformer

The **Polux Terraformer** is a porous mineral collar that helps a Polux tree
restore the terrain around it. Find it in the **Biotech** build menu. It costs
40 steel and 1 industrial component, and must be built directly on a Polux
tree. Only one terraformer can be placed on each tree. Construction preserves
the tree and its roots.

Fitted trees receive a teamwork bonus from nearby operational fitted trees whose
cleanup radii overlap. Each tree counts itself, up to nine participants:

| Fitted trees in the local group | Cleanup interval per tree |
| --- | --- |
| 1 | 10 in-game hours |
| 2–3 | 9 hours |
| 4–6 | 8 hours |
| 7–9 | 7 hours |

The bonus is sampled when a tree is fitted and after each successful clean;
neighbor changes apply to its next cycle. Vanilla pumps choose and clean their
own targets, without global phases or reserved tiles. With no pollution in
range, fitted pumps advance to 300 ticks remaining and wait there. Replanting
preserves the ring's remaining cooldown. Unfitted trees retain vanilla timing.

Wastepack haulers prefer eligible primed trees over nearby trees still on
cooldown. Batch planning and queued stops use the live pump timer, falling back
to cooling trees when no primed destination is deliverable.

Whenever the tree absorbs one unit of ground pollution, the terraformer spreads
one fertilizer pack outward from its base. Each pack improves up to six
ground cells; three hits advance a cell by one stage. Soft sand progresses to
sand, stony soil, lichen-covered soil, marshy soil, regular soil, and finally
rich soil. Spread has **no maximum radius**—it flows through all connected,
passable natural ground (including existing rich soil) and radiates outward so
the closest, poorest terrain is upgraded first, with thicker bands for poorer
terrain:

| Terrain | Distance when stony soil reaches 87 tiles | Band thickness |
| --- | ---: | ---: |
| Stony soil | 87 | 30 |
| Lichen-covered soil | 57 | 20 |
| Marshy soil | 37 | 14 |
| Regular soil | 23 | 15 |
| Rich soil | 8 | 8+ (grows continuously) |

As fertilizer continues to flow, all bands march outward past 87 tiles (or
outward from the outer edge of existing rich soil) until every connected,
passable natural tile is enriched. Fertilizer does not downgrade existing
terrain, and water, floors, foundations, and mineable rock can limit the
spread. Once every connected natural tile is fully enriched, a pollution cycle
improves nothing, and the terraformer ejects its pack beside itself as
a haulable fertilizer pack instead of wasting it. This uses
`CBC_FertilizerPack` from **ChickenBatteryCage** if that mod is loaded; without
it, the virtual packs are simply lost. Select the terraformer to see how many
pollution units and fertilizer packs it has processed and ejected. If the Polux
tree is removed, the terraformer waits for a replacement rather than going
inactive.

A terraformer does not harvest its tree; harvest mature trees manually. If the
tree is removed, the harness marks a stored Polux seed for planting and the
vanilla planting job sends a grower. The same replant task appears when fire,
damage, or anything else removes the tree from a harness. The harness releases
mechanites into its 3x3 footprint that kill any growth except the Polux tree it
is fitted to, clearing adjacent sowing blockers within a day or so. Deconstruct
the harness first if you want to remove its tree permanently.

### Biome restoration

As Polux terraformers restore a surface colony's open natural ground cover, the
map's biome (and its world tile) advances automatically through climate-matched
stages (enabled by default in mod settings):

- **Arid ladder**: Extreme Desert → Desert (25% ground cover) → Arid Shrubland
  (50%) → Temperate Forest, Tropical Rainforest (≥ 24°C), or Boreal Forest
  (≤ 0°C) at 75%.
- **Cold ladder**: Ice Sheet → Tundra (25%) → Boreal Forest (or Temperate
  Forest at ≥ 10°C) at 65%.
- **Scarlands**: Advances to a temperature-matched forest at 65%.

Intermediate transitions require ground pollution at or below 50%, and forested
climax transitions require ground pollution at or below 25%. Each transition
updates the world tile's primary biome and terrain layer, nudges minimum
rainfall to match the new biome, resets wild plant spawner caches so new flora
and wildlife match the restored biome, and sends a positive event letter. Select
any Polux terraformer to see the colony's progress toward the next biome.

## Harvesting

A Polux tree takes 70 growing days to mature. Until it reaches 100% growth the
vanilla **Harvest** order is refused, and the inspect pane says so. Once it is
fully grown, harvest it normally anywhere on the map - no growing zone is needed.
Polux trees are never harvested automatically, including trees with a Polux
Terraformer. Harvesting destroys the tree without leaving a stump.

Each tree drops 0 to 3 seeds:

| Seeds | Chance |
|---|---:|
| 0 | 10% |
| 1 | 25% |
| 2 | 50% |
| 3 | 15% |

When a terraformer harvest produces at least one seed, the harness consumes one
of them to replant immediately and the rest drop normally. If the roll produces
zero seeds, the harness marks an existing seed in storage for a grower to plant.
The colony cannot sell or gift Polux seeds, but traders, including the orbital
exotic trader, still stock them.

## Pollution cleaning speed

Manual ground-pollution cleanup now scales with the cleaner's **Intellectual**
skill, **Moving** capacity, **Detoxifier bionics**, and global work speed. The
result appears in the pawn's **Info Card → Stats → Work → pollution clearing
speed** with a full breakdown. An endgame cleaner with high Intellect, boosted
Moving, and a detoxifier bionic can finish a 5,600-work cleanup cycle in
roughly a quarter of the vanilla time.

| Factor | Multiplier |
| --- | ---: |
| Base | 100% |
| Intellectual | `0.60 + 0.06 × level` (60% at level 0, 102% at level 7, 180% at level 20) |
| Moving | Linear with health capacity (100% normal, 125% with a pair of bionic legs, 150% with a pair of archotech legs) |
| Detoxifier bionic | ×150% for **any** installed detoxifier bionic; multiple detoxifier organs do not stack |
| Global work speed | ×WorkSpeedGlobal |

The detoxifier match covers Biotech's detoxifier lung and detoxifier kidney,
Royalty's **sterilizing stomach** (internally `DetoxifierStomach`), and modded
detoxifier livers, hearts, or other implants whose defName, removed item, or
label contains “Detoxifier”. The speed scaling can be turned off in the mod
settings.

### What Intellectual affects

Intellectual is broader than research. The same skill level that makes a
colonist scrub pollution faster also speeds up complex drug production,
hacking, reading, and DLC study work.

| Stat / use | Availability | What it speeds up | Formula | Level 20 |
| --- | --- | --- | --- | ---: |
| **Pollution clearing speed** | PoluxKeeper | Manual ground-pollution cleanup | `0.60 + 0.06 × level` | **180%** |
| **Drug synthesis speed** | Core | Complex drugs at a drug lab: flake, yayo, go-juice, wake-up, penoxycyline | `0.30 + 0.0875 × level` | **205%** |
| **Research speed** | Core | Research benches and scanning equipment such as ground-penetrating and long-range mineral scanners | `0.08 + 0.115 × level` | **238%** |
| **Hacking speed** | Ideology | Ancient-terminal hacking | `0.75 + 0.025 × level` | **125%** |
| **Hacking stealth** | Ideology | Hacking progress before a temporary lockout | `1.0` at level 0, `2.0` at 10, `3.5` at 20 | **350%** |
| **Reading speed** | Ideology | How quickly this person reads books | `1.00 + 0.02 × level` | **140%** |
| **Entity study rate** | Anomaly | Generating knowledge from unnatural entities | `0.08 + 0.115 × level` | **238%** |
| **Activity suppression speed** | Anomaly | Suppressing unnatural entities | Intellectual-based | — |
| **Piloting ability** | Odyssey | Piloting vehicles | `0.20 + 0.075 × level` | **170%** |

The pollution-clearing row shows the Intellectual factor alone; final cleaning
speed also multiplies Moving, the Detoxifier bonus, and global work speed.
Simple drugs such as smokeleaf joints and psychite tea use **Cooking**, not
Intellectual.

## Smart pollution cleanup

Vanilla `ClearPollution` only reserves a single tile even though each completed
job absorbs up to **6 polluted cells** within a **10-tile** radius, and its
final cleanup pass ignores other cleaners' active targets. Without coordination,
several colonists rush the same small Toxic Rain puddle and the fastest cleaner
wipes out everyone else's progress mid-scrub.

PoluxKeeper coordinates all active pollution cleaners—colonists, slaves, and
**Cleansweeper** mechanoids alike—using transient in-memory claims rebuilt
automatically on load (no save-file changes):

- **6-cell suction batch claims**: Whenever a cleaner reserves a target cell,
  the coordinator predicts and claims the up-to-6 same-room cells that job will
  absorb (prioritizing cells inside the **Pollution removal area** within 10
  tiles). Other cleaners skip those claimed cells automatically, so a 5-cell
  puddle only draws one cleaner instead of the whole colony. Right-clicking a
  covered neighbor reports that it is already covered by that cleaner's job,
  while forcing the cleaner's primary target cell still allows vanilla takeover.
- **Non-clobber completion lock**: When a faster cleaner finishes nearby, it
  cannot unpollute any cell claimed by another active cleaner, preventing
  aborted jobs and wasted walking or scrubbing ticks.
- **3×3-tile inter-cleaner spacing, decided per polluted cluster**: A cleaner's
  spacing halo is a **3×3 square** centered on the tile it is cleaning, so
  another cleaner may take any tile two or more tiles away. Within each
  connected cluster of cleanable polluted cells larger than **30** cells, halo
  tiles are deferred while the cluster still has unclaimed cells outside every
  cleaner's halo; compact clusters fall back so additional cleaners can join
  and claim their own 6-cell batches. Only polluted cells inside the removal
  area form a cluster, so pollution intentionally left inside Polux groves
  never affects spacing.

| Cleanable polluted tiles in a cluster | Inter-cleaner spacing within that cluster | 6-cell batch claims & lock |
| --- | --- | --- |
| **More than 30** | Each cleaner keeps a **3×3 tile** halo clear while unclaimed cells remain outside the halos; compact clusters fall back so more cleaners can join | Active |
| **30 or fewer** | Suspended so cleaners can finish the final pockets side-by-side | Active |

Smart pollution cleanup is enabled by default and can be toggled off in the mod
settings (**Coordinate pollution cleaners to prevent overlap and wasted work**).

## Toxic rain

Toxic rain is a weather event and incident. Each roll selects a duration of
1 to 15 whole in-game days. Every additional day raises the nominal daily
removal rate by 1/21 of a percentage point. The removal budget is the **total**
pollution pulled across all bordering world tiles combined, mapped 1:1 onto the
colony map's pollutable cells (unroofed ground first, falling back to roofed
pollutable cells only if outdoor ground is saturated). Each transfer step splits
its budget evenly across all currently polluted bordering tiles; if a tile runs
out before taking its equal share, the unspent remainder is redistributed evenly
among the remaining polluted neighbors (for example, a 15-day / 25% storm draws
4.17% from each of 6 heavily polluted neighbors, or 2% from a 2% neighbor and
4.6% from each of the other 5). The incident letter identifies the affected
colony map, and the active Toxic Rain status shows the remaining time.

| Duration (days) | Roll chance | Total removal (percentage points) | Nominal points/day |
|---:|---:|---:|---:|
| 1 | 2% | 1.00 | 1.000 |
| 2 | 6% | 2.10 | 1.048 |
| 3 | 13% | 3.29 | 1.095 |
| 4 | 10% | 4.57 | 1.143 |
| 5 | 11% | 5.95 | 1.190 |
| 6 | 11% | 7.43 | 1.238 |
| 7 | 10% | 9.00 | 1.286 |
| 8 | 9% | 10.67 | 1.333 |
| 9 | 6% | 12.43 | 1.381 |
| 10 | 5% | 14.29 | 1.429 |
| 11 | 7% | 16.24 | 1.476 |
| 12 | 3% | 18.29 | 1.524 |
| 13 | 4% | 20.43 | 1.571 |
| 14 | 2% | 22.67 | 1.619 |
| 15 | 1% | 25.00 | 1.667 |

Removal values are rounded for display. The game uses the unrounded budget.

## Toxic rain attractor

This building is added only when Royalty is enabled. Without that DLC the rest
of the mod is unchanged. The attractor is a player-built pollution controller.
It uses the weather controller artwork and draws pollution toward the colony.
One map holds one attractor. It requires the wastepack atomizer research.

For **Attract pollution**, the intensity control sets a 1–20 percentage point
outgoing budget per tile within a 25-tile radius and a run length of 1–15 days.
Transfers run on the same
staggered dump-step cadence as normal toxic rain (a random `30,000–75,000` tick
interval per step, capped at the remaining run time, plus a final slice at
completion), with each step's allowance proportional to the elapsed fraction of
the run. Each transfer step uses the pollution present before that step's moves,
so new receipts cannot move again until the next step.

Pollution moves only to adjacent tiles one step closer to the colony. Multiple
routes share one source budget. Full tiles block incoming pollution, partial
capacity limits transfers, and blocked daily allowance is not banked. Inner
tiles move first so outgoing pollution can free capacity for incoming pollution.
Other settlements are not exempt; the attractor warns about settlements in range.
This affects world-tile pollution, not simulated NPC health or diplomacy.

**Attract pollution** only migrates world-tile pollution inward and stops at the
tiles bordering the colony. It does not pollute the colony map or
start toxic rain. Once pollution sits on bordering tiles (and until they are
drained below 100%), use **Local toxic rain** or wait for natural toxic rain to
pull it off those bordering tiles onto the map.

The **Local toxic rain** action starts the ordinary toxic rain event instead of
an attracted-pollution run, and draws only from the world tiles that border the
map. The selected intensity's run length, rounded to the nearest whole day,
sets the maximum duration. Local rain uses the shortest duration in the table
whose total removal budget can clear all bordering pollution, up to that maximum.
It is disabled when none of those neighbors hold pollution.

The world-map **Attractor pollution** toggle displays a transparent red trail.
Tint strength reflects device-deposited pollution still present, not pre-existing
pollution. Hover a tinted tile for its total pollution and device contribution.
Attribution and the toggle survive saves. Moving pollution onward or cleaning
it reduces the tint; unrelated cleanup removes the attributed contribution first.

Run the dependency-free routing regression tests with
`dotnet run --project Tests/AttractorFlow.Tests.csproj`.

Setting the intensity starts charging. Spare grid generation fills the
capacitor to that intensity. The 20% setting needs 10 kW-days, so a larger
surplus fills the charge faster. Starting the action spends that charge. After
the run stops, the capacitor recharges to 2 kW-days on its own. Set the
intensity again to charge a stronger run. The grid must keep supplying the
running draw: 0.5 kW at 1%, and 10 kW at 20%. A power outage pauses charging
or operation without losing progress. Shutting the machine down ends the run;
world pollution already moved stays where it is, and the capacitor starts its
default recharge.

### Toxic rain vs. toxic rain attractor

| Aspect | Normal Toxic Rain (`ToxicRain` / `ToxicRainWeather`) | Toxic Rain Attractor (`Building_ToxicRainAttractor`) |
|---|---|---|
| **Shared transfer pipeline** | Uses `ToxicRainCycle` → `AttractorPollution.Transfer` → `ToxicRainTransferRules.DistributeBudget` → `ToxicRainTransfer.MovePollution`. | Uses `ToxicRainCycle` → `AttractorPollution.Transfer` → `AttractorFlow.Move(..., deliverToColony: false)` for world-tile migration only; never calls `ToxicRainTransfer.MovePollution`. |
| **Source tiles / radius** | **Radius `1`** — immediate bordering tiles only (`BeginNormalVisit`). | **Radius `25`** (`Building_ToxicRainAttractor.Radius`) — distant tiles (`distance >= 2`) hop inward one tile per step via `AttractorFlow.Move` and stop at the bordering (`distance == 1`) ring. |
| **Intensity & duration** | Rolls `1–15` whole days or uses the Local toxic rain selection; budgets `1–25` percentage points **total** across bordering tiles, split evenly with redistribution as tiles run dry. | Player-selected `1–20` percentage points via the intensity slider; runs for `1–15` days. Ends early once no tile at `distance >= 2` holds pollution. |
| **Step cadence** | **Staggered** across the storm on a random per-cycle interval of **`30,000–75,000` ticks** (`RollDumpIntervalTicks`), capped at remaining event time, plus a final slice at completion. | **Identical** — staggered on the same **`30,000–75,000` tick** random per-cycle interval, capped at remaining run time, plus a final slice at completion. |
| **Ground pollution** | **Direct 1:1 cell pollution** (`PollutionGrid.SetPolluted`) on distinct unpolluted cells (unroofed ground first, falling back to roofed pollutable cells once outdoor ground is saturated). | **None** — map ground is only polluted during Toxic Rain (natural, *Local toxic rain*, or *Saturation storm*). |
| **Ticking & power** | Ticks in `GameCondition_ToxicRain.GameConditionTick()` (`AdvanceNormalCycle(1)`); runs unconditionally with **no power requirement**. | Ticks in `Building_ToxicRainAttractor.TickRare()` (`250` ticks) and requires continuous grid power (`0.5 kW` per `%`, up to `10 kW`); power loss pauses progress without resetting. |
| **Weather behavior** | Forces toxic rain for the entire event duration. | Does not force weather, start toxic rain, or pollute the map. |
| **World side effects & ledger** | Pulls directly off distance-1 tiles onto the map; all removals are recorded in `PlanetRestoration` and `RestorationMapComponent` (and clear any `AttractorDeposit` on those neighbors). | Shifts pollution inward across `distance >= 2` tiles into neighboring closer tiles up to the distance-1 ring (which can contaminate intervening settlements and updates `AttractorPollution.deposits` for the world overlay). Each tile's net reduction from a transfer is recorded in `PlanetRestoration` and `RestorationMapComponent`, so distant tiles the attractor cleans appear in the cleanup ledger too; `deposits` remains the per-tile overlay attribution. |

## Imperial Waste Logistics

When **both Biotech and Royalty** are active, the Empire can finance and operate an
inter-settlement toxic wastepack shipping network between your colonies. Without
Royalty, the Biotech-only features of PoluxKeeper continue to load and operate unchanged.

The core rule is simple: **the Empire supplies the materials, engineers, freight
vehicles, and fuel; the player maintains the Polux groves and processing hubs.**
Wastepacks remain real physical items at both origin and destination—nothing is
auto-deleted, atomized, or duplicated, and shipping does not interfere with
`ToxicRainCycle`, `AttractorPollution`, `PlanetRestoration`, or the Polux Terraformer.

### Buildings and eligibility

Both charters appear in the **Biotech** Architect tab as temporary **Imperial
Construction Markers** (zero player resource cost):

- **Imperial Waste Dispatch Terminal** (`PoluxKeeper_ImperialDispatchTerminal`)
  - **Request eligibility**: Biotech + Royalty active, active non-hostile Empire with
    **at least +50 goodwill**, active player settlement map, **strictly more than 50%
    ground pollution** (`map.pollutionGrid.TotalPollution / map.Area > 0.5`, matching
    `poluxgrove-stats`; e.g., 31,251 of 62,500 cells on a 250×250 map, not world-tile
    pollution), and at most one Imperial logistics facility/marker per map.
  - **After commissioning**: Cleaning the map below 50% or goodwill dipping from +50 to
    +49 does **not** destroy or revoke the terminal. Only active Empire hostility (or a
    missing/defeated Empire) safely suspends service until relations recover.
- **Imperial Waste Receiving Beacon** (`PoluxKeeper_ImperialReceivingBeacon`)
  - **Request eligibility**: Biotech + Royalty active, active non-hostile Empire with
    **at least +50 goodwill**, active player settlement map with at least 50 clear
    unroofed cells in its 15×15 unloading zone, and at most one Imperial logistics
    facility/marker per map.
  - **No pollution requirement**: Clean 0%-polluted Polux groves are ideal receiving hubs.
  - Each settlement takes a single role (Dispatch **or** Receiving) to prevent automatic
    cyclic re-export loops.

### Empire-funded physical construction

Placing either charter creates an **Imperial Construction Marker** reserving the site
at zero player cost (`Requested` → `AwaitingSupplies` → `UnderConstruction` →
`Commissioned`). The Empire drops the required steel and components via drop pods
(marked forbidden to colonists) and dispatches two Imperial engineers
(`Empire_Common_Laborer`) who physically haul the materials to the marker, construct
the installation, commission it, and depart the map.

- Commissioned facilities use player faction ownership with an explicit Imperial
  provenance flag so colonists can haul to them and players can configure gizmos
  without triggering faction hostility; deconstructing or canceling yields **zero
  salvage** and cleans up unused Imperial supplies to prevent resource farming.
- If supplies are destroyed or engineers are lost, bounded Imperial resupply and crew
  replacement recover the project automatically; if limits are reached, the marker
  enters `FailedRecoverable` with **Retry Imperial charter** and **Cancel Imperial
  charter** gizmos.

### Automated waste-only shipping and backpressure

- **Wastepacks only**: Colonists automatically load toxic wastepacks into the dispatch
  terminal's 500-pack buffer using the standard **Hauling** work type. All non-wastepack
  items are rejected.
- **One-time destination assignment**: Click **Select destination** to pick any other
  player settlement with a commissioned **Imperial Waste Receiving Beacon** on the world
  map. The destination persists across shipments and save/reload and is revalidated
  before every launch.
- **Batch size (250–500 packs)**: Configure the automatic launch threshold anywhere in
  `250–500` (default `500`), or use **Launch eligible shipment** manually (always
  enforcing the `250` minimum). Batches below 250 never depart; buffers above 500 ship
  500 and keep the remainder buffered.
- **Planet-wide Empire-funded flights**: No player chemfuel, steel, or component upkeep,
  and no 70-tile vanilla shuttle cap. In-transit shipments appear on the world map as
  **Imperial Waste Freight** objects with persistent exactly-once accounting.
- **Receiving zone and backpressure**: Each Receiving Beacon reserves a 15×15 unloading
  zone (up to 224 cells / 1,120 wastepacks) with a configurable acceptance limit
  (default `1,000`). In-transit reservations prevent simultaneous origins from
  overbooking one hub. If a destination becomes full, blocked, paused, unloaded, or
  destroyed during flight, the shipment enters a visible **Holding** state with no
  cargo loss or duplication and can be retried automatically or manually rerouted to
  another commissioned beacon.

### Passenger shuttles

At either commissioned facility, use **Call passenger shuttle**. A separate shuttle
lands nearby and is selected automatically. Calling again selects the shuttle already
on the map. On the shuttle, use **Set to load** to choose free colonists and
tame animals with an **Allowed area** selector. Pen animals, wild animals, and
cargo are not passengers. Once everyone has boarded, use **Launch passenger shuttle**
and choose any other loaded, player-owned map with a commissioned Dispatch Terminal
or Receiving Beacon. The facilities can be the same type or different types. Both
ends need clear, unroofed space for a 5×3 shuttle. There is no passenger mass limit.
The shuttle lands at the destination and unloads automatically. The vessel
descends onto the pad when called and lifts off when launched or dismissed. Use
**Dismiss empty shuttle** to free up its landing space when you don't need a
return flight.

Passenger flights are Empire-funded and do not need a freight route, a wastepack
batch, or room in the receiving zone. If the destination becomes unavailable
mid-flight, the shuttle holds and retries. Select it on the world map to choose
an emergency landing at another loaded, player-owned map.

## Cleanup record

The **Cleanup Record** tab (and the green shading on the world-map **Attractor
pollution** overlay) tracks cumulative pollution removed across the planet,
expressed as fractions of a full world tile. Totals only grow and survive
abandoning a colony.

What counts toward each tile's total depends on whether that map has reached
**0% ground pollution** yet:

| Source | Polluted map (before first 0%) | Clean map (after reaching 0%, or started clean) |
| --- | --- | --- |
| **Polux tree** (`pumpsPerWastepack == 0`) | Counted on the destroying map | Counted on the destroying map |
| **Wastepack atomizer** (`CompAtomizer.DoAtomize`) | Counted on the destroying map (6 cells/pack) | Counted on the destroying map (6 cells/pack) |
| **Toxic rain & attractor draw-down** | Counted on the reduced world tile | Counted on the reduced world tile |
| **Bagging ground pollution** (`ClearPollution` / Pollution Pump) | Counted on the source map | Not counted |

- **Initial cleanup of a polluted colony**: Bagging ground pollution credits the
  source map while you clear it toward 0%, even if the resulting wastepacks are
  shipped off-map via Imperial Waste Logistics or caravans. Any packs destroyed
  locally before the map hits 0% also credit the destroying map.
- **Once a map hits 0% ground pollution** (or on maps that start at 0%, such as
  a clean Polux grove): Bagging is no longer credited on that map. From that
  point on, only actual pollution destruction—Polux trees, wastepack atomizers,
  and toxic rain draw-down—credits the map that destroys it, including wastepacks
  from dump quests, mechanoids, toxic generators, and inter-settlement shipments.

## Translations

These languages are fully translated:

- Arabic
- Chinese (Simplified)
- Chinese (Traditional)
- French
- Hindi
- Portuguese (European)
- Portuguese (Brazilian)
- Spanish (Castilian)
- Spanish (Latin American)

These languages still need a full translation:

- Catalan
- Czech
- Danish
- Dutch
- Estonian
- Finnish
- German
- Greek
- Hungarian
- Italian
- Japanese
- Korean
- Norwegian
- Polish
- Romanian
- Russian
- Slovak
- Swedish
- Turkish
- Ukrainian
- Vietnamese

## Build and install

The C# project remains in `Source/`. The 1.6 configuration targets .NET Framework
4.8; the 1.7 configuration targets .NET 10. Building requires a .NET SDK, the
managed assemblies from a RimWorld 1.6 installation, and the RimWorld 1.7
installation at `/rimworld/1.7-steam`. Run `./build.sh` from this repository's
root. The default game installation is `/rimworld/1.6`.

```sh
./build.sh
# Run all dependency-free regression tests (AttractorFlow, FertilizerMath, Imperial Waste Logistics):
dotnet run --project Tests/AttractorFlow.Tests.csproj
# Use a different RimWorld installation:
RimWorldInstall=/path/to/RimWorld ./build.sh
# Build and copy the mod into that installation's Mods directory:
./build.sh /path/to/RimWorld
# Package the built mod:
./release.sh /tmp/PoluxKeeper-1.0.0.zip
```

These paths assume the Linux game layout. RimWorld 1.6 uses
`RimWorldLinux_Data/Managed`; RimWorld 1.7 keeps its assemblies in the install
root.

`./build.sh` writes `PoluxKeeper.dll` to
`/rimworld/1.6/Mods/PoluxKeeper/1.6/Assemblies/` and
`/rimworld/1.6/Mods/PoluxKeeper/1.7/Assemblies/`, then copies that installed pack
to `/rimworld/1.7-steam/Mods/PoluxKeeper`. The assembly is not stored in this
repository. Enable the mod after Biotech, and restart RimWorld after building or
updating the assembly.

## In-game verification

1. Load a Biotech map with several Polux trees at different growth percentages.
2. Select each tree and compare the inspect percentage with its vanilla growth
   value in developer tools.
3. Repeatedly click **Find other Polux trees**. Confirm one tree is selected at a
   time, the camera follows it, and the cycle wraps. Repeat with a single tree.
4. Zoom out and back in. Confirm distant markers remain readable, show the right
   percentages, and disappear at close zoom.
5. Save and reload, switch maps, and remove or plant a tree. Confirm the markers
   and cycling reflect the current map's trees.
6. Try the Harvest order on an immature tree and confirm it is refused. On a fully
   grown tree, confirm Harvest is available outside any growing zone, destroys the
   tree without a stump, and drops 0 to 3 seeds.
7. Fit a Polux Terraformer and confirm growers do not harvest the tree
   automatically. Manually harvest it and confirm the harness replants with a
   harvested seed or marks a stored seed for planting when the roll is zero.
8. Plant a shrub or leave a stump in the harness footprint and confirm the mechanites
   kill it within roughly a day while leaving the fitted Polux tree alone.

### Imperial Waste Logistics walkthrough & verification

1. Load a Biotech + Royalty save with two player settlements: Settlement A (>50% ground
   pollution) and Settlement B (0% polluted Polux grove), with Empire goodwill at +50.
2. Verify that at +49 goodwill or <=50% ground pollution, placing the **Imperial Waste
   Dispatch Terminal** charter from the Biotech tab is rejected with the specific reason.
3. Place the **Imperial Waste Receiving Beacon** charter on Settlement B (0% polluted)
   and the **Imperial Waste Dispatch Terminal** charter on Settlement A (>50% polluted).
   Confirm zero player materials are consumed, Imperial drop pods deliver steel and
   components, Imperial engineers physically build and commission both facilities, and
   the engineers depart the map.
4. Select the commissioned Dispatch Terminal on Settlement A, click **Select destination**,
   and pick Settlement B on the world map. Confirm non-player settlements, Settlement A
   itself, and settlements without a commissioned beacon cannot be selected.
5. Watch colonists automatically haul toxic wastepacks (only wastepacks) into the
   terminal. Confirm 249 packs do not launch, 250–500 packs launch automatically at the
   configured threshold, an **Imperial Waste Freight** object flies across the world map,
   and the exact same pack count unloads as physical stacks inside Settlement B's 15×15
   unloading zone.
6. Test save/reload mid-construction and mid-flight, test filling or pausing Settlement B
   so an inbound flight enters **Holding** without losing or duplicating packs, and test
   making the Empire hostile to confirm service suspends safely without destroying
   commissioned buildings.
7. At a Receiving Beacon, use **Call passenger shuttle** and verify a separate vessel
   lands and is selected. Call again and verify it selects the same vessel. On the
   shuttle, use **Set to load** with a colonist and a tame area-managed animal
   (e.g. a husky). Verify both board, while a pen animal (e.g. a muffalo), prisoners,
   and loose cargo are absent from the manifest. Send them in both directions with
   an empty waste buffer, then try a trip with only the animal.
8. Save/reload with passengers boarded and again in flight. Block the landing area
   or remove the destination facility. Verify the shuttle keeps its passengers,
   then land them by reopening the landing area or choosing an emergency landing.
9. Verify terminal-to-terminal and beacon-to-beacon flights, as well as trips
   between unlike facilities. Try a passenger manifest above the old 2,000 kg
   limit; it should be accepted and launch normally. Maps without a commissioned
   facility, unloaded maps, and other factions' maps should not be offered.

Part of the [Better Rimworlds](https://github.com/BetterRimworlds) collection.
