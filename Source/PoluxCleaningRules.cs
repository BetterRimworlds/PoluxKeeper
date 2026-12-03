/*
 * This file is part of BetterRimworlds.PoluxKeeper.
 * Licensed under the MIT License.
 */

using System;
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

// Pure coordinated-cleaning phase and scheduling math. Kept free of game and
// engine types so the standalone test suite can verify the 3x3 stagger, the
// 300-tick prime, and the nine-hour minimum exactly as the game runs them.
public static class PoluxCleaningRules
{
    public const int TicksPerHour = 2500;
    public const int PrimeTicks = 300;
    public const int PhaseCount = 9;
    public const int CooldownTicks = PhaseCount * TicksPerHour; // 22,500 ticks (9h)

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

    // Derives a phase from repeating position-based row/column indices on a
    // regular farm, with a deterministic fallback for irregular groves.
    public static int PhaseForGridCell(int x, int z, int stepX, int stepZ)
    {
        if (stepX > 0 && stepZ > 0)
        {
            int col = PositiveMod(FloorDiv(x, stepX), 3);
            int row = PositiveMod(FloorDiv(z, stepZ), 3);
            return StaggeredPhase3x3[row, col];
        }

        return PositiveMod(HashCombineInt(x, z), PhaseCount);
    }

    // O(N log N) dominant spacing detector per axis. Groups positions by row
    // and by column, counts adjacent deltas within 1..maxStep, and picks the
    // most frequent delta, tie-breaking by the smallest step.
    public static (int stepX, int stepZ) DetectDominantGridSteps(
        IReadOnlyList<(int x, int z)> positions, int maxStep)
    {
        if (positions == null || positions.Count < 2 || maxStep < 1)
            return (0, 0);

        List<(int x, int z)> sorted = new List<(int x, int z)>(positions);
        Dictionary<int, int> deltaCounts = new Dictionary<int, int>();

        sorted.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
        CollectDeltas(sorted, deltaCounts, maxStep, horizontal: true);
        int stepX = MostFrequentDelta(deltaCounts);

        sorted.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z));
        deltaCounts.Clear();
        CollectDeltas(sorted, deltaCounts, maxStep, horizontal: false);
        int stepZ = MostFrequentDelta(deltaCounts);

        return (stepX, stepZ);
    }

    private static void CollectDeltas(
        List<(int x, int z)> sorted,
        Dictionary<int, int> deltaCounts,
        int maxStep,
        bool horizontal)
    {
        for (int i = 1; i < sorted.Count; i++)
        {
            (int x, int z) previous = sorted[i - 1];
            (int x, int z) current = sorted[i];

            if (horizontal)
            {
                if (current.z != previous.z)
                    continue;
            }
            else if (current.x != previous.x)
            {
                continue;
            }

            int delta = horizontal ? current.x - previous.x : current.z - previous.z;
            if (delta < 1 || delta > maxStep)
                continue;

            deltaCounts.TryGetValue(delta, out int count);
            deltaCounts[delta] = count + 1;
        }
    }

    private static int MostFrequentDelta(Dictionary<int, int> deltaCounts)
    {
        int bestDelta = 0;
        int bestCount = 0;
        foreach (KeyValuePair<int, int> pair in deltaCounts)
        {
            if (pair.Value > bestCount || (pair.Value == bestCount && pair.Key < bestDelta))
            {
                bestDelta = pair.Key;
                bestCount = pair.Value;
            }
        }
        return bestDelta;
    }

    // A clean footprint parks 300 ticks before its next allowed clean, so a
    // new spill can wake it without ever violating the nine-hour minimum.
    public static int PrimeReadyTick(int nextAllowedCleanTick)
    {
        return nextAllowedCleanTick > PrimeTicks ? nextAllowedCleanTick - PrimeTicks : 0;
    }

    public static bool IsPrimedAt(bool primingPath, int nextAllowedCleanTick, int now)
    {
        return primingPath && now >= PrimeReadyTick(nextAllowedCleanTick);
    }

    // Exact phase-slot calculation across the repeating nine-hour cycle.
    public static int NextRegularTurnAtOrAfter(int phase, int subOffset, int earliestTick)
    {
        int slot = phase * TicksPerHour + subOffset;
        int rem = PositiveMod(earliestTick, CooldownTicks);
        int delta = slot - rem;
        if (delta < 0)
            delta += CooldownTicks;
        return earliestTick + delta;
    }

    // A primed ring cleans 300 ticks after assignment. Otherwise it waits for
    // its next regular phase slot at or after the earliest allowed tick.
    public static int ComputeDueTick(
        bool primingPath, int nextAllowedCleanTick, int phase, int subOffset, int now)
    {
        int minAllowed = Math.Max(now + PrimeTicks, nextAllowedCleanTick);
        if (IsPrimedAt(primingPath, nextAllowedCleanTick, now))
            return minAllowed;
        return NextRegularTurnAtOrAfter(phase, subOffset, minAllowed);
    }

    // Stable offset within the hourly phase, spreading distant blocks without
    // lengthening any individual ring's nine-hour cycle.
    public static int ComputeSubOffset(int x, int z)
    {
        uint hash = (uint)HashCombineInt(x * 73856093, z * 19349663);
        return (int)(hash % TicksPerHour);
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
        if (modulus <= 0)
            return 0;
        int m = value % modulus;
        return m < 0 ? m + modulus : m;
    }

    // Pure integer hash used so identical positions always map to the same
    // offset, with no game dependency.
    private static int HashCombineInt(int seed, int value)
    {
        uint sum = unchecked((uint)value + 2654435769u);
        sum = unchecked(sum + (uint)(seed << 6));
        sum = unchecked(sum + (uint)(seed >> 2));
        return unchecked((int)((uint)seed ^ sum));
    }
}
