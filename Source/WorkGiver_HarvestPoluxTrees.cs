using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Vanilla growers only scan growing zones, and Polux trees are not sowable.
// This giver lets growers collect mature Polux trees that carry a Polux
// Terraformer, which then replants the tree itself. Trees without a harness
// are harvested only by explicit player orders.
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

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (t is not Plant plant || plant.def.defName != TreeDefName)
            return false;
        if (plant.LifeStage != PlantLifeStage.Mature || !plant.HarvestableNow || !plant.CanYieldNow())
            return false;
        if (!plant.def.plant.autoHarvestable)
            return false;
        if (plant.Map == null ||
            PoluxTerraformerUtility.FindTerraformerAt(plant.Map, plant.Position) == null)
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
