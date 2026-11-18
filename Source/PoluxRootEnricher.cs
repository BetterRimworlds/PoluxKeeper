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
using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public static class PoluxRootEnricherUtility
{
    public const string BuildingDefName = "PoluxRootEnricher";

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

    public static bool HasEnricherAt(Map map, IntVec3 cell, Thing thingToIgnore)
    {
        if (map == null || !cell.InBounds(map))
            return false;

        List<Thing> things = map.thingGrid.ThingsListAtFast(cell);
        for (int i = 0; i < things.Count; i++)
        {
            Thing t = things[i];
            if (t == thingToIgnore || t.Destroyed)
                continue;
            if (t.def.defName == BuildingDefName)
                return true;
            if (t.def.entityDefToBuild != null && t.def.entityDefToBuild.defName == BuildingDefName)
                return true;
        }
        return false;
    }
}

public class PlaceWorker_PoluxRootEnricher : PlaceWorker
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

        if (PoluxRootEnricherUtility.FindPoluxTreeAt(map, loc) == null)
            return "PoluxKeeper_MustPlaceOnPoluxTree".Translate();

        if (PoluxRootEnricherUtility.HasEnricherAt(map, loc, thingToIgnore))
            return "PoluxKeeper_AlreadyHasRootEnricher".Translate();

        return true;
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

        Plant tree = PoluxRootEnricherUtility.FindPoluxTreeAt(Map, Position);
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
        string status = Spawned && Map != null && PoluxRootEnricherUtility.FindPoluxTreeAt(Map, Position) != null
            ? "PoluxKeeper_RootEnricherStatus".Translate(totalPollutionProcessed, totalPacksApplied)
            : "PoluxKeeper_RootEnricherNoTree".Translate();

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
