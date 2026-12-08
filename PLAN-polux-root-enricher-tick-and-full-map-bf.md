# Performance Fix Plan: polux-root-enricher-tick-and-full-map-bf

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-polux-root-enricher-tick-and-full-map-bf`
- **Severity:** HIGH
- **Detected At (UTC):** 2026-12-08 16:39:33
- **Capture Tier:** 30s/10k
- **Measured Impact:** ~11.3% main-thread (5544.0ms incl, 120.0ms self), 0.34% all-threads
- **Code Location:** `Source/PoluxTerraformer.cs:L420-L468`

## Problem Summary

Building_PoluxRootEnricher.Tick() performs per-tick tree lookups, GetComp calls, and boxed FieldInfo.GetValue reflection, while each pump cycle triggers Rehabilitate/GrowMany to allocate a full-map visited array and BFS the entire map just to pick 6 cells.

## Proposed Optimization

Cache the bound Plant/CompPollutionPump reference and use a compiled FieldRef/delegate (or Harmony postfix on CompPollutionPump) instead of per-tick FindPoluxTreeAt and FieldInfo.GetValue, and bound FertilizerSpreadMath.GrowMany's BFS radius or reuse a cached visited buffer and stop early once enough candidates are found.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
