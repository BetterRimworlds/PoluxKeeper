using System;
using BetterRimworlds.PoluxKeeper;

static class BiomeMealRewardRulesTests
{
    static void Assert(bool cond, string msg)
    {
        if (!cond)
            throw new Exception("BiomeMealRewardRulesTests: " + msg);
    }

    static void Equal(int expected, int actual, string msg)
    {
        if (expected != actual)
            throw new Exception($"BiomeMealRewardRulesTests: {msg} (expected {expected}, got {actual})");
    }

    public static void Run()
    {
        // Defaults
        Equal(1000, BiomeMealRewardRules.DefaultSurvivalBatchMeals, "Default survival batch is 1000");
        Equal(100, BiomeMealRewardRules.DefaultLavishBatchMeals, "Default lavish batch is 100");
        Equal(10, BiomeMealRewardRules.DefaultSurvivalCadenceDays, "Default survival cadence is 10 days");
        Equal(15, BiomeMealRewardRules.DefaultLavishCadenceDays, "Default lavish cadence is 15 days");

        // Packet-of-50 meal snapping & clamping
        Equal(50, BiomeMealRewardRules.SnapSurvivalBatch(0), "Survival batch clamps to min 50");
        Equal(50, BiomeMealRewardRules.SnapSurvivalBatch(74), "74 rounds to 50");
        Equal(100, BiomeMealRewardRules.SnapSurvivalBatch(75), "75 rounds to 100");
        Equal(1000, BiomeMealRewardRules.SnapSurvivalBatch(1000), "1000 stays 1000");
        Equal(2000, BiomeMealRewardRules.SnapSurvivalBatch(5000), "Survival batch clamps to max 2000");

        Equal(50, BiomeMealRewardRules.SnapLavishBatch(10), "Lavish batch clamps to min 50");
        Equal(150, BiomeMealRewardRules.SnapLavishBatch(130), "130 rounds to 150");
        Equal(1000, BiomeMealRewardRules.SnapLavishBatch(1500), "Lavish batch clamps to max 1000");

        // Packet-of-5 day snapping & clamping (5..60)
        Equal(5, BiomeMealRewardRules.SnapCadenceDays(0), "Cadence clamps to min 5 days");
        Equal(5, BiomeMealRewardRules.SnapCadenceDays(7), "7 rounds to 5 days");
        Equal(10, BiomeMealRewardRules.SnapCadenceDays(8), "8 rounds to 10 days");
        Equal(15, BiomeMealRewardRules.SnapCadenceDays(15), "15 stays 15 days");
        Equal(60, BiomeMealRewardRules.SnapCadenceDays(90), "Cadence clamps to max 60 days");

        // Per-step rewards
        BiomeMealReward rExt = BiomeMealRewardRules.RewardForStep("ExtremeDesert");
        Equal(2000, rExt.SurvivalMeals, "ExtremeDesert -> Desert survival meals");
        Equal(100, rExt.LavishMeals, "ExtremeDesert -> Desert lavish meals");

        BiomeMealReward rDes = BiomeMealRewardRules.RewardForStep("Desert");
        Equal(3000, rDes.SurvivalMeals, "Desert -> AridShrubland survival meals");
        Equal(200, rDes.LavishMeals, "Desert -> AridShrubland lavish meals");

        BiomeMealReward rArid = BiomeMealRewardRules.RewardForStep("AridShrubland");
        Equal(5000, rArid.SurvivalMeals, "AridShrubland -> Lush survival meals");
        Equal(400, rArid.LavishMeals, "AridShrubland -> Lush lavish meals");

        BiomeMealReward rIce = BiomeMealRewardRules.RewardForStep("IceSheet");
        Equal(2000, rIce.SurvivalMeals, "IceSheet -> Tundra survival meals");
        Equal(100, rIce.LavishMeals, "IceSheet -> Tundra lavish meals");

        BiomeMealReward rTun = BiomeMealRewardRules.RewardForStep("Tundra");
        Equal(4000, rTun.SurvivalMeals, "Tundra -> Forest survival meals");
        Equal(300, rTun.LavishMeals, "Tundra -> Forest lavish meals");

        BiomeMealReward rScar = BiomeMealRewardRules.RewardForStep("Scarlands");
        Equal(5000, rScar.SurvivalMeals, "Scarlands -> Lush survival meals");
        Equal(400, rScar.LavishMeals, "Scarlands -> Lush lavish meals");

        // Multi-step jump sums every crossed step
        BiomeMealReward multiJump = BiomeMealRewardRules.RewardForTransition("ExtremeDesert", "TemperateForest", 18f);
        Equal(10000, multiJump.SurvivalMeals, "ExtremeDesert -> TemperateForest sums all 3 survival steps");
        Equal(700, multiJump.LavishMeals, "ExtremeDesert -> TemperateForest sums all 3 lavish steps");

        BiomeMealReward twoJump = BiomeMealRewardRules.RewardForTransition("Desert", "TemperateForest", 18f);
        Equal(8000, twoJump.SurvivalMeals, "Desert -> TemperateForest sums 2 survival steps");
        Equal(600, twoJump.LavishMeals, "Desert -> TemperateForest sums 2 lavish steps");

        // Queue starts empty (no food before first biome change)
        var q = new BiomeMealRewardQueue();
        Assert(!q.HasPendingDrops, "New queue has no pending drops before first biome change");
        Equal(0, q.TryTakeDueSurvivalDrop(0, 1000, 10, false), "Empty queue yields 0 survival meals");
        Equal(0, q.TryTakeDueLavishDrop(0, 100, 15, false), "Empty queue yields 0 lavish meals");

        // Enqueue Desert -> AridShrubland (3000 survival, 200 lavish) at tick 1,000,000
        int t0 = 1_000_000;
        q.Enqueue(rDes, t0);
        Assert(q.HasPendingDrops, "Queue has pending drops after biome transition");

        // Weather block defers immediate drop without losing it
        Equal(0, q.TryTakeDueSurvivalDrop(t0, 1000, 10, weatherBlocked: true), "Toxic rain defers survival drop");
        Equal(3000, q.SurvivalMealsRemaining, "Deferred survival drop stays in queue");

        // Once clear, first 1000 survival drops immediately, next scheduled +10 days
        Equal(1000, q.TryTakeDueSurvivalDrop(t0 + 5000, 1000, 10, weatherBlocked: false), "First survival drop is 1000");
        Equal(2000, q.SurvivalMealsRemaining, "2000 survival meals remain");
        Equal(t0 + 5000 + 10 * BiomeMealRewardRules.TicksPerDay, q.NextSurvivalDropTick, "Next survival drop is +10 days");
        Equal(0, q.TryTakeDueSurvivalDrop(t0 + 5000 + 9 * BiomeMealRewardRules.TicksPerDay, 1000, 10, false), "Too early at +9 days");

        // Lavish first drop is delayed +1 day, then every 15 days
        Equal(0, q.TryTakeDueLavishDrop(t0 + 1000, 100, 15, false), "Lavish does not drop before Day +1");
        int tLav1 = t0 + BiomeMealRewardRules.FirstLavishDelayTicks;
        Equal(100, q.TryTakeDueLavishDrop(tLav1, 100, 15, false), "First lavish drop is 100 on Day +1");
        Equal(100, q.LavishMealsRemaining, "100 lavish meals remain");
        Equal(tLav1 + 15 * BiomeMealRewardRules.TicksPerDay, q.NextLavishDropTick, "Next lavish drop is +15 days");
        Equal(0, q.TryTakeDueLavishDrop(tLav1 + 14 * BiomeMealRewardRules.TicksPerDay, 100, 15, false), "Too early at +14 days");
        Equal(100, q.TryTakeDueLavishDrop(tLav1 + 15 * BiomeMealRewardRules.TicksPerDay, 100, 15, false), "Second lavish drop at +15 days");
        Equal(0, q.LavishMealsRemaining, "Lavish queue drained cleanly");
        Equal(-1, q.NextLavishDropTick, "Drained lavish queue resets timer to -1");

        // Back-to-back upgrade appends to active survival queue without overwriting timer
        int savedNextSurv = q.NextSurvivalDropTick;
        q.Enqueue(new BiomeMealReward(500, 100), t0 + 20000);
        Equal(2500, q.SurvivalMealsRemaining, "Appended survival meals add to remaining");
        Equal(savedNextSurv, q.NextSurvivalDropTick, "Existing survival drop schedule is preserved");
        Equal(100, q.LavishMealsRemaining, "Re-enqueued lavish meals start fresh");
        Equal(t0 + 20000 + BiomeMealRewardRules.FirstLavishDelayTicks, q.NextLavishDropTick, "Fresh lavish schedule uses Day +1");

        // Partial final batch drops exact remainder
        q.LoadState(350, 0, 100, -1);
        Equal(350, q.TryTakeDueSurvivalDrop(100, 1000, 10, false), "Remainder smaller than batch drops cleanly");
        Assert(!q.HasPendingDrops, "Queue is empty after final partial drop");

        Console.WriteLine("All BiomeMealRewardRules assertions passed.");
    }
}
