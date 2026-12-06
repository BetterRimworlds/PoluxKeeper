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
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Noise;

namespace BetterRimworlds.PoluxKeeper;

public sealed class MapComponent_PoluxFertilizerCharge : MapComponent
{
    private const int MinBandPenaltyRefreshTicks = 600;

    private Dictionary<IntVec3, int> charges = new Dictionary<IntVec3, int>();
    private ModuleBase cachedNoise;
    private FertilizerSpreadScratch cachedScratch;
    private int cachedMinBandPenalty = -1;
    private int minBandPenaltyTick = -1;

    public MapComponent_PoluxFertilizerCharge(Map map) : base(map)
    {
    }

    internal ModuleBase SpreadNoise =>
        cachedNoise ??= new ScaleBias(
            0.5,
            0.5,
            new Perlin(0.015, 2.0, 0.5, 6, map.uniqueID, QualityMode.Medium));

    internal FertilizerSpreadScratch SpreadScratch =>
        cachedScratch ??= new FertilizerSpreadScratch();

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

    public int GetCharge(IntVec3 cell)
    {
        return charges.TryGetValue(cell, out int charge) ? charge : 0;
    }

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
        private readonly ModuleBase noise;
        private readonly MapComponent_PoluxFertilizerCharge chargeComp;
        private readonly BiomeTransitionMapComponent biomeComp;
        private TerrainDef lastDef;
        private TerrainRuleInfo lastInfo;

        public MapCellSource(
            Map map,
            ModuleBase noise,
            MapComponent_PoluxFertilizerCharge chargeComp,
            BiomeTransitionMapComponent biomeComp)
        {
            this.map = map;
            this.terrainGrid = map.terrainGrid;
            this.topGrid = this.terrainGrid.topGrid;
            this.underGrid = UnderGridRef != null ? UnderGridRef(this.terrainGrid) : null;
            this.edifices = map.edificeGrid.InnerArray;
            this.noise = noise;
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

        public double NoiseVariation(int x, int z) => noise.GetValue(x, 0f, z);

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

        int minBandPenalty = chargeComp.GetMinBandPenalty();
        if (minBandPenalty == int.MaxValue)
            return 0;

        MapCellSource source = new MapCellSource(
            map,
            chargeComp.SpreadNoise,
            chargeComp,
            map.GetComponent<BiomeTransitionMapComponent>());

        return FertilizerSpreadMath.GrowMany(
            root.x,
            root.z,
            map.Size.x,
            map.Size.z,
            FertilizerSpreadMath.CellsImprovedPerPack,
            packs,
            ref source,
            chargeComp.SpreadScratch,
            boundBfsBySpreadScore: true,
            minBandPenalty: minBandPenalty);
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
