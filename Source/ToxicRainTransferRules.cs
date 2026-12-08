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
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

// Pure 1:1 world-tile-to-map-cell pollution conversion rules shared by
// normal Toxic Rain and the Saturation Storm. Kept free of RimWorld/Unity
// types so the math can be verified directly by unit tests.
public static class ToxicRainTransferRules
{
    public const double RoundingTolerance = 0.0001;
    public const float AllocationEpsilon = 0.0000001f;

    // Splits a total storm-step budget evenly across all currently polluted
    // bordering tiles. When a tile runs out of pollution before consuming its
    // equal share, the unspent remainder is redistributed evenly among the
    // remaining polluted tiles until totalAllowance is met or every tile is
    // drained.
    public static float[] DistributeBudget(IReadOnlyList<float> tilePollutions, float totalAllowance)
    {
        if (tilePollutions == null || tilePollutions.Count == 0)
            return Array.Empty<float>();

        float[] allocations = new float[tilePollutions.Count];
        if (totalAllowance <= 0f)
            return allocations;

        double[] available = new double[tilePollutions.Count];
        double[] taken = new double[tilePollutions.Count];
        int activeCount = 0;
        for (int i = 0; i < tilePollutions.Count; i++)
        {
            double p = tilePollutions[i];
            if (p > AllocationEpsilon)
            {
                available[i] = p;
                activeCount++;
            }
        }

        double remaining = totalAllowance;
        while (remaining > AllocationEpsilon && activeCount > 0)
        {
            double share = remaining / activeCount;
            double takenThisPass = 0.0;
            int nextActive = 0;

            for (int i = 0; i < available.Length; i++)
            {
                if (available[i] <= AllocationEpsilon)
                    continue;

                double take = Math.Min(share, available[i]);
                taken[i] += take;
                available[i] -= take;
                takenThisPass += take;
                if (available[i] > AllocationEpsilon)
                    nextActive++;
            }

            remaining -= takenThisPass;
            activeCount = nextActive;
            if (takenThisPass <= AllocationEpsilon)
                break;
        }

        for (int i = 0; i < taken.Length; i++)
            allocations[i] = (float)taken[i];

        return allocations;
    }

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
