using BetterRimworlds.PoluxKeeper;

static class PoluxTeamworkRulesTests
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception("PoluxTeamworkRules: " + message);
    }

    public static void Run()
    {
        int[] expected = { 25000, 25000, 22500, 22500, 20000, 20000, 20000, 17500, 17500, 17500, 17500 };
        for (int count = 0; count <= 10; count++)
            Check(PoluxTeamworkRules.IntervalTicks(count) == expected[count], "interval boundary " + count);
        Check(PoluxTeamworkRules.ClampTreeCount(99) == 9, "count cap");
        Check(PoluxTeamworkRules.PreserveElapsedProgress(12000, 25000, 17500) == 4500, "progress preserved");
        Check(PoluxTeamworkRules.AdvancePrimedTimer(500, 60) == 440, "prime advances");
        Check(PoluxTeamworkRules.AdvancePrimedTimer(320, 60) == 300, "prime parks");
        Check(PoluxTeamworkRules.AdvancePrimedTimer(300, 60) == 300, "parked timer remains");
        Check(PoluxTeamworkRules.PreserveElapsedProgress(300, 17500, 17500) == 300, "primed replant retains timer");
        Check(PoluxTeamworkRules.PreserveElapsedProgress(5000, 17500, 25000) == 12500, "lost bonus preserves elapsed work");
        Check(PoluxTeamworkRules.MigrateRemaining(40000, 22500, false, 0, 17500) == 17500, "16-hour legacy turn bounded to seven hours");
        Check(PoluxTeamworkRules.MigrateRemaining(12500, 22500, false, 10000, 17500) == 2500, "pending legacy turn retains progress");
        Check(PoluxTeamworkRules.MigrateRemaining(-1, 22500, true, 23000, 17500) == 300, "idle legacy prime restored");
        Check(PoluxTeamworkRules.MigrateRemaining(-1, 22500, false, 10000, 17500) == 12500, "unassigned legacy cooldown retained");
        int timer = 17500;
        for (int i = 0; i < 286; i++) timer = PoluxTeamworkRules.AdvancePrimedTimer(timer);
        Check(timer == 340, "priming does not finish before cooldown minus300");
        timer = PoluxTeamworkRules.AdvancePrimedTimer(timer);
        Check(timer == 300, "priming finishes at floor");
        for (int i = 0; i < 100; i++) timer = PoluxTeamworkRules.AdvancePrimedTimer(timer);
        Check(timer == 300, "long idle cannot erase wake-up delay");
        Console.WriteLine("All Polux teamwork rules assertions passed.");
    }
}
