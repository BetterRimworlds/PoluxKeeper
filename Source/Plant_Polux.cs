using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

/// <summary>
/// A Polux tree is harvested once, at full growth, and is destroyed. The seed
/// count is rolled here instead of coming from the def's fixed harvestYield.
/// </summary>
public sealed class Plant_Polux : Plant
{
    private const string SeedDefName = "PoluxSeed";

    // Indexed by seed count: 0 = 10%, 1 = 25%, 2 = 50%, 3 = 15%.
    private static readonly int[] SeedWeights = { 10, 25, 50, 15 };
    private const int TotalSeedWeight = 100;

    public override int YieldNow()
    {
        // Keep the def's harvestedThingDef so the vanilla harvest flow is happy,
        // but suppress its fixed yield. The real drop is rolled in PlantCollected
        // so it cannot be scaled by harvest-yield stats.
        return 0;
    }

    public override void PlantCollected(Pawn by, PlantDestructionMode plantDestructionMode)
    {
        if (Growth >= 0.999f &&
            (plantDestructionMode == PlantDestructionMode.Cut || plantDestructionMode == PlantDestructionMode.Chop) &&
            by != null && by.Spawned && by.Map != null)
        {
            int count = RollSeedCount();
            ThingDef seedDef = count > 0 ? DefDatabase<ThingDef>.GetNamedSilentFail(SeedDefName) : null;
            if (seedDef != null)
            {
                Thing seeds = ThingMaker.MakeThing(seedDef);
                seeds.stackCount = count;
                GenPlace.TryPlaceThing(seeds, by.PositionHeld, by.MapHeld, ThingPlaceMode.Near);
            }
        }

        base.PlantCollected(by, plantDestructionMode);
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
