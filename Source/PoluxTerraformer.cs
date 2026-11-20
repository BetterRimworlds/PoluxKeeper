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

    private static ThingDef buildingDef;

    public static ThingDef BuildingDef =>
        buildingDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(BuildingDefName);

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

    public static Building_PoluxRootEnricher FindTerraformerAt(Map map, IntVec3 cell)
    {
        if (map == null || !cell.InBounds(map))
            return null;

        List<Thing> things = map.thingGrid.ThingsListAtFast(cell);
        for (int i = 0; i < things.Count; i++)
        {
            if (things[i] is Building_PoluxRootEnricher terraformer && !terraformer.Destroyed)
                return terraformer;
        }
        return null;
    }

    public static int CountOverlappingOtherPoluxTrees(Map map, IntVec3 cell)
    {
        ThingDef treeDef = PoluxWasteUtility.TreeDef;
        if (map == null || treeDef == null || !cell.InBounds(map))
            return 0;

        int overlapping = 0;
        List<Thing> trees = map.listerThings.ThingsOfDef(treeDef);
        for (int i = 0; i < trees.Count; i++)
        {
            if (trees[i] is not Plant plant || plant.Destroyed || !plant.Spawned)
                continue;
            if (plant.Position == cell)
                continue;

            CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(plant);
            if (props != null && props.radius > 0f && plant.Position.DistanceTo(cell) <= props.radius)
                overlapping++;
        }
        return overlapping;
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
    private int totalPacksEjected;
    private bool wasteAutomationEnabled;
    private bool wasteRuptureFailed;

    public bool WasteAutomationEnabled => wasteAutomationEnabled;

    public bool WasteRuptureFailed => wasteRuptureFailed;

    public void SetWasteAutomationEnabled(bool enabled)
    {
        if (wasteAutomationEnabled == enabled)
            return;

        wasteAutomationEnabled = enabled;
        wasteRuptureFailed = false;

        if (Spawned && Map != null)
        {
            Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(Map, Position);
            Map.GetComponent<PoluxTreeMapComponent>()?.Waste.NotifyAutomationChanged(tree);
        }
    }

    internal void NotifyRupture(bool pollutionIncreased)
    {
        wasteRuptureFailed = !pollutionIncreased;
    }

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        if (!respawningAfterLoad)
        {
            wasteAutomationEnabled =
                PoluxTerraformerUtility.CountOverlappingOtherPoluxTrees(map, Position) >= 2;
            wasteRuptureFailed = false;
        }

        Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(map, Position);
        map.GetComponent<PoluxTreeMapComponent>()?.Waste.NotifyAutomationChanged(tree);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        Map map = Map;
        IntVec3 pos = Position;
        base.DeSpawn(mode);
        if (map != null)
        {
            Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(map, pos);
            map.GetComponent<PoluxTreeMapComponent>()?.Waste.NotifyAutomationChanged(tree);
        }
    }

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
            int strikes = PoluxFertilizerSpread.Rehabilitate(
                Map, Position, packs, out bool attempted);
            totalPollutionProcessed++;
            if (strikes > 0)
                totalPacksApplied += packs;
            else if (attempted)
                EjectFertilizerPacks(packs);
        }

        lastTicksUntilPump = currentTicks;
    }

    private void EjectFertilizerPacks(int packs)
    {
        if (packs <= 0 || Map == null)
            return;

        ThingDef def = PoluxFertilizerSpread.FertilizerPackDef;
        if (def == null)
            return;

        Thing ejected = ThingMaker.MakeThing(def);
        ejected.stackCount = packs;
        if (!GenPlace.TryPlaceThing(ejected, Position, Map, ThingPlaceMode.Near))
        {
            ejected.Destroy();
            return;
        }

        totalPacksEjected += packs;
    }

    public override string GetInspectString()
    {
        string baseText = base.GetInspectString();
        Plant tree = Spawned && Map != null ? PoluxTerraformerUtility.FindPoluxTreeAt(Map, Position) : null;
        string status = tree != null
            ? "PoluxKeeper_TerraformerStatus".Translate(totalPollutionProcessed, totalPacksApplied)
            : "PoluxKeeper_TerraformerNoTree".Translate();

        if (tree != null && totalPacksEjected > 0)
            status += "\n" + "PoluxKeeper_TerraformerEjected".Translate(totalPacksEjected);

        string result = string.IsNullOrEmpty(baseText) ? status : baseText + "\n" + status;

#if RIMWORLD16 || RIMWORLD17
        if (Spawned && Map != null && tree != null &&
            PoluxWasteUtility.FeatureAvailable(Map))
        {
            PoluxWasteCoordinator coordinator =
                PoluxWasteUtility.CoordinatorFor(Map);
            if (coordinator != null)
            {
                PoluxWasteStatus wasteStatus = coordinator.GetStatus(tree);
                result += "\n" + PoluxWasteUtility.StatusKey(wasteStatus).Translate();
            }
        }
#endif

        return result;
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos())
            yield return gizmo;

#if RIMWORLD16 || RIMWORLD17
        if (Spawned && Map != null && PoluxWasteUtility.FeatureAvailable(Map))
        {
            Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(Map, Position);
            if (tree != null && PoluxWasteUtility.PumpProps(tree) != null)
            {
                yield return new Command_Toggle
                {
                    defaultLabel = "PoluxKeeper_WasteAutomation".Translate(),
                    defaultDesc = "PoluxKeeper_WasteAutomationDesc".Translate(),
                    groupable = false,
                    icon = PoluxWasteUtility.WastepackDef?.uiIcon ?? TexButton.OpenInspector,
                    isActive = () => wasteAutomationEnabled,
                    toggleAction = () => SetWasteAutomationEnabled(!wasteAutomationEnabled)
                };
            }
        }
#endif
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref trackedTreeId, "trackedTreeId", -1);
        Scribe_Values.Look(ref lastTicksUntilPump, "lastTicksUntilPump", -1);
        Scribe_Values.Look(ref totalPollutionProcessed, "totalPollutionProcessed", 0);
        Scribe_Values.Look(ref totalPacksApplied, "totalPacksApplied", 0);
        Scribe_Values.Look(ref totalPacksEjected, "totalPacksEjected", 0);
        Scribe_Values.Look(ref wasteAutomationEnabled, "poluxWasteAutomation", false);
        Scribe_Values.Look(ref wasteRuptureFailed, "poluxWasteRuptureFailed", false);
    }
}
