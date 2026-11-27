# poluxgrove

A small Rust CLI that reports **per-map pollution and polux grove stats** from a
RimWorld `.rws` save. It reads the save directly (no game install required):
it decodes the DEFLATE-compressed grids, the bit-packed pollution grid, and the
world tile pollution grid, then joins them against the map's polux trees.

Built by `./build.sh` at the repository root, or by `poluxgrove/build.sh`.

## Why

`PoluxKeeper` (the in-game mod) shows growth and local pollution for one tree at a
time. This tool answers the whole-map question: *how much is left, how much can
the grove actually reach, and is the grove even the thing doing the work?*

## Usage

```sh
./poluxgrove/target/release/poluxgrove-stats <save.rws> [more.rws ...] [options]
```

Options:

| Option | Meaning |
|---|---|
| `--trees` | list every polux tree: `(x, z)`, growth %, age, cells cleaned |
| `--map <n>` | only report map number `n` (1-based) |
| `--radius <cells>` | polux pump reach radius (default `7.9`, from `CompProperties_PollutionPump`) |
| `--min-pollution <pct>` | hide maps whose ground pollution is below `<pct>`% |
| `--json` | emit JSON instead of the text report |
| `--no-color` | disable ANSI colour |
| `-h`, `--help` | usage |

Multiple saves can be passed (e.g. `poluxgrove-stats ~/Saves/*.rws`) so a home tile and
an off-world colony can be totalled together. Waste that was *exported off a tile*
is invisible to any single save — that is a data limitation, not a tool bug.

## What the columns mean

- **Cumulative effort** — recorded ground cleanup on the map and cleanup of
  neighboring world tiles attributed to that map, as percentages (100% equals one
  fully polluted tile). JSON retains tile-units. Repeated cleanup
  after repollution adds to this total; it is not limited to the starting pollution.
  Ground cleanup includes removal into wastepacks, not just destruction by trees.
  Tracking starts when the relevant ledger exists; missing history is reported as
  `not recorded` (JSON: `null`). JSON exposes these as `cumulativeEffort` on each map.
  The `pumping` line instead sums counters on currently existing trees, not lifetime
  map activity. Current and starting ground pollution share one line; net removed
  is only their difference, not cumulative throughput.

- **World pollution** — one tile-unit is one world tile at 100%. `world pollution`
  is the save. `at worldgen` is the same sum of the paint `WorldGenStep_Pollution`
  applied (kept only when that paint still matches the save). The first percent is
  that sum divided by the tile count, the share of a fully polluted planet. The
  second percent is how many tiles are above zero. `since worldgen` is the
  difference: tile-units removed as a share of the original paint, painted tiles
  that are now clean, and how many tiles gained or lost pollution. Cleared tiles
  are included in the loss count.
- **Cleaned by us** — the save's cleanup ledgers. One entry per world tile this
  play has taken pollution off: bordering tiles drawn down by toxic rain, visit
  after visit, the colony tile when its ground pollution falls, and tiles the
  Toxic Rain Attractor pulled pollution from. Attractor deposits with a negative
  `amount` are merged in; positive deposits, which are pollution moved onto a
  tile, are ignored. Where a newer save has the same attractor cleanup in both
  `PlanetRestoration` and `attractorDeposits`, the larger per-tile value is used
  so it is not counted twice. The total only grows, so abandoning a map or a
  later dump does not drop a tile back out. `brought to zero` counts tiles one of
  those writes left empty. Saves made before the ledgers existed report zeros.
  This is not the worldgen delta: daily decay is not included.
  Individual tiles follow in descending order of cumulative pollution removed,
  with tile ID, coordinates when available, layer, percent removed, whether a
  cleanup ever brought the tile to zero, and current pollution when available.
  A previously cleared tile can be polluted again. JSON includes these entries
  under `world.restoration.tiles_detail`; unavailable location/current values
  are `null`. Other layers retain their ledger details without borrowing the
  surface layer's coordinates or pollution.
