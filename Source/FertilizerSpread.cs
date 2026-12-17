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
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Noise;

namespace BetterRimworlds.PoluxKeeper;

public sealed class MapComponent_PoluxFertilizerCharge : MapComponent
{
    private const int MinBandPenaltyRefreshTicks = 600;
    private const int ExhaustedComponentCooldownTicks = 600;
    private const int RootCacheTtlTicks = 25000;
    internal const int CachedCandidatesPerRoot = 24;

    private sealed class CachedRootTargets
    {
        public int[] CellIndices;
        public int[] BandPenalties;
        public int Count;
        public int Cursor;
        public int CreatedTick;
        public int MinBandPenalty;
    }

    private Dictionary<IntVec3, int> charges = new Dictionary<IntVec3, int>();
    private ModuleBase cachedNoise;
    private double[] noiseSamples;
    private BitArray sampledNoiseCells;
    private FertilizerSpreadScratch cachedScratch;
    private int cachedMinBandPenalty = -1;
    private int minBandPenaltyTick = -1;
    private int spreadCacheVersion;
    private int[] exhaustedUntilTick;
    private readonly Dictionary<int, CachedRootTargets> rootTargetCache = new Dictionary<int, CachedRootTargets>();
    private readonly int[] cachedStrikeBuf = new int[FertilizerSpreadMath.CellsImprovedPerPack];

    public MapComponent_PoluxFertilizerCharge(Map map) : base(map)
    {
    }

    private ModuleBase SpreadNoise =>
        cachedNoise ??= new ScaleBias(
            0.5,
            0.5,
            new Perlin(0.015, 2.0, 0.5, 6, map.uniqueID, QualityMode.Medium));

    internal FertilizerSpreadScratch SpreadScratch =>
        cachedScratch ??= new FertilizerSpreadScratch();

    internal double GetNoiseVariation(int x, int z)
    {
        if (noiseSamples == null)
        {
            int cellCount = map.cellIndices.NumGridCells;
            noiseSamples = new double[cellCount];
            sampledNoiseCells = new BitArray(cellCount);
        }

        int index = z * map.Size.x + x;
        if (!sampledNoiseCells[index])
        {
            noiseSamples[index] = SpreadNoise.GetValue(x, 0f, z);
            sampledNoiseCells[index] = true;
        }

        return noiseSamples[index];
    }

    internal int SpreadCacheVersion => spreadCacheVersion;

    internal void InvalidateSpreadCaches()
    {
        rootTargetCache.Clear();
        exhaustedUntilTick = null;
        cachedMinBandPenalty = -1;
        spreadCacheVersion++;
    }

    internal int GetMinBandPenalty()
    {
        int now = Find.TickManager.TicksGame;
        if (cachedMinBandPenalty >= 0 &&
            now >= minBandPenaltyTick &&
            now - minBandPenaltyTick < MinBandPenaltyRefreshTicks)
        {
            return cachedMinBandPenalty;
        }

        cachedMinBandPenalty = PoluxFertilizerSpread.ComputeMinBandPenalty(map);
        minBandPenaltyTick = now;
        return cachedMinBandPenalty;
    }

    internal void NotifyLowerBandPenalty(int penalty)
    {
        if (cachedMinBandPenalty < 0 || penalty < cachedMinBandPenalty)
            cachedMinBandPenalty = penalty;
    }

    internal bool IsCellExhausted(int idx, int now)
    {
        return exhaustedUntilTick != null &&
            (uint)idx < (uint)exhaustedUntilTick.Length &&
            now < exhaustedUntilTick[idx];
    }

