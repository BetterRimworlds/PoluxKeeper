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
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Command_Toggle groups by label and icon, then lets every matching toggle
// inherit a click. A selection-wide toggle would run once per selected
// terraformer and flip back to its starting state. The clicked command already
// updates the whole selection, so only it should fire.
public sealed class Command_Toggle_SelectionWide : Command_Toggle
{
    public override bool InheritInteractionsFrom(Gizmo other) => false;
}

public static class PoluxTerraformerUtility
{
    public const string BuildingDefName = "BRW_PoluxTerraformer";
    public const string SeedDefName = "PoluxSeed";

    private static ThingDef buildingDef;
    private static ThingDef seedDef;

    public static ThingDef BuildingDef =>
        buildingDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(BuildingDefName);

    public static ThingDef SeedDef =>
        seedDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(SeedDefName);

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

    // Multi-select actions operate on every selected terraformer on the same
    // map, not just the one whose gizmo happened to be clicked.
    public static List<Building_PoluxRootEnricher> SelectedTerraformers(
        Building_PoluxRootEnricher source)
    {
        var result = new List<Building_PoluxRootEnricher>();
        if (source == null)
            return result;

        List<object> selected = Find.Selector?.SelectedObjectsListForReading;
        if (selected != null)
        {
            for (int i = 0; i < selected.Count; i++)
            {
                if (selected[i] is Building_PoluxRootEnricher terraformer &&
                    IsMultiSelectPeer(source, terraformer) &&
                    !result.Contains(terraformer))
                    result.Add(terraformer);
            }
        }
        if (IsMultiSelectPeer(source, source) && !result.Contains(source))
            result.Add(source);
        return result;
    }

    public static bool AllSelectedWasteAutomationEnabled(
        Building_PoluxRootEnricher source)
    {
        if (source == null)
            return false;

        bool found = false;
        List<object> selected = Find.Selector?.SelectedObjectsListForReading;
        if (selected != null)
        {
            for (int i = 0; i < selected.Count; i++)
            {
                if (selected[i] is not Building_PoluxRootEnricher terraformer ||
                    !IsMultiSelectPeer(source, terraformer))
                    continue;
                found = true;
                if (!terraformer.WasteAutomationEnabled)
                    return false;
            }
        }
        return found ? true : source.WasteAutomationEnabled;
    }

    public static void SetSelectedWasteAutomationEnabled(
        Building_PoluxRootEnricher source, bool enabled)
    {
        if (source == null)
            return;

        bool found = false;
        List<object> selected = Find.Selector?.SelectedObjectsListForReading;
        if (selected != null)
        {
            for (int i = 0; i < selected.Count; i++)
            {
                if (selected[i] is not Building_PoluxRootEnricher terraformer ||
                    !IsMultiSelectPeer(source, terraformer))
                    continue;
                found = true;
                terraformer.SetWasteAutomationEnabled(enabled);
            }
        }
        if (!found)
            source.SetWasteAutomationEnabled(enabled);
    }

