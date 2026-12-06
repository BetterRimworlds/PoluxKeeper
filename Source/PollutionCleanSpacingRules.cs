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
    // A cleaner's spacing halo is a 3x3 square centered on the tile it is
    // cleaning, so cleaners may work within two tiles of each other.
    public const int SpacingHaloHalfWidth = 1;
    public const int SuspendSpacingThreshold = 30;

    // Cluster labels stored in the coordinator's component grid.
    public const int ComponentNotCleanable = -2;
    public const int ComponentUnlabeled = -1;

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

    // Spacing is a per-cluster decision. A compact cluster whose unclaimed cells
    // all sit inside an active cleaner's 3x3 halo must not be starved just
    // because some unrelated pocket elsewhere on the map has cells outside a
    // halo: another cleaner may join and claim its own 6-cell batch.
    public static bool ShouldEnforceSpacing(int clusterCellCount, bool anyUnclaimedOutsideSpacingHalo)
    {
        return clusterCellCount > SuspendSpacingThreshold && anyUnclaimedOutsideSpacingHalo;
    }

    // Labels the 4-connected clusters of cleanable cells and reports, per cluster,
    // its cell count and whether any unclaimed cell lies outside every active
    // cleaner's spacing halo. Only cleaned cells inside the pollution-removal area
    // are passed in, so pollution left inside Polux groves never joins a cluster.
    //
    // Component ids are kept in componentIds: ComponentNotCleanable for cells that
    // are not part of the input, ComponentUnlabeled while the flood fill is running,
    // and a cluster index once labeled. labeledCells remembers the previous run's
    // output so the next run can reset only those cells instead of the whole grid.
    public static int LabelSpacingClusters(
        int mapWidth,
        int mapHeight,
        IReadOnlyList<int> cleanableCells,
        int[] cellOwnerJobId,
        bool[] spacingHaloGrid,
        int[] componentIds,
        List<int> labeledCells,
        List<int> componentCellCounts,
        List<bool> componentHasUnclaimedOutsideHalo,
        List<int> stack)
    {
        if (mapWidth <= 0 || mapHeight <= 0 ||
            cleanableCells == null || componentIds == null ||
            labeledCells == null || componentCellCounts == null ||
            componentHasUnclaimedOutsideHalo == null || stack == null)
            return 0;

        int totalCells = mapWidth * mapHeight;
        if (componentIds.Length < totalCells)
            return 0;

        for (int i = 0; i < labeledCells.Count; i++)
        {
            int index = labeledCells[i];
            if (index >= 0 && index < totalCells)
                componentIds[index] = ComponentNotCleanable;
        }

        labeledCells.Clear();
        componentCellCounts.Clear();
        componentHasUnclaimedOutsideHalo.Clear();
        stack.Clear();

        for (int i = 0; i < cleanableCells.Count; i++)
        {
            int index = cleanableCells[i];
            if (index >= 0 && index < totalCells)
                componentIds[index] = ComponentUnlabeled;
        }

        int ownerLen = cellOwnerJobId?.Length ?? 0;
        int haloLen = spacingHaloGrid?.Length ?? 0;

        int componentCount = 0;
        for (int i = 0; i < cleanableCells.Count; i++)
        {
            int seed = cleanableCells[i];
            if (seed < 0 || seed >= totalCells || componentIds[seed] != ComponentUnlabeled)
                continue;

            int componentId = componentCount++;
            componentIds[seed] = componentId;
            stack.Add(seed);
            int cellCount = 0;
            bool hasUnclaimedOutsideHalo = false;

            while (stack.Count > 0)
            {
                int last = stack.Count - 1;
                int index = stack[last];
                stack.RemoveAt(last);

                cellCount++;
                labeledCells.Add(index);

                if (!hasUnclaimedOutsideHalo)
                {
                    int owner = index < ownerLen ? cellOwnerJobId[index] : -1;
                    bool insideHalo = index < haloLen && spacingHaloGrid[index];
                    if (owner == -1 && !insideHalo)
                        hasUnclaimedOutsideHalo = true;
                }

                int x = index % mapWidth;
                if (x > 0)
                {
                    int neighbor = index - 1;
                    if (componentIds[neighbor] == ComponentUnlabeled)
                    {
                        componentIds[neighbor] = componentId;
                        stack.Add(neighbor);
                    }
                }
                if (x < mapWidth - 1)
                {
                    int neighbor = index + 1;
                    if (componentIds[neighbor] == ComponentUnlabeled)
                    {
                        componentIds[neighbor] = componentId;
                        stack.Add(neighbor);
                    }
                }
                if (index >= mapWidth)
                {
                    int neighbor = index - mapWidth;
                    if (componentIds[neighbor] == ComponentUnlabeled)
                    {
                        componentIds[neighbor] = componentId;
                        stack.Add(neighbor);
                    }
                }
                if (index + mapWidth < totalCells)
                {
                    int neighbor = index + mapWidth;
                    if (componentIds[neighbor] == ComponentUnlabeled)
                    {
                        componentIds[neighbor] = componentId;
                        stack.Add(neighbor);
                    }
                }
            }

            componentCellCounts.Add(cellCount);
            componentHasUnclaimedOutsideHalo.Add(hasUnclaimedOutsideHalo);
        }

        return componentCount;
    }

    // Returns true when (cellX, cellZ) falls inside the 3x3 square centered on
    // any active cleaner's root (Chebyshev distance <= spacingHalfWidth).
    public static bool IsWithinSpacingHalo(
        int cellX,
        int cellZ,
        IReadOnlyList<(int x, int z)> activeRoots,
        int spacingHalfWidth = SpacingHaloHalfWidth)
    {
        if (activeRoots == null || activeRoots.Count == 0 || spacingHalfWidth < 0)
            return false;

        for (int i = 0; i < activeRoots.Count; i++)
        {
            int dx = cellX - activeRoots[i].x;
            int dz = cellZ - activeRoots[i].z;
            if (dx >= -spacingHalfWidth && dx <= spacingHalfWidth &&
                dz >= -spacingHalfWidth && dz <= spacingHalfWidth)
                return true;
        }

        return false;
    }

    // clusterCellCount and anyUnclaimedOutsideSpacingHalo describe the polluted
    // cluster that (cellX, cellZ) belongs to, not the whole map.
    public static bool CanAssignCell(
        bool isClaimedByOther,
        bool isWithinSpacingHalo,
        int clusterCellCount,
        bool anyUnclaimedOutsideSpacingHalo)
    {
        if (isClaimedByOther)
            return false;

        if (ShouldEnforceSpacing(clusterCellCount, anyUnclaimedOutsideSpacingHalo) && isWithinSpacingHalo)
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
