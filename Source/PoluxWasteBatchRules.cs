using System;
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

public readonly struct PoluxRoutePoint
{
    public readonly int Index;
    public readonly int X;
    public readonly int Z;

    public PoluxRoutePoint(int index, int x, int z)
    {
        Index = index;
        X = x;
        Z = z;
    }
}

// Pure rules for multi-tree wastepack batching and storage-first source
// selection. Kept free of Verse/RimWorld types so the standalone test suite can
// verify it directly.
public static class PoluxWasteBatchRules
{
    public const int MaxBatchSize = 5;

    // A hauler carries at most MaxBatchSize (5) wastepacks, bounded by carry
    // capacity and the available source stack.
    public static int ComputeBatchCapacity(int pawnMaxCarry, int sourceStackCount)
    {
        if (pawnMaxCarry <= 0 || sourceStackCount <= 0)
            return 0;
        return Math.Min(MaxBatchSize, Math.Min(pawnMaxCarry, sourceStackCount));
    }

    // Prefer wastepacks already hauled into central storage. Only fall back to
    // loose wastepacks when no wastepack storage with free space is configured,
    // so normal Hauling moves loose packs into storage first.
    public static bool ShouldUseLoosePacks(
        bool hasStoredPacks,
        bool hasConfiguredStorageWithSpace)
    {
        if (hasStoredPacks)
            return false;
        return !hasConfiguredStorageWithSpace;
    }

    // When choosing among candidate stacks, prefer stacks large enough to fill
    // the desired batch (or the largest available stack if none reaches it).
    public static int PreferredMinimumStack(int maxAvailableStack, int desiredBatch)
    {
        if (maxAvailableStack <= 0 || desiredBatch <= 0)
            return 0;
        return Math.Min(maxAvailableStack, desiredBatch);
    }

    // Orders delivery stops by greedy nearest-neighbor starting from the pickup
    // point so a hauler carrying up to 5 packs walks a short path through the
    // grove without backtracking.
    public static List<int> OrderRoute(
        int startX,
        int startZ,
        IReadOnlyList<PoluxRoutePoint> points)
    {
        List<int> order = new List<int>(points?.Count ?? 0);
        if (points == null || points.Count == 0)
            return order;

        bool[] used = new bool[points.Count];
        int curX = startX;
        int curZ = startZ;

        for (int step = 0; step < points.Count; step++)
        {
            int best = -1;
            long bestDistSq = long.MaxValue;

            for (int i = 0; i < points.Count; i++)
            {
                if (used[i])
                    continue;

                long dx = points[i].X - curX;
                long dz = points[i].Z - curZ;
                long distSq = dx * dx + dz * dz;
                if (distSq < bestDistSq ||
                    (distSq == bestDistSq && best >= 0 && points[i].Index < points[best].Index))
                {
                    bestDistSq = distSq;
                    best = i;
                }
            }

            if (best < 0)
                break;

            used[best] = true;
            order.Add(points[best].Index);
            curX = points[best].X;
            curZ = points[best].Z;
        }

        return order;
    }
}
