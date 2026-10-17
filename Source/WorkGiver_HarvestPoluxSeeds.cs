using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

public class WorkGiver_HarvestPoluxSeeds : WorkGiver_Scanner
{
    // CompPlantPreventCutting blocks the vanilla harvest givers unless the order
    // is forced. Seed collection is not a cut, so this giver does not consult it.
    // Same batch cap as WorkGiver_GrowerHarvest, so one grower walks a small grove.
    private const float MaxBatchWork = 2400f;
    private const float BatchRadius = 12f;

    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override ThingRequest PotentialWorkThingRequest
    {
        get
        {
            ThingDef tree = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreePolux");
            if (tree == null)
                return ThingRequest.ForGroup(ThingRequestGroup.Undefined);
            return ThingRequest.ForDef(tree);
        }
    }

    public override bool ShouldSkip(Pawn pawn, bool forced = false)
    {
        // Right-click "Harvest" stays on the vanilla grower giver, which already
        // accepts a forced order on the clicked cell. This giver only creates the
        // unforced job that growing-zone scanning never creates.
        if (forced || !PoluxKeeper.Settings.autoHarvestSeeds)
            return true;
        return !PoluxSeedHarvest.MapHasSeedCrop(pawn.Map);
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (forced || !PoluxKeeper.Settings.autoHarvestSeeds)
            return false;
        if (t is not Plant plant || !PoluxSeedHarvest.ReadyToHarvest(plant))
            return false;
        if (!plant.def.plant.autoHarvestable)
            return false;
        if (plant.IsForbidden(pawn) || plant.IsBurning())
            return false;
        if (!pawn.CanReserve(plant, 1, -1, null, forced))
            return false;
        return pawn.CanReach(plant, PathEndMode.Touch, pawn.NormalMaxDanger());
    }

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (!HasJobOnThing(pawn, t, forced))
            return null;

        Job job = JobMaker.MakeJob(JobDefOf.Harvest);
        job.AddQueuedTarget(TargetIndex.A, t);
        float work = t.def.plant.harvestWork;
        foreach (Thing nearby in GenRadial.RadialDistinctThingsAround(t.Position, pawn.Map, BatchRadius, false))
        {
            if (!HasJobOnThing(pawn, nearby, forced))
                continue;
            float added = nearby.def.plant.harvestWork;
            if (work + added > MaxBatchWork)
                break;
            work += added;
            job.AddQueuedTarget(TargetIndex.A, nearby);
        }
        if (job.targetQueueA != null && job.targetQueueA.Count >= 3)
            job.targetQueueA.SortBy(target => target.Cell.DistanceToSquared(pawn.Position));
        return job;
    }
}
