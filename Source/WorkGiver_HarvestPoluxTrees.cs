using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// The vanilla grower harvest giver only scans growing zones. Polux trees grow
// wherever they were planted, so this giver walks every mature Polux tree on the
// map and hands the vanilla Harvest job to a grower.
public class WorkGiver_HarvestPoluxTrees : WorkGiver_Scanner
{
    private const string TreeDefName = "Plant_TreePolux";

    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override ThingRequest PotentialWorkThingRequest
    {
        get
        {
            ThingDef tree = DefDatabase<ThingDef>.GetNamedSilentFail(TreeDefName);
            if (tree == null)
                return ThingRequest.ForGroup(ThingRequestGroup.Undefined);
            return ThingRequest.ForDef(tree);
        }
    }

    public override bool ShouldSkip(Pawn pawn, bool forced = false)
    {
        // Forced orders are handled by the vanilla grower giver, which already
        // accepts a forced cell anywhere on the map.
        return forced || !PoluxKeeper.Settings.autoHarvestSeeds;
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (!PoluxKeeper.Settings.autoHarvestSeeds)
            return false;
        if (t is not Plant plant || plant.def.defName != TreeDefName)
            return false;
        if (plant.LifeStage != PlantLifeStage.Mature || !plant.HarvestableNow || !plant.CanYieldNow())
            return false;
        if (!plant.def.plant.autoHarvestable)
            return false;
        if (plant.TryGetComp<CompPlantPreventCutting>(out CompPlantPreventCutting prevent) && prevent.PreventCutting)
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
        return JobMaker.MakeJob(JobDefOf.Harvest, t);
    }
}
