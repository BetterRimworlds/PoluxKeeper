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

// Pure 1:1 world-tile-to-map-cell pollution conversion rules shared by
// normal Toxic Rain and the Saturation Storm. Kept free of RimWorld/Unity
// types so the math can be verified directly by unit tests.
public static class ToxicRainTransferRules
{
    public const double RoundingTolerance = 0.0001;

    // Converts a requested world-tile pollution fraction into the number of
    // pollutable map cells to pollute so 1% of a world tile equals 1% of the
    // map's pollutable cells.
    public static int CellsForAllowance(
        float tilePollution,
        float requestedAllowance,
        int pollutableCells,
        bool finalSlice)
    {
        if (pollutableCells <= 0 || tilePollution <= 0f || requestedAllowance <= 0f)
            return 0;

        float effective = Math.Min(tilePollution, requestedAllowance);
        double raw = (double)effective * pollutableCells;
        if (finalSlice)
        {
            int roundedUp = (int)Math.Ceiling(raw - RoundingTolerance);
            return Math.Max(1, roundedUp);
        }

        return (int)Math.Floor(raw + RoundingTolerance);
    }

    // Converts the actual number of map cells polluted back into the world-tile
    // pollution fraction to subtract, capped at maxRemoval so a final slice
    // never subtracts more than remained on the tile.
    public static float WorldRemovalForCells(int placedCells, int pollutableCells, float maxRemoval)
    {
        if (placedCells <= 0 || pollutableCells <= 0 || maxRemoval <= 0f)
            return 0f;

        float byCells = (float)((double)placedCells / pollutableCells);
        return Math.Min(maxRemoval, byCells);
    }
}
