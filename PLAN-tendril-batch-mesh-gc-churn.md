# Performance Fix Plan: tendril-batch-mesh-gc-churn

- **Target Mod:** PoluxKeeper (`HopeSeekr.BetterRimworlds.PoluxKeeper`)
- **Git Branch:** `autonomo-tendril-batch-mesh-gc-churn`
- **Severity:** MEDIUM
- **Detected At (UTC):** 2026-12-08 19:28:20
- **Capture Tier:** autonomous
- **Measured Impact:** 75,052 KB GC alloc in 29.99s (~2.5 MB/s), ~0.25% main-thread (74.0 ms incl)
- **Code Location:** `Source/PoluxTerraformerTendrils.cs:L272-L277,L382-L444`

## Problem Summary

PoluxTerraformerTendrilRenderer.RebuildBatchMesh allocates 75,052 KB over 29.99s (~2.5 MB/s) by rebuilding and re-uploading the dynamic Mesh via SetVertices/SetUVs/SetTriangles every 0.2s.

## Proposed Optimization

Only call RebuildBatchMesh when visible tendril state or viewRect actually changes (or increase MeshRefreshIntervalSeconds and animate sap pulse in shader/glows), and use Mesh.SetVertexBufferData/SetIndexBufferData with persistent NativeArray buffers instead of Clear + SetVertices/SetUVs/SetTriangles.

## Verification Criteria

1. Minimal, safe code change adhering to repository conventions (`AGENTS.md` if present).
2. `./build.sh` succeeds with 0 errors and stages updated assemblies into `/rimworld/1.7-steam/Mods/`.
3. No behavioral regressions; measurable reduction in CPU time and/or GC allocations on the test savegame.
