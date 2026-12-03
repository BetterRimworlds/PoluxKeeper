using BetterRimworlds.PoluxKeeper;

static class PoluxCleaningRulesTests
{
    static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception("Cleaning: " + message);
    }

    public static void Run()
    {
        // 1. A regular 3x3 block staggers through all nine phases exactly.
        int[,] expected =
        {
            { 0, 6, 1 },
            { 4, 2, 7 },
            { 3, 8, 5 }
        };
        var seen = new HashSet<int>();
        for (int row = 0; row < 3; row++)
        {
            for (int col = 0; col < 3; col++)
            {
                int phase = PoluxCleaningRules.PhaseForGridCell(col * 6, row * 6, 6, 6);
                Check(phase == expected[row, col],
                    $"3x3 phase at row {row}, col {col} is {expected[row, col]}, got {phase}");
                seen.Add(phase);
            }
        }
        Check(seen.SetEquals(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }),
            "3x3 block uses all nine distinct phases");

        var block = new List<(int x, int z)>();
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
                block.Add((col * 6, row * 6));
        Check(PoluxCleaningRules.DetectDominantGridSteps(block, 20) == (6, 6),
            "detects a 6/6 step on a 3x3 block");

        var farm = new List<(int x, int z)>();
        for (int row = 0; row < 30; row++)
            for (int col = 0; col < 30; col++)
                farm.Add((col * 6, row * 6));
        Check(PoluxCleaningRules.DetectDominantGridSteps(farm, 20) == (6, 6),
            "detects a 6/6 step on a 30x30 (900-ring) farm");
        Check(PoluxCleaningRules.DetectDominantGridSteps(
                new List<(int x, int z)> { (0, 0), (0, 10) }, 20) == (0, 10),
            "a single-axis grid reports zero for the empty axis");

        // 2. Irregular groves and negative coordinates stay deterministic and
        //    inside the valid phase range.
        for (int x = -25; x <= 25; x++)
        {
            for (int z = -25; z <= 25; z++)
            {
                int fallback = PoluxCleaningRules.PhaseForGridCell(x, z, 0, 0);
                Check(fallback >= 0 && fallback < PoluxCleaningRules.PhaseCount,
                    "fallback phase stays in 0..8");
                Check(fallback == PoluxCleaningRules.PhaseForGridCell(x, z, 0, 0),
                    "fallback phase is deterministic");

                int grid = PoluxCleaningRules.PhaseForGridCell(x, z, 6, 6);
                Check(grid >= 0 && grid < PoluxCleaningRules.PhaseCount,
                    "negative-coordinate grid phase stays in 0..8");
            }
        }

        // 3. The 300-tick prime never allows a clean before the nine-hour minimum.
        const int cleanedAt = 1000;
        int nextAllowed = cleanedAt + PoluxCleaningRules.CooldownTicks;
        Check(nextAllowed == 23500, "T=1000 sets the next allowed clean to 23500");
        Check(PoluxCleaningRules.PrimeReadyTick(nextAllowed) == 23200,
            "prime-ready tick is 300 before the next allowed clean");

        Check(!PoluxCleaningRules.IsPrimedAt(true, nextAllowed, 23199),
            "not primed one tick before the prime-ready tick");
        int notYetPrimed = PoluxCleaningRules.ComputeDueTick(
            true, nextAllowed, 6, 123, 23199);
        Check(notYetPrimed >= 23500,
            $"an unprimed ring waits for a regular turn at or after 23500, got {notYetPrimed}");

        Check(PoluxCleaningRules.IsPrimedAt(true, nextAllowed, 23200),
            "primed exactly at the prime-ready tick");
        Check(PoluxCleaningRules.ComputeDueTick(true, nextAllowed, 6, 123, 23200) == 23500,
            "a primed ring still never cleans before T + 9h");

        Check(PoluxCleaningRules.IsPrimedAt(true, nextAllowed, 50000),
            "remains primed during a long idle");
        Check(PoluxCleaningRules.ComputeDueTick(true, nextAllowed, 6, 123, 50000) == 50300,
            "a primed ring bursts 300 ticks after assignment");

        Check(PoluxCleaningRules.PrimeReadyTick(100) == 0,
            "no prime-ready tick when the next allowed clean is already tiny");

        // 4. Two full staggered nine-hour cycles.
        string[] names = { "T1", "T3", "T5", "T4", "T6", "T2", "T7", "T8", "T9" };
        var firstTurns = new List<(int phase, int due)>();
        for (int phase = 0; phase < PoluxCleaningRules.PhaseCount; phase++)
        {
            int due = PoluxCleaningRules.ComputeDueTick(
                false, PoluxCleaningRules.CooldownTicks, phase, 0, 0);
            Check(due == PoluxCleaningRules.CooldownTicks + phase * PoluxCleaningRules.TicksPerHour,
                $"{names[phase]} first regular turn is +{9 + phase}h");
            firstTurns.Add((phase, due));
        }

        firstTurns.Sort((a, b) => a.due.CompareTo(b.due));
        for (int i = 0; i < firstTurns.Count; i++)
            Check(firstTurns[i].phase == i,
                $"regular order follows phase {i} ({names[i]})");

        foreach ((int phase, int due) in firstTurns)
        {
            int second = PoluxCleaningRules.ComputeDueTick(
                false, due + PoluxCleaningRules.CooldownTicks, phase, 0, due);
            Check(second == due + PoluxCleaningRules.CooldownTicks,
                $"{names[phase]} second cycle turn is exactly 9h later");
        }

        // A non-zero sub-offset shifts the slot but not the nine-hour cadence.
        for (int phase = 0; phase < PoluxCleaningRules.PhaseCount; phase++)
        {
            int subOffset = (phase * 431 + 17) % PoluxCleaningRules.TicksPerHour;
            int first = PoluxCleaningRules.NextRegularTurnAtOrAfter(
                phase, subOffset, PoluxCleaningRules.CooldownTicks);
            int second = PoluxCleaningRules.ComputeDueTick(
                false, first + PoluxCleaningRules.CooldownTicks, phase, subOffset, first);
            Check(second == first + PoluxCleaningRules.CooldownTicks,
                $"{names[phase]} keeps its cadence with sub-offset {subOffset}");
        }

        // 5. A stolen claim mid-cleanup must not reset the ring's cooldown.
        const int t7NextAllowed = 22500;
        const int t7SubOffset = 123;
        Check(!PoluxCleaningRules.IsPrimedAt(false, t7NextAllowed, 25000),
            "a sustained-cleanup ring has not primed");
        Check(PoluxCleaningRules.ComputeDueTick(false, t7NextAllowed, 6, t7SubOffset, 25000) == 37623,
            "stolen claim preserves the phase-6 regular turn, not a 300-tick burst");

        // 6. A restored clean footprint primes and bursts again.
        Check(PoluxCleaningRules.IsPrimedAt(true, t7NextAllowed, 25000),
            "a clean-footprint ring is primed");
        Check(PoluxCleaningRules.ComputeDueTick(true, t7NextAllowed, 6, t7SubOffset, 25000) == 25300,
            "re-primed ring bursts 300 ticks after assignment");

        // Sub-offsets stay stable and inside the hourly window.
        for (int x = -10; x <= 10; x++)
        {
            for (int z = -10; z <= 10; z++)
            {
                int offset = PoluxCleaningRules.ComputeSubOffset(x, z);
                Check(offset >= 0 && offset < PoluxCleaningRules.TicksPerHour,
                    "sub-offset stays in 0..2499");
                Check(offset == PoluxCleaningRules.ComputeSubOffset(x, z),
                    "sub-offset is deterministic");
            }
        }

        Console.WriteLine("All coordinated-cleaning rules assertions passed.");
    }
}
