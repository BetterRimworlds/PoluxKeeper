using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Stock Polux trees yield wood and are destroyed when harvested, and growers never
// visit them because harvest scanning only walks growing zones. PoluxTree.xml turns
// the same tree into a repeating seed crop; this recognizes that crop and ignores the
// stock wood chop.
public static class PoluxSeedHarvest
{
    private const string TreeDefName = "Plant_TreePolux";
    private const string SeedDefName = "PoluxSeed";

    public static bool DefYieldsSeeds()
    {
        ThingDef tree = DefDatabase<ThingDef>.GetNamedSilentFail(TreeDefName);
        ThingDef seed = DefDatabase<ThingDef>.GetNamedSilentFail(SeedDefName);
        return tree?.plant != null && seed != null && !tree.plant.HarvestDestroys
            && tree.plant.Harvestable && tree.plant.harvestedThingDef == seed;
    }

    public static bool ReadyToHarvest(Plant plant)
    {
        if (!IsSeedCrop(plant) || plant.LifeStage != PlantLifeStage.Mature || !plant.CanYieldNow())
            return false;
        if (plant.Map.designationManager.DesignationOn(plant, DesignationDefOf.CutPlant) != null)
            return false;
        if (plant.Map.designationManager.DesignationOn(plant, DesignationDefOf.ExtractTree) != null)
            return false;
        return true;
    }

    public static bool MapHasSeedCrop(Map map)
    {
        ThingDef tree = DefDatabase<ThingDef>.GetNamedSilentFail(TreeDefName);
        // HarvestDestroys is def data. Stock trees die and drop wood, so there is
        // nothing to scan until PoluxTree.xml makes the harvest leave the tree standing.
        if (tree?.plant == null || tree.plant.HarvestDestroys || map == null)
            return false;
        if (DefYieldsSeeds())
            return true;
        foreach (Thing thing in map.listerThings.ThingsOfDef(tree))
        {
            if (thing is Plant plant && IsSeedCrop(plant))
                return true;
        }
        return false;
    }

    private static bool IsSeedCrop(Plant plant)
    {
        if (plant == null || !plant.Spawned || plant.Destroyed || plant.Map == null)
            return false;
        if (plant.def.defName != TreeDefName || plant.def.plant == null || plant.def.plant.HarvestDestroys)
            return false;
        if (plant.def.plant.harvestedThingDef?.defName == SeedDefName)
            return true;

        ThingDef seed = DefDatabase<ThingDef>.GetNamedSilentFail(SeedDefName);
        if (seed == null)
            return false;
        foreach (ThingComp comp in plant.AllComps)
        {
            foreach (ThingDefCountClass extra in comp.GetAdditionalHarvestYield())
            {
                if (extra.thingDef == seed && extra.count > 0)
                    return true;
            }
        }
        return false;
    }
}
