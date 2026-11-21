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

using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.Noise;

namespace BetterRimworlds.PoluxKeeper;

public sealed class MapComponent_PoluxFertilizerCharge : MapComponent
{
    private Dictionary<IntVec3, int> charges = new Dictionary<IntVec3, int>();

    public MapComponent_PoluxFertilizerCharge(Map map) : base(map)
    {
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

    private static ThingDef fertilizerPackDef;

    public static ThingDef FertilizerPackDef =>
        fertilizerPackDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(FertilizerPackDefName);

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

        ModuleBase noise = new ScaleBias(
            0.5,
            0.5,
            new Perlin(0.015, 2.0, 0.5, 6, map.uniqueID, QualityMode.Medium));

        return FertilizerSpreadMath.GrowMany(
            root.x,
            root.z,
            map.Size.x,
            map.Size.z,
            FertilizerSpreadMath.CellsImprovedPerPack,
            packs,
            (x, z) => CanImprove(map, new IntVec3(x, 0, z)),
            (x, z) => IsPassable(map, new IntVec3(x, 0, z)),
            (x, z) => Score(map, root, noise, new IntVec3(x, 0, z)),
            (x, z) => ApplyImprovement(map, new IntVec3(x, 0, z), chargeComp));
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

    private static double Score(Map map, IntVec3 root, ModuleBase noise, IntVec3 cell)
    {
        TerrainDef terrain = GroundAt(map, cell);
        double variation = noise.GetValue(cell.x, 0f, cell.z);
        return FertilizerTerrainRules.SpreadScore(
            cell.x - root.x,
            cell.z - root.z,
            variation,
            TargetFor(terrain));
    }

    private static string TargetFor(TerrainDef terrain) =>
        FertilizerTerrainRules.TargetDefNameFor(terrain?.defName, terrain?.driesTo?.defName);

    private static void ApplyImprovement(
        Map map,
        IntVec3 cell,
        MapComponent_PoluxFertilizerCharge chargeComp)
    {
        TerrainDef current = GroundAt(map, cell);
        if (current == null || !chargeComp.RecordHit(cell))
            return;

        string targetName = TargetFor(current);
        TerrainDef target = DefDatabase<TerrainDef>.GetNamedSilentFail(targetName);
        if (target == null || target == current)
            return;

        if (map.terrainGrid.UnderTerrainAt(cell) != null)
            map.terrainGrid.SetUnderTerrain(cell, target);
        else
            map.terrainGrid.SetTerrain(cell, target);

        map.GetComponent<BiomeTransitionMapComponent>()?.NotifyTerrainImproved();
    }
}
