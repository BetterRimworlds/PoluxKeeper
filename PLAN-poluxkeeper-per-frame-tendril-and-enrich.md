# Performance Fix Plan: poluxkeeper-per-frame-tendril-and-enrich

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-poluxkeeper-per-frame-tendril-and-enrich`
- **Severity:** MEDIUM
- **Detected At (UTC):** 2026-12-08 16:03:39
- **Capture Tier:** 30s/10k
- **Measured Impact:** ~0.5% main-thread per-frame (153ms incl, 56ms self in FindNextPollutedCell, 19ms self in UpdateVisibleState); ~0.8% main-thread in TickRare/PoisonBlockingGrowth (233ms incl)
- **Code Location:** `BetterRimworlds.PoluxKeeper.PoluxTerraformerTendrilRenderer.UpdateVisibleState`

## Problem Summary

PoluxKeeper spends ~0.5% main-thread time per-frame in PoluxTerraformerTendrilRenderer.Draw()/UpdateVisibleState()/FindNextPollutedCell() (153ms incl, 75ms self) and ~0.8% in Building_PoluxRootEnricher.TickRare()/PoisonBlockingGrowth() (233ms incl), creating per-frame CPU overhead and scaling risk.

## Proposed Optimization

Throttle or event-drive tendril visibility/polluted-cell state updates instead of scanning cells every frame in MapComponentUpdate/Draw, and cache or early-out expensive checks in Building_PoluxRootEnricher.PoisonBlockingGrowth.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
