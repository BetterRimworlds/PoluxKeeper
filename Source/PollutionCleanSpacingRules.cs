using System;
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

// Pure rules for pollution-cleaning suction batch prediction and inter-cleaner
// spacing. Kept free of Verse/RimWorld types so the standalone test suite can
// verify batch claims, room boundaries, spacing thresholds, compact-cluster
// fallback, and non-clobber locks directly.
public static class PollutionCleanSpacingRules
{
    public const int MaxCellsPerJob = 6;
    public const int SuctionRadius = 10;
    public const int SuctionRadiusSquared = 100;
    public const int PreferredSpacingRadius = 20;
    public const int PreferredSpacingRadiusSquared = 400;
    public const int SuspendSpacingThreshold = 30;

    // Predicts the up-to-6 polluted cells that a ClearPollution job rooted at
    // (rootX, rootZ) will absorb, mirroring vanilla's two-pass radial order:
    //   Pass 1: cells in PollutionClear with distSq < 100, same room, unclaimed
    //   Pass 2: any polluted cell with distSq <= 100, same room, unclaimed
    // The batch always starts with the root cell itself when in bounds.
    public static int PredictSuctionBatch(
        int rootX,
        int rootZ,
        int mapWidth,
        int mapHeight,
        IReadOnlyList<(int dx, int dz)> radialOffsets,
        Func<int, bool> isInPollutionClear,
        Func<int, bool> isPolluted,
        Func<int, bool> isSameRoomAsRoot,
        Func<int, bool> isClaimedByOther,
        int[] destination,
        int maxCells = MaxCellsPerJob)
    {
        if (destination == null || destination.Length == 0 || maxCells <= 0)
            return 0;

        if (mapWidth <= 0 || mapHeight <= 0 ||
            rootX < 0 || rootX >= mapWidth ||
            rootZ < 0 || rootZ >= mapHeight)
            return 0;

        int limit = maxCells < destination.Length ? maxCells : destination.Length;
        int rootIndex = rootZ * mapWidth + rootX;
        destination[0] = rootIndex;
        int count = 1;

        if (count >= limit || radialOffsets == null || isPolluted == null)
            return count;

        // Pass 1: PollutionClear cells strictly within suction radius (distSq < 100).
        if (isInPollutionClear != null)
        {
            for (int i = 0; i < radialOffsets.Count && count < limit; i++)
            {
                int dx = radialOffsets[i].dx;
                int dz = radialOffsets[i].dz;
                int distSq = dx * dx + dz * dz;
                if (distSq >= SuctionRadiusSquared)
                    continue;

                int x = rootX + dx;
                int z = rootZ + dz;
                if (x < 0 || x >= mapWidth || z < 0 || z >= mapHeight)
                    continue;

                int index = z * mapWidth + x;
                if (Contains(destination, count, index))
                    continue;
                if (!isInPollutionClear(index) || !isPolluted(index))
                    continue;
                if (isSameRoomAsRoot != null && !isSameRoomAsRoot(index))
                    continue;
                if (isClaimedByOther != null && isClaimedByOther(index))
                    continue;

                destination[count++] = index;
            }
        }

        // Pass 2: Any polluted cell within suction radius (distSq <= 100).
        for (int i = 0; i < radialOffsets.Count && count < limit; i++)
        {
            int dx = radialOffsets[i].dx;
            int dz = radialOffsets[i].dz;
            int distSq = dx * dx + dz * dz;
            if (distSq > SuctionRadiusSquared)
                continue;

            int x = rootX + dx;
            int z = rootZ + dz;
            if (x < 0 || x >= mapWidth || z < 0 || z >= mapHeight)
                continue;

            int index = z * mapWidth + x;
            if (Contains(destination, count, index))
                continue;
            if (!isPolluted(index))
                continue;
            if (isSameRoomAsRoot != null && !isSameRoomAsRoot(index))
                continue;
            if (isClaimedByOther != null && isClaimedByOther(index))
                continue;

            destination[count++] = index;
        }

        return count;
    }

    public static bool ShouldEnforceSpacing(int cleanablePollutedCount, bool anyUnclaimedOutsideSpacingHalo)
    {
        return cleanablePollutedCount > SuspendSpacingThreshold && anyUnclaimedOutsideSpacingHalo;
    }

    // Returns true when (cellX, cellZ) is strictly closer than the spacing
    // radius (distSq < spacingRadiusSquared) to any active cleaner's root.
    public static bool IsWithinSpacingHalo(
        int cellX,
        int cellZ,
        IReadOnlyList<(int x, int z)> activeRoots,
        int spacingRadiusSquared = PreferredSpacingRadiusSquared)
    {
        if (activeRoots == null || activeRoots.Count == 0 || spacingRadiusSquared <= 0)
            return false;

        for (int i = 0; i < activeRoots.Count; i++)
        {
            int dx = cellX - activeRoots[i].x;
            int dz = cellZ - activeRoots[i].z;
            if (dx * dx + dz * dz < spacingRadiusSquared)
                return true;
        }

        return false;
    }

    public static bool CanAssignCell(
        bool isClaimedByOther,
        bool isWithinSpacingHalo,
        int cleanablePollutedCount,
        bool anyUnclaimedOutsideSpacingHalo)
    {
        if (isClaimedByOther)
            return false;

        if (ShouldEnforceSpacing(cleanablePollutedCount, anyUnclaimedOutsideSpacingHalo) && isWithinSpacingHalo)
            return false;

        return true;
    }

    public static bool CanUnpolluteCell(bool vanillaCanUnpollute, bool isClaimedByOther)
    {
        return vanillaCanUnpollute && !isClaimedByOther;
    }

    private static bool Contains(int[] values, int count, int target)
    {
        for (int i = 0; i < count; i++)
        {
            if (values[i] == target)
                return true;
        }

        return false;
    }
}
