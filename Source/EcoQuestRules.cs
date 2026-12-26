/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxKeeper
 *
 * This file is licensed under the MIT License.
 *
 */

using System;

namespace BetterRimworlds.PoluxKeeper;

public static class EcoQuestConstants
{
    public const double QualificationThreshold = 0.05;
    public const int MaxTerrainStepIndex = 6;
    public const int CheckIntervalTicks = 2500;
    public const int DefaultCellsPerWastepack = 6;
}

public enum MealDeliveryScheduleKind
{
    ImminentBiomeDrop,
    ScheduledBiomeDrop,
    WeatherDelayedBiomeDrop,
    HostileHoldBiomeDrop,
    DisabledSettingsHold,
    InboundFreightReward,
    AwaitingNextBiomeMilestone,
    AllBiomeStipendsComplete
}

public readonly struct NextMealDeliveryInfo
{
    public MealDeliveryScheduleKind Kind { get; }
    public int PrimaryDueTick { get; }
    public int TicksUntilDue { get; }
    public int NextSurvivalBatch { get; }
    public int NextLavishBatch { get; }
    public bool PrimaryIncludesSurvival { get; }
    public bool PrimaryIncludesLavish { get; }
    public int ExpectedFreightMeals { get; }

    public bool HasPendingBiomeDrops => NextSurvivalBatch > 0 || NextLavishBatch > 0;

    public NextMealDeliveryInfo(
        MealDeliveryScheduleKind kind,
        int primaryDueTick,
        int ticksUntilDue,
        int nextSurvivalBatch,
        int nextLavishBatch,
        bool primaryIncludesSurvival,
        bool primaryIncludesLavish,
        int expectedFreightMeals)
    {
        Kind = kind;
        PrimaryDueTick = primaryDueTick;
        TicksUntilDue = ticksUntilDue;
        NextSurvivalBatch = nextSurvivalBatch;
        NextLavishBatch = nextLavishBatch;
        PrimaryIncludesSurvival = primaryIncludesSurvival;
        PrimaryIncludesLavish = primaryIncludesLavish;
        ExpectedFreightMeals = expectedFreightMeals;
    }
}

public static class EcoQuestRules
{
    public static int TerrainStepIndex(
        string defName,
        float fertility,
        bool isNatural,
        bool isWater,
        bool isFoundation,
        bool isFloor,
        bool hasMineableRock,
        out bool countsTowardLand)
    {
        return TerrainStepIndex(
            defName,
            fertility,
            isNatural,
            isWater,
            isFoundation,
            isFloor,
            hasMineableRock,
            isMountain: false,
            out countsTowardLand);
    }

    public static int TerrainStepIndex(
        string defName,
        float fertility,
        bool isNatural,
        bool isWater,
        bool isFoundation,
        bool isFloor,
        bool hasMineableRock,
        bool isMountain,
        out bool countsTowardLand)
    {
        countsTowardLand = false;
        if (isMountain || string.IsNullOrEmpty(defName) || hasMineableRock || isWater || isFoundation || isFloor)
            return 0;

        if (!isNatural && !FertilizerTerrainRules.IsRoughStone(defName))
            return 0;

        countsTowardLand = true;

        switch (defName)
        {
            case "SoftSand":
                return 0;
            case "Sand":
            case "Ice":
                return 1;
            case "Gravel":
                return 2;
            case "MossyTerrain":
                return 3;
            case "MarshyTerrain":
            case "Mud":
                return 4;
            case "Soil":
                return 5;
            case "SoilRich":
            case "Riverbank":
                return 6;
            default:
                if (FertilizerTerrainRules.IsRoughStone(defName))
                    return 1;
                if (fertility >= 1.4f)
                    return 6;
                if (fertility >= 1.0f)
                    return 5;
                if (fertility >= 0.7f)
                    return 2;
                return 1;
        }
    }

    public static int RemainingStepsForIndex(int stepIndex)
    {
        int clamped = Math.Max(0, Math.Min(EcoQuestConstants.MaxTerrainStepIndex, stepIndex));
        return EcoQuestConstants.MaxTerrainStepIndex - clamped;
    }

    public static long RemainingStepsFromCounts(
        int softSand,
        int sand,
        int rock,
        int gravel,
        int mossy,
        int mud,
        int marshy,
        int soil,
        int richSoil,
        int other)
    {
        return Math.Max(0, softSand) * 6L
             + (Math.Max(0, sand) + Math.Max(0, rock) + Math.Max(0, other)) * 5L
             + Math.Max(0, gravel) * 4L
             + Math.Max(0, mossy) * 3L
             + (Math.Max(0, mud) + Math.Max(0, marshy)) * 2L
             + Math.Max(0, soil) * 1L;
    }