    internal void MarkVisitedComponentExhausted(int now)
    {
        FertilizerSpreadScratch scratch = cachedScratch;
        int[] queue = scratch?.BfsQueue;
        int count = scratch?.BfsCount ?? 0;
        if (queue == null || count <= 0)
            return;

        int len = map.cellIndices.NumGridCells;
        if (exhaustedUntilTick == null || exhaustedUntilTick.Length < len)
            exhaustedUntilTick = new int[len];

        if (count > queue.Length)
            count = queue.Length;

        int until = now + ExhaustedComponentCooldownTicks;
        int sizeX = map.Size.x;
        bool packed = scratch.BfsPacked;
        for (int i = 0; i < count; i++)
        {
            int item = queue[i];
            int idx = packed ? ((item >> 16) * sizeX) + (item & 0xFFFF) : item;
            if ((uint)idx < (uint)exhaustedUntilTick.Length)
                exhaustedUntilTick[idx] = until;
        }
    }

    internal bool TryApplyCachedTargets<TSource>(
        int rootIdx,
        int sizeX,
        int now,
        int minBandPenalty,
        int cellCount,
        ref TSource source,
        out int strikes)
        where TSource : struct, IFertilizerCellSource
    {
        strikes = 0;
        if (cellCount <= 0 || cellCount > cachedStrikeBuf.Length)
            return false;
        if (!rootTargetCache.TryGetValue(rootIdx, out CachedRootTargets cached))
            return false;
        if (cached == null || now < cached.CreatedTick || now - cached.CreatedTick >= RootCacheTtlTicks ||
            cached.MinBandPenalty > minBandPenalty || cached.Cursor >= cached.Count)
            return false;

        int matched = 0;
        int newCursor = cached.Cursor;
        bool advancingCursor = true;
        int[] indices = cached.CellIndices;
        int[] penalties = cached.BandPenalties;
        int count = cached.Count;

        for (int i = cached.Cursor; i < count && matched < cellCount; i++)
        {
            int idx = indices[i];
            int z = idx / sizeX;
            int x = idx - z * sizeX;
            if (!source.CanImprove(idx, x, z, out int bp) || bp > penalties[i])
            {
                if (advancingCursor)
                    newCursor = i + 1;
                continue;
            }

            advancingCursor = false;
            cachedStrikeBuf[matched++] = idx;
        }

        cached.Cursor = newCursor;
        if (matched < cellCount)
            return false;

        for (int i = 0; i < matched; i++)
        {
            int idx = cachedStrikeBuf[i];
            int z = idx / sizeX;
            int x = idx - z * sizeX;
            source.ApplyStrike(idx, x, z);
        }

        strikes = matched;
        return true;
    }

    internal void StoreRootTargets<TSource>(
        int rootIdx,
        int sizeX,
        int now,
        int minBandPenalty,
        int cacheVersion,
        ref TSource source)
        where TSource : struct, IFertilizerCellSource
    {
        if (cachedScratch == null || cachedScratch.LastSortedCount <= 0 || cachedScratch.TopKHeap == null)
            return;
        // A strike that changes terrain bumps spreadCacheVersion and drops the
        // search cache. The heap still describes the old ground, so publishing
        // it would restore stale indices and penalties. Charge-only hits leave
        // the version, and the ranking, unchanged.
        if (cacheVersion != spreadCacheVersion)
            return;

        FertilizerSpreadMath.Entry[] heap = cachedScratch.TopKHeap;
        int sortedCount = cachedScratch.LastSortedCount;
        if (!rootTargetCache.TryGetValue(rootIdx, out CachedRootTargets cached))
        {
            cached = new CachedRootTargets
            {
                CellIndices = new int[CachedCandidatesPerRoot],
                BandPenalties = new int[CachedCandidatesPerRoot]
            };
            rootTargetCache[rootIdx] = cached;
        }
        else if (cached.CellIndices.Length < sortedCount)
        {
            cached.CellIndices = new int[sortedCount];
            cached.BandPenalties = new int[sortedCount];
        }

        int stored = 0;
        for (int i = 0; i < sortedCount && stored < cached.CellIndices.Length; i++)
        {
            int sx = heap[i].X;
            int sz = heap[i].Z;
            int sIdx = sz * sizeX + sx;
            if (!source.CanImprove(sIdx, sx, sz, out int bp))
                continue;

            cached.CellIndices[stored] = sIdx;
            cached.BandPenalties[stored] = bp;
            stored++;
        }

        cached.Count = stored;
        cached.Cursor = 0;
        cached.CreatedTick = now;
        cached.MinBandPenalty = minBandPenalty;
    }

