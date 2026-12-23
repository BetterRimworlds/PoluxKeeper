namespace BetterRimworlds.PoluxKeeper;

// Pure decision rules for WorkGiver_PlantSeed plant-cutting guards.
// Kept free of Verse/RimWorld types so the standalone test suite can verify
// target-plant and PreventCutting protection directly.
public static class PoluxPlantSeedRules
{
    public static bool CanCutExistingPlantForSeed(
        bool samePlantDef,
        bool preventCutting,
        bool forced,
        bool canReserve,
        bool pawnWillingToCut)
    {
        if (samePlantDef)
            return false;

        if (!forced && preventCutting)
            return false;

        return canReserve && pawnWillingToCut;
    }
}
