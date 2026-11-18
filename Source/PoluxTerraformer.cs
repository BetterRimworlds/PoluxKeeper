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
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public static class PoluxTerraformerUtility
{
    public const string BuildingDefName = "BRW_PoluxTerraformer";

    internal static bool IsTerraformer(BuildableDef def)
    {
        return def is ThingDef thingDef && (thingDef.entityDefToBuild ?? thingDef).defName == BuildingDefName;
    }

    public static Plant FindPoluxTreeAt(Map map, IntVec3 cell)
    {
        if (map == null || !cell.InBounds(map))
            return null;

        List<Thing> things = map.thingGrid.ThingsListAtFast(cell);
        for (int i = 0; i < things.Count; i++)
        {
            if (things[i] is Plant plant &&
                !plant.Destroyed &&
                plant.def.defName == PoluxWasteUtility.TreeDefName)
                return plant;
        }
        return null;
    }

    public static bool HasTerraformerAt(Map map, IntVec3 cell, Thing thingToIgnore)
    {
        if (map == null || !cell.InBounds(map))
            return false;

        List<Thing> things = map.thingGrid.ThingsListAtFast(cell);
        for (int i = 0; i < things.Count; i++)
        {
            Thing t = things[i];
            if (t == thingToIgnore || t.Destroyed)
                continue;
            if (IsTerraformer(t.def))
                return true;
        }
        return false;
    }
}

public class PlaceWorker_PoluxTerraformer : PlaceWorker
{
    public override AcceptanceReport AllowsPlacing(
        BuildableDef checkingDef,
        IntVec3 loc,
        Rot4 rot,
        Map map,
        Thing thingToIgnore = null,
        Thing thing = null)
    {
        if (map == null || !loc.InBounds(map))
            return false;

        if (PoluxTerraformerUtility.FindPoluxTreeAt(map, loc) == null)
            return "PoluxKeeper_MustPlaceOnPoluxTree".Translate();

        if (PoluxTerraformerUtility.HasTerraformerAt(map, loc, thingToIgnore))
            return "PoluxKeeper_AlreadyHasTerraformer".Translate();

        return true;
    }
}

// Construction checks plants before consulting clearBuildingArea.
[HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.BlocksConstruction))]
internal static class PoluxTerraformerConstructionPatch
{
    private static bool Prefix(Thing constructible, Thing t, ref bool __result)
    {
        if (t.def.defName != PoluxWasteUtility.TreeDefName ||
            !PoluxTerraformerUtility.IsTerraformer(constructible.def))
            return true;

        __result = false;
        return false;
    }
}

// Even when the finished collar is plant-safe, the generated frame has fill
// and would wipe the tree as soon as it spawns.
[HarmonyPatch(typeof(GenSpawn), nameof(GenSpawn.SpawningWipes))]
internal static class PoluxTerraformerSpawnPatch
{
    private static bool Prefix(BuildableDef newEntDef, BuildableDef oldEntDef, ref bool __result)
    {
        if (oldEntDef?.defName != PoluxWasteUtility.TreeDefName ||
            !PoluxTerraformerUtility.IsTerraformer(newEntDef))
            return true;

        __result = false;
        return false;
    }
}

public class Building_PoluxRootEnricher : Building
{
    private static readonly FieldInfo TicksUntilPumpField =
        typeof(CompPollutionPump).GetField(
            "ticksUntilPump",
            BindingFlags.Instance | BindingFlags.NonPublic);

    private int trackedTreeId = -1;
    private int lastTicksUntilPump = -1;
    private int totalPollutionProcessed;
    private int totalPacksApplied;

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned || Map == null || TicksUntilPumpField == null)
            return;

        Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(Map, Position);
        if (tree == null || tree.Destroyed)
        {
            trackedTreeId = -1;
            lastTicksUntilPump = -1;
            return;
        }

        CompPollutionPump pump = tree.GetComp<CompPollutionPump>();
        if (pump == null)
            return;

        int currentTicks = (int)TicksUntilPumpField.GetValue(pump);
        if (trackedTreeId != tree.thingIDNumber)
        {
            trackedTreeId = tree.thingIDNumber;
            lastTicksUntilPump = currentTicks;
            return;
        }

        if (currentTicks > lastTicksUntilPump)
        {
            int packs = FertilizerSpreadMath.PacksPerPollutionUnit;
            PoluxFertilizerSpread.Rehabilitate(Map, Position, packs);
            totalPollutionProcessed++;
            totalPacksApplied += packs;
        }

        lastTicksUntilPump = currentTicks;
    }

    public override string GetInspectString()
    {
        string baseText = base.GetInspectString();
        string status = Spawned && Map != null && PoluxTerraformerUtility.FindPoluxTreeAt(Map, Position) != null
            ? "PoluxKeeper_TerraformerStatus".Translate(totalPollutionProcessed, totalPacksApplied)
            : "PoluxKeeper_TerraformerNoTree".Translate();

        return string.IsNullOrEmpty(baseText) ? status : baseText + "\n" + status;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref trackedTreeId, "trackedTreeId", -1);
        Scribe_Values.Look(ref lastTicksUntilPump, "lastTicksUntilPump", -1);
        Scribe_Values.Look(ref totalPollutionProcessed, "totalPollutionProcessed", 0);
        Scribe_Values.Look(ref totalPacksApplied, "totalPacksApplied", 0);
    }
}
