using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

/// <summary>
/// A Polux tree is harvested once, at full growth, and is destroyed. The seed
/// count is rolled here instead of coming from the def's fixed harvestYield.
/// When a Polux Terraformer is on the tree, the harness immediately replants
/// one of the produced seeds, or leaves the cell for a storage-seed replant
/// task when the harvest produced none.
/// </summary>
public sealed class Plant_Polux : Plant
{
    // Indexed by seed count: 0 = 10%, 1 = 25%, 2 = 50%, 3 = 15%.
    private static readonly int[] SeedWeights = { 10, 25, 50, 15 };
    private const int TotalSeedWeight = 100;

    public override float GrowthRate
    {
        get
        {
            if (Spawned && Map != null)
            {
                PoluxCleaningCoordinator cleaning = PoluxCleaningCoordinator.TryGetForMap(Map);
                if (cleaning != null && cleaning.IsTreeDormant(this))
                    return 0f;
            }
            return base.GrowthRate;
        }
    }

    public override int YieldNow()
    {
        // Keep the def's harvestedThingDef so the vanilla harvest flow is happy,
        // but suppress its fixed yield. The real drop is rolled in PlantCollected
        // so it cannot be scaled by harvest-yield stats.
        return 0;
    }

    public override void PlantCollected(Pawn by, PlantDestructionMode plantDestructionMode)
    {
        Map map = Map;
        IntVec3 cell = Position;
        bool harvested = Growth >= 0.999f &&
            (plantDestructionMode == PlantDestructionMode.Cut ||
             plantDestructionMode == PlantDestructionMode.Chop) &&
            by != null && by.Spawned && by.Map != null;
        int seedCount = harvested ? RollSeedCount() : 0;
        Building_PoluxRootEnricher terraformer = map != null
            ? PoluxTerraformerUtility.FindTerraformerAt(map, cell)
            : null;

        base.PlantCollected(by, plantDestructionMode);

        if (!harvested)
            return;

        // The terraformer harness plants one of the harvested seeds itself.
        // If the roll was zero, its tick creates a storage-seed replant task.
        if (terraformer != null && terraformer.Spawned && !terraformer.Destroyed &&
            seedCount > 0 && SpawnReplacement(map, cell))
            seedCount--;

        if (seedCount > 0)
            DropSeeds(by, seedCount);
    }

    private bool SpawnReplacement(Map map, IntVec3 cell)
    {
        Thing thing = GenSpawn.Spawn(def, cell, map);
        if (thing is not Plant plant)
            return false;

        plant.Growth = 0.0001f;
        plant.sown = true;
        map.mapDrawer.MapMeshDirty(cell, MapMeshFlagDefOf.Things);
        PoluxTerraformerUtility.ClearReplantTask(map, cell);
        return true;
    }

    private static void DropSeeds(Pawn by, int count)
    {
        ThingDef seedDef = PoluxTerraformerUtility.SeedDef;
        if (count <= 0 || seedDef == null || by == null || !by.Spawned || by.Map == null)
            return;

        Thing seeds = ThingMaker.MakeThing(seedDef);
        seeds.stackCount = count;
        GenPlace.TryPlaceThing(seeds, by.PositionHeld, by.MapHeld, ThingPlaceMode.Near);
    }

    private static int RollSeedCount()
    {
        int roll = Rand.Range(0, TotalSeedWeight);
        for (int count = 0; count < SeedWeights.Length; count++)
        {
            if (roll < SeedWeights[count])
                return count;
            roll -= SeedWeights[count];
        }
        return 2;
    }
}
