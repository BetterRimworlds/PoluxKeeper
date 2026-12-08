using BetterRimworlds.PoluxKeeper;

static class SaturationStormRulesTests
{
    private static void Check(bool value, string message)
    {
        if (!value)
            throw new Exception("SaturationStormRules: " + message);
    }

    private static void CheckClose(float actual, float expected, float tolerance, string message)
    {
        if (Math.Abs(actual - expected) > tolerance)
            throw new Exception($"SaturationStormRules: {message} (expected {expected}, got {actual})");
    }

    public static void Run()
    {
        // Rate math: 10% per 12 hours (30,000 ticks), 40 drops of 750 ticks.
        CheckClose(SaturationStormRules.AllowanceForTicks(0), 0f, 1e-6f, "zero ticks allowance");
        CheckClose(SaturationStormRules.AllowanceForTicks(SaturationStormRules.HalfDayTicks), 0.10f, 1e-6f, "12h allowance is 10%");
        CheckClose(SaturationStormRules.AllowanceForTicks(SaturationStormRules.DropIntervalTicks), 0.0025f, 1e-6f, "drop interval allowance");

        // 40 drops of 750 ticks equals 30,000 ticks and exactly 0.10f (10% of pollutable map cells).
        const int map250Cells = 62500;
        float totalRemoved = 0f;
        int totalCells = 0;
        float pending = 0f;
        float tilePollution = 0.50f;
        for (int i = 0; i < 40; i++)
        {
            float req = SaturationStormRules.NextPendingAllowance(pending, SaturationStormRules.DropIntervalTicks);
            int cells = ToxicRainTransferRules.CellsForAllowance(tilePollution, req, map250Cells, finalSlice: false);
            float removed = ToxicRainTransferRules.WorldRemovalForCells(cells, map250Cells, Math.Min(tilePollution, req));
            tilePollution -= removed;
            totalRemoved += removed;
            totalCells += cells;
            pending = SaturationStormRules.RemainingPendingAfterTransfer(req, removed, tilePollution);
        }
        Check(totalCells == 6250, $"12h 250x250 map cells should be 6250, got {totalCells}");
        CheckClose(totalRemoved, 0.10f, 1e-5f, "12h total removed is 10%");
        CheckClose(pending, 0f, 1e-5f, "pending clears evenly over 4-drop cycle");

        // Non-round pollutable cell count (e.g. mountainous map) preserves 1:1 world-to-map ratio.
        const int mountainCells = 48123;
        float mountainRemoved = 0f;
        int mountainPlaced = 0;
        float mountainPending = 0f;
        float mountainTile = 0.50f;
        for (int i = 0; i < 40; i++)
        {
            float req = SaturationStormRules.NextPendingAllowance(mountainPending, SaturationStormRules.DropIntervalTicks);
            int cells = ToxicRainTransferRules.CellsForAllowance(mountainTile, req, mountainCells, finalSlice: false);
            float removed = ToxicRainTransferRules.WorldRemovalForCells(cells, mountainCells, Math.Min(mountainTile, req));
            mountainTile -= removed;
            mountainRemoved += removed;
            mountainPlaced += cells;
            mountainPending = SaturationStormRules.RemainingPendingAfterTransfer(req, removed, mountainTile);
        }
        Check(mountainPlaced == 4812, $"mountain 10% should be 4812 cells, got {mountainPlaced}");
        CheckClose(mountainRemoved, (float)mountainPlaced / mountainCells, 1e-6f, "world removal matches map % 1:1");

        // Partial placement when the map hits 100% mid-batch only subtracts the fraction actually polluted.
        float partialRemoval = ToxicRainTransferRules.WorldRemovalForCells(50, map250Cells, 0.0025f);
        CheckClose(partialRemoval, 50f / map250Cells, 1e-7f, "partial placement scales world removal 1:1");

        // Final slice rounds tiny remainder up to at least 1 cell and caps removal at remaining tile pollution.
        int finalCells = ToxicRainTransferRules.CellsForAllowance(0.00001f, 0.0025f, map250Cells, finalSlice: true);
        Check(finalCells == 1, $"final slice tiny remainder should be 1 cell, got {finalCells}");
        float finalRemoval = ToxicRainTransferRules.WorldRemovalForCells(finalCells, map250Cells, 0.00001f);
        CheckClose(finalRemoval, 0.00001f, 1e-7f, "final slice caps removal at remaining tile pollution");

        // Final slice triggers when remaining tile pollution <= requested allowance.
        Check(SaturationStormRules.ShouldUseFinalSlice(0.0002f, 0.0025f), "final slice for small remainder");
        Check(SaturationStormRules.ShouldUseFinalSlice(0.0025f, 0.0025f), "final slice at exact match");
        Check(!SaturationStormRules.ShouldUseFinalSlice(0.01f, 0.0025f), "non-final slice while tile has more");

        // Map saturation checks: 100.0% threshold (>= 99.95% or exact full).
        Check(!SaturationStormRules.IsMapSaturated(0, 0), "empty pollutable grid is not saturated");
        Check(!SaturationStormRules.IsMapSaturated(9994, 10000), "99.94% is not yet 100.0%");
        Check(SaturationStormRules.IsMapSaturated(9995, 10000), "99.95% rounds to 100.0%");
        Check(SaturationStormRules.IsMapSaturated(10000, 10000), "100.00% is saturated");

        // Border clean checks: 0.00%.
        Check(SaturationStormRules.IsBorderClean(0f), "0.00% border is clean");
        Check(SaturationStormRules.IsBorderClean(0.000005f), "epsilon border is clean");
        Check(!SaturationStormRules.IsBorderClean(0.0005f), "one wastepack on border is not clean");

        // Stop reason priority and conditions.
        Check(
            SaturationStormRules.EvaluateStopReason(true, false, true, 5000, 10000, 0.25f)
                == SaturationStopReason.None,
            "normal running continues");
        Check(
            SaturationStormRules.EvaluateStopReason(false, false, true, 5000, 10000, 0.25f)
                == SaturationStopReason.AttractorUnavailable,
            "missing attractor stops");
        Check(
            SaturationStormRules.EvaluateStopReason(true, true, false, 5000, 10000, 0.25f)
                == SaturationStopReason.SolarFlare,
            "solar flare takes precedence over power lost");
        Check(
            SaturationStormRules.EvaluateStopReason(true, false, false, 5000, 10000, 0.25f)
                == SaturationStopReason.PowerLost,
            "power outage autostops");
        Check(
            SaturationStormRules.EvaluateStopReason(true, false, true, 10000, 10000, 0.25f)
                == SaturationStopReason.MapSaturated,
            "100.0% map autostops");
        Check(
            SaturationStormRules.EvaluateStopReason(true, false, true, 5000, 10000, 0f)
                == SaturationStopReason.BorderClean,
            "0.00% border autostops");

        // ToxicRainTransferRules.DistributeBudget: equal split across 6 neighbors >= 10% for 25% total.
        float[] equalSix = ToxicRainTransferRules.DistributeBudget(
            new[] { 0.10f, 0.10f, 0.10f, 0.10f, 0.10f, 0.10f }, 0.25f);
        Check(equalSix.Length == 6, "equal split length");
        for (int i = 0; i < 6; i++)
            CheckClose(equalSix[i], 0.25f / 6f, 1e-6f, $"equal split tile {i}");
        CheckClose(equalSix.Sum(), 0.25f, 1e-6f, "equal split sum is 25%");

        // Redistribution when one tile runs out: 2% + five 10% tiles -> 2% and five 4.6% (23/5).
        float[] oneDry = ToxicRainTransferRules.DistributeBudget(
            new[] { 0.02f, 0.10f, 0.10f, 0.10f, 0.10f, 0.10f }, 0.25f);
        CheckClose(oneDry[0], 0.02f, 1e-6f, "2% tile drained completely");
        for (int i = 1; i < 6; i++)
            CheckClose(oneDry[i], 0.046f, 1e-6f, $"remaining tile {i} gets 4.6%");
        CheckClose(oneDry.Sum(), 0.25f, 1e-6f, "redistributed sum is 25%");

        // Multi-tier exhaustion across several small tiles.
        float[] multiTier = ToxicRainTransferRules.DistributeBudget(
            new[] { 0.01f, 0.02f, 0.03f, 0.10f, 0.10f, 0.10f }, 0.25f);
        CheckClose(multiTier[0], 0.01f, 1e-6f, "tier 1 drained");
        CheckClose(multiTier[1], 0.02f, 1e-6f, "tier 2 drained");
        CheckClose(multiTier[2], 0.03f, 1e-6f, "tier 3 drained");
        for (int i = 3; i < 6; i++)
            CheckClose(multiTier[i], 0.19f / 3f, 1e-6f, $"tier 4 tile {i}");
        CheckClose(multiTier.Sum(), 0.25f, 1e-6f, "multi-tier sum is 25%");

        // Total available pollution below storm budget drains everything cleanly.
        float[] underBudget = ToxicRainTransferRules.DistributeBudget(
            new[] { 0.01f, 0.02f, 0.03f, 0f, 0f, 0f }, 0.25f);
        CheckClose(underBudget[0], 0.01f, 1e-6f, "under-budget tile 0");
        CheckClose(underBudget[1], 0.02f, 1e-6f, "under-budget tile 1");
        CheckClose(underBudget[2], 0.03f, 1e-6f, "under-budget tile 2");
        CheckClose(underBudget.Sum(), 0.06f, 1e-6f, "under-budget sum");

        // Staggered multi-step dumps reproduce the exact single-pass totals.
        float[] live = { 0.02f, 0.10f, 0.10f, 0.10f, 0.10f, 0.10f };
        float[] cumulative = new float[6];
        float[] stepAllowances = { 0.04f, 0.06f, 0.05f, 0.07f, 0.03f };
        for (int s = 0; s < stepAllowances.Length; s++)
        {
            float[] alloc = ToxicRainTransferRules.DistributeBudget(live, stepAllowances[s]);
            for (int i = 0; i < 6; i++)
            {
                live[i] -= alloc[i];
                cumulative[i] += alloc[i];
            }
        }
        CheckClose(cumulative[0], 0.02f, 1e-6f, "staggered 2% tile drained");
        for (int i = 1; i < 6; i++)
            CheckClose(cumulative[i], 0.046f, 1e-6f, $"staggered tile {i} gets 4.6%");
        CheckClose(cumulative.Sum(), 0.25f, 1e-6f, "staggered sum is 25%");

        Console.WriteLine("All saturation-storm rules assertions passed.");
    }
}