    public static long EstimateFallbackCompletedSteps(
        int totalEnricherPacksApplied,
        long fertilizerOnlyTerrainSteps,
        int transitionsApplied,
        long currentRemainingSteps)
    {
        long enricherSteps = Math.Max(0L, totalEnricherPacksApplied) * 2L;
        long reconstructed = Math.Max(enricherSteps, Math.Max(0L, fertilizerOnlyTerrainSteps));

        if (transitionsApplied > 0 && currentRemainingSteps > 0)
        {
            long minBiomeSteps = (long)Math.Ceiling((0.25 * currentRemainingSteps) / 0.75);
            if (reconstructed < minBiomeSteps)
                reconstructed = minBiomeSteps;
        }

        return reconstructed;
    }

    public static double ComputeTerraformingFraction(
        long baselineRemainingSteps,
        long currentRemainingSteps,
        bool anyRestorationActivity)
    {
        if (baselineRemainingSteps <= 0)
            return anyRestorationActivity ? 1.0 : 0.0;

        double raw = (double)(baselineRemainingSteps - currentRemainingSteps) / baselineRemainingSteps;
        if (raw <= 0.0)
            return 0.0;
        if (raw >= 1.0)
            return 1.0;
        return raw;
    }

    public static bool MeetsQualificationThreshold(double terraformingFraction)
    {
        return terraformingFraction >= EcoQuestConstants.QualificationThreshold;
    }

    public static bool IsCompleted(double terraformingFraction, int remainingPollutionCells)
    {
        return terraformingFraction >= 1.0 && remainingPollutionCells <= 0;
    }

    /// <summary>
    /// Marks every non-rock cell reachable via cardinal steps from any non-rock cell on the
    /// four map borders. Sealed pockets enclosed inside mineable rock remain <c>false</c>.
    /// </summary>
    public static void MarkEdgeConnectedNonRockCells(
        int width,
        int height,
        bool[] blockedByRock,
        bool[] reachableOut,
        int[] queueScratch)
    {
        int total = width * height;
        if (width <= 0 || height <= 0 || blockedByRock == null || reachableOut == null || queueScratch == null
            || blockedByRock.Length < total || reachableOut.Length < total || queueScratch.Length < total)
        {
            return;
        }

        Array.Clear(reachableOut, 0, total);
        int head = 0;
        int tail = 0;

        for (int x = 0; x < width; x++)
        {
            int top = x;
            if (!blockedByRock[top] && !reachableOut[top])
            {
                reachableOut[top] = true;
                queueScratch[tail++] = top;
            }

            int bottom = (height - 1) * width + x;
            if (!blockedByRock[bottom] && !reachableOut[bottom])
            {
                reachableOut[bottom] = true;
                queueScratch[tail++] = bottom;
            }
        }

        for (int z = 1; z < height - 1; z++)
        {
            int rowStart = z * width;
            if (!blockedByRock[rowStart] && !reachableOut[rowStart])
            {
                reachableOut[rowStart] = true;
                queueScratch[tail++] = rowStart;
            }

            int rowEnd = rowStart + width - 1;
            if (!blockedByRock[rowEnd] && !reachableOut[rowEnd])
            {
                reachableOut[rowEnd] = true;
                queueScratch[tail++] = rowEnd;
            }
        }

        while (head < tail)
        {
            int idx = queueScratch[head++];
            int x = idx % width;
            int z = idx / width;

            if (x > 0)
            {
                int n = idx - 1;
                if (!blockedByRock[n] && !reachableOut[n])
                {
                    reachableOut[n] = true;
                    queueScratch[tail++] = n;
                }
            }

            if (x + 1 < width)
            {
                int n = idx + 1;
                if (!blockedByRock[n] && !reachableOut[n])
                {
                    reachableOut[n] = true;
                    queueScratch[tail++] = n;
                }
            }

            if (z > 0)
            {
                int n = idx - width;
                if (!blockedByRock[n] && !reachableOut[n])
                {
                    reachableOut[n] = true;
                    queueScratch[tail++] = n;
                }
            }

            if (z + 1 < height)
            {
                int n = idx + width;
                if (!blockedByRock[n] && !reachableOut[n])
                {
                    reachableOut[n] = true;
                    queueScratch[tail++] = n;
                }
            }
        }
    }

