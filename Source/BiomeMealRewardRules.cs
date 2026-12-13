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

public readonly struct BiomeMealReward
{
    public int SurvivalMeals { get; }
    public int LavishMeals { get; }

    public int TotalMeals => SurvivalMeals + LavishMeals;

    public BiomeMealReward(int survivalMeals, int lavishMeals)
    {
        SurvivalMeals = survivalMeals > 0 ? survivalMeals : 0;
        LavishMeals = lavishMeals > 0 ? lavishMeals : 0;
    }
}

public static class BiomeMealRewardRules
{
    public const int TicksPerDay = 60000;
    public const int FirstLavishDelayTicks = TicksPerDay;

    public const int MealPacketStep = 50;
    public const int MinSurvivalBatchMeals = 50;
    public const int MaxSurvivalBatchMeals = 2000;
    public const int DefaultSurvivalBatchMeals = 1000;

    public const int MinLavishBatchMeals = 50;
    public const int MaxLavishBatchMeals = 1000;
    public const int DefaultLavishBatchMeals = 100;

    public const int DayPacketStep = 5;
    public const int MinCadenceDays = 5;
    public const int MaxCadenceDays = 60;
    public const int DefaultSurvivalCadenceDays = 10;
    public const int DefaultLavishCadenceDays = 15;

    public static int SnapMeals(int value, int min, int max)
    {
        int clamped = value < min ? min : (value > max ? max : value);
        int snapped = ((clamped + (MealPacketStep / 2)) / MealPacketStep) * MealPacketStep;
        if (snapped < min)
            return min;
        if (snapped > max)
            return max;
        return snapped;
    }

    public static int SnapSurvivalBatch(int value)
    {
        return SnapMeals(value, MinSurvivalBatchMeals, MaxSurvivalBatchMeals);
    }

    public static int SnapLavishBatch(int value)
    {
        return SnapMeals(value, MinLavishBatchMeals, MaxLavishBatchMeals);
    }

    public static int SnapCadenceDays(int value)
    {
        int clamped = value < MinCadenceDays ? MinCadenceDays : (value > MaxCadenceDays ? MaxCadenceDays : value);
        int snapped = ((clamped + (DayPacketStep / 2)) / DayPacketStep) * DayPacketStep;
        if (snapped < MinCadenceDays)
            return MinCadenceDays;
        if (snapped > MaxCadenceDays)
            return MaxCadenceDays;
        return snapped;
    }

    public static BiomeMealReward RewardForStep(string fromBiomeDefName)
    {
        if (string.IsNullOrEmpty(fromBiomeDefName))
            return default;

        switch (fromBiomeDefName)
        {
            case "ExtremeDesert":
            case "IceSheet":
                return new BiomeMealReward(2000, 100);
            case "Desert":
                return new BiomeMealReward(3000, 200);
            case "Tundra":
                return new BiomeMealReward(4000, 300);
            case "AridShrubland":
            case "Scarlands":
                return new BiomeMealReward(5000, 400);
            default:
                return default;
        }
    }

    // Sums every BiomeStep crossed from fromBiomeDefName to toBiomeDefName so
    // multi-step jumps (e.g. ExtremeDesert -> TemperateForest once pollution
    // clears) credit every intermediate milestone.
    public static BiomeMealReward RewardForTransition(
        string fromBiomeDefName,
        string toBiomeDefName,
        float averageTemperature)
    {
        if (string.IsNullOrEmpty(fromBiomeDefName) ||
            string.IsNullOrEmpty(toBiomeDefName) ||
            string.Equals(fromBiomeDefName, toBiomeDefName, StringComparison.Ordinal))
        {
            return default;
        }

        int totalSurvival = 0;
        int totalLavish = 0;
        string cursor = fromBiomeDefName;

        for (int guard = 0; guard < 10; guard++)
        {
            BiomeStep? maybeStep = BiomeProgressionRules.NextStepFor(cursor, averageTemperature);
            if (!maybeStep.HasValue)
                break;

            BiomeMealReward stepReward = RewardForStep(cursor);
            totalSurvival += stepReward.SurvivalMeals;
            totalLavish += stepReward.LavishMeals;

            string next = maybeStep.Value.TargetBiomeDefName;
            if (string.Equals(next, cursor, StringComparison.Ordinal))
                break;

            cursor = next;
            if (string.Equals(cursor, toBiomeDefName, StringComparison.Ordinal))
                return new BiomeMealReward(totalSurvival, totalLavish);
        }

        return totalSurvival > 0 || totalLavish > 0
            ? new BiomeMealReward(totalSurvival, totalLavish)
            : RewardForStep(fromBiomeDefName);
    }
}

