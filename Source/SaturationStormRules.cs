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

public enum SaturationStopReason
{
    None = 0,
    MapSaturated = 1,
    BorderClean = 2,
    SolarFlare = 3,
    PowerLost = 4,
    AttractorUnavailable = 5
}

// Pure scheduling and stop-condition rules for the Toxic Rain Attractor's
// Saturation Storm action. Kept free of RimWorld/Unity types so the math
// can be verified directly by unit tests.
public static class SaturationStormRules
{
    // Pulls 10% (0.10 tile-units) per 12 in-game hours (30,000 ticks) from each
    // bordering world tile.
    public const float RatePer12Hours = 0.10f;
    public const int HalfDayTicks = 30000;

    // 750 ticks = 1/40th of 12 hours (18 in-game minutes, 3 rare ticks).
    // Yields 0.0025 per drop = exactly 5 wastepacks per land tile per drop.
    public const int DropIntervalTicks = 750;

    // 99.95%+ rounds to 100.0% in 1-decimal map readouts.
    public const float MapSaturationThreshold = 0.9995f;

    // Effectively 0.00% world tile pollution.
    public const float BorderCleanEpsilon = 0.00001f;

    public static bool IsMapSaturated(int pollutedCells, int pollutableCells)
    {
        if (pollutableCells <= 0)
            return false;

        return pollutedCells >= pollutableCells
            || (float)pollutedCells / pollutableCells >= MapSaturationThreshold;
    }

    public static bool IsBorderClean(float maxBorderPollution)
    {
        return maxBorderPollution <= BorderCleanEpsilon;
    }

    public static float AllowanceForTicks(int ticks)
    {
        if (ticks <= 0)
            return 0f;

        return RatePer12Hours * ticks / HalfDayTicks;
    }

    public static float NextPendingAllowance(float previousPending, int ticks)
    {
        float next = Math.Max(0f, previousPending) + AllowanceForTicks(ticks);
        return Math.Min(RatePer12Hours, next);
    }

    public static bool ShouldUseFinalSlice(float tilePollution, float requestedAllowance)
    {
        return tilePollution <= requestedAllowance + BorderCleanEpsilon;
    }

    public static float RemainingPendingAfterTransfer(
        float requestedAllowance,
        float removed,
        float tilePollutionAfter)
    {
        if (tilePollutionAfter <= BorderCleanEpsilon)
            return 0f;

        return Math.Max(0f, requestedAllowance - removed);
    }

    public static SaturationStopReason EvaluateStopReason(
        bool attractorAvailable,
        bool solarFlareActive,
        bool hasPower,
        int pollutedCells,
        int pollutableCells,
        float maxBorderPollution)
    {
        if (!attractorAvailable)
            return SaturationStopReason.AttractorUnavailable;
        if (solarFlareActive)
            return SaturationStopReason.SolarFlare;
        if (!hasPower)
            return SaturationStopReason.PowerLost;
        if (IsMapSaturated(pollutedCells, pollutableCells))
            return SaturationStopReason.MapSaturated;
        if (IsBorderClean(maxBorderPollution))
            return SaturationStopReason.BorderClean;

        return SaturationStopReason.None;
    }
}
