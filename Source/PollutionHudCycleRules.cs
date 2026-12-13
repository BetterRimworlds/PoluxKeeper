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

using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

public static class PollutionHudCycleRules
{
    public const int MaxCycleSpots = 10;

    public static bool CanCycle(int pollutedCount) =>
        pollutedCount > 0 && pollutedCount <= MaxCycleSpots;

    public static bool TryGetNextCellIndex(
        IReadOnlyList<int> sortedCellIndices,
        int lastVisitedCellIndex,
        out int nextCellIndex)
    {
        if (sortedCellIndices == null || !CanCycle(sortedCellIndices.Count))
        {
            nextCellIndex = -1;
            return false;
        }

        for (int i = 0; i < sortedCellIndices.Count; i++)
        {
            int candidate = sortedCellIndices[i];
            if (candidate > lastVisitedCellIndex)
            {
                nextCellIndex = candidate;
                return true;
            }
        }

        nextCellIndex = sortedCellIndices[0];
        return true;
    }
}