public sealed class BiomeMealRewardQueue
{
    public int SurvivalMealsRemaining { get; private set; }
    public int LavishMealsRemaining { get; private set; }
    public int NextSurvivalDropTick { get; private set; } = -1;
    public int NextLavishDropTick { get; private set; } = -1;

    public bool HasPendingDrops => SurvivalMealsRemaining > 0 || LavishMealsRemaining > 0;

    public void LoadState(
        int survivalRemaining,
        int lavishRemaining,
        int nextSurvivalTick,
        int nextLavishTick)
    {
        SurvivalMealsRemaining = survivalRemaining > 0 ? survivalRemaining : 0;
        LavishMealsRemaining = lavishRemaining > 0 ? lavishRemaining : 0;
        NextSurvivalDropTick = SurvivalMealsRemaining > 0 ? nextSurvivalTick : -1;
        NextLavishDropTick = LavishMealsRemaining > 0 ? nextLavishTick : -1;
    }

    public void Enqueue(BiomeMealReward reward, int currentTick)
    {
        if (reward.SurvivalMeals > 0)
        {
            bool wasEmpty = SurvivalMealsRemaining <= 0 || NextSurvivalDropTick < 0;
            SurvivalMealsRemaining += reward.SurvivalMeals;
            if (wasEmpty)
                NextSurvivalDropTick = currentTick;
        }

        if (reward.LavishMeals > 0)
        {
            bool wasEmpty = LavishMealsRemaining <= 0 || NextLavishDropTick < 0;
            LavishMealsRemaining += reward.LavishMeals;
            if (wasEmpty)
                NextLavishDropTick = currentTick + BiomeMealRewardRules.FirstLavishDelayTicks;
        }
    }

    public int TryTakeDueSurvivalDrop(
        int currentTick,
        int configuredBatchSize,
        int configuredCadenceDays,
        bool weatherBlocked)
    {
        if (weatherBlocked || SurvivalMealsRemaining <= 0)
            return 0;

        if (NextSurvivalDropTick < 0)
            NextSurvivalDropTick = currentTick;

        if (currentTick < NextSurvivalDropTick)
            return 0;

        int batch = BiomeMealRewardRules.SnapSurvivalBatch(configuredBatchSize);
        int drop = Math.Min(SurvivalMealsRemaining, batch);
        SurvivalMealsRemaining -= drop;

        if (SurvivalMealsRemaining > 0)
        {
            int intervalTicks = BiomeMealRewardRules.SnapCadenceDays(configuredCadenceDays)
                * BiomeMealRewardRules.TicksPerDay;
            NextSurvivalDropTick = currentTick + intervalTicks;
        }
        else
        {
            NextSurvivalDropTick = -1;
        }

        return drop;
    }

    public int TryTakeDueLavishDrop(
        int currentTick,
        int configuredBatchSize,
        int configuredCadenceDays,
        bool weatherBlocked)
    {
        if (weatherBlocked || LavishMealsRemaining <= 0)
            return 0;

        if (NextLavishDropTick < 0)
            NextLavishDropTick = currentTick;

        if (currentTick < NextLavishDropTick)
            return 0;

        int batch = BiomeMealRewardRules.SnapLavishBatch(configuredBatchSize);
        int drop = Math.Min(LavishMealsRemaining, batch);
        LavishMealsRemaining -= drop;

        if (LavishMealsRemaining > 0)
        {
            int intervalTicks = BiomeMealRewardRules.SnapCadenceDays(configuredCadenceDays)
                * BiomeMealRewardRules.TicksPerDay;
            NextLavishDropTick = currentTick + intervalTicks;
        }
        else
        {
            NextLavishDropTick = -1;
        }

        return drop;
    }
}
