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

/// <summary>
/// Pure scheduling and 9-phase staggering rules for coordinated Polux cleaning.
/// Kept free of RimWorld/Verse/Unity dependencies so unit tests execute the
/// exact same math as the runtime coordinator.
/// </summary>
public static class PoluxCleaningRules
{
    public const int TicksPerHour = 2500;
    public const int PrimeTicks = 300;
    public const int PhaseCount = 9;
    public const int CooldownTicks = PhaseCount * TicksPerHour; // 22,500

    // Matches PLAN-CoordinatedCleaning.md:
    //   Row 0: T1 (+9h)=0,  T7 (+15h)=6, T3 (+10h)=1
    //   Row 1: T6 (+13h)=4, T5 (+11h)=2, T8 (+16h)=7
    //   Row 2: T4 (+12h)=3, T9 (+17h)=8, T2 (+14h)=5
    // Regular order: T1 -> T3 -> T5 -> T4 -> T6 -> T2 -> T7 -> T8 -> T9
    private static readonly int[,] StaggeredPhase3x3 =
    {
        { 0, 6, 1 },
        { 4, 2, 7 },
        { 3, 8, 5 }
    };

    public static int PhaseForGridCell(int x, int z, int stepX, int stepZ)
    {
        if (stepX > 0 && stepZ > 0)
        {
            int col = PositiveMod(FloorDiv(x, stepX), 3);
            int row = PositiveMod(FloorDiv(z, stepZ), 3);
            return StaggeredPhase3x3[row, col];
        }

        unchecked
        {
            int hash = (x * 73856093) ^ (z * 19349663);
            return PositiveMod(hash, PhaseCount);
        }
    }

    public static (int stepX, int stepZ) DetectDominantGridSteps(
        IReadOnlyList<(int x, int z)> positions,
        int maxStep)
    {
        if (positions == null || positions.Count < 2 || maxStep < 1)
            return (0, 0);

        int count = positions.Count;
        var sorted = new List<(int x, int z)>(count);
        for (int i = 0; i < count; i++)
            sorted.Add(positions[i]);

        int[] deltaCounts = new int[maxStep + 1];

        // X spacing: group by z, sort by x, count adjacent dx in 1..maxStep.
        sorted.Sort((a, b) =>
        {
            int cmp = a.z.CompareTo(b.z);
            return cmp != 0 ? cmp : a.x.CompareTo(b.x);
        });
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].z != sorted[i - 1].z)
                continue;
            int dx = sorted[i].x - sorted[i - 1].x;
            if (dx >= 1 && dx <= maxStep)
                deltaCounts[dx]++;
        }
        int stepX = PickDominantDelta(deltaCounts);

        // Z spacing: group by x, sort by z, count adjacent dz in 1..maxStep.
        Array.Clear(deltaCounts, 0, deltaCounts.Length);
        sorted.Sort((a, b) =>
        {
            int cmp = a.x.CompareTo(b.x);
            return cmp != 0 ? cmp : a.z.CompareTo(b.z);
        });
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].x != sorted[i - 1].x)
                continue;
            int dz = sorted[i].z - sorted[i - 1].z;
            if (dz >= 1 && dz <= maxStep)
                deltaCounts[dz]++;
        }
        int stepZ = PickDominantDelta(deltaCounts);

        return (stepX, stepZ);
    }

    public static int PrimeReadyTick(int nextAllowedCleanTick)
    {
        return nextAllowedCleanTick > PrimeTicks
            ? nextAllowedCleanTick - PrimeTicks
            : 0;
    }

    public static bool IsPrimedAt(bool primingPath, int nextAllowedCleanTick, int now)
    {
        return primingPath && now >= PrimeReadyTick(nextAllowedCleanTick);
    }

    public static int NextRegularTurnAtOrAfter(int phase, int subOffset, int earliestTick)
    {
        int slot = phase * TicksPerHour + subOffset;
        int rem = PositiveMod(earliestTick, CooldownTicks);
        int delta = slot - rem;
        if (delta < 0)
            delta += CooldownTicks;
        return earliestTick + delta;
    }

    public static int ComputeDueTick(
        bool primingPath,
        int nextAllowedCleanTick,
        int phase,
        int subOffset,
        int now)
    {
        int minAllowed = Math.Max(now + PrimeTicks, nextAllowedCleanTick);
        if (IsPrimedAt(primingPath, nextAllowedCleanTick, now))
            return minAllowed;
        return NextRegularTurnAtOrAfter(phase, subOffset, minAllowed);
    }

    public static int ComputeSubOffset(int x, int z)
    {
        unchecked
        {
            uint hash = (uint)((x * 73856093) ^ (z * 19349663));
            hash ^= hash >> 16;
            hash *= 0x85ebca6b;
            hash ^= hash >> 13;
            return (int)(hash % TicksPerHour);
        }
    }

    public static int FloorDiv(int a, int b)
    {
        int q = a / b;
        int r = a % b;
        if (r != 0 && ((a < 0) ^ (b < 0)))
            q--;
        return q;
    }

    public static int PositiveMod(int value, int modulus)
    {
        int m = value % modulus;
        return m < 0 ? m + modulus : m;
    }

    private static int PickDominantDelta(int[] deltaCounts)
    {
        int bestStep = 0;
        int bestCount = 0;
        for (int d = 1; d < deltaCounts.Length; d++)
        {
            if (deltaCounts[d] > bestCount)
            {
                bestCount = deltaCounts[d];
                bestStep = d;
            }
        }
        return bestStep;
    }
}
