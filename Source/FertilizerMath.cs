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
        return SpreadScoreFromDist(
            Math.Sqrt((double)dx * dx + (double)dz * dz),
            variation,
            BandPenalty(targetDefName));
    }

    public static double SpreadScoreFromDist(double euclideanDist, double variation, int bandPenalty)
    {
        double clamped = variation < 0.0 ? 0.0 : (variation > 1.0 ? 1.0 : variation);
        double distance = euclideanDist + clamped * 2.0;
        return 1.0 / (1.0 + distance + bandPenalty);
    }
}

public interface IFertilizerCellSource
{
    bool InspectCell(int idx, int x, int z, out bool canImprove, out int bandPenalty);
    bool CanImprove(int idx, int x, int z, out int bandPenalty);
    double NoiseVariation(int x, int z);
    void ApplyStrike(int idx, int x, int z);
}

public sealed class FertilizerSpreadScratch
{
    public int[] VisitedStamp;
    public int CurrentStamp;
    public readonly Queue<int> Bfs = new Queue<int>();

    internal void Prepare(int cellCount)
    {
        if (VisitedStamp == null || VisitedStamp.Length < cellCount)
        {
            VisitedStamp = new int[cellCount];
            CurrentStamp = 1;
        }
        else if (CurrentStamp == int.MaxValue)
        {
            Array.Clear(VisitedStamp, 0, VisitedStamp.Length);
            CurrentStamp = 1;
        }
        else
        {
            CurrentStamp++;
        }

        Bfs.Clear();
    }
}

public static class FertilizerSpreadMath
{
    public const int CellsImprovedPerPack = 6;
    public const int PacksPerPollutionUnit = 1;

