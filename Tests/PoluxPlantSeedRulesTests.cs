using BetterRimworlds.PoluxKeeper;

static class PoluxPlantSeedRulesTests
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception("PoluxPlantSeedRules: " + message);
    }

    public static void Run()
    {
        Check(
            !PoluxPlantSeedRules.CanCutExistingPlantForSeed(
                samePlantDef: true, preventCutting: false, forced: false,
                canReserve: true, pawnWillingToCut: true),
            "never cuts an existing plant matching the seed's target plant");

        Check(
            !PoluxPlantSeedRules.CanCutExistingPlantForSeed(
                samePlantDef: true, preventCutting: false, forced: true,
                canReserve: true, pawnWillingToCut: true),
            "even forced planting does not cut an existing plant of the same def");

        Check(
            !PoluxPlantSeedRules.CanCutExistingPlantForSeed(
                samePlantDef: false, preventCutting: true, forced: false,
                canReserve: true, pawnWillingToCut: true),
            "automatic planting respects CompPlantPreventCutting");

        Check(
            PoluxPlantSeedRules.CanCutExistingPlantForSeed(
                samePlantDef: false, preventCutting: true, forced: true,
                canReserve: true, pawnWillingToCut: true),
            "forced planting may cut a different plant with PreventCutting");

        Check(
            PoluxPlantSeedRules.CanCutExistingPlantForSeed(
                samePlantDef: false, preventCutting: false, forced: false,
                canReserve: true, pawnWillingToCut: true),
            "cuts an unprotected blocking plant of a different def");

        Check(
            !PoluxPlantSeedRules.CanCutExistingPlantForSeed(
                samePlantDef: false, preventCutting: false, forced: false,
                canReserve: false, pawnWillingToCut: true),
            "requires reservation");

        Check(
            !PoluxPlantSeedRules.CanCutExistingPlantForSeed(
                samePlantDef: false, preventCutting: false, forced: false,
                canReserve: true, pawnWillingToCut: false),
            "requires pawn willingness to cut");

        Console.WriteLine("All Polux plant-seed rules assertions passed.");
    }
}
