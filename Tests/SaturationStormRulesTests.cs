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

        // 40 drops of 750 ticks equals 30,000 ticks and exactly 0.10f (200 land wastepacks at 0.0005/pack).
        float totalLand = 0f;
        float pendingLand = 0f;
        float landTile = 0.50f;
        for (int i = 0; i < 40; i++)
        {
            float req = SaturationStormRules.NextPendingAllowance(pendingLand, SaturationStormRules.DropIntervalTicks);
            int packs = (int)Math.Floor(req / 0.0005f + 0.0001f);
            float removed = Math.Min(landTile, packs * 0.0005f);
            landTile -= removed;
            totalLand += removed;
            pendingLand = SaturationStormRules.RemainingPendingAfterTransfer(req, removed, landTile);
        }
        CheckClose(totalLand, 0.10f, 1e-5f, "12h land total removed is 10%");
        CheckClose(pendingLand, 0f, 1e-6f, "land pending clears evenly");

        // Water tiles (0.004/pack = 25 packs per 10%) carry fractional pending allowance across drops.
        float totalWater = 0f;
        float pendingWater = 0f;
        float waterTile = 0.50f;
        for (int i = 0; i < 40; i++)
        {
            float req = SaturationStormRules.NextPendingAllowance(pendingWater, SaturationStormRules.DropIntervalTicks);
            int packs = (int)Math.Floor(req / 0.004f + 0.0001f);
            float removed = Math.Min(waterTile, packs * 0.004f);
            waterTile -= removed;
            totalWater += removed;
            pendingWater = SaturationStormRules.RemainingPendingAfterTransfer(req, removed, waterTile);
        }
        CheckClose(totalWater, 0.10f, 1e-5f, "12h water total removed is 10%");
        CheckClose(pendingWater, 0f, 1e-6f, "water pending resolves over 12h");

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

        Console.WriteLine("All saturation-storm rules assertions passed.");
    }
}
