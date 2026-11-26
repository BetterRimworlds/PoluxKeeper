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
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

internal static class PoluxTerrainProtection
{
    internal static bool IsTerraformer(Thing thing)
    {
        if (thing is Building_PoluxRootEnricher)
            return true;

        return thing != null && PoluxTerraformerUtility.IsTerraformer(thing.def);
    }

    internal static bool IsProtected(Map map, IntVec3 cell)
    {
        if (map == null || !cell.InBounds(map))
            return false;

        List<Thing> things = cell.GetThingList(map);
        for (int i = 0; i < things.Count; i++)
        {
            if (IsTerraformer(things[i]))
                return true;
        }

        return false;
    }

    internal static bool HasPendingTerrain(Map map, IntVec3 cell)
    {
        if (map == null || !cell.InBounds(map))
            return false;

        List<Thing> things = cell.GetThingList(map);
        for (int i = 0; i < things.Count; i++)
        {
            if (IsPendingTerrain(things[i]))
                return true;
        }

        return false;
    }

    internal static bool IsPendingTerrain(Thing thing)
    {
        if (thing is not Blueprint && thing is not Frame)
            return false;

        return thing.def.entityDefToBuild is TerrainDef;
    }

    internal static bool IsProtectedFloorConstructible(Thing thing)
    {
        return IsPendingTerrain(thing) &&
            thing.Map != null &&
            IsProtected(thing.Map, thing.Position);
    }

    // Old saves may already contain floor blueprints or frames on a harness
    // cell. Cancel them with the same semantics as the vanilla cancel
    // designator, which refunds a frame's delivered resources.
    internal static void ReconcilePendingFloors(Map map)
    {
        if (map?.listerThings == null)
            return;

        List<Thing> pendingFloors = new List<Thing>();
        pendingFloors.AddRange(map.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint));
        pendingFloors.AddRange(map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame));

        for (int i = 0; i < pendingFloors.Count; i++)
        {
            Thing thing = pendingFloors[i];
            if (thing == null || thing.Destroyed || !thing.Spawned)
                continue;
            if (!IsPendingTerrain(thing))
                continue;
            if (!IsProtected(map, thing.Position))
                continue;

            thing.Destroy(DestroyMode.Cancel);
        }
    }
}

[HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.CanPlaceBlueprintAt_NewTemp))]
internal static class PoluxTerrainFloorPlacementPatch
{
    private static void Postfix(
        BuildableDef entDef,
        IntVec3 center,
        Map map,
        ref AcceptanceReport __result)
    {
        if (!__result.Accepted || entDef is not TerrainDef)
            return;

        if (PoluxTerrainProtection.IsProtected(map, center))
            __result = "BRW_CannotBuildFloorUnderTerraformer".Translate();
    }
}

[HarmonyPatch(typeof(Map), nameof(Map.FinalizeInit))]
internal static class PoluxTerrainLoadPatch
{
    private static void Postfix(Map __instance)
    {
        if (Current.ProgramState == ProgramState.Playing)
        {
            PoluxTerrainProtection.ReconcilePendingFloors(__instance);
            return;
        }

        // Map.FinalizeInit runs while the game is still loading. Cancelling
        // there would skip the normal refund, so wait until loading finishes.
        LongEventHandler.ExecuteWhenFinished(
            () => PoluxTerrainProtection.ReconcilePendingFloors(__instance));
    }
}

[HarmonyPatch(typeof(WorkGiver_ConstructFinishFrames), nameof(WorkGiver_ConstructFinishFrames.JobOnThing))]
internal static class PoluxTerrainFinishFramePatch
{
    private static bool Prefix(Thing t, ref Job __result)
    {
        if (!PoluxTerrainProtection.IsProtectedFloorConstructible(t))
            return true;

        __result = null;
        return false;
    }
}

[HarmonyPatch(
    typeof(GenConstruct),
    nameof(GenConstruct.CanConstruct),
    new[] { typeof(Thing), typeof(Pawn), typeof(bool), typeof(bool), typeof(JobDef) })]
internal static class PoluxTerrainCanConstructPatch
{
    private static bool Prefix(Thing t, ref bool __result)
    {
        if (!PoluxTerrainProtection.IsProtectedFloorConstructible(t))
            return true;

        __result = false;
        return false;
    }
}
