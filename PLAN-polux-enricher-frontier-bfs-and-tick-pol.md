# Performance Fix Plan: polux-enricher-frontier-bfs-and-tick-pol

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-polux-enricher-frontier-bfs-and-tick-pol`
- **Severity:** HIGH
- **Detected At (UTC):** 2026-12-08 16:54:30
- **Capture Tier:** 30s/10k
- **Measured Impact:** ~7.4% main-thread (3104.0ms incl, 466.0ms self in Building_PoluxRootEnricher.Tick; 2290.0ms incl in PopulateFrontier), 0.21% all-threads
- **Code Location:** `Source/FertilizerMath.cs:L182-L358`

## Problem Summary

Building_PoluxRootEnricher.Tick and PoluxFertilizerSpread.Rehabilitate spend ~7.4% of main-thread wall time repeatedly running full outward BFS scans in FertilizerSpreadMath.PopulateFrontier and per-cell EvaluateCell/GetTerrainEvalInfo lookups, plus per-tick reflection polling of CompPollutionPump.

## Proposed Optimization

Incrementally expand the BFS frontier from the previous max-scanned ring (or maintain a persistent per-map/per-tree dirty set) instead of restarting PopulateFrontier from radius 0, inline terrain/edifice checks without per-cell delegate/Dictionary overhead, and poll CompPollutionPump on a coarse interval (e.g. every 30-60 ticks) or via a Harmony postfix on the pump cycle.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
