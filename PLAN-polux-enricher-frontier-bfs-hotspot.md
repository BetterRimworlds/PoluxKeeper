# Performance Fix Plan: polux-enricher-frontier-bfs-hotspot

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-polux-enricher-frontier-bfs-hotspot`
- **Severity:** HIGH
- **Detected At (UTC):** 2026-12-08 16:49:57
- **Capture Tier:** 30s/10k
- **Measured Impact:** ~7.8% main-thread (2601.0ms incl, 456.0ms self) in Tick(); ~5.3% main-thread (1779.0ms incl, 768.0ms self) in PopulateFrontier; 0.22% all-threads
- **Code Location:** `Source/FertilizerMath.cs:L245-L351`

## Problem Summary

Building_PoluxRootEnricher.Tick() spends ~5.3% of main-thread time in Rehabilitate -> PopulateFrontier running large BFS scans and per-cell terrain/noise evaluations. Inflated radius bounds from BandPenalty and frequent FrontierCache invalidation cause repeated full-area scans that degrade TPS and cause frame spikes.

## Proposed Optimization

Verify PoluxFertilizerTopologyPatches.Active in RimWorld 1.7 and scope topology invalidation to cells within a root's active radius instead of map-wide; additionally, make PopulateFrontier incremental or cache TerrainDef/passability per cell index and tighten the BFS radius bound by tracking the best possible score by distance.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
