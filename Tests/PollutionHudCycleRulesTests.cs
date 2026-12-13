using BetterRimworlds.PoluxKeeper;

static class PollutionHudCycleRulesTests
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception("PollutionHudCycleRules: " + message);
    }

    public static void Run()
    {
        Check(!PollutionHudCycleRules.CanCycle(-1), "negative count cannot cycle");
        Check(!PollutionHudCycleRules.CanCycle(0), "zero count cannot cycle");
        for (int count = 1; count <= 10; count++)
            Check(PollutionHudCycleRules.CanCycle(count), "count " + count + " can cycle");
        Check(!PollutionHudCycleRules.CanCycle(11), "eleven spots cannot cycle");
        Check(!PollutionHudCycleRules.CanCycle(500), "many spots cannot cycle");

        Check(!PollutionHudCycleRules.TryGetNextCellIndex(null, -1, out int next) && next == -1,
            "null list returns false");
        Check(!PollutionHudCycleRules.TryGetNextCellIndex(Array.Empty<int>(), -1, out next) && next == -1,
            "empty list returns false");

        int[] eleven = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
        Check(!PollutionHudCycleRules.TryGetNextCellIndex(eleven, -1, out next) && next == -1,
            "more than 10 spots returns false");

        int[] single = { 42 };
        Check(PollutionHudCycleRules.TryGetNextCellIndex(single, -1, out next) && next == 42,
            "single spot first click");
        Check(PollutionHudCycleRules.TryGetNextCellIndex(single, 42, out next) && next == 42,
            "single spot wraps to itself");

        int[] spots = { 10, 25, 40, 100 };
        Check(PollutionHudCycleRules.TryGetNextCellIndex(spots, -1, out next) && next == 10,
            "first click picks first spot");
        Check(PollutionHudCycleRules.TryGetNextCellIndex(spots, 10, out next) && next == 25,
            "second click picks second spot");
        Check(PollutionHudCycleRules.TryGetNextCellIndex(spots, 25, out next) && next == 40,
            "third click picks third spot");
        Check(PollutionHudCycleRules.TryGetNextCellIndex(spots, 40, out next) && next == 100,
            "fourth click picks fourth spot");
        Check(PollutionHudCycleRules.TryGetNextCellIndex(spots, 100, out next) && next == 10,
            "fifth click wraps to first spot");

        // When the previously visited spot (25) is cleaned, the next click should still visit 40 without skipping it.
        int[] afterClean = { 10, 40, 100 };
        Check(PollutionHudCycleRules.TryGetNextCellIndex(afterClean, 25, out next) && next == 40,
            "cleaning current spot does not skip the next spot");

        // Exactly 10 spots cycles through all 10 and wraps cleanly.
        int[] ten = { 5, 15, 25, 35, 45, 55, 65, 75, 85, 95 };
        int cursor = -1;
        for (int i = 0; i < ten.Length; i++)
        {
            Check(PollutionHudCycleRules.TryGetNextCellIndex(ten, cursor, out next) && next == ten[i],
                "ten-spot cycle step " + i);
            cursor = next;
        }
        Check(PollutionHudCycleRules.TryGetNextCellIndex(ten, cursor, out next) && next == ten[0],
            "ten-spot cycle wraps");

        Console.WriteLine("All pollution HUD cycle rules assertions passed.");
    }
}