    private const double DetourMargin = 16.0;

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
        return GrowMany(
            rootX,
            rootZ,
            sizeX,
            sizeZ,
            cellCount,
            packs,
            canImprove,
            isPassable,
            scoreAt,
            applyStrike,
            scoreUpperBoundAt: null,
            scratch: null,
            boundBfsBySpreadScore: false);
    }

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
        Action<int, int> applyStrike,
        Func<int, int, double> scoreUpperBoundAt,
        FertilizerSpreadScratch scratch,
        bool boundBfsBySpreadScore,
        int minBandPenalty = 0)
    {
        if (cellCount <= 0 || packs <= 0 || sizeX <= 0 || sizeZ <= 0)
            return 0;
        if (rootX < 0 || rootX >= sizeX || rootZ < 0 || rootZ >= sizeZ)
            return 0;
        if (!isPassable(rootX, rootZ))
            return 0;

        int totalCells = sizeX * sizeZ;
        int maxCandidates = (int)Math.Min((long)cellCount * packs, totalCells);
        TopKQueue topK = new TopKQueue(maxCandidates);

        int[] visitedStamp;
        int stamp;
        Queue<int> bfs;
        if (scratch != null)
        {
            scratch.Prepare(totalCells);
            visitedStamp = scratch.VisitedStamp;
            stamp = scratch.CurrentStamp;
            bfs = scratch.Bfs;
        }
        else
        {
            visitedStamp = new int[totalCells];
            stamp = 1;
            bfs = new Queue<int>();
        }

        int rootIdx = rootZ * sizeX + rootX;
        visitedStamp[rootIdx] = stamp;
        bfs.Enqueue(rootIdx);

        long seq = 0;
        bool sawBlocked = false;
        while (bfs.Count > 0)
        {
            int idx = bfs.Dequeue();
            int x = idx % sizeX;
            int z = idx / sizeX;

            if (canImprove(x, z))
            {
                if (!topK.IsFull ||
                    scoreUpperBoundAt == null ||
                    scoreUpperBoundAt(x, z) > topK.WorstScore)
                {
                    topK.Offer(scoreAt(x, z), seq++, x, z);
                }
            }

            double maxExpandDistSq = double.PositiveInfinity;
            if (boundBfsBySpreadScore && topK.IsFull && topK.WorstScore > 0.0)
            {
                double maxUsefulRadius = (1.0 / topK.WorstScore) - 1.0 - minBandPenalty;
                double limit = sawBlocked ? maxUsefulRadius + DetourMargin : maxUsefulRadius + 1.0;
                if (limit < 0.0)
                    limit = 0.0;
                maxExpandDistSq = limit * limit;
            }

            for (int d = 0; d < 4; d++)
            {
                int nx = x + CardinalDx[d];
                int nz = z + CardinalDz[d];
                if (nx < 0 || nx >= sizeX || nz < 0 || nz >= sizeZ)
                    continue;

                if (!double.IsPositiveInfinity(maxExpandDistSq))
                {
                    double ndx = nx - rootX;
                    double ndz = nz - rootZ;
                    if (ndx * ndx + ndz * ndz > maxExpandDistSq)
                        continue;
                }

                int nIdx = nz * sizeX + nx;
                if (visitedStamp[nIdx] == stamp)
                    continue;
                visitedStamp[nIdx] = stamp;

                if (isPassable(nx, nz))
                    bfs.Enqueue(nIdx);
                else
                    sawBlocked = true;
            }
        }

        if (topK.Count == 0)
            return 0;

        ScoreQueue queue = topK.ToScoreQueue();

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

    public static int GrowMany<TSource>(
        int rootX,
        int rootZ,
        int sizeX,
        int sizeZ,
        int cellCount,
        int packs,
        ref TSource source,
        FertilizerSpreadScratch scratch,
        bool boundBfsBySpreadScore = true,
        int minBandPenalty = 0)
        where TSource : struct, IFertilizerCellSource
    {
        if (cellCount <= 0 || packs <= 0 || sizeX <= 0 || sizeZ <= 0)
            return 0;
        if (rootX < 0 || rootX >= sizeX || rootZ < 0 || rootZ >= sizeZ)
            return 0;

        int rootIdx = rootZ * sizeX + rootX;
        if (!source.InspectCell(rootIdx, rootX, rootZ, out bool rootCanImprove, out int rootBandPenalty))
            return 0;

        int totalCells = sizeX * sizeZ;
        int maxCandidates = (int)Math.Min((long)cellCount * packs, totalCells);
        TopKQueue topK = new TopKQueue(maxCandidates);

        int[] visitedStamp;
        int stamp;
        Queue<int> bfs;
        if (scratch != null)
        {
            scratch.Prepare(totalCells);
            visitedStamp = scratch.VisitedStamp;
            stamp = scratch.CurrentStamp;
            bfs = scratch.Bfs;
        }
        else
        {
            visitedStamp = new int[totalCells];
            stamp = 1;
            bfs = new Queue<int>();
        }

        long seq = 0;
        if (rootCanImprove)
        {
            if (rootBandPenalty < minBandPenalty)
                minBandPenalty = rootBandPenalty;
            double rootScore = FertilizerTerrainRules.SpreadScoreFromDist(
                0.0, source.NoiseVariation(rootX, rootZ), rootBandPenalty);
            topK.Offer(rootScore, seq++, rootX, rootZ);
        }

        visitedStamp[rootIdx] = stamp;
        bfs.Enqueue(rootIdx);

        bool sawBlocked = false;
        double worstInvMinusOne = topK.IsFull && topK.WorstScore > 0.0
            ? (1.0 / topK.WorstScore) - 1.0
            : double.PositiveInfinity;

        while (bfs.Count > 0)
        {
            int idx = bfs.Dequeue();
            int x = idx % sizeX;
            int z = idx / sizeX;

            double maxExpandDistSq = double.PositiveInfinity;
            if (boundBfsBySpreadScore && !double.IsPositiveInfinity(worstInvMinusOne))
            {
                double maxUsefulRadius = worstInvMinusOne - minBandPenalty;
                double limit = sawBlocked ? maxUsefulRadius + DetourMargin : maxUsefulRadius + 1.0;
                if (limit < 0.0)
                    limit = 0.0;
                maxExpandDistSq = limit * limit;
            }

            for (int d = 0; d < 4; d++)
            {
                int nx = x + CardinalDx[d];
                int nz = z + CardinalDz[d];
                if (nx < 0 || nx >= sizeX || nz < 0 || nz >= sizeZ)
                    continue;

                double ndx = nx - rootX;
                double ndz = nz - rootZ;
                double distSq = ndx * ndx + ndz * ndz;
                if (!double.IsPositiveInfinity(maxExpandDistSq) && distSq > maxExpandDistSq)
                    continue;

                int nIdx = nz * sizeX + nx;
                if (visitedStamp[nIdx] == stamp)
                    continue;
                visitedStamp[nIdx] = stamp;

                if (!source.InspectCell(nIdx, nx, nz, out bool canImprove, out int bandPenalty))
                {
                    sawBlocked = true;
                    continue;
                }

                bfs.Enqueue(nIdx);

                if (!canImprove)
                    continue;

                if (bandPenalty < minBandPenalty)
                    minBandPenalty = bandPenalty;

                if (!topK.IsFull)
                {
                    double score = FertilizerTerrainRules.SpreadScoreFromDist(
                        Math.Sqrt(distSq), source.NoiseVariation(nx, nz), bandPenalty);
                    topK.Offer(score, seq++, nx, nz);
                    if (topK.IsFull && topK.WorstScore > 0.0)
                        worstInvMinusOne = (1.0 / topK.WorstScore) - 1.0;
                }
                else
                {
                    double maxR = worstInvMinusOne - bandPenalty;
                    if (maxR > 0.0 && distSq <= maxR * maxR + 1e-6)
                    {
                        double score = FertilizerTerrainRules.SpreadScoreFromDist(
                            Math.Sqrt(distSq), source.NoiseVariation(nx, nz), bandPenalty);
                        topK.Offer(score, seq++, nx, nz);
                        if (topK.WorstScore > 0.0)
                            worstInvMinusOne = (1.0 / topK.WorstScore) - 1.0;
                    }
                }
            }
        }

        if (topK.Count == 0)
            return 0;

        ScoreQueue queue = topK.ToScoreQueue();

        int totalStrikes = 0;
        List<(int x, int z)> struck = packs > 1 ? new List<(int, int)>(cellCount) : null;

        for (int pack = 0; pack < packs && queue.Count > 0; pack++)
        {
            struck?.Clear();
            int struckThisPack = 0;
            while (struckThisPack < cellCount && queue.Count > 0)
            {
                (int x, int z) = queue.Pop();
                int idx = z * sizeX + x;
                if (!source.CanImprove(idx, x, z, out _))
                    continue;

                source.ApplyStrike(idx, x, z);
                totalStrikes++;
                struckThisPack++;
                struck?.Add((x, z));
            }

            if (struck != null && pack + 1 < packs)
            {
                for (int i = 0; i < struck.Count; i++)
                {
                    (int x, int z) = struck[i];
                    int idx = z * sizeX + x;
                    if (source.CanImprove(idx, x, z, out int bp))
                    {
                        double dx = x - rootX;
                        double dz = z - rootZ;
                        double score = FertilizerTerrainRules.SpreadScoreFromDist(
                            Math.Sqrt(dx * dx + dz * dz),
                            source.NoiseVariation(x, z),
                            bp);
                        queue.Push(score, seq++, x, z);
                    }
                }
            }
        }

        return totalStrikes;
    }

    private struct Entry
    {
        public double Score;
        public long Seq;
        public int X;
        public int Z;
    }

    private static int CompareBetter(Entry a, Entry b)
    {
        int cmp = a.Score.CompareTo(b.Score);
        if (cmp != 0)
            return cmp;
        return b.Seq.CompareTo(a.Seq);
    }

    // Min-heap of bounded size K keeping the K highest-scoring entries.
    // heap[0] is the worst entry among the kept top K.
    private sealed class TopKQueue
    {
        private readonly Entry[] heap;
        private readonly int capacity;
        private int count;

        public TopKQueue(int capacity)
        {
            this.capacity = capacity;
            this.heap = new Entry[capacity];
        }

        public int Count => count;
        public bool IsFull => count >= capacity;
        public double WorstScore => count > 0 ? heap[0].Score : double.NegativeInfinity;

        public void Offer(double score, long seq, int x, int z)
        {
            Entry entry = new Entry { Score = score, Seq = seq, X = x, Z = z };
            if (count < capacity)
            {
                heap[count] = entry;
                SiftUp(count);
                count++;
                return;
            }

            if (CompareBetter(entry, heap[0]) <= 0)
                return;

            heap[0] = entry;
            SiftDown(0);
        }

        public ScoreQueue ToScoreQueue()
        {
            ScoreQueue queue = new ScoreQueue(count);
            for (int i = 0; i < count; i++)
                queue.Push(heap[i].Score, heap[i].Seq, heap[i].X, heap[i].Z);
            return queue;
        }

        private void SiftUp(int i)
        {
            Entry item = heap[i];
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (CompareBetter(item, heap[parent]) >= 0)
                    break;
                heap[i] = heap[parent];
                i = parent;
            }
            heap[i] = item;
        }

        private void SiftDown(int i)
        {
            Entry item = heap[i];
            while (true)
            {
                int left = (i << 1) + 1;
                if (left >= count)
                    break;

                int worst = left;
                int right = left + 1;
                if (right < count && CompareBetter(heap[right], heap[left]) < 0)
                    worst = right;

                if (CompareBetter(heap[worst], item) >= 0)
                    break;

                heap[i] = heap[worst];
                i = worst;
            }
            heap[i] = item;
        }
    }

    private sealed class ScoreQueue
    {
        private readonly List<Entry> heap;

        public ScoreQueue(int initialCapacity = 0)
        {
            heap = initialCapacity > 0 ? new List<Entry>(initialCapacity) : new List<Entry>();
        }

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
                if (CompareBetter(item, heap[parent]) <= 0)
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
                if (right < count && CompareBetter(heap[right], heap[left]) > 0)
                    best = right;

                if (CompareBetter(heap[best], item) <= 0)
                    break;

                heap[i] = heap[best];
                i = best;
            }
            heap[i] = item;
        }
    }
}
