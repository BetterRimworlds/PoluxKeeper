using BetterRimworlds.PoluxKeeper;

static class PoluxCleaningRulesTests
{
    static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception("PoluxCleaningRules: " + message);
    }

    public static void Run()
    {
        // 1. 3x3 staggered phase order & grid step detection.
        int[,] expectedPhases =
        {
            { 0, 6, 1 },
            { 4, 2, 7 },
            { 3, 8, 5 }
        };

        var block3x3 = new List<(int x, int z)>(9);
        var seenPhases = new HashSet<int>();
        for (int row = 0; row < 3; row++)
        {
            for (int col = 0; col < 3; col++)
            {
                int x = col * 6;
                int z = row * 6;
                block3x3.Add((x, z));
                int phase = PoluxCleaningRules.PhaseForGridCell(x, z, 6, 6);
                Check(phase == expectedPhases[row, col],
                    $"3x3 ({row},{col}) expected phase {expectedPhases[row, col]}, got {phase}");
                seenPhases.Add(phase);
            }
        }
        Check(seenPhases.Count == PoluxCleaningRules.PhaseCount, "3x3 block covers all 9 distinct phases");

        var (stepX3, stepZ3) = PoluxCleaningRules.DetectDominantGridSteps(block3x3, 20);
        Check(stepX3 == 6 && stepZ3 == 6, $"3x3 grid steps expected (6, 6), got ({stepX3}, {stepZ3})");

        var farm30x30 = new List<(int x, int z)>(900);
        for (int row = 0; row < 30; row++)
            for (int col = 0; col < 30; col++)
                farm30x30.Add((10 + col * 6, 14 + row * 6));
        var (stepX30, stepZ30) = PoluxCleaningRules.DetectDominantGridSteps(farm30x30, 20);
        Check(stepX30 == 6 && stepZ30 == 6, $"30x30 grid steps expected (6, 6), got ({stepX30}, {stepZ30})");

        // 2. Negative & irregular coordinates.
        for (int x = -18; x <= 18; x += 5)
        {
            for (int z = -18; z <= 18; z += 7)
            {
                int irregular = PoluxCleaningRules.PhaseForGridCell(x, z, 0, 6);
                Check(irregular >= 0 && irregular < PoluxCleaningRules.PhaseCount,
                    $"irregular phase in 0..8 for ({x},{z})");
                Check(irregular == PoluxCleaningRules.PhaseForGridCell(x, z, 0, 6),
                    $"irregular phase is deterministic for ({x},{z})");

                int negGrid = PoluxCleaningRules.PhaseForGridCell(x, z, 6, 6);
                Check(negGrid >= 0 && negGrid < PoluxCleaningRules.PhaseCount,
                    $"grid phase in 0..8 for ({x},{z})");

                int sub = PoluxCleaningRules.ComputeSubOffset(x, z);
                Check(sub >= 0 && sub < PoluxCleaningRules.TicksPerHour,
                    $"subOffset in 0..2499 for ({x},{z})");
                Check(sub == PoluxCleaningRules.ComputeSubOffset(x, z),
                    $"subOffset is deterministic for ({x},{z})");
            }
        }

        // 3. 300-tick prime & 9-hour minimum.
        int cleanedAt = 1000;
        int nextAllowed = cleanedAt + PoluxCleaningRules.CooldownTicks; // 23,500
        int primeReady = PoluxCleaningRules.PrimeReadyTick(nextAllowed);
        Check(primeReady == 23200, $"PrimeReadyTick expected 23200, got {primeReady}");

        Check(!PoluxCleaningRules.IsPrimedAt(true, nextAllowed, 23199),
            "not primed at 23199");
        int dueBeforePrime = PoluxCleaningRules.ComputeDueTick(true, nextAllowed, phase: 4, subOffset: 0, now: 23199);
        Check(dueBeforePrime >= nextAllowed,
            $"unprimed due tick {dueBeforePrime} must be >= {nextAllowed}");

        Check(PoluxCleaningRules.IsPrimedAt(true, nextAllowed, 23200),
            "primed at exact prime tick 23200");
        int dueAtPrime = PoluxCleaningRules.ComputeDueTick(true, nextAllowed, phase: 4, subOffset: 0, now: 23200);
        Check(dueAtPrime == 23500,
            $"primed at 23200 must clean at 23500 (T + 9h), got {dueAtPrime}");

        Check(PoluxCleaningRules.IsPrimedAt(true, nextAllowed, 50000),
            "primed after long idle at 50000");
        int dueLongIdle = PoluxCleaningRules.ComputeDueTick(true, nextAllowed, phase: 4, subOffset: 0, now: 50000);
        Check(dueLongIdle == 50300,
            $"primed at 50000 must clean at 50300 (300 ticks), got {dueLongIdle}");

        // 4. Two full 9-hour staggered cycles.
        // Row 0: T1(0,0), T7(6,0), T3(12,0)
        // Row 1: T6(0,6), T5(6,6), T8(12,6)
        // Row 2: T4(0,12), T9(6,12), T2(12,12)
        var rings = new (string name, int x, int z)[]
        {
            ("T1", 0, 0), ("T7", 6, 0), ("T3", 12, 0),
            ("T6", 0, 6), ("T5", 6, 6), ("T8", 12, 6),
            ("T4", 0, 12), ("T9", 6, 12), ("T2", 12, 12)
        };

        var cycle1 = new List<(string name, int dueTick)>();
        var cycle2 = new List<(string name, int dueTick)>();
        foreach (var r in rings)
        {
            int phase = PoluxCleaningRules.PhaseForGridCell(r.x, r.z, 6, 6);
            // Burst at T = 0, sustained cleanup (primingPath = false), nextAllowed = 22,500.
            int firstTurn = PoluxCleaningRules.ComputeDueTick(
                primingPath: false,
                nextAllowedCleanTick: PoluxCleaningRules.CooldownTicks,
                phase: phase,
                subOffset: 0,
                now: 0);
            cycle1.Add((r.name, firstTurn));

            int secondTurn = PoluxCleaningRules.ComputeDueTick(
                primingPath: false,
                nextAllowedCleanTick: firstTurn + PoluxCleaningRules.CooldownTicks,
                phase: phase,
                subOffset: 0,
                now: firstTurn);
            cycle2.Add((r.name, secondTurn));
            Check(secondTurn - firstTurn == PoluxCleaningRules.CooldownTicks,
                $"{r.name} cycle 2 spacing expected 22500, got {secondTurn - firstTurn}");

            // Also verify non-zero subOffset preserves exact 22,500-tick spacing.
            int sub = PoluxCleaningRules.ComputeSubOffset(r.x, r.z);
            int firstWithSub = PoluxCleaningRules.ComputeDueTick(
                primingPath: false,
                nextAllowedCleanTick: PoluxCleaningRules.CooldownTicks,
                phase: phase,
                subOffset: sub,
                now: 0);
            int secondWithSub = PoluxCleaningRules.ComputeDueTick(
                primingPath: false,
                nextAllowedCleanTick: firstWithSub + PoluxCleaningRules.CooldownTicks,
                phase: phase,
                subOffset: sub,
                now: firstWithSub);
            Check(secondWithSub - firstWithSub == PoluxCleaningRules.CooldownTicks,
                $"{r.name} with subOffset={sub} cycle 2 spacing expected 22500, got {secondWithSub - firstWithSub}");
        }

        cycle1.Sort((a, b) => a.dueTick.CompareTo(b.dueTick));
        string[] expectedOrder = { "T1", "T3", "T5", "T4", "T6", "T2", "T7", "T8", "T9" };
        for (int i = 0; i < expectedOrder.Length; i++)
        {
            Check(cycle1[i].name == expectedOrder[i],
                $"cycle 1 slot {i} expected {expectedOrder[i]}, got {cycle1[i].name}");
            int expectedTick = (9 + i) * PoluxCleaningRules.TicksPerHour;
            Check(cycle1[i].dueTick == expectedTick,
                $"cycle 1 {cycle1[i].name} expected tick {expectedTick}, got {cycle1[i].dueTick}");
        }

        cycle2.Sort((a, b) => a.dueTick.CompareTo(b.dueTick));
        for (int i = 0; i < expectedOrder.Length; i++)
        {
            Check(cycle2[i].name == expectedOrder[i],
                $"cycle 2 slot {i} expected {expectedOrder[i]}, got {cycle2[i].name}");
            int expectedTick = (18 + i) * PoluxCleaningRules.TicksPerHour;
            Check(cycle2[i].dueTick == expectedTick,
                $"cycle 2 {cycle2[i].name} expected tick {expectedTick}, got {cycle2[i].dueTick}");
        }

        // 5. Stolen claim during sustained cleanup preserves phase.
        Check(!PoluxCleaningRules.IsPrimedAt(false, 22500, 25000),
            "sustained cleanup is not primed even past PrimeReadyTick");
        int stolenDue = PoluxCleaningRules.ComputeDueTick(
            primingPath: false,
            nextAllowedCleanTick: 22500,
            phase: 6,
            subOffset: 123,
            now: 25000);
        int expectedStolenDue = 15 * PoluxCleaningRules.TicksPerHour + 123; // 37,623
        Check(stolenDue == expectedStolenDue,
            $"stolen claim expected regular phase-6 turn {expectedStolenDue}, got {stolenDue}");

        // 6. Clean footprint re-priming.
        Check(PoluxCleaningRules.IsPrimedAt(true, 22500, 25000),
            "re-primed ring is primed at 25000");
        int reprimedDue = PoluxCleaningRules.ComputeDueTick(
            primingPath: true,
            nextAllowedCleanTick: 22500,
            phase: 6,
            subOffset: 123,
            now: 25000);
        Check(reprimedDue == 25300,
            $"re-primed ring expected 300-tick burst at 25300, got {reprimedDue}");

        Console.WriteLine("All Polux cleaning rules assertions passed.");
    }
}