    private static bool IsMultiSelectPeer(
        Building_PoluxRootEnricher source, Building_PoluxRootEnricher candidate)
    {
        return candidate != null &&
               !candidate.Destroyed &&
               candidate.Spawned &&
               candidate.Map == source.Map &&
               candidate.Faction == Faction.OfPlayer;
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

    // Reuses the vanilla plant-placement rules for the Polux tree. The tree
    // already standing on the cell is not a reason to reject the harness.
    public static AcceptanceReport TerrainCanSupportPoluxTree(Map map, IntVec3 cell)
    {
        ThingDef treeDef = PoluxWasteUtility.TreeDef;
        if (treeDef == null || map == null || !cell.InBounds(map))
            return true;

        AcceptanceReport report = treeDef.CanEverPlantAt(
            cell,
            map,
            out Thing blockingThing,
            canWipePlantsExceptTree: true,
            checkMapTemperature: false);
        if (report.Accepted)
            return true;

        if (blockingThing is Plant plant &&
            plant.def.defName == PoluxWasteUtility.TreeDefName)
            return true;

        if (blockingThing != null && IsTerraformer(blockingThing.def))
            return true;

        return report;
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

    // Marks the harness cell on a stored Polux seed. Vanilla WorkGiver_PlantSeed
    // turns that marking into a grower's planting job, and the seed's own gizmo
    // lets the player cancel it.
    public static bool MarkReplantTask(Map map, IntVec3 cell)
    {
        return MarkReplantTask(map, cell, out _);
    }

    public static bool MarkReplantTask(Map map, IntVec3 cell, out Thing markedSeed)
    {
        markedSeed = null;
        if (map == null || !cell.IsValid)
            return false;

        ThingDef seed = SeedDef;
        if (seed == null)
            return false;

        List<Thing> seeds = map.listerThings.ThingsOfDef(seed);
        if (seeds.Count == 0)
            return false;

        ThingDef tree = PoluxWasteUtility.TreeDef;
        if (tree == null || !tree.CanNowPlantAt(cell, map) ||
            PlantUtility.AdjacentSowBlocker(tree, cell, map) != null)
        {
            ClearReplantTask(map, cell);
            return false;
        }

        for (int i = 0; i < seeds.Count; i++)
        {
            Thing thing = seeds[i];
            if (thing.Destroyed || !thing.Spawned || thing.IsForbidden(Faction.OfPlayer) ||
                thing.IsBurning() || !thing.IsInAnyStorage())
                continue;

            CompPlantable plantable = thing.TryGetComp<CompPlantable>();
            if (plantable == null)
                continue;
            if (plantable.PlantCells.Contains(cell))
            {
                markedSeed = thing;
                return true;
            }
            if (plantable.PlantCells.Count >= thing.stackCount)
                continue;

            plantable.PlantCells.Add(cell);
            markedSeed = thing;
            return true;
        }
        return false;
    }

    public static void ClearReplantTask(Map map, IntVec3 cell)
    {
        if (map == null || !cell.IsValid)
            return;

        ThingDef seed = SeedDef;
        if (seed == null)
            return;

        List<Thing> seeds = map.listerThings.ThingsOfDef(seed);
        for (int i = 0; i < seeds.Count; i++)
            seeds[i].TryGetComp<CompPlantable>()?.PlantCells.Remove(cell);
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

        if (PoluxTerrainProtection.HasPendingTerrain(map, loc))
            return "BRW_CannotPlaceTerraformerOverPendingFloor".Translate();

        if (PoluxTerraformerUtility.FindPoluxTreeAt(map, loc) == null)
            return "PoluxKeeper_MustPlaceOnPoluxTree".Translate();

        if (PoluxTerraformerUtility.HasTerraformerAt(map, loc, thingToIgnore))
            return "PoluxKeeper_AlreadyHasTerraformer".Translate();

        AcceptanceReport terrain = PoluxTerraformerUtility.TerrainCanSupportPoluxTree(map, loc);
        if (!terrain.Accepted)
            return terrain;

        return true;
    }
}

// Construction checks plants before consulting clearBuildingArea.
[HarmonyPatch(typeof(GenConstruct), nameof(GenConstruct.BlocksConstruction))]
internal static class PoluxTerraformerConstructionPatch
{
    private static bool Prefix(Thing constructible, Thing t, ref bool __result)
    {
        if (t.def != PoluxWasteUtility.TreeDef ||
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
        if (oldEntDef != PoluxWasteUtility.TreeDef ||
            !PoluxTerraformerUtility.IsTerraformer(newEntDef))
            return true;

        __result = false;
        return false;
    }
}

// Vanilla WorkGiver_PlantSeed does not check CanEverPlantAt or AdjacentSowBlocker,
// while JobDriver_PlantSeed fails immediately if either is blocked. Guard
// JobOnThing so blocked cells do not loop 10 jobs in one tick.
[HarmonyPatch(typeof(WorkGiver_PlantSeed), nameof(WorkGiver_PlantSeed.JobOnThing))]
internal static class WorkGiverPlantSeedPatch
{
    private static void Postfix(Pawn pawn, Thing t, ref Job __result)
    {
        if (__result == null || __result.def != JobDefOf.PlantSeed)
            return;

        ThingDef plantDef = __result.plantDefToSow;
        IntVec3 cell = __result.targetB.Cell;
        Map map = pawn?.Map ?? t?.Map;
        if (plantDef == null || map == null || !cell.IsValid)
            return;

        if (PlantUtility.AdjacentSowBlocker(plantDef, cell, map) != null ||
            !plantDef.CanEverPlantAt(cell, map, canWipePlantsExceptTree: false, checkMapTemperature: false))
        {
            __result = null;
        }
    }
}

// The terraformer sits on FloorEmplacement beneath the Polux tree, so clicking
// the cell selects the tree first. Redirect the initial click to the collar
// while still allowing a second click to cycle back to the tree.
[HarmonyPatch(typeof(Selector), "SelectUnderMouse")]
internal static class PoluxTerraformerSelectPatch
{
    private static void Prefix(Selector __instance, ref List<Building_PoluxRootEnricher> __state)
    {
        List<object> selected = __instance.SelectedObjectsListForReading;
        if (selected == null || selected.Count == 0)
            return;

        for (int i = 0; i < selected.Count; i++)
        {
            if (selected[i] is Building_PoluxRootEnricher terraformer)
            {
                __state ??= new List<Building_PoluxRootEnricher>();
                __state.Add(terraformer);
            }
        }
    }

    private static void Postfix(Selector __instance, List<Building_PoluxRootEnricher> __state)
    {
        List<object> selected = __instance.SelectedObjectsListForReading;
        if (selected == null || selected.Count == 0)
            return;

        List<KeyValuePair<Plant, Building_PoluxRootEnricher>> replacements = null;
        for (int i = 0; i < selected.Count; i++)
        {
            if (selected[i] is not Plant plant ||
                plant.Destroyed ||
                !plant.Spawned ||
                plant.Map == null ||
                plant.def.defName != PoluxWasteUtility.TreeDefName)
                continue;

            Building_PoluxRootEnricher terraformer =
                PoluxTerraformerUtility.FindTerraformerAt(plant.Map, plant.Position);
            if (terraformer == null)
                continue;

            if (__state != null && __state.Contains(terraformer))
                continue;

            replacements ??= new List<KeyValuePair<Plant, Building_PoluxRootEnricher>>();
            replacements.Add(new KeyValuePair<Plant, Building_PoluxRootEnricher>(plant, terraformer));
        }

        if (replacements == null)
            return;

        for (int i = 0; i < replacements.Count; i++)
        {
            Plant plant = replacements[i].Key;
            Building_PoluxRootEnricher terraformer = replacements[i].Value;
            __instance.Deselect(plant);
            if (!__instance.IsSelected(terraformer))
                __instance.Select(terraformer, playSound: false, forceDesignatorDeselect: false);
        }
    }
}

public class Building_PoluxRootEnricher : Building
{
    private static readonly AccessTools.FieldRef<CompPollutionPump, int> TicksUntilPumpRef =
        CreateTicksUntilPumpRef();

    private const int MechaniteInterval = 250;
    private const int PumpPollInterval = 30;
    private const int ReplantScanRetryTicks = 500;
    private const int ReplantValidateTicks = 2500;
    private const float MechaniteDamage = 1f;

    private static ThingDef mechaniteMoteDef;

    private static ThingDef MechaniteMoteDef =>
        mechaniteMoteDef ??= DefDatabase<ThingDef>.GetNamedSilentFail("Mote_ToxicDamage");

    private static AccessTools.FieldRef<CompPollutionPump, int> CreateTicksUntilPumpRef()
    {
        FieldInfo field = typeof(CompPollutionPump).GetField(
            "ticksUntilPump",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null
            ? AccessTools.FieldRefAccess<CompPollutionPump, int>(field)
            : null;
    }

    private int trackedTreeId = -1;
    private int lastTicksUntilPump = -1;
    private int totalPollutionProcessed;
    private int totalPacksApplied;
    private int totalPacksEjected;
    private bool wasteAutomationEnabled;

    private Plant cachedTree;
    private CompPollutionPump cachedPump;
    private CompProperties_PollutionPump cachedPumpProps;
    private int nextNullTreeLookupTick = -1;
    private bool replantTaskDirty = true;
    private Thing cachedReplantSeed;
    private int nextReplantTaskScanTick;
    private int nextReplantTaskValidateTick;

    public int TotalPacksApplied => totalPacksApplied;
    private bool wasteRuptureFailed;

    public bool WasteAutomationEnabled => wasteAutomationEnabled;

    public bool WasteRuptureFailed => wasteRuptureFailed;

    public override void SetFaction(Faction newFaction, Pawn recruiter = null)
    {
        base.SetFaction(newFaction, recruiter);
        Map?.GetComponent<MapComponent_FertilizerPipeline>()?.Invalidate();
    }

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

        cachedReplantSeed = null;
        replantTaskDirty = true;
        nextReplantTaskScanTick = 0;
        nextReplantTaskValidateTick = 0;

        Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(map, Position);
        PoluxTreeMapComponent comp = map.GetComponent<PoluxTreeMapComponent>();
        comp?.Waste.NotifyAutomationChanged(tree);
        comp?.Tendrils.Register(this);
        comp?.Cleaning.NotifyTerraformerSpawned(this);
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        Map map = Map;
        IntVec3 pos = Position;
        map?.GetComponent<PoluxTreeMapComponent>()?.Cleaning.NotifyTerraformerRemoved(this);
        base.DeSpawn(mode);
        if (map != null)
        {
            PoluxTerraformerUtility.ClearReplantTask(map, pos);
            Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(map, pos);
            PoluxTreeMapComponent comp = map.GetComponent<PoluxTreeMapComponent>();
            comp?.Waste.NotifyAutomationChanged(tree);
            comp?.Tendrils.Deregister(this);
        }
    }

    private Plant RefreshCachedTree(bool allowNullCooldown)
    {
        Plant currentTree = cachedTree;
        if (currentTree == null || currentTree.Destroyed || !currentTree.Spawned ||
            currentTree.Map != Map || currentTree.Position != Position)
        {
            int nowTick = Find.TickManager.TicksGame;
            if (allowNullCooldown && currentTree == null && nowTick < nextNullTreeLookupTick)
                return null;

            currentTree = PoluxTerraformerUtility.FindPoluxTreeAt(Map, Position);
            cachedTree = currentTree;
            cachedPump = currentTree?.GetComp<CompPollutionPump>();
            cachedPumpProps = cachedPump != null ? PoluxWasteUtility.PumpProps(currentTree) : null;
            nextNullTreeLookupTick = currentTree == null ? nowTick + 30 : -1;
        }
        return currentTree;
    }

    internal bool TryGetTendrilPumpState(
        out Plant tree,
        out CompProperties_PollutionPump props,
        out IntVec3 claimedTarget,
        out bool isCoordinated,
        out float progress,
        out int ticksLeft)
    {
        tree = null;
        props = null;
        claimedTarget = IntVec3.Invalid;
        isCoordinated = false;
        progress = 0f;
        ticksLeft = int.MaxValue;

        if (!Spawned || Map == null)
            return false;

        PoluxCleaningCoordinator cleaning = PoluxCleaningCoordinator.TryGetForMap(Map);
        if (cleaning != null &&
            cleaning.TryGetTendrilState(this, out tree, out props, out claimedTarget, out progress, out ticksLeft))
        {
            isCoordinated = true;
            return true;
        }

        if (TicksUntilPumpRef == null)
            return false;

        Plant currentTree = RefreshCachedTree(allowNullCooldown: true);
        CompProperties_PollutionPump pumpProps = cachedPumpProps;
        if (currentTree == null || cachedPump == null || pumpProps == null ||
            pumpProps.intervalTicks <= 0 || pumpProps.radius <= 0f)
            return false;

        ticksLeft = TicksUntilPumpRef(cachedPump);
        tree = currentTree;
        props = pumpProps;
        progress = 1f - (float)ticksLeft / pumpProps.intervalTicks;
        return true;
    }

    internal void HandleSuccessfulClean()
    {
        Map.GetComponent<PoluxTreeMapComponent>()?.Tendrils.NotifyPollutionConsumed(this);
        int packs = FertilizerSpreadMath.PacksPerPollutionUnit;
        int strikes = PoluxFertilizerSpread.Rehabilitate(
            Map, Position, packs, out bool attempted);
        totalPollutionProcessed++;
        if (strikes > 0)
            totalPacksApplied += packs;
        else if (attempted)
            EjectFertilizerPacks(packs);
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned || Map == null)
            return;

        if (this.IsHashIntervalTick(MechaniteInterval))
        {
            PoisonBlockingGrowth();
            SyncReplantTask();
        }

        if (TicksUntilPumpRef == null || !this.IsHashIntervalTick(PumpPollInterval))
            return;

        if (PoluxCleaningCoordinator.TryGetForMap(Map)?.IsEnrolled(this) == true)
            return;

        Plant tree = RefreshCachedTree(allowNullCooldown: false);
        if (tree == null)
        {
            trackedTreeId = -1;
            lastTicksUntilPump = -1;
            return;
        }

        CompPollutionPump pump = cachedPump;
        if (pump == null)
            return;

        int currentTicks = TicksUntilPumpRef(pump);
        if (trackedTreeId != tree.thingIDNumber)
        {
            trackedTreeId = tree.thingIDNumber;
            lastTicksUntilPump = currentTicks;
            return;
        }

        if (currentTicks > lastTicksUntilPump)
            HandleSuccessfulClean();

        lastTicksUntilPump = currentTicks;
    }

    // The harness releases mechanites that kill anything growing in its 3x3
    // footprint except the Polux tree it is fitted to. This clears adjacent
    // sow blockers and any stump left by fire or damage, whether or not a
    // Polux tree is currently present.
    private void PoisonBlockingGrowth()
    {
        ThingDef mote = MechaniteMoteDef;
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                IntVec3 cell = Position + new IntVec3(dx, 0, dz);
                if (!cell.InBounds(Map))
                    continue;

                List<Thing> things = cell.GetThingList(Map);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is not Plant plant || plant.Destroyed)
                        continue;
                    if (plant.Position == Position &&
                        plant.def.defName == PoluxWasteUtility.TreeDefName)
                        continue;

                    plant.TakeDamage(new DamageInfo(DamageDefOf.Rotting, MechaniteDamage));
                    if (mote != null && !plant.Destroyed)
                        MoteMaker.MakeStaticMote(plant.Position, Map, mote, 0.7f);
                }
            }
        }
    }

    // Called by the map coordinator on a rotating budget. Coordinated
    // terraformers are removed from the normal tick list, so this preserves
    // their periodic footprint and replant maintenance without a per-tick
    // callback per building.
    internal void CoordinatorMaintenance()
    {
        if (!Spawned || Map == null)
            return;

        PoisonBlockingGrowth();
        SyncReplantTask();
    }

    private void SyncReplantTask()
    {
        Plant tree = RefreshCachedTree(allowNullCooldown: false);

        if (tree != null)
        {
            if (replantTaskDirty)
            {
                PoluxTerraformerUtility.ClearReplantTask(Map, Position);
                replantTaskDirty = false;
            }
            cachedReplantSeed = null;
            return;
        }

        int now = Find.TickManager?.TicksGame ?? 0;

        // The common steady state is a task that has already been marked. Check
        // the cached seed directly, and only re-run the expensive cell
        // validation occasionally so a harvested grove does not rescan every
        // stored seed for every empty harness every few seconds.
        if (replantTaskDirty && IsCachedReplantSeedValid())
        {
            if (now < nextReplantTaskValidateTick)
                return;
        }
        else if (now < nextReplantTaskScanTick)
        {
            return;
        }

        if (PoluxTerraformerUtility.MarkReplantTask(Map, Position, out Thing seed) &&
            seed != null)
        {
            cachedReplantSeed = seed;
            replantTaskDirty = true;
            nextReplantTaskScanTick = now + ReplantScanRetryTicks;
        }
        else
        {
            cachedReplantSeed = null;
            replantTaskDirty = false;
            nextReplantTaskScanTick = now + ReplantScanRetryTicks;
        }

        // Stagger validation across harnesses instead of waking them together.
        nextReplantTaskValidateTick =
            now + ReplantValidateTicks + (thingIDNumber & 1023);
    }

    private bool IsCachedReplantSeedValid()
    {
        Thing seed = cachedReplantSeed;
        if (seed == null || seed.Destroyed || !seed.Spawned || seed.Map != Map)
        {
            cachedReplantSeed = null;
            return false;
        }

        CompPlantable plantable = seed.TryGetComp<CompPlantable>();
        if (plantable == null || !plantable.PlantCells.Contains(Position))
        {
            cachedReplantSeed = null;
            return false;
        }
        return true;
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
        if (Faction == Faction.OfPlayer &&
            Map.GetComponent<MapComponent_FertilizerPipeline>().TryDeliver(this, ejected))
        {
            totalPacksEjected += packs;
            return;
        }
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

        string biomeProgress = Map?.GetComponent<BiomeTransitionMapComponent>()?.GetInspectLine();
        if (!string.IsNullOrEmpty(biomeProgress))
            status += "\n" + biomeProgress;

        string coordinatedInspect = Map?.GetComponent<PoluxTreeMapComponent>()?.Cleaning.GetInspectLine(this);
        if (!string.IsNullOrEmpty(coordinatedInspect))
        {
            status += "\n" + coordinatedInspect;
        }
        else
        {
            CompPollutionPump pump = tree?.GetComp<CompPollutionPump>();
            string pumpInspect = pump?.CompInspectStringExtra();
            if (!string.IsNullOrEmpty(pumpInspect))
                status += "\n" + pumpInspect;
        }

        string result = string.IsNullOrEmpty(baseText) ? status : baseText + "\n" + status;

        if (Spawned && Faction == Faction.OfPlayer)
        {
            var pipeline = Map.GetComponent<MapComponent_FertilizerPipeline>();
            if (pipeline.HasOutput(this))
                result += "\n" + (pipeline.HasOutput(this, includePlans: false)
                    ? "PoluxKeeper_PipelineConnected" : "PoluxKeeper_PipelinePlanned").Translate();
        }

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

        if (Spawned && Faction == Faction.OfPlayer)
        {
            var pipeline = Map.GetComponent<MapComponent_FertilizerPipeline>();
            if (!pipeline.HasOutput(this))
            {
                if (pipeline.HasTerminalNetwork())
                    yield return FertilizerPipeline.ConnectCommand(this);
                yield return FertilizerPipeline.OutputCommand(this);
            }
        }

#if RIMWORLD16 || RIMWORLD17
        if (Spawned && Map != null && PoluxWasteUtility.FeatureAvailable(Map))
        {
            Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(Map, Position);
            if (tree != null && PoluxWasteUtility.PumpProps(tree) != null)
            {
                yield return new Command_Toggle_SelectionWide
                {
                    defaultLabel = "PoluxKeeper_WasteAutomation".Translate(),
                    defaultDesc = "PoluxKeeper_WasteAutomationDesc".Translate(),
                    alsoClickIfOtherInGroupClicked = false,
                    icon = PoluxWasteUtility.WastepackDef?.uiIcon ?? TexButton.OpenInspector,
                    isActive = () => PoluxTerraformerUtility.AllSelectedWasteAutomationEnabled(this),
                    toggleAction = () => PoluxTerraformerUtility.SetSelectedWasteAutomationEnabled(
                        this, !PoluxTerraformerUtility.AllSelectedWasteAutomationEnabled(this))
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