- **Terrain** — a single original → current comparison of Fertile ground
  (soil, rich soil, lichen-covered soil, and marshy soil), Rich Soil (included
  in Fertile), and Soft Ground (soft sand, mud, and marshy soil). Percentages
  use the whole map; fertility and softness can overlap. Older abandoned-map
  snapshots do not distinguish mud or marshy soil from other terrain.
  The map's original sand, soil,
  gravel, and rock, rebuilt from the world seed the way
  `GenStep_ElevationFertility` and `GenStep_Terrain` paint a desert, compared
  with the save's terrain grid. Greened cells are soil, rich soil, or lichen
  that the seed did not generate. Seed agreement is how many sand, gravel, and
  rock cells still on the map match that rebuild. A low agreement means the
  rebuild should not be trusted (a tile mutator, or a biome this tool does not
  paint). Desert, extreme desert, and arid shrubland are the biomes it paints.
- **Abandoned map** — the same pollution and terrain figures for a map the
  player left, including a home colony, a camp, or a quest map. Leaving
  destroys the map, so the tool cannot read its grids; the mod takes a snapshot
  in `MapRemoved`, while the terrain and pollution grids still exist, and stores
  it in the `PlanetRestoration` world component. The snapshot survives in the
  save even though the map does not.
  `pollutionAtGen` and `terrainAtGen` come from the map generation (or, for a
  colony that predates this feature, from `PollutionInfo` when it can still be
  read), and `pollutionNow` / `terrainNow` are the last values before removal.
  Terrain is recorded only for the desert biomes above.
- **Rolling snapshot** — while a map still exists the mod also refreshes a
  copy of those figures every five in-game days. If the map is removed without
  the removal callback running (a force-quit while leaving, or another mod
  removing it), the tool falls back to that copy. Snapshot entries are only
  listed once no live map carries the same `uniqueId`, so a colony that is
  still on the map is not mistaken for an abandoned one.
  Saves made before the snapshot existed simply have no abandoned-map entries.
- **Ground pollution** — polluted cells / all cells, from `Map.pollutionGrid`.
- **At generation** — `PollutionInfo.pollutionAtGen`, the cell count recorded when
  the map was generated. `net removed` is the difference.
- **World tile** — `Find.WorldGrid[tile].pollution`, which the game sets to
  `pollutionGrid.TotalPollution / pollutableCells`. This is the percentage shown on
  the world map, and it is usually a little higher than the all-cells figure.
  **worldgen** is that same tile as `WorldGenStep_Pollution` first painted it,
  rebuilt from the world seed. Toxic rain, settlement, and the daily world
  decay all move the stored value off that paint.
- **Adjacent tiles** — world tiles that share an edge with the colony tile.
  Only polluted neighbors are listed, with compass direction, latitude and
  longitude, the current pollution percent, and the world-generation percent
  when the rebuild matches the save. A negative delta is pollution that has
  left that tile since the planet was created.
- **pumping** — the sum of every tree's `CompPollutionPump.currentIntervalPumps`.
  A polux tree has `pumpsPerWastepack = 0`, so its counter never resets and is a
  true lifetime count of cleaned cells.
- **reach** — polluted cells within `radius` of at least one tree. The rest are
  **out of reach** until more trees are planted.
- **rate** — `theoretical` is `mature trees × 2.4 cells/day` (one cell per
  25,000 ticks). `grove actual` is cells cleaned divided by the grove's age, i.e.
  what the trees have really been averaging.

## Grid orientation

Pollution is a `BoolGrid`: one bit per cell, LSB-first within each byte, indexed
`z * sizeX + x` (`Verse.CellIndicesUtility.CellToIndex`). Verified against the
decompiled 1.6 assembly and cross-checked against the roof grid (no tree or
building lands under a roof only if the orientation is right).

## Building

```sh
./poluxgrove/build.sh          # -> target/release/poluxgrove-stats
./poluxgrove/build.sh /tmp/out # build and copy elsewhere
```

Requires only a Rust toolchain (edition 2021).
