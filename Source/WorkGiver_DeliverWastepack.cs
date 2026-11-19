using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Delivers exactly one toxic wastepack to a clear cell beside an opted-in
// Polux terraformer. The terraformer is the scanned target; the actual work is
// the normal Hauling work type.
public class WorkGiver_DeliverWastepack : WorkGiver_Scanner
{
    private Pawn cachedPawn;
    private Plant cachedTree;
    private Thing cachedPack;
    private IntVec3 cachedCell;
    private int cachedTick = -1;

    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override ThingRequest PotentialWorkThingRequest
    {
        get
        {
            ThingDef building = PoluxTerraformerUtility.BuildingDef;
            if (building == null)
                return ThingRequest.ForGroup(ThingRequestGroup.Undefined);
            return ThingRequest.ForDef(building);
        }
    }

    public override bool ShouldSkip(Pawn pawn, bool forced = false)
    {
        if (forced || pawn?.Map == null)
            return true;
        if (!PoluxWasteUtility.FeatureAvailable(pawn.Map))
            return true;
        PoluxWasteCoordinator coordinator = PoluxWasteUtility.CoordinatorFor(pawn.Map);
        return coordinator == null || !coordinator.HasEnabledTree();
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (forced || !(t is Building_PoluxRootEnricher terraformer) ||
            !terraformer.WasteAutomationEnabled || terraformer.WasteRuptureFailed)
            return false;

        Plant plant = PoluxTerraformerUtility.FindPoluxTreeAt(
            terraformer.Map, terraformer.Position);
        if (plant == null)
            return false;

        if (!TryFindDelivery(pawn, plant, out Thing pack, out IntVec3 cell))
            return false;

        cachedPawn = pawn;
        cachedTree = plant;
        cachedPack = pack;
        cachedCell = cell;
        cachedTick = Find.TickManager.TicksGame;
        return true;
    }

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (forced || !(t is Building_PoluxRootEnricher terraformer) ||
            !terraformer.WasteAutomationEnabled || terraformer.WasteRuptureFailed)
            return null;

        Plant plant = PoluxTerraformerUtility.FindPoluxTreeAt(
            terraformer.Map, terraformer.Position);
        if (plant == null)
            return null;

        Thing pack;
        IntVec3 cell;
        if (cachedTick == Find.TickManager.TicksGame &&
            cachedPawn == pawn &&
            cachedTree == plant &&
            CanStillDeliver(pawn, plant, cachedPack, cachedCell))
        {
            pack = cachedPack;
            cell = cachedCell;
        }
        else if (!TryFindDelivery(pawn, plant, out pack, out cell))
        {
            return null;
        }

        JobDef def = PoluxWasteUtility.DeliveryJobDef;
        if (def == null)
            return null;

        Job job = JobMaker.MakeJob(def, pack, cell, plant);
        job.count = 1;
        return job;
    }

    private bool TryFindDelivery(Pawn pawn, Plant tree, out Thing pack, out IntVec3 cell)
    {
        pack = null;
        cell = IntVec3.Invalid;
        PoluxWasteCoordinator coordinator = PoluxWasteUtility.CoordinatorFor(pawn?.Map);
        if (coordinator == null)
            return false;
        return coordinator.TryFindDelivery(pawn, tree, out pack, out cell);
    }

    // Recheck the cached candidate without repeating the map-wide source
    // search. JobOnThing is called immediately after HasJobOnThing.
    private bool CanStillDeliver(Pawn pawn, Plant tree, Thing pack, IntVec3 cell)
    {
        if (pawn?.Map == null || pack == null || pack.Destroyed ||
            !pack.SpawnedOrAnyParentSpawned || cell == IntVec3.Invalid)
            return false;

        PoluxWasteCoordinator coordinator = PoluxWasteUtility.CoordinatorFor(pawn.Map);
        if (coordinator == null)
            return false;
        if (!coordinator.IsTreeReady(tree, false))
            return false;
        if (coordinator.HasOverlappingDelivery(tree))
            return false;
        if (!PoluxWasteUtility.IsCellClearForDrop(pawn.Map, cell))
            return false;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null ||
            !PoluxWasteUtility.HasCleanDissolutionPocket(pawn.Map, tree, props, cell))
            return false;

        if (!pawn.CanReserve(tree, 1, -1, null, false))
            return false;
        if (!pawn.CanReserve(pack, 1, -1, null, false))
            return false;
        return pawn.CanReserve(cell, 1, -1, null, false);
    }
}
