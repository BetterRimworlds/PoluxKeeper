# Performance Fix Plan: polux-fertilizer-spread-bfs-hotspot

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-polux-fertilizer-spread-bfs-hotspot`
- **Severity:** HIGH
- **Detected At (UTC):** 2026-12-08 16:44:18
- **Capture Tier:** 30s/10k
- **Measured Impact:** ~9.1% main-thread (3917ms incl) in Tick(), ~7.0% (3015ms incl) in Rehabilitate/GrowMany, 0.23% all-threads
- **Code Location:** `Source/FertilizerMath.cs:L133-L280`

## Problem Summary

Building_PoluxRootEnricher.Tick() and PoluxFertilizerSpread.Rehabilitate/GrowMany consume ~9.1% and ~7.0% of main-thread time because each pollution pump triggers a fresh BFS over a large radius (inflated by BandPenalty up to 85+ tiles) and calls separate delegates that query GroundAt and HasMineableRock multiple times per cell.

## Proposed Optimization

Cache or incrementally maintain the reachable/improvable cell frontier per map/enricher (invalidating only on terrain or edifice changes) instead of running a full BFS on every pump, and merge IsPassable, CanImprove, and Score into a single GroundAt/HasMineableRock lookup per visited cell.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
