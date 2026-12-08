# Performance Fix Plan: poluxkeeper-root-enricher-poison-blockin

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-poluxkeeper-root-enricher-poison-blockin`
- **Severity:** MEDIUM
- **Detected At (UTC):** 2026-12-08 12:58:50
- **Capture Tier:** 30s/10k
- **Measured Impact:** ~1.8% main-thread (533ms incl, 16ms self) in Tick(); ~1.5% main-thread (461ms incl, 19ms self) in PoisonBlockingGrowth(); 0.05% all-threads
- **Code Location:** `Building_PoluxRootEnricher.PoisonBlockingGrowth`

## Problem Summary

Building_PoluxRootEnricher.Tick() consumes 533ms inclusive (~1.8% main-thread wall time) over a 30.09s capture, driven primarily by PoisonBlockingGrowth() at 461ms inclusive (~1.5% main-thread). Running this blocking-growth check frequently on the simulation thread degrades TPS as more enricher buildings are placed.

## Proposed Optimization

Throttle PoisonBlockingGrowth() to run on a coarser tick interval (e.g., TickRare/HashIntervalTick) or cache nearby blocking-plant state and invalidate only on relevant cell/plant changes.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh 1` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
