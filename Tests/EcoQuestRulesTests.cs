using System;
using BetterRimworlds.PoluxKeeper;

static class EcoQuestRulesTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception("EcoQuestRulesTests failed: " + message);
    }

    private static void Near(double expected, double actual, string message)
    {
        if (Math.Abs(expected - actual) > 1e-6)
            throw new Exception($"EcoQuestRulesTests failed ({message}): expected {expected}, got {actual}");
    }

    public static void Run()
    {
        // 1. Terrain step indices & land filtering
        Assert(EcoQuestRules.TerrainStepIndex("SoftSand", 0f, true, false, false, false, false, out bool cSoft) == 0 && cSoft, "SoftSand -> 0");
        Assert(EcoQuestRules.TerrainStepIndex("Sand", 0f, true, false, false, false, false, out bool cSand) == 1 && cSand, "Sand -> 1");
        Assert(EcoQuestRules.TerrainStepIndex("Ice", 0f, true, false, false, false, false, out bool cIce) == 1 && cIce, "Ice -> 1");
        Assert(EcoQuestRules.TerrainStepIndex("Granite_Rough", 0f, false, false, false, false, false, out bool cRough) == 1 && cRough, "Rough stone -> 1");
        Assert(EcoQuestRules.TerrainStepIndex("Gravel", 0.7f, true, false, false, false, false, out bool cGravel) == 2 && cGravel, "Gravel -> 2");
        Assert(EcoQuestRules.TerrainStepIndex("MossyTerrain", 1.0f, true, false, false, false, false, out bool cMoss) == 3 && cMoss, "MossyTerrain -> 3");
        Assert(EcoQuestRules.TerrainStepIndex("MarshyTerrain", 1.0f, true, false, false, false, false, out bool cMarsh) == 4 && cMarsh, "MarshyTerrain -> 4");
        Assert(EcoQuestRules.TerrainStepIndex("Mud", 0f, true, false, false, false, false, out bool cMud) == 4 && cMud, "Mud -> 4");
        Assert(EcoQuestRules.TerrainStepIndex("Soil", 1.0f, true, false, false, false, false, out bool cSoil) == 5 && cSoil, "Soil -> 5");
        Assert(EcoQuestRules.TerrainStepIndex("SoilRich", 1.4f, true, false, false, false, false, out bool cRich) == 6 && cRich, "SoilRich -> 6");
        Assert(EcoQuestRules.TerrainStepIndex("Riverbank", 1.4f, true, false, false, false, false, out bool cRiver) == 6 && cRiver, "Riverbank -> 6");
        Assert(EcoQuestRules.TerrainStepIndex("WaterShallow", 0f, true, true, false, false, false, out bool cWater) == 0 && !cWater, "Water excluded");
        Assert(EcoQuestRules.TerrainStepIndex("Soil", 1.0f, true, false, false, false, true, out bool cRock) == 0 && !cRock, "Mineable rock excluded");
        Assert(EcoQuestRules.TerrainStepIndex("Granite_Rough", 0f, false, false, false, false, false, isMountain: true, out bool cMountain) == 0 && !cMountain, "Mountain tile excluded");
        Assert(EcoQuestRules.TerrainStepIndex("SoilRich", 1.4f, true, false, false, false, false, isMountain: true, out bool cMountainRich) == 0 && !cMountainRich, "Roofed mountain tile excluded even when rich");

        // 2. Untouched baselines on any biome are 0.0% (zero false positives)
        long extremeDesertGen = EcoQuestRules.RemainingStepsFromCounts(0, 60000, 0, 0, 0, 0, 0, 0, 0, 0); // 300,000 steps
        long temperateForestGen = EcoQuestRules.RemainingStepsFromCounts(0, 0, 0, 5000, 0, 0, 0, 45000, 10000, 0); // 65,000 steps
        Near(0.0, EcoQuestRules.ComputeTerraformingFraction(extremeDesertGen, extremeDesertGen, false), "Untouched ExtremeDesert -> 0%");
        Near(0.0, EcoQuestRules.ComputeTerraformingFraction(temperateForestGen, temperateForestGen, false), "Untouched TemperateForest -> 0%");
        Assert(!EcoQuestRules.MeetsQualificationThreshold(0.0), "Untouched map never qualifies");

        // 3. 5.0% threshold on ExtremeDesert (15,000 of 300,000 steps) and 4.9% below threshold
        double desert5Pct = EcoQuestRules.ComputeTerraformingFraction(extremeDesertGen, extremeDesertGen - 15000, true);
        Near(0.05, desert5Pct, "15,000 / 300,000 -> 5.0%");
        Assert(EcoQuestRules.MeetsQualificationThreshold(desert5Pct), "Exact 5.0% meets qualification threshold");
        double desert49Pct = EcoQuestRules.ComputeTerraformingFraction(extremeDesertGen, extremeDesertGen - 14700, true);
        Assert(!EcoQuestRules.MeetsQualificationThreshold(desert49Pct), "4.9% stays below qualification threshold");

        // 4. 5.0% threshold on TemperateForest (3,250 of 65,000 steps) and 100% completion
        double forest5Pct = EcoQuestRules.ComputeTerraformingFraction(temperateForestGen, temperateForestGen - 3250, true);
        Near(0.05, forest5Pct, "3,250 / 65,000 -> 5.0%");
        Assert(EcoQuestRules.MeetsQualificationThreshold(forest5Pct), "TemperateForest 5.0% meets threshold");
        Near(1.0, EcoQuestRules.ComputeTerraformingFraction(temperateForestGen, 0, true), "All land SoilRich -> 100%");
        Assert(!EcoQuestRules.IsCompleted(1.0, 1), "Remaining pollution prevents completion");
        Assert(!EcoQuestRules.IsCompleted(0.999, 0), "Incomplete terraforming prevents completion");
        Assert(EcoQuestRules.IsCompleted(1.0, 0), "Full terraforming and restoration completes quest");

        // 4b. Untouched mountainous Desert legacy delta (rock cancels out between atGen and now)
        long mountainAtGen = EcoQuestRules.RemainingStepsFromCounts(0, 47500, 15000, 0, 0, 0, 0, 0, 0, 0);
        long mountainNow = EcoQuestRules.RemainingStepsFromCounts(0, 47500, 15000, 0, 0, 0, 0, 0, 0, 0);
        long openLandNow = EcoQuestRules.RemainingStepsFromCounts(0, 47500, 0, 0, 0, 0, 0, 0, 0, 0);
        long mountainGained = Math.Max(0L, mountainAtGen - mountainNow);
        Near(0.0, EcoQuestRules.ComputeTerraformingFraction(openLandNow + mountainGained, openLandNow, false),
            "Untouched mountainous Desert legacy delta -> 0%");

        // 5. Fallback step reconstruction for existing saves
        Assert(EcoQuestRules.EstimateFallbackCompletedSteps(0, 0, 0, 300000) == 0, "Untouched existing save -> 0 steps");
        Assert(EcoQuestRules.EstimateFallbackCompletedSteps(7500, 0, 0, 285000) == 15000, "7,500 packs applied -> 15,000 steps");
        Assert(EcoQuestRules.EstimateFallbackCompletedSteps(0, 16000, 0, 284000) == 16000, "Fertilizer-only terrain steps honored");
        Assert(EcoQuestRules.EstimateFallbackCompletedSteps(0, 0, 1, 225000) == 75000, "Transitioned save guarantees at least 25% progress");

        // 6. Next Meal Delivery resolver
        var survivalFirst = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 1000, survivalRemaining: 2000, lavishRemaining: 100,
            nextSurvivalDropTick: 5000, nextLavishDropTick: 9000,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: true, empireHostile: false, weatherBlocked: false,
            hasInboundFreight: false, inboundFreightArrivalTick: 0, inboundFreightPackCount: 0, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: true, nextBiomeRewardSurvival: 2000, nextBiomeRewardLavish: 100);
        Assert(survivalFirst.Kind == MealDeliveryScheduleKind.ScheduledBiomeDrop, "Scheduled drop kind");
        Assert(survivalFirst.PrimaryIncludesSurvival && !survivalFirst.PrimaryIncludesLavish, "Earlier survival track selected");
        Assert(survivalFirst.TicksUntilDue == 4000, "Exact countdown ticks");

        var lavishFirst = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 1000, survivalRemaining: 350, lavishRemaining: 50,
            nextSurvivalDropTick: 8000, nextLavishDropTick: 3000,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: true, empireHostile: false, weatherBlocked: false,
            hasInboundFreight: false, inboundFreightArrivalTick: 0, inboundFreightPackCount: 0, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: true, nextBiomeRewardSurvival: 2000, nextBiomeRewardLavish: 100);
        Assert(lavishFirst.PrimaryIncludesLavish && !lavishFirst.PrimaryIncludesSurvival, "Earlier lavish track selected");
        Assert(lavishFirst.NextSurvivalBatch == 350 && lavishFirst.NextLavishBatch == 50, "Final batches clamped to remaining");

        var combinedOverdue = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 10000, survivalRemaining: 500, lavishRemaining: 50,
            nextSurvivalDropTick: 9000, nextLavishDropTick: 9500,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: true, empireHostile: false, weatherBlocked: false,
            hasInboundFreight: false, inboundFreightArrivalTick: 0, inboundFreightPackCount: 0, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: false, nextBiomeRewardSurvival: 0, nextBiomeRewardLavish: 0);
        Assert(combinedOverdue.Kind == MealDeliveryScheduleKind.ImminentBiomeDrop, "Overdue clear drop is imminent");
        Assert(combinedOverdue.PrimaryIncludesSurvival && combinedOverdue.PrimaryIncludesLavish, "Both overdue tracks combined");

        var weatherDelayed = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 10000, survivalRemaining: 500, lavishRemaining: 0,
            nextSurvivalDropTick: 9000, nextLavishDropTick: 0,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: true, empireHostile: false, weatherBlocked: true,
            hasInboundFreight: false, inboundFreightArrivalTick: 0, inboundFreightPackCount: 0, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: false, nextBiomeRewardSurvival: 0, nextBiomeRewardLavish: 0);
        Assert(weatherDelayed.Kind == MealDeliveryScheduleKind.WeatherDelayedBiomeDrop, "Weather-blocked overdue drop");

        var hostileHold = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 1000, survivalRemaining: 500, lavishRemaining: 0,
            nextSurvivalDropTick: 5000, nextLavishDropTick: 0,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: true, empireHostile: true, weatherBlocked: false,
            hasInboundFreight: false, inboundFreightArrivalTick: 0, inboundFreightPackCount: 0, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: false, nextBiomeRewardSurvival: 0, nextBiomeRewardLavish: 0);
        Assert(hostileHold.Kind == MealDeliveryScheduleKind.HostileHoldBiomeDrop, "Hostile Empire holds drop");

        var disabledHold = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 1000, survivalRemaining: 500, lavishRemaining: 0,
            nextSurvivalDropTick: 5000, nextLavishDropTick: 0,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: false, empireHostile: false, weatherBlocked: false,
            hasInboundFreight: false, inboundFreightArrivalTick: 0, inboundFreightPackCount: 0, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: false, nextBiomeRewardSurvival: 0, nextBiomeRewardLavish: 0);
        Assert(disabledHold.Kind == MealDeliveryScheduleKind.DisabledSettingsHold, "Disabled settings holds drop");

        var inboundFreight = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 2000, survivalRemaining: 0, lavishRemaining: 0,
            nextSurvivalDropTick: 0, nextLavishDropTick: 0,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: true, empireHostile: false, weatherBlocked: false,
            hasInboundFreight: true, inboundFreightArrivalTick: 12000, inboundFreightPackCount: 250, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: true, nextBiomeRewardSurvival: 2000, nextBiomeRewardLavish: 100);
        Assert(inboundFreight.Kind == MealDeliveryScheduleKind.InboundFreightReward, "Inbound freight promoted when no biome stipend queued");
        Assert(inboundFreight.ExpectedFreightMeals == 50, "250 packs / 5 = 50 survival meals");
        Assert(inboundFreight.TicksUntilDue == 10000, "Inbound freight ETA ticks");

        var awaitingBiome = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 2000, survivalRemaining: 0, lavishRemaining: 0,
            nextSurvivalDropTick: 0, nextLavishDropTick: 0,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: true, empireHostile: false, weatherBlocked: false,
            hasInboundFreight: false, inboundFreightArrivalTick: 0, inboundFreightPackCount: 0, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: true, nextBiomeRewardSurvival: 2000, nextBiomeRewardLavish: 100);
        Assert(awaitingBiome.Kind == MealDeliveryScheduleKind.AwaitingNextBiomeMilestone, "Awaiting next biome milestone");

        var allComplete = EcoQuestRules.ResolveNextMealDelivery(
            nowTick: 2000, survivalRemaining: 0, lavishRemaining: 0,
            nextSurvivalDropTick: 0, nextLavishDropTick: 0,
            snappedSurvivalBatch: 1000, snappedLavishBatch: 100,
            enableBiomeMealRewards: true, empireHostile: false, weatherBlocked: false,
            hasInboundFreight: false, inboundFreightArrivalTick: 0, inboundFreightPackCount: 0, wastepacksPerSurvivalMeal: 5,
            hasNextBiomeStep: false, nextBiomeRewardSurvival: 0, nextBiomeRewardLavish: 0);
        Assert(allComplete.Kind == MealDeliveryScheduleKind.AllBiomeStipendsComplete, "All stipends complete");

        // 7. Wastepack disposal accounting (zero double counting)
        Near(100.0, EcoQuestRules.ComputePoluxWastepackEquivalents(600, 6), "600 cells / 6 = 100.0 pack eq.");
        Near(625.0, EcoQuestRules.ComputeTotalDisposedWastepackEquivalents(600, 25, 500, 6), "100 + 25 + 500 = 625.0 (no double count)");

        // 8. Edge-connected non-rock reachability (sealed pockets vs open ground)
        {
            // 7x7 grid:
            //   1x1 sealed pocket at (2, 2)
            //   L-shaped 3-cell sealed pocket at (4, 4), (5, 4), (4, 5)
            //   Diagonal gap does NOT connect a sealed pocket to the outside.
            const int w = 7;
            const int h = 7;
            bool[] rock = new bool[w * h];
            bool[] reach = new bool[w * h];
            int[] queue = new int[w * h];

            // Ring around (2, 2)
            rock[1 * w + 2] = true;
            rock[3 * w + 2] = true;
            rock[2 * w + 1] = true;
            rock[2 * w + 3] = true;

            // Seal L-shape (4,4), (5,4), (4,5)
            rock[3 * w + 4] = true;
            rock[3 * w + 5] = true;
            rock[4 * w + 3] = true;
            rock[4 * w + 6] = true;
            rock[5 * w + 3] = true;
            rock[5 * w + 5] = true;
            rock[6 * w + 4] = true;

            EcoQuestRules.MarkEdgeConnectedNonRockCells(w, h, rock, reach, queue);

            Assert(!reach[2 * w + 2], "1x1 sealed pocket is unreachable");
            Assert(!reach[4 * w + 4], "sealed cluster (4,4) is unreachable");
            Assert(!reach[4 * w + 5], "sealed cluster (5,4) is unreachable");
            Assert(!reach[5 * w + 4], "sealed cluster (4,5) is unreachable");
            Assert(reach[0], "corner edge cell is reachable");
            Assert(reach[1 * w + 1], "diagonal neighbor outside rock ring is reachable");
            Assert(reach[6 * w + 6], "opposite corner is reachable");

            // River / rock ridge splitting map into two open halves (both touch map edge)
            Array.Clear(rock, 0, rock.Length);
            for (int z = 0; z < h; z++)
                rock[z * w + 3] = true;
            EcoQuestRules.MarkEdgeConnectedNonRockCells(w, h, rock, reach, queue);
            Assert(reach[2 * w + 1], "left open half touching edge is reachable");
            Assert(reach[2 * w + 5], "right open half touching edge is reachable");
            Assert(!reach[2 * w + 3], "rock ridge cell itself is not reachable");

            // All rock -> nothing reachable
            for (int i = 0; i < rock.Length; i++)
                rock[i] = true;
            EcoQuestRules.MarkEdgeConnectedNonRockCells(w, h, rock, reach, queue);
            for (int i = 0; i < reach.Length; i++)
                Assert(!reach[i], "all-rock map has no reachable cells");
        }

        Console.WriteLine("All EcoQuestRules assertions passed.");
    }
}
