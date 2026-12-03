using System;
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

public readonly struct PoluxRoutePoint
{
    public readonly int Index;
    public readonly int X;
    public readonly int Z;
    public readonly bool IsPrimed;

    public PoluxRoutePoint(int index, int x, int z, bool isPrimed = false)
    {
        Index = index;
        X = x;
        Z = z;
        IsPrimed = isPrimed;
    }
}

// Pure rules for multi-tree wastepack batching. Kept free of Verse/RimWorld
// types so the standalone test suite can verify it directly.
public static class PoluxWasteBatchRules
{
    public const int MaxBatchSize = 5;

    // When a ready tree has at most this many polluted cells left, dispatch
    // immediately even if a full batch of 5 has not accumulated yet, so the
    // tree never goes idle waiting for a batch (2 cells = 12 in-game hours).
    public const int UrgentPollutedCellThreshold = 2;

    // A hauler carries at most MaxBatchSize (5) wastepacks, bounded by carry
    // capacity and the available source packs.
    public static int ComputeBatchCapacity(int pawnMaxCarry, int availablePacks)
    {
        if (pawnMaxCarry <= 0 || availablePacks <= 0)
            return 0;
        return Math.Min(MaxBatchSize, Math.Min(pawnMaxCarry, availablePacks));
    }

    // How many wastepacks a tree can absorb right now without exceeding its
    // configured buffer (or its pump footprint).
    public static int RemainingPackCapacity(
        int pollutedCells,
        int cellsPerPack,
        int maxBufferPacks,
        int footprintCells)
    {
        if (cellsPerPack <= 0 || maxBufferPacks <= 0 || footprintCells <= 0)
            return 0;
        int buffer = Math.Min(cellsPerPack * maxBufferPacks, footprintCells);
        int freeCells = buffer - Math.Max(0, pollutedCells);
        return freeCells >= cellsPerPack ? freeCells / cellsPerPack : 0;
    }

    // Avoid sending a hauler across the map with a single wastepack while every
    // ready tree still has hours of pollution left to clean. Dispatch once a
    // full carry batch is ready and available, or immediately when any ready
    // tree is getting close to running dry.
    public static bool ShouldDispatchBatch(
        int effectiveBatchPacks,
        int pawnMaxCarry,
        bool hasUrgentTree)
    {
        if (effectiveBatchPacks <= 0 || pawnMaxCarry <= 0)
            return false;
        if (hasUrgentTree)
            return true;
        int targetBatch = Math.Min(MaxBatchSize, pawnMaxCarry);
        return effectiveBatchPacks >= targetBatch;
    }

    // When choosing among candidate stacks, prefer stacks large enough to fill
    // the desired batch (or the largest available stack if none reaches it).
    public static int PreferredMinimumStack(int maxAvailableStack, int desiredBatch)
    {
        if (maxAvailableStack <= 0 || desiredBatch <= 0)
            return 0;
        return Math.Min(maxAvailableStack, desiredBatch);
    }

    // Visits primed trees first, using greedy nearest-neighbor ordering within
    // each readiness class, starting from the pickup point.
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
                if (best < 0 ||
                    (points[i].IsPrimed && !points[best].IsPrimed) ||
                    (points[i].IsPrimed == points[best].IsPrimed &&
                     (distSq < bestDistSq ||
                      (distSq == bestDistSq && points[i].Index < points[best].Index))))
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