    public int GetCharge(IntVec3 cell)
    {
        return charges.TryGetValue(cell, out int charge) ? charge : 0;
    }

    public bool HasPendingCharges => charges != null && charges.Count > 0;

    public bool RecordHit(IntVec3 cell)
    {
        charges.TryGetValue(cell, out int current);
        bool transformed = FertilizerChargeMath.ApplyHit(current, out int next);
        if (next == 0)
            charges.Remove(cell);
        else
            charges[cell] = next;
        return transformed;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref charges, "poluxFertilizerCharges", LookMode.Value, LookMode.Value);
        if (Scribe.mode == LoadSaveMode.PostLoadInit && charges == null)
            charges = new Dictionary<IntVec3, int>();
    }
}

public static class PoluxFertilizerSpread
{
    public const string FertilizerPackDefName = "CBC_FertilizerPack";

    private readonly struct TerrainRuleInfo
    {
        public readonly bool Passable;
        public readonly bool CanConvert;
        public readonly int BandPenalty;
        public readonly TerrainDef TargetDef;

        public TerrainRuleInfo(bool passable, bool canConvert, int bandPenalty, TerrainDef targetDef)
        {
            Passable = passable;
            CanConvert = canConvert;
            BandPenalty = bandPenalty;
            TargetDef = targetDef;
        }
    }

    private static readonly AccessTools.FieldRef<TerrainGrid, TerrainDef[]> UnderGridRef =
        CreateUnderGridRef();

