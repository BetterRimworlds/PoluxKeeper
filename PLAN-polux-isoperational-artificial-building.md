# Performance Fix Plan: polux-isoperational-artificial-building

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-polux-isoperational-artificial-building`
- **Severity:** HIGH
- **Detected At (UTC):** 2026-12-08 12:45:56
- **Capture Tier:** 30s/10k
- **Measured Impact:** ~6.1% main-thread (1829.0ms incl, 1.0ms self), 0.17% all-threads; AfterVanillaTick ~5.0% (1518.0ms incl)
- **Code Location:** `Source/PoluxWasteUtility.cs:L173-L194`

## Problem Summary

PoluxWasteUtility.IsOperational consumes ~6.1% of main-thread wall time (1829.0ms inclusive) because AfterVanillaTick and tendril updates repeatedly call listerArtificialBuildingsForMeditation.GetForCell(tree.Position, props.radius) and GetComp<CompPowerTrader>() for every Polux tree.

## Proposed Optimization

Cache the listerArtificialBuildingsForMeditation.GetForCell result per tree/position (refreshing on a much longer interval or invalidating when artificial buildings spawn/despawn) and avoid GetComp<CompPowerTrader>() lookups when the plant def has no power comp.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh 1` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
