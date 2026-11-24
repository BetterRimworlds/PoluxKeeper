using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Hauls up to 5 toxic wastepacks (preferring central storage) and distributes
// one to a clear cell beside each ready opted-in Polux terraformer in one trip.
// Priority sits below HaulGeneral so loose packs are hauled to storage first.
public class WorkGiver_DeliverWastepack : WorkGiver_Scanner
{
    private readonly List<PoluxWasteStop> batchStops = new List<PoluxWasteStop>();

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

        PoluxWasteCoordinator coordinator = PoluxWasteUtility.CoordinatorFor(pawn?.Map);
        return coordinator != null &&
            coordinator.TryFindDelivery(pawn, plant, out _, out _);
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

        PoluxWasteCoordinator coordinator = PoluxWasteUtility.CoordinatorFor(pawn?.Map);
        if (coordinator == null)
            return null;

        batchStops.Clear();
        if (!coordinator.TryFindBatchDelivery(pawn, plant, out Thing pack, batchStops) ||
            batchStops.Count == 0)
            return null;

        JobDef def = PoluxWasteUtility.DeliveryJobDef;
        if (def == null)
            return null;

        PoluxWasteStop first = batchStops[0];
        Job job = JobMaker.MakeJob(def, pack, first.Cell, first.Tree);
        if (batchStops.Count > 1)
        {
            job.targetQueueA = new List<LocalTargetInfo>(batchStops.Count - 1);
            job.targetQueueB = new List<LocalTargetInfo>(batchStops.Count - 1);
            for (int i = 1; i < batchStops.Count; i++)
            {
                job.targetQueueA.Add(batchStops[i].Tree);
                job.targetQueueB.Add(batchStops[i].Cell);
            }
        }
        job.count = batchStops.Count;
        return job;
    }
}
