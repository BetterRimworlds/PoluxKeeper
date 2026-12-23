/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxKeeper
 *
 * This file is licensed under the MIT License.
 */

using System;
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

public readonly struct AutoCleanCursor : IEquatable<AutoCleanCursor>
{
    public readonly int X;
    public readonly int TopZ;

    public AutoCleanCursor(int x, int topZ)
    {
        X = x;
        TopZ = topZ;
    }

    public bool Equals(AutoCleanCursor other) => X == other.X && TopZ == other.TopZ;
    public override bool Equals(object obj) => obj is AutoCleanCursor other && Equals(other);
    public override int GetHashCode() => (X * 397) ^ TopZ;
    public static bool operator ==(AutoCleanCursor left, AutoCleanCursor right) => left.Equals(right);
    public static bool operator !=(AutoCleanCursor left, AutoCleanCursor right) => !left.Equals(right);
    public override string ToString() => $"({X}, {TopZ})";
}

public readonly struct AutoCleanSquare : IEquatable<AutoCleanSquare>
{
    public readonly int MinX;
    public readonly int MaxX;
    public readonly int MinZ;
    public readonly int MaxZ;

    public AutoCleanSquare(int minX, int maxX, int minZ, int maxZ)
    {
        MinX = minX;
        MaxX = maxX;
        MinZ = minZ;
        MaxZ = maxZ;
    }

    public int Width => MaxX - MinX + 1;
    public int Height => MaxZ - MinZ + 1;
    public int CellCount => Width * Height;

    public bool Contains(int x, int z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;

    public bool Equals(AutoCleanSquare other) =>
        MinX == other.MinX && MaxX == other.MaxX && MinZ == other.MinZ && MaxZ == other.MaxZ;
    public override bool Equals(object obj) => obj is AutoCleanSquare other && Equals(other);
    public override int GetHashCode() => (((MinX * 397) ^ MaxX) * 397 ^ MinZ) * 397 ^ MaxZ;
    public static bool operator ==(AutoCleanSquare left, AutoCleanSquare right) => left.Equals(right);
    public static bool operator !=(AutoCleanSquare left, AutoCleanSquare right) => !left.Equals(right);
    public override string ToString() => $"[{MinX}..{MaxX}, {MinZ}..{MaxZ}]";
}

public enum AutoCleanSweepOutcome
{
    FoundSquare,
    FoundHiddenOnlySquare,
    DeferredByBudget,
    FullPassEmpty,
    HitSolidBoundary
}

public interface IAutoCleanSquareScanner
{
    // Prepares per-square state (such as grove exclusions) and returns any
    // extra work cost to deduct from the update's search budget.
    int PrepareSquare(AutoCleanSquare square);

    // Returns true when cell (x, z) at localIndex within the square is
    // currently polluted and eligible for automatic designation.
    bool IsCellEligible(int x, int z, int localIndex);

    // Stages an eligible cell for the current candidate square.
    void CollectCell(int x, int z);

    // Commits staged cells (and any hidden-cell records) from the current
    // candidate square into the sweep's pending batch.
    void CommitSquare();

    // Discards staged cells (and any hidden-cell records) from the current
    // candidate square.
    void DiscardSquare();

    // Returns true when the current candidate square contained at least one
    // polluted cell hidden under fog of war (not excluded by a Polux tree).
    bool HasHiddenCellsInCurrentSquare();
}

// Pure sweep geometry, bounds clipping, bounded search, and exclusion helpers
// for automatic pollution-removal area expansion. Kept free of Verse/RimWorld
// types so the standalone test suite can exercise every edge case directly.
public static class AutoPollutionCleanupRules
{
    public const int DefaultSquareSize = 16;
    public const int MinSquareSize = 4;
    public const int MaxSquareSize = 32;

    public const int SolidRowThreshold = 6;
    public const int SolidSquareTopUpMaxRemaining = 4;

    // Fogged polluted cells at or below this count are removed. A larger
    // fogged neighborhood is kept so the player can be shown where it is.
    public const int SmallFoggedPocketMaxCells = 3;
    public const int DefaultMinCellsPerCleaner = 6;
    public const int MinCellsPerCleaner = 0;
    public const int MaxCellsPerCleaner = 36;

    public const int UpdateIntervalTicks = 2000;
    public const int DeferredSearchIntervalTicks = 30;
    public const int IdleRetryIntervalTicks = 10000;

    public const int MaxSearchCellsPerUpdate = 4096;
    public const int MaxBatchAdditions = 1024;
    public const int MaxRetireCellsPerUpdate = 1024;

    // When fewer than 5 unfogged polluted tiles remain in PollutionClear, allow
    // a top-up sweep to paint a solid square instead of stalling on a few
    // leftover tiles.
    public static bool ShouldAllowSolidSquareDuringTopUp(int unfoggedPollutedCount)
    {
        return unfoggedPollutedCount <= SolidSquareTopUpMaxRemaining;
    }

    public static bool IsSmallFoggedPollutionPocket(int foggedPollutedIn3x3)
    {
        return foggedPollutedIn3x3 <= SmallFoggedPocketMaxCells;
    }

    public static int ClampSquareSize(int squareSize)
    {
        if (squareSize < MinSquareSize)
            return MinSquareSize;
        if (squareSize > MaxSquareSize)
            return MaxSquareSize;
        return squareSize;
    }

    public static int ClampMinCellsPerCleaner(int cellsPerCleaner)
    {
        if (cellsPerCleaner < MinCellsPerCleaner)
            return MinCellsPerCleaner;
        if (cellsPerCleaner > MaxCellsPerCleaner)
            return MaxCellsPerCleaner;
        return cellsPerCleaner;
    }

    public static int ComputeTargetPollutedCells(
        int cleanerCount, int cellsPerCleaner, int maxBatchAdditions = MaxBatchAdditions)
    {
        if (maxBatchAdditions <= 0)
            return 0;
        if (cleanerCount <= 0 || cellsPerCleaner <= 0)
            return 1;

        long target = (long)cleanerCount * cellsPerCleaner;
        if (target > maxBatchAdditions)
            return maxBatchAdditions;
        return (int)target;
    }

    public static AutoCleanCursor StartCursor(int mapWidth, int mapHeight, int squareSize = DefaultSquareSize)
    {
        if (mapWidth <= 0 || mapHeight <= 0)
            return new AutoCleanCursor(0, 0);

        int size = ClampSquareSize(squareSize);
        GetGridBounds(mapWidth, mapHeight, size, out int centerX, out int centerZ, out int minGx, out int maxGx, out int minGz, out int maxGz);

        int gx = 0;
        int gz = 0;
        if (gx >= minGx && gx <= maxGx && gz >= minGz && gz <= maxGz)
            return CursorFromGrid(gx, gz, centerX, centerZ, size);

        int maxRadius = MaxGridRadius(minGx, maxGx, minGz, maxGz);
        while (true)
        {
            NextSpiralTile(ref gx, ref gz);
            if (Math.Max(Math.Abs(gx), Math.Abs(gz)) > maxRadius)
                return CursorFromGrid(minGx, maxGz, centerX, centerZ, size);
            if (gx >= minGx && gx <= maxGx && gz >= minGz && gz <= maxGz)
                return CursorFromGrid(gx, gz, centerX, centerZ, size);
        }
    }

    public static bool IsValidCursor(AutoCleanCursor cursor, int mapWidth, int mapHeight, int squareSize)
    {
        if (mapWidth <= 0 || mapHeight <= 0 || squareSize < MinSquareSize || squareSize > MaxSquareSize)
            return false;

        GetGridBounds(mapWidth, mapHeight, squareSize, out int centerX, out int centerZ, out int minGx, out int maxGx, out int minGz, out int maxGz);
        if (!TryGridFromCursor(cursor, centerX, centerZ, squareSize, out int gx, out int gz))
            return false;

        return gx >= minGx && gx <= maxGx && gz >= minGz && gz <= maxGz;
    }

    public static int TotalSquareCount(int mapWidth, int mapHeight, int squareSize)
    {
        if (mapWidth <= 0 || mapHeight <= 0)
            return 0;

        int size = ClampSquareSize(squareSize);
        GetGridBounds(mapWidth, mapHeight, size, out _, out _, out int minGx, out int maxGx, out int minGz, out int maxGz);
        int cols = maxGx - minGx + 1;
        int rows = maxGz - minGz + 1;
        return cols * rows;
    }

    public static AutoCleanSquare GetClippedSquare(
        AutoCleanCursor cursor, int mapWidth, int mapHeight, int squareSize)
    {
        int size = ClampSquareSize(squareSize);
        int minX = Math.Max(0, cursor.X);
        int maxX = Math.Min(mapWidth - 1, cursor.X + size - 1);
        int maxZ = Math.Min(mapHeight - 1, cursor.TopZ);
        int minZ = Math.Max(0, cursor.TopZ - size + 1);
        return new AutoCleanSquare(minX, maxX, minZ, maxZ);
    }

    // Returns the area the sweep should actually scan for a cursor. Map edges
    // can clip one side of the desired square (for example 25x25 down to 25x20).
    // When that leaves the square too narrow, widen the other axis so the area
    // stays as close as possible to the original square, rounded down. A 25x20
    // strip therefore becomes 31x20. Corners are widened along their shorter
    // side first, and expansion never exceeds MaxSquareSize in either axis.
    public static AutoCleanSquare GetExpandedSquare(
        AutoCleanCursor cursor, int mapWidth, int mapHeight, int squareSize)
    {
        int size = ClampSquareSize(squareSize);
        AutoCleanSquare clipped = GetClippedSquare(cursor, mapWidth, mapHeight, size);
        if (mapWidth <= 0 || mapHeight <= 0 || (clipped.Width >= size && clipped.Height >= size))
            return clipped;

        long targetCells = (long)size * size;
        int minX = clipped.MinX;
        int maxX = clipped.MaxX;
        int minZ = clipped.MinZ;
        int maxZ = clipped.MaxZ;

        // Each pass can widen one axis, so a corner square gets a chance to
        // recover area from both clipped sides.
        for (int pass = 0; pass < 2; pass++)
        {
            int width = maxX - minX + 1;
            int height = maxZ - minZ + 1;
            if ((long)width * height >= targetCells)
                break;

            bool expandWidth;
            if (width < size && height >= size)
                expandWidth = false;  // width clipped, heighten to restore area
            else if (height < size && width >= size)
                expandWidth = true;   // height clipped, widen to restore area
            else if (width < size && height < size)
                expandWidth = width <= height; // corner: grow the shorter side
            else
                break;

            if (expandWidth)
            {
                int desiredWidth = (int)Math.Min(MaxSquareSize, targetCells / height);
                if (desiredWidth <= width)
                    break;
                ExpandRange(minX, maxX, desiredWidth, mapWidth, out minX, out maxX);
            }
            else
            {
                int desiredHeight = (int)Math.Min(MaxSquareSize, targetCells / width);
                if (desiredHeight <= height)
                    break;
                ExpandRange(minZ, maxZ, desiredHeight, mapHeight, out minZ, out maxZ);
            }
        }

        return new AutoCleanSquare(minX, maxX, minZ, maxZ);
    }

    private static void ExpandRange(
        int min, int max, int desiredCount, int bound, out int newMin, out int newMax)
    {
        int current = max - min + 1;
        if (desiredCount <= current)
        {
            newMin = min;
            newMax = max;
            return;
        }

        if (desiredCount >= bound)
        {
            newMin = 0;
            newMax = bound - 1;
            return;
        }

        int padding = desiredCount - current;
        newMin = min - padding / 2;
        newMax = newMin + desiredCount - 1;
        if (newMin < 0)
        {
            newMin = 0;
            newMax = desiredCount - 1;
        }
        else if (newMax >= bound)
        {
            newMax = bound - 1;
            newMin = bound - desiredCount;
        }
    }

    public static AutoCleanCursor AdvanceCursor(
        AutoCleanCursor cursor, int mapWidth, int mapHeight, int squareSize, out bool wrapped)
    {
        int size = ClampSquareSize(squareSize);
        if (mapWidth <= 0 || mapHeight <= 0)
        {
            wrapped = true;
            return new AutoCleanCursor(0, 0);
        }

        GetGridBounds(mapWidth, mapHeight, size, out int centerX, out int centerZ, out int minGx, out int maxGx, out int minGz, out int maxGz);
        if (!TryGridFromCursor(cursor, centerX, centerZ, size, out int gx, out int gz)
            || gx < minGx || gx > maxGx || gz < minGz || gz > maxGz)
        {
            wrapped = true;
            return StartCursor(mapWidth, mapHeight, size);
        }

        int maxRadius = MaxGridRadius(minGx, maxGx, minGz, maxGz);
        while (true)
        {
            NextSpiralTile(ref gx, ref gz);
            if (Math.Max(Math.Abs(gx), Math.Abs(gz)) > maxRadius)
            {
                wrapped = true;
                return StartCursor(mapWidth, mapHeight, size);
            }

            if (gx >= minGx && gx <= maxGx && gz >= minGz && gz <= maxGz)
            {
                wrapped = false;
                return CursorFromGrid(gx, gz, centerX, centerZ, size);
            }
        }
    }

    private static void GetGridBounds(
        int mapWidth,
        int mapHeight,
        int size,
        out int centerX,
        out int centerZ,
        out int minGx,
        out int maxGx,
        out int minGz,
        out int maxGz)
    {
        centerX = mapWidth / 2;
        centerZ = mapHeight / 2;
        int leftCols = (centerX + size - 1) / size;
        int rightCols = (mapWidth - centerX + size - 1) / size;
        int bottomRows = (centerZ + size - 1) / size;
        int topRows = (mapHeight - centerZ + size - 1) / size;
        minGx = 1 - leftCols;
        maxGx = rightCols;
        minGz = -bottomRows;
        maxGz = topRows - 1;
    }

    private static int MaxGridRadius(int minGx, int maxGx, int minGz, int maxGz)
    {
        int rx = Math.Max(Math.Abs(minGx), Math.Abs(maxGx));
        int rz = Math.Max(Math.Abs(minGz), Math.Abs(maxGz));
        return Math.Max(rx, rz);
    }

    private static AutoCleanCursor CursorFromGrid(int gx, int gz, int centerX, int centerZ, int size)
    {
        int x = centerX + (gx - 1) * size;
        int topZ = centerZ + (gz + 1) * size - 1;
        return new AutoCleanCursor(x, topZ);
    }

    private static bool TryGridFromCursor(
        AutoCleanCursor cursor, int centerX, int centerZ, int size, out int gx, out int gz)
    {
        int dx = cursor.X - centerX;
        int dz = cursor.TopZ - (centerZ - 1);
        if (dx % size != 0 || dz % size != 0)
        {
            gx = 0;
            gz = 0;
            return false;
        }

        gx = (dx / size) + 1;
        gz = (dz / size) - 1;
        return true;
    }

    public static bool IsCellBeforeCursor(
        int cellX,
        int cellZ,
        AutoCleanCursor cursor,
        int mapWidth,
        int mapHeight,
        int squareSize)
    {
        if (mapWidth <= 0 || mapHeight <= 0)
            return false;
        if (cellX < 0 || cellX >= mapWidth || cellZ < 0 || cellZ >= mapHeight)
            return false;

        int size = ClampSquareSize(squareSize);
        GetGridBounds(mapWidth, mapHeight, size, out int centerX, out int centerZ, out int minGx, out int maxGx, out int minGz, out int maxGz);
        if (!TryGridFromCursor(cursor, centerX, centerZ, size, out int cursorGx, out int cursorGz)
            || cursorGx < minGx || cursorGx > maxGx || cursorGz < minGz || cursorGz > maxGz)
        {
            return false;
        }

        int cellGx = FloorDiv(cellX - centerX, size) + 1;
        int cellGz = FloorDiv(cellZ - centerZ, size);
        return SpiralRank(cellGx, cellGz) < SpiralRank(cursorGx, cursorGz);
    }

    private static int FloorDiv(int a, int b)
    {
        int q = a / b;
        int r = a % b;
        if (r < 0)
            q--;
        return q;
    }

    // Returns the 0-based step index of (gx, gz) along the clockwise outward
    // spiral defined by NextSpiralTile.
    public static int SpiralRank(int gx, int gz)
    {
        int k = Math.Max(Math.Abs(gx), Math.Abs(gz));
        if (k == 0)
            return 0;

        int ringStart = (2 * k - 1) * (2 * k - 1);
        if (gx == k && gz < k)
            return ringStart + (k - 1 - gz);
        if (gz == -k)
            return ringStart + (2 * k) + (k - 1 - gx);
        if (gx == -k)
            return ringStart + (4 * k) + (gz + k - 1);
        return ringStart + (6 * k) + (gx + k - 1);
    }

    // Advances one tile along a clockwise outward spiral starting at (0, 0)
    // going East -> South -> West -> North:
    // (0,0) -> (1,0) -> (1,-1) -> (0,-1) -> (-1,-1) -> (-1,0) -> (-1,1) -> (0,1) -> (1,1) -> (2,1) ...
    private static void NextSpiralTile(ref int gx, ref int gz)
    {
        int k = Math.Max(Math.Abs(gx), Math.Abs(gz));
        if (gz == k)
            gx++;
        else if (gx == k && gz > -k)
            gz--;
        else if (gz == -k && gx > -k)
            gx--;
        else
            gz++;
    }

    public static bool SquareIntersectsBounds(
        AutoCleanSquare square, int centerX, int centerZ, int radiusCeil)
    {
        if (radiusCeil < 0)
            return false;
        return centerX + radiusCeil >= square.MinX
            && centerX - radiusCeil <= square.MaxX
            && centerZ + radiusCeil >= square.MinZ
            && centerZ - radiusCeil <= square.MaxZ;
    }

    public static int MarkRadialExclusionsInSquare(
        bool[] scratchBuffer,
        AutoCleanSquare square,
        int centerX,
        int centerZ,
        IReadOnlyList<(int dx, int dz)> radialOffsets)
    {
        if (scratchBuffer == null || radialOffsets == null || scratchBuffer.Length < square.CellCount)
            return 0;

        int width = square.Width;
        int count = radialOffsets.Count;
        for (int i = 0; i < count; i++)
        {
            int x = centerX + radialOffsets[i].dx;
            int z = centerZ + radialOffsets[i].dz;
            if (x < square.MinX || x > square.MaxX || z < square.MinZ || z > square.MaxZ)
                continue;

            int localIndex = (z - square.MinZ) * width + (x - square.MinX);
            scratchBuffer[localIndex] = true;
        }

        return count;
    }

    public static void ValidateOwnedIndices(List<int> ownedIndices, int numGridCells)
    {
        if (ownedIndices == null || ownedIndices.Count == 0)
            return;

        if (numGridCells <= 0)
        {
            ownedIndices.Clear();
            return;
        }

        HashSet<int> seen = new HashSet<int>();
        int write = 0;
        for (int read = 0; read < ownedIndices.Count; read++)
        {
            int index = ownedIndices[read];
            if (index < 0 || index >= numGridCells || !seen.Add(index))
                continue;

            ownedIndices[write++] = index;
        }

        if (write < ownedIndices.Count)
            ownedIndices.RemoveRange(write, ownedIndices.Count - write);
    }

    // Groups 4-connected cell indices into distinct pockets and writes one
    // deterministic representative index (the minimum index) per pocket.
    public static void GroupConnectedPockets(
        IReadOnlyList<int> cellIndices,
        int mapWidth,
        int mapHeight,
        List<int> representativeIndicesOut)
    {
        representativeIndicesOut.Clear();
        if (cellIndices == null || cellIndices.Count == 0 || mapWidth <= 0 || mapHeight <= 0)
            return;

        int numGridCells = mapWidth * mapHeight;
        HashSet<int> remaining = new HashSet<int>();
        List<int> ordered = new List<int>(cellIndices.Count);
        for (int i = 0; i < cellIndices.Count; i++)
        {
            int index = cellIndices[i];
            if (index >= 0 && index < numGridCells && remaining.Add(index))
                ordered.Add(index);
        }

        if (ordered.Count == 0)
            return;

        ordered.Sort();
        Queue<int> queue = new Queue<int>();

        for (int i = 0; i < ordered.Count; i++)
        {
            int seed = ordered[i];
            if (!remaining.Remove(seed))
                continue;

            representativeIndicesOut.Add(seed);
            queue.Enqueue(seed);

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                int x = current % mapWidth;
                int z = current / mapWidth;

                if (x > 0 && remaining.Remove(current - 1))
                    queue.Enqueue(current - 1);
                if (x + 1 < mapWidth && remaining.Remove(current + 1))
                    queue.Enqueue(current + 1);
                if (z > 0 && remaining.Remove(current - mapWidth))
                    queue.Enqueue(current - mapWidth);
                if (z + 1 < mapHeight && remaining.Remove(current + mapWidth))
                    queue.Enqueue(current + mapWidth);
            }
        }
    }

    // Walks clipped, area-preserving squares starting from cursor until it
    // accumulates at least minTargetCells of scattered pollution (stopping
    // before any solid row/column of solidRunThreshold consecutive polluted
    // cells once scattered cells have been collected or when allowSolidSquare
    // is false), collects a single solid square when starting fresh, exhausts
    // the per-update search budget, or finishes a full pass with no eligible
    // target.
    public static AutoCleanSweepOutcome StepSweep<TScanner>(
        ref AutoCleanCursor cursor,
        ref int scannedSquaresInPass,
        int mapWidth,
        int mapHeight,
        int squareSize,
        int searchBudget,
        int maxAdditions,
        TScanner scanner,
        int minTargetCells = 1,
        int solidRunThreshold = SolidRowThreshold,
        bool allowSolidSquare = true)
        where TScanner : IAutoCleanSquareScanner
    {
        if (mapWidth <= 0 || mapHeight <= 0 || maxAdditions <= 0)
            return AutoCleanSweepOutcome.FullPassEmpty;

        int size = ClampSquareSize(squareSize);
        if (!IsValidCursor(cursor, mapWidth, mapHeight, size))
        {
            cursor = StartCursor(mapWidth, mapHeight, size);
            scannedSquaresInPass = 0;
        }

        int totalSquares = TotalSquareCount(mapWidth, mapHeight, size);
        if (totalSquares <= 0)
            return AutoCleanSweepOutcome.FullPassEmpty;

        if (scannedSquaresInPass < 0)
            scannedSquaresInPass = 0;
        else if (scannedSquaresInPass > totalSquares)
            scannedSquaresInPass = totalSquares;

        int effectiveMinTarget = minTargetCells < 1
            ? 1
            : (minTargetCells > maxAdditions ? maxAdditions : minTargetCells);
        int effectiveSolidRun = solidRunThreshold > 0
            ? Math.Min(solidRunThreshold, size)
            : int.MaxValue;

        int remainingBudget = searchBudget;
        int totalCollected = 0;
        int[] colRuns = new int[MaxSquareSize];
        // A widened edge square can cover cells committed earlier in this sweep.
        // Those cells stay out of later totals so the batch still reaches its target.
        var stagedCells = new HashSet<long>();
        var squareCellKeys = new List<long>();

        while (scannedSquaresInPass < totalSquares)
        {
            AutoCleanSquare square = GetExpandedSquare(cursor, mapWidth, mapHeight, size);
            if (square.CellCount > remainingBudget)
            {
                if (totalCollected > 0)
                {
                    scannedSquaresInPass = 0;
                    return AutoCleanSweepOutcome.FoundSquare;
                }

                return AutoCleanSweepOutcome.DeferredByBudget;
            }

            remainingBudget -= square.CellCount;
            int exclusionCost = scanner.PrepareSquare(square);
            if (exclusionCost > 0)
                remainingBudget -= exclusionCost;

            int width = square.Width;
            Array.Clear(colRuns, 0, width);
            squareCellKeys.Clear();
            int remainingCapacity = maxAdditions - totalCollected;
            int squareCollected = 0;
            bool hasSolidRun = false;
            bool abortSolidSquare = false;
            bool reachedCapacity = false;

            for (int z = square.MaxZ; z >= square.MinZ && !abortSolidSquare && !reachedCapacity; z--)
            {
                int rowOffset = (z - square.MinZ) * width;
                int rowRun = 0;
                for (int x = square.MinX; x <= square.MaxX; x++)
                {
                    int dx = x - square.MinX;
                    int localIndex = rowOffset + dx;
                    long cellKey = (long)z * mapWidth + x;
                    if (!stagedCells.Contains(cellKey) && scanner.IsCellEligible(x, z, localIndex))
                    {
                        rowRun++;
                        colRuns[dx]++;
                        if (rowRun >= effectiveSolidRun || colRuns[dx] >= effectiveSolidRun)
                        {
                            hasSolidRun = true;
                            if (totalCollected > 0 || !allowSolidSquare)
                            {
                                abortSolidSquare = true;
                                break;
                            }
                        }

                        if (squareCollected < remainingCapacity)
                        {
                            scanner.CollectCell(x, z);
                            squareCellKeys.Add(cellKey);
                            squareCollected++;
                            if (squareCollected >= remainingCapacity && totalCollected == 0 && allowSolidSquare)
                            {
                                hasSolidRun = true;
                                reachedCapacity = true;
                                break;
                            }
                        }
                    }
                    else
                    {
                        rowRun = 0;
                        colRuns[dx] = 0;
                    }
                }
            }

            if (abortSolidSquare)
            {
                scanner.DiscardSquare();
                squareCellKeys.Clear();
                scannedSquaresInPass = 0;
                return totalCollected > 0
                    ? AutoCleanSweepOutcome.FoundSquare
                    : AutoCleanSweepOutcome.HitSolidBoundary;
            }

            cursor = AdvanceCursor(cursor, mapWidth, mapHeight, size, out _);
            scannedSquaresInPass++;

            if (squareCollected > 0)
            {
                scanner.CommitSquare();
                for (int i = 0; i < squareCellKeys.Count; i++)
                    stagedCells.Add(squareCellKeys[i]);
                squareCellKeys.Clear();
                totalCollected += squareCollected;
                if (hasSolidRun || totalCollected >= effectiveMinTarget || totalCollected >= maxAdditions)
                {
                    scannedSquaresInPass = 0;
                    return AutoCleanSweepOutcome.FoundSquare;
                }
            }
            else if (scanner.HasHiddenCellsInCurrentSquare())
            {
                // Reached only for a fog pocket large enough to keep. The
                // scanner clears one to three fogged cells before this,
                // including specks beside unfogged pollution, and those
                // squares fall through to discard so the sweep continues.
                // Visible cells already committed stay on the batch, and
                // this square's hidden records join them.
                scanner.CommitSquare();
                squareCellKeys.Clear();
                scannedSquaresInPass = 0;
                if (totalCollected > 0)
                    return AutoCleanSweepOutcome.FoundSquare;

                return AutoCleanSweepOutcome.FoundHiddenOnlySquare;
            }
            else
            {
                scanner.DiscardSquare();
                squareCellKeys.Clear();
            }
        }

        scannedSquaresInPass = 0;
        return totalCollected > 0
            ? AutoCleanSweepOutcome.FoundSquare
            : AutoCleanSweepOutcome.FullPassEmpty;
    }
}
