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

public static class FertilizerChargeMath
{
    public const int PacksToTransform = 3;

    public static bool ApplyHit(int currentCharge, out int nextCharge)
    {
        int next = currentCharge + 1;
        if (next >= PacksToTransform)
        {
            nextCharge = 0;
            return true;
        }

        nextCharge = next;
        return false;
    }
}

public static class FertilizerTerrainRules
{
    public const int ReferenceSpreadRadius = 87;

    public static bool IsImproved(string defName)
    {
        return defName == "SoilRich" || defName == "Riverbank";
    }

    public static bool IsRoughStone(string defName)
    {
        return defName != null &&
            (defName.EndsWith("_Rough", StringComparison.Ordinal) ||
             defName.EndsWith("_RoughHewn", StringComparison.Ordinal));
    }

    public static bool CanConvert(
        string defName,
        bool isNatural,
        bool isWater,
        bool isFoundation,
        bool isFloor,
        bool hasMineableRock)
    {
        if (string.IsNullOrEmpty(defName) || hasMineableRock || isWater || isFoundation || isFloor)
            return false;
        if (IsImproved(defName))
            return false;

        return isNatural || IsRoughStone(defName);
    }

    public static string TargetDefNameFor(string defName, string driesToDefName)
    {
        switch (defName)
        {
            case "SoftSand": return "Sand";
            case "Sand": return "Gravel";
            case "Gravel": return "MossyTerrain";
            case "MossyTerrain": return "MarshyTerrain";
            case "MarshyTerrain": return "Soil";
            case "Soil": return "SoilRich";
            default:
                if (IsRoughStone(defName))
                    return "Gravel";
                return !string.IsNullOrEmpty(driesToDefName) ? driesToDefName : "Gravel";
        }
    }

    public static int ReferenceBandRadius(string targetDefName)
    {
        switch (targetDefName)
        {
            case "MossyTerrain": return 57;
            case "MarshyTerrain": return 37;
            case "Soil": return 23;
            case "SoilRich":
            case "Riverbank": return 8;
            default: return ReferenceSpreadRadius;
        }
    }

    public static int BandPenalty(string targetDefName)
    {
        // Delay inner upgrades so outer grades radiate ahead with thicker bands
        // (30 Gravel, 20 Mossy, 14 Marshy, 15 Soil) around a smaller 8-tile Rich
        // core while Soft Sand gets a 6-tile head start over Gravel. Spread has no
        // hard radius limit: once inner ground is Rich Soil, the bands keep
        // marching outward across the map.
        return targetDefName == "Sand"
            ? 0
            : 6 + ReferenceSpreadRadius - ReferenceBandRadius(targetDefName);
    }

    public static double SpreadScore(int dx, int dz, double variation, string targetDefName)
    {
        double clamped = variation < 0.0 ? 0.0 : (variation > 1.0 ? 1.0 : variation);
        double distance = Math.Sqrt((double)dx * dx + (double)dz * dz) + clamped * 2.0;
        return 1.0 / (1.0 + distance + BandPenalty(targetDefName));
    }
}

public static class FertilizerSpreadMath
{
    public const int CellsImprovedPerPack = 6;
    public const int PacksPerPollutionUnit = 1;

    private static readonly int[] CardinalDx = { 0, -1, 0, 1 };
    private static readonly int[] CardinalDz = { -1, 0, 1, 0 };

    public static int GrowMany(
        int rootX,
        int rootZ,
        int sizeX,
        int sizeZ,
        int cellCount,
        int packs,
        Func<int, int, bool> canImprove,
        Func<int, int, bool> isPassable,
        Func<int, int, double> scoreAt,
        Action<int, int> applyStrike)
    {
        if (cellCount <= 0 || packs <= 0 || sizeX <= 0 || sizeZ <= 0)
            return 0;
        if (rootX < 0 || rootX >= sizeX || rootZ < 0 || rootZ >= sizeZ)
            return 0;
        if (!isPassable(rootX, rootZ))
            return 0;

        ScoreQueue queue = new ScoreQueue();
        bool[] visited = new bool[sizeX * sizeZ];
        Queue<int> bfs = new Queue<int>();

        int rootIdx = rootZ * sizeX + rootX;
        visited[rootIdx] = true;
        bfs.Enqueue(rootIdx);

        long seq = 0;
        while (bfs.Count > 0)
        {
            int idx = bfs.Dequeue();
            int x = idx % sizeX;
            int z = idx / sizeX;

            if (canImprove(x, z))
                queue.Push(scoreAt(x, z), seq++, x, z);

            for (int d = 0; d < 4; d++)
            {
                int nx = x + CardinalDx[d];
                int nz = z + CardinalDz[d];
                if (nx < 0 || nx >= sizeX || nz < 0 || nz >= sizeZ)
                    continue;

                int nIdx = nz * sizeX + nx;
                if (visited[nIdx])
                    continue;
                visited[nIdx] = true;

                if (isPassable(nx, nz))
                    bfs.Enqueue(nIdx);
            }
        }

        int totalStrikes = 0;
        List<(int x, int z)> struck = new List<(int, int)>(cellCount);

        for (int pack = 0; pack < packs && queue.Count > 0; pack++)
        {
            struck.Clear();
            while (struck.Count < cellCount && queue.Count > 0)
            {
                (int x, int z) = queue.Pop();
                if (!canImprove(x, z))
                    continue;

                applyStrike(x, z);
                totalStrikes++;
                struck.Add((x, z));
            }

            for (int i = 0; i < struck.Count; i++)
            {
                (int x, int z) = struck[i];
                if (canImprove(x, z))
                    queue.Push(scoreAt(x, z), seq++, x, z);
            }
        }

        return totalStrikes;
    }

    private sealed class ScoreQueue
    {
        private struct Entry
        {
            public double Score;
            public long Seq;
            public int X;
            public int Z;
        }

        private readonly List<Entry> heap = new List<Entry>();

        public int Count => heap.Count;

        public void Push(double score, long seq, int x, int z)
        {
            heap.Add(new Entry { Score = score, Seq = seq, X = x, Z = z });
            SiftUp(heap.Count - 1);
        }

        public (int x, int z) Pop()
        {
            Entry top = heap[0];
            int last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            if (heap.Count > 0)
                SiftDown(0);
            return (top.X, top.Z);
        }

        private void SiftUp(int i)
        {
            Entry item = heap[i];
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (Compare(item, heap[parent]) <= 0)
                    break;
                heap[i] = heap[parent];
                i = parent;
            }
            heap[i] = item;
        }

        private void SiftDown(int i)
        {
            Entry item = heap[i];
            int count = heap.Count;
            while (true)
            {
                int left = (i << 1) + 1;
                if (left >= count)
                    break;

                int best = left;
                int right = left + 1;
                if (right < count && Compare(heap[right], heap[left]) > 0)
                    best = right;

                if (Compare(heap[best], item) <= 0)
                    break;

                heap[i] = heap[best];
                i = best;
            }
            heap[i] = item;
        }

        private static int Compare(Entry a, Entry b)
        {
            int cmp = a.Score.CompareTo(b.Score);
            if (cmp != 0)
                return cmp;
            return b.Seq.CompareTo(a.Seq);
        }
    }
}
