# Performance Fix Plan: polux-is-operational-per-tick-overhead

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-polux-is-operational-per-tick-overhead`
- **Severity:** HIGH
- **Detected At (UTC):** 2026-12-08 13:59:06
- **Capture Tier:** 30s/10k
- **Measured Impact:** ~6.7% main-thread (2019.0ms incl, 2.0ms self), 0.20% all-threads
- **Code Location:** `PoluxWasteUtility.IsOperational`

## Problem Summary

PoluxWasteUtility.IsOperational consumes ~6.7% of main-thread wall time (2019.0ms inclusive, 2.0ms self) during a 30s capture, mostly invoked per tick via CompPollutionPumpTeamworkPatch.Postfix and PoluxTeamworkService.AfterVanillaTick (1683.0ms inclusive).

## Proposed Optimization

Cache operational/readiness state per pump/tree with tick-interval throttling or event-driven invalidation instead of recomputing downstream checks in IsOperational on every tick.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