    private static AccessTools.FieldRef<TerrainGrid, TerrainDef[]> CreateUnderGridRef()
    {
        FieldInfo field = typeof(TerrainGrid).GetField(
            "underGrid",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null
            ? AccessTools.FieldRefAccess<TerrainGrid, TerrainDef[]>(field)
            : null;
    }

    private static TerrainDef[] terrainRuleKeys = new TerrainDef[256];
    private static TerrainRuleInfo[] terrainRuleValues = new TerrainRuleInfo[256];

    private static ThingDef fertilizerPackDef;

    public static ThingDef FertilizerPackDef =>
        fertilizerPackDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(FertilizerPackDefName);

    private static TerrainRuleInfo LookupRule(TerrainDef terrain)
    {
        if (terrain == null)
            return default;

        int index = terrain.index;
        if ((uint)index < (uint)terrainRuleKeys.Length && ReferenceEquals(terrainRuleKeys[index], terrain))
            return terrainRuleValues[index];

        bool canConvert = FertilizerTerrainRules.CanConvert(
            terrain.defName,
            terrain.natural,
            terrain.IsWater,
            terrain.isFoundation,
            terrain.IsFloor,
            false);
        bool passable = canConvert || FertilizerTerrainRules.IsImproved(terrain.defName);
        int bandPenalty = 0;
        TerrainDef targetDef = null;
        if (canConvert)
        {
            string targetName = TargetFor(terrain);
            bandPenalty = FertilizerTerrainRules.BandPenalty(targetName);
            targetDef = DefDatabase<TerrainDef>.GetNamedSilentFail(targetName);
        }

        TerrainRuleInfo info = new TerrainRuleInfo(passable, canConvert, bandPenalty, targetDef);
        if (index >= terrainRuleKeys.Length)
        {
            int newLen = terrainRuleKeys.Length * 2;
            while (newLen <= index)
                newLen *= 2;
            Array.Resize(ref terrainRuleKeys, newLen);
            Array.Resize(ref terrainRuleValues, newLen);
        }
        terrainRuleKeys[index] = terrain;
        terrainRuleValues[index] = info;
        return info;
    }

    internal static bool SpreadRulesChanged(TerrainDef before, TerrainDef after)
    {
        if (ReferenceEquals(before, after))
            return false;

        TerrainRuleInfo oldRule = LookupRule(before);
        TerrainRuleInfo newRule = LookupRule(after);
        // Removing a candidate without blocking the path is safe: cached targets are
        // rechecked before use, and the old minimum penalty is still a lower bound.
        return oldRule.Passable != newRule.Passable ||
            (newRule.CanConvert && (!oldRule.CanConvert || oldRule.BandPenalty != newRule.BandPenalty));
    }

    internal static int ComputeMinBandPenalty(Map map)
    {
        if (map == null)
            return 0;

        TerrainGrid terrainGrid = map.terrainGrid;
        TerrainDef[] topGrid = terrainGrid.topGrid;
        TerrainDef[] underGrid = UnderGridRef != null ? UnderGridRef(terrainGrid) : null;
        Building[] edifices = map.edificeGrid.InnerArray;
        int totalCells = map.Size.x * map.Size.z;

        int minPenalty = int.MaxValue;
        TerrainDef lastDef = null;
        TerrainRuleInfo lastInfo = default;

        for (int i = 0; i < totalCells; i++)
        {
            Building edifice = edifices[i];
            if (edifice != null && edifice.def != null && edifice.def.mineable)
                continue;

            TerrainDef terrain = (underGrid != null ? underGrid[i] : terrainGrid.UnderTerrainAt(i)) ?? topGrid[i];
            if (terrain == null)
                continue;

            TerrainRuleInfo info;
            if (ReferenceEquals(terrain, lastDef))
            {
                info = lastInfo;
            }
            else
            {
                info = LookupRule(terrain);
                lastDef = terrain;
                lastInfo = info;
            }

            if (info.CanConvert && info.BandPenalty < minPenalty)
            {
                minPenalty = info.BandPenalty;
                if (minPenalty == 0)
                    return 0;
            }
        }

        return minPenalty;
    }

    private struct MapCellSource : IFertilizerCellSource
    {
        private readonly Map map;
        private readonly TerrainGrid terrainGrid;
        private readonly TerrainDef[] topGrid;
        private readonly TerrainDef[] underGrid;
        private readonly Building[] edifices;
        private readonly MapComponent_PoluxFertilizerCharge chargeComp;
        private readonly BiomeTransitionMapComponent biomeComp;
        private TerrainDef lastDef;
        private TerrainRuleInfo lastInfo;

        public MapCellSource(
            Map map,
            MapComponent_PoluxFertilizerCharge chargeComp,
            BiomeTransitionMapComponent biomeComp)
        {
            this.map = map;
            this.terrainGrid = map.terrainGrid;
            this.topGrid = this.terrainGrid.topGrid;
            this.underGrid = UnderGridRef != null ? UnderGridRef(this.terrainGrid) : null;
            this.edifices = map.edificeGrid.InnerArray;
            this.chargeComp = chargeComp;
            this.biomeComp = biomeComp;
            this.lastDef = null;
            this.lastInfo = default;
        }

        public bool InspectCell(int idx, int x, int z, out bool canImprove, out int bandPenalty)
        {
            Building edifice = edifices[idx];
            if (edifice != null && edifice.def != null && edifice.def.mineable)
            {
                canImprove = false;
                bandPenalty = 0;
                return false;
            }

            TerrainDef terrain = (underGrid != null ? underGrid[idx] : terrainGrid.UnderTerrainAt(idx)) ?? topGrid[idx];
            if (terrain == null)
            {
                canImprove = false;
                bandPenalty = 0;
                return false;
            }

            TerrainRuleInfo info;
            if (ReferenceEquals(terrain, lastDef))
            {
                info = lastInfo;
            }
            else
            {
                info = LookupRule(terrain);
                lastDef = terrain;
                lastInfo = info;
            }

            canImprove = info.CanConvert;
            bandPenalty = info.BandPenalty;
            if (canImprove)
                chargeComp.NotifyLowerBandPenalty(bandPenalty);
            return info.Passable;
        }

        public bool CanImprove(int idx, int x, int z, out int bandPenalty)
        {
            InspectCell(idx, x, z, out bool canImprove, out bandPenalty);
            return canImprove;
        }

        public double NoiseVariation(int x, int z) => chargeComp.GetNoiseVariation(x, z);

        public void ApplyStrike(int idx, int x, int z)
        {
            IntVec3 cell = new IntVec3(x, 0, z);
            ApplyImprovement(map, idx, cell, chargeComp, biomeComp);
        }
    }

    public static int Rehabilitate(Map map, IntVec3 root, int packs, out bool attempted)
    {
        attempted = false;
        if (map == null || packs <= 0 || !root.InBounds(map))
            return 0;

        MapComponent_PoluxFertilizerCharge chargeComp =
            map.GetComponent<MapComponent_PoluxFertilizerCharge>();
        if (chargeComp == null)
            return 0;

        // A root that cannot carry the spread is not the same as ground that
        // is already fully enriched; the terraformer must not eject packs for it.
        if (!IsPassable(map, root))
            return 0;

        attempted = true;

        int now = Find.TickManager.TicksGame;
        int sizeX = map.Size.x;
        int rootIdx = root.z * sizeX + root.x;
        if (chargeComp.IsCellExhausted(rootIdx, now))
            return 0;

        int minBandPenalty = chargeComp.GetMinBandPenalty();
        if (minBandPenalty == int.MaxValue)
            return 0;

        MapCellSource source = new MapCellSource(
            map,
            chargeComp,
            map.GetComponent<BiomeTransitionMapComponent>());

        if (packs == 1 &&
            chargeComp.TryApplyCachedTargets(
                rootIdx,
                sizeX,
                now,
                minBandPenalty,
                FertilizerSpreadMath.CellsImprovedPerPack,
                ref source,
                out int cachedStrikes))
        {
            return cachedStrikes;
        }

        int cacheVersion = chargeComp.SpreadCacheVersion;
        int strikes = FertilizerSpreadMath.GrowMany(
            root.x,
            root.z,
            sizeX,
            map.Size.z,
            FertilizerSpreadMath.CellsImprovedPerPack,
            packs,
            ref source,
            chargeComp.SpreadScratch,
            boundBfsBySpreadScore: true,
            minBandPenalty: minBandPenalty,
            minCandidateCapacity: packs == 1 ? MapComponent_PoluxFertilizerCharge.CachedCandidatesPerRoot : 0);

        if (strikes == 0)
            chargeComp.MarkVisitedComponentExhausted(now);
        else if (packs == 1)
            chargeComp.StoreRootTargets(rootIdx, sizeX, now, minBandPenalty, cacheVersion, ref source);

        return strikes;
    }

    public static TerrainDef GroundAt(Map map, IntVec3 cell)
    {
        return map.terrainGrid.UnderTerrainAt(cell) ?? cell.GetTerrain(map);
    }

    public static bool HasMineableRock(Map map, IntVec3 cell)
    {
        Building edifice = cell.GetEdifice(map);
        return edifice != null && edifice.def != null && edifice.def.mineable;
    }

    public static bool IsMountainCell(Map map, IntVec3 cell, TerrainDef ground = null)
    {
        if (map == null || !cell.InBounds(map))
            return false;

        RoofDef roof = map.roofGrid?.RoofAt(cell);
        if (roof != null && roof.isNatural)
            return true;

        TerrainDef terrain = ground ?? GroundAt(map, cell);
        return terrain != null && FertilizerTerrainRules.IsRoughStone(terrain.defName);
    }

    public static bool CanImprove(Map map, IntVec3 cell)
    {
        if (map == null || !cell.InBounds(map))
            return false;
        TerrainDef terrain = GroundAt(map, cell);
        if (terrain == null)
            return false;

        return FertilizerTerrainRules.CanConvert(
            terrain.defName,
            terrain.natural,
            terrain.IsWater,
            terrain.isFoundation,
            terrain.IsFloor,
            HasMineableRock(map, cell));
    }

    public static bool IsPassable(Map map, IntVec3 cell)
    {
        if (map == null || !cell.InBounds(map) || HasMineableRock(map, cell))
            return false;

        TerrainDef terrain = GroundAt(map, cell);
        if (terrain == null)
            return false;
        if (FertilizerTerrainRules.IsImproved(terrain.defName))
            return true;

        return FertilizerTerrainRules.CanConvert(
            terrain.defName,
            terrain.natural,
            terrain.IsWater,
            terrain.isFoundation,
            terrain.IsFloor,
            false);
    }

    private static string TargetFor(TerrainDef terrain) =>
        FertilizerTerrainRules.TargetDefNameFor(terrain?.defName, terrain?.driesTo?.defName);

    private static void ApplyImprovement(
        Map map,
        int idx,
        IntVec3 cell,
        MapComponent_PoluxFertilizerCharge chargeComp,
        BiomeTransitionMapComponent biomeComp)
    {
        TerrainDef under = map.terrainGrid.UnderTerrainAt(idx);
        TerrainDef current = under ?? map.terrainGrid.TerrainAt(idx);
        if (current == null || !chargeComp.RecordHit(cell))
            return;

        TerrainDef target = LookupRule(current).TargetDef;
        if (target == null || target == current)
            return;

        if (under != null)
            map.terrainGrid.SetUnderTerrain(cell, target);
        else
            map.terrainGrid.SetTerrain(cell, target);

        biomeComp?.NotifyTerrainImproved();
    }
}

[HarmonyPatch]
internal static class PoluxFertilizerTerrainChangePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetTerrain));
        yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetUnderTerrain));
        yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.RemoveTopLayer));
        yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetTempTerrain));
        yield return AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.RemoveGravshipTerrainUnsafe));
    }

    private static TerrainDef SpreadTerrainAt(TerrainGrid grid, int index) =>
        grid.UnderTerrainAt(index) ?? grid.topGrid[index];

    private static void Prefix(TerrainGrid __instance, Map ___map, IntVec3 __0, out TerrainDef __state)
    {
        __state = SpreadTerrainAt(__instance, ___map.cellIndices.CellToIndex(__0));
    }

    private static void Postfix(TerrainGrid __instance, Map ___map, IntVec3 __0, TerrainDef __state)
    {
        TerrainDef current = SpreadTerrainAt(__instance, ___map.cellIndices.CellToIndex(__0));
        if (PoluxFertilizerSpread.SpreadRulesChanged(__state, current))
            ___map.GetComponent<MapComponent_PoluxFertilizerCharge>()?.InvalidateSpreadCaches();

        // Map generation writes the fertility table through SetTerrain. Pack
        // dissolution and the terraformer both advance one fertilizer step
        // after that, including on a colony with no Polux tree.
        if (MapGenerator.mapBeingGenerated == ___map)
            return;

        if (!FertilizerTerrainRules.IsFertilizerAdvancement(__state?.defName, current?.defName))
            return;

        ___map.GetComponent<BiomeTransitionMapComponent>()?.NotifyTerrainImproved();
    }
}

[HarmonyPatch]
internal static class PoluxFertilizerEdificeChangePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(EdificeGrid), nameof(EdificeGrid.Register));
        yield return AccessTools.Method(typeof(EdificeGrid), nameof(EdificeGrid.DeRegister));
    }

    private static void Postfix(Map ___map, Building __0)
    {
        if (__0.def.mineable)
            ___map.GetComponent<MapComponent_PoluxFertilizerCharge>()?.InvalidateSpreadCaches();
    }
}