    public static NextMealDeliveryInfo ResolveNextMealDelivery(
        int nowTick,
        int survivalRemaining,
        int lavishRemaining,
        int nextSurvivalDropTick,
        int nextLavishDropTick,
        int snappedSurvivalBatch,
        int snappedLavishBatch,
        bool enableBiomeMealRewards,
        bool empireHostile,
        bool weatherBlocked,
        bool hasInboundFreight,
        int inboundFreightArrivalTick,
        int inboundFreightPackCount,
        int wastepacksPerSurvivalMeal,
        bool hasNextBiomeStep,
        int nextBiomeRewardSurvival,
        int nextBiomeRewardLavish)
    {
        int nextSurvivalBatch = survivalRemaining > 0
            ? Math.Min(survivalRemaining, Math.Max(1, snappedSurvivalBatch))
            : 0;
        int nextLavishBatch = lavishRemaining > 0
            ? Math.Min(lavishRemaining, Math.Max(1, snappedLavishBatch))
            : 0;

        int expectedFreightMeals = (hasInboundFreight && wastepacksPerSurvivalMeal > 0 && inboundFreightPackCount > 0)
            ? inboundFreightPackCount / wastepacksPerSurvivalMeal
            : 0;

        if (nextSurvivalBatch > 0 || nextLavishBatch > 0)
        {
            bool includeSurvival;
            bool includeLavish;
            int primaryDueTick;

            if (nextSurvivalBatch > 0 && nextLavishBatch > 0)
            {
                bool bothDueNow = nextSurvivalDropTick <= nowTick && nextLavishDropTick <= nowTick;
                if (bothDueNow || nextSurvivalDropTick == nextLavishDropTick)
                {
                    includeSurvival = true;
                    includeLavish = true;
                    primaryDueTick = Math.Min(nextSurvivalDropTick, nextLavishDropTick);
                }
                else if (nextSurvivalDropTick < nextLavishDropTick)
                {
                    includeSurvival = true;
                    includeLavish = false;
                    primaryDueTick = nextSurvivalDropTick;
                }
                else
                {
                    includeSurvival = false;
                    includeLavish = true;
                    primaryDueTick = nextLavishDropTick;
                }
            }
            else if (nextSurvivalBatch > 0)
            {
                includeSurvival = true;
                includeLavish = false;
                primaryDueTick = nextSurvivalDropTick;
            }
            else
            {
                includeSurvival = false;
                includeLavish = true;
                primaryDueTick = nextLavishDropTick;
            }

            int ticksUntil = Math.Max(0, primaryDueTick - nowTick);
            MealDeliveryScheduleKind kind;
            if (!enableBiomeMealRewards)
                kind = MealDeliveryScheduleKind.DisabledSettingsHold;
            else if (empireHostile)
                kind = MealDeliveryScheduleKind.HostileHoldBiomeDrop;
            else if (primaryDueTick <= nowTick)
                kind = weatherBlocked
                    ? MealDeliveryScheduleKind.WeatherDelayedBiomeDrop
                    : MealDeliveryScheduleKind.ImminentBiomeDrop;
            else
                kind = MealDeliveryScheduleKind.ScheduledBiomeDrop;

            return new NextMealDeliveryInfo(
                kind,
                primaryDueTick,
                ticksUntil,
                nextSurvivalBatch,
                nextLavishBatch,
                includeSurvival,
                includeLavish,
                expectedFreightMeals);
        }

        if (expectedFreightMeals > 0)
        {
            int ticksUntil = Math.Max(0, inboundFreightArrivalTick - nowTick);
            return new NextMealDeliveryInfo(
                MealDeliveryScheduleKind.InboundFreightReward,
                inboundFreightArrivalTick,
                ticksUntil,
                0,
                0,
                false,
                false,
                expectedFreightMeals);
        }

        if (hasNextBiomeStep && (nextBiomeRewardSurvival > 0 || nextBiomeRewardLavish > 0))
        {
            return new NextMealDeliveryInfo(
                MealDeliveryScheduleKind.AwaitingNextBiomeMilestone,
                0,
                0,
                0,
                0,
                false,
                false,
                0);
        }

        return new NextMealDeliveryInfo(
            MealDeliveryScheduleKind.AllBiomeStipendsComplete,
            0,
            0,
            0,
            0,
            false,
            false,
            0);
    }

    public static double ComputePoluxWastepackEquivalents(
        long poluxCellsCleaned,
        int cellsPerPack = EcoQuestConstants.DefaultCellsPerWastepack)
    {
        if (poluxCellsCleaned <= 0 || cellsPerPack <= 0)
            return 0.0;
        return (double)poluxCellsCleaned / cellsPerPack;
    }

    public static double ComputeTotalDisposedWastepackEquivalents(
        long poluxCellsCleaned,
        int packsAtomized,
        int packsShippedDelivered,
        int cellsPerPack = EcoQuestConstants.DefaultCellsPerWastepack)
    {
        return ComputePoluxWastepackEquivalents(poluxCellsCleaned, cellsPerPack)
             + Math.Max(0, packsAtomized)
             + Math.Max(0, packsShippedDelivered);
    }
}
