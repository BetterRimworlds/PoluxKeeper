using BetterRimworlds.PoluxKeeper;

if (args.Contains("PoluxTeamworkRulesTests"))
{
    PoluxTeamworkRulesTests.Run();
    return;
}
if (args.Contains("PoluxWasteBatchRulesTests"))
{
    PoluxWasteBatchRulesTests.Run();
    return;
}
if (args.Contains("ImperialCivicRulesTests"))
{
    ImperialCivicRulesTests.Run();
    return;
}
if (args.Contains("BiomeMealRewardRulesTests"))
{
    BiomeMealRewardRulesTests.Run();
    return;
}

static void Equal(float expected, float actual, string label)
{
    if (Math.Abs(expected - actual) > 0.000001f)
        throw new Exception($"{label}: expected {expected}, got {actual}");
}

static float Step(Dictionary<int, float> pollution, Dictionary<int, int> distances,
    Dictionary<int, List<int>> routes, float allowance, bool sinkOpen = true,
    Dictionary<int, float> budgets = null, bool deliverToColony = true)
{
    budgets ??= pollution.Keys.ToDictionary(t => t, _ => 1f);
    float delivered = 0f;
    AttractorFlow.Move(pollution, distances, routes, budgets, allowance, (source, target, requested) =>
    {
        if (target < 0 && !deliverToColony)
            throw new Exception("Border-only migration must never transfer to colony (target < 0).");
        if (target < 0 && !sinkOpen)
            return 0f;
        if (target < 0)
            delivered += requested;
        return requested;
    }, deliverToColony);
    return delivered;
}

var chain = new Dictionary<int, List<int>> { [1] = new(), [2] = new() { 1 }, [3] = new() { 2 } };
var distance = new Dictionary<int, int> { [1] = 1, [2] = 2, [3] = 3 };
var p = new Dictionary<int, float> { [1] = 0f, [2] = 0f, [3] = 0.10f };
float rate = 0.10f / 8f;
Equal(0f, Step(p, distance, chain, rate), "Day 1: clean neighbors mean no delivery/rain");
Equal(rate, p[2], "Day 1: exactly one hop");
Equal(0f, p[1], "Day 1: no cascading");
Equal(0f, Step(p, distance, chain, rate), "Day 2: still no delivery/rain");
Equal(rate, Step(p, distance, chain, rate), "Day 3: arrival at colony");
Equal(0.10f, p.Values.Sum() + rate, "Conserved pollution");

p = new() { [1] = 1f, [2] = 0.6f, [3] = 0f };
Equal(0f, Step(p, distance, chain, rate, false), "Blocked colony accepts nothing");
Equal(0.6f, p[2], "Saturated downstream tile blocks source");
p[1] = 0.995f;
Step(p, distance, chain, rate, false);
Equal(1f, p[1], "Partial capacity fills exactly");
Equal(0.595f, p[2], "Only accepted pollution removed");

p = new() { [1] = 1f, [2] = 0.6f, [3] = 0f };
Step(p, distance, chain, rate);
Equal(1f, p[1], "Downstream outgoing transfer frees capacity");
Equal(0.6f - rate, p[2], "Upstream can use freed capacity");

var branchDistance = new Dictionary<int, int> { [1] = 1, [2] = 1, [3] = 2 };
var branches = new Dictionary<int, List<int>> { [1] = new(), [2] = new(), [3] = new() { 1, 2 } };
p = new() { [1] = 0f, [2] = 0f, [3] = 0.10f };
Step(p, branchDistance, branches, rate, false);
Equal(rate / 2f, p[1], "Split route A");
Equal(rate / 2f, p[2], "Split route B");
Equal(0.10f - rate, p[3], "Branches share one budget");

p = new() { [1] = 0.999f, [2] = 0f, [3] = 0.10f };
Step(p, branchDistance, branches, rate, false);
Equal(1f, p[1], "Small branch fills");
Equal(rate - 0.001f, p[2], "Unused share redistributed");

p = new() { [1] = 0f, [2] = 0f, [3] = 0.10f };
Step(p, distance, chain, rate, true, new() { [1] = 0f, [2] = 0f, [3] = 0.002f });
Equal(0.098f, p[3], "Cycle budget caps daily draw");

p = new() { [1] = 0.5f, [2] = 0f, [3] = 0f };
float total = 0f;
for (int day = 0; day < 8; day++)
    total += Step(p, distance, chain, rate);
Equal(0.10f, total, "10% draw over eight days");
Equal(0.40f, p[1], "Eight-day balance");

// Border-only migration (deliverToColony: false): stops at distance-1 tiles without dropping wastepacks.
p = new() { [1] = 0.5f, [2] = 0f, [3] = 0f };
Equal(0f, Step(p, distance, chain, rate, deliverToColony: false), "Border-only: distance-1 never delivers to colony");
Equal(0.5f, p[1], "Border-only: distance-1 pollution stays on bordering tile");

p = new() { [1] = 0f, [2] = 0f, [3] = 0.10f };
Equal(0f, Step(p, distance, chain, rate, deliverToColony: false), "Border-only day 1: no colony delivery");
Equal(rate, p[2], "Border-only day 1: distance 3 -> distance 2");
Equal(0f, p[1], "Border-only day 1: distance 1 still clean");
Equal(0f, Step(p, distance, chain, rate, deliverToColony: false), "Border-only day 2: no colony delivery");
Equal(rate, p[1], "Border-only day 2: arrives on bordering tile");
Equal(0f, Step(p, distance, chain, rate, deliverToColony: false), "Border-only day 3: stops at bordering tile");
Equal(2f * rate, p[1], "Border-only day 3: accumulates on bordering tile without dropping");
Equal(0.10f, p.Values.Sum(), "Border-only: total world pollution conserved");

p = new() { [1] = 0.995f, [2] = 0.6f, [3] = 0f };
Equal(0f, Step(p, distance, chain, rate, deliverToColony: false), "Border-only saturated: no colony delivery");
Equal(1f, p[1], "Border-only: bordering tile fills to 100%");
Equal(0.595f, p[2], "Border-only: distance-2 capped by bordering tile remaining capacity");
Equal(0f, Step(p, distance, chain, rate, deliverToColony: false), "Border-only full border: blocked");
Equal(0.595f, p[2], "Border-only: full bordering tile blocks distance-2");

// Multi-attractor Voronoi partitioning and loaded-map exclusion tests.
static Dictionary<int, List<int>> BuildGrid(int width, int height)
{
    var g = new Dictionary<int, List<int>>(width * height);
    for (int y = 0; y < height; y++)
    {
        for (int x = 0; x < width; x++)
        {
            int id = y * width + x;
            var n = new List<int>(4);
            if (x > 0) n.Add(id - 1);
            if (x + 1 < width) n.Add(id + 1);
            if (y > 0) n.Add(id - width);
            if (y + 1 < height) n.Add(id + width);
            g[id] = n;
        }
    }
    return g;
}

static void RunPartitionedStep(
    int origin,
    int radius,
    IReadOnlyList<AttractorParticipant> participants,
    HashSet<int> blocked,
    Dictionary<int, List<int>> graph,
    Dictionary<int, float> worldPollution,
    float allowance)
{
    var owned = AttractorFlow.ComputeOwnedDistances(
        origin,
        radius,
        participants,
        blocked,
        (t, dest) => dest.AddRange(graph[t]));
    var snap = new Dictionary<int, float>(owned.Count);
    var routes = new Dictionary<int, List<int>>(owned.Count);
    var budgets = new Dictionary<int, float>(owned.Count);
    foreach (int t in owned.Keys)
    {
        snap[t] = worldPollution[t];
        budgets[t] = 1f;
        routes[t] = graph[t].Where(n => owned.ContainsKey(n)).ToList();
    }
    AttractorFlow.Move(snap, owned, routes, budgets, allowance, (src, dst, req) =>
    {
        if (blocked.Contains(src) || blocked.Contains(dst))
            throw new Exception($"Attractor touched blocked loaded-map tile: {src} -> {dst}");
        float moved = Math.Min(req, Math.Min(worldPollution[src], 1f - worldPollution[dst]));
        worldPollution[src] -= moved;
        worldPollution[dst] += moved;
        return moved;
    }, deliverToColony: false);
}

// 1. Loaded colony map inside an attractor's radius is never drained or written to, and outer pollution routes around it.
{
    var g = BuildGrid(7, 5); // origin A=(0,2)=14, loaded colony E=(2,2)=16, polluted outer tile P=(4,2)=18
    int originA = 2 * 7 + 0;
    int colonyE = 2 * 7 + 2;
    int outerP = 2 * 7 + 4;
    var blocked = new HashSet<int> { colonyE };
    var ownedA = AttractorFlow.ComputeOwnedDistances(
        originA, 10, new[] { new AttractorParticipant(originA, 10) }, blocked,
        (t, dest) => dest.AddRange(g[t]));
    if (ownedA.ContainsKey(colonyE))
        throw new Exception("Loaded colony tile must never appear in owned distances.");
    if (!ownedA.ContainsKey(outerP) || ownedA[outerP] != 6)
        throw new Exception($"Outer tile behind loaded colony should detour at distance 6, got {ownedA.GetValueOrDefault(outerP, -1)}.");

    var wp = g.Keys.ToDictionary(t => t, _ => 0f);
    wp[colonyE] = 0.80f; // Colony E has real map pollution that vanilla PollutionGrid would keep restoring.
    wp[outerP] = 0.25f;
    float initialNonColony = wp.Where(kv => kv.Key != colonyE).Sum(kv => kv.Value);
    for (int step = 0; step < 12; step++)
    {
        RunPartitionedStep(originA, 10, new[] { new AttractorParticipant(originA, 10) }, blocked, g, wp, 0.05f);
        // Simulate vanilla PollutionGrid resetting Colony E's world tile back to 0.80f every tick.
        Equal(0.80f, wp[colonyE], "Loaded colony tile must remain untouched");
        wp[colonyE] = 0.80f;
    }
    Equal(initialNonColony, wp.Where(kv => kv.Key != colonyE).Sum(kv => kv.Value), "Non-colony mass conserved with zero cloning");
    Equal(0f, wp[outerP], "Outer tile drained by routing around loaded colony");
    float borderSum = g[originA].Sum(n => wp[n]);
    Equal(0.25f, borderSum, "All outer pollution arrived on attractor border around loaded colony");
}

// 2. Two overlapping simultaneous attractors + a loaded colony between them: disjoint partition, geodesic convexity, zero cloning, zero tug-of-war.
{
    var g = BuildGrid(11, 5); // A=(1,2)=23, E=(5,2)=27 (loaded colony), B=(9,2)=31; overlap radius=10
    int originA = 2 * 11 + 1;
    int colonyE = 2 * 11 + 5;
    int originB = 2 * 11 + 9;
    var participants = new[]
    {
        new AttractorParticipant(originA, 10),
        new AttractorParticipant(originB, 10)
    };
    var blockedA = new HashSet<int> { colonyE, originB };
    var blockedB = new HashSet<int> { colonyE, originA };
    var ownedA = AttractorFlow.ComputeOwnedDistances(originA, 10, participants, blockedA, (t, dest) => dest.AddRange(g[t]));
    var ownedB = AttractorFlow.ComputeOwnedDistances(originB, 10, participants, blockedB, (t, dest) => dest.AddRange(g[t]));

    if (ownedA.Keys.Intersect(ownedB.Keys).Any())
        throw new Exception("Overlapping active attractors must have strictly disjoint tile ownership.");
    if (ownedA.ContainsKey(colonyE) || ownedB.ContainsKey(colonyE))
        throw new Exception("Loaded colony between overlapping attractors must be excluded from both.");
    foreach (var (owned, label) in new[] { (ownedA, "A"), (ownedB, "B") })
    {
        foreach (var kv in owned)
        {
            if (kv.Value >= 2 && !g[kv.Key].Any(n => owned.TryGetValue(n, out int nd) && nd == kv.Value - 1))
                throw new Exception($"Geodesic convexity violated for {label} at tile {kv.Key} (d={kv.Value}).");
        }
    }

    var wp = g.Keys.ToDictionary(t => t, _ => 0f);
    wp[colonyE] = 0.003f; // Like Evehope!
    int leftTile = 2 * 11 + 4;  // closer to A (dA=3, dB=5)
    int rightTile = 2 * 11 + 6; // closer to B (dA=5, dB=3)
    wp[leftTile] = 0.20f;
    wp[rightTile] = 0.30f;

    for (int step = 0; step < 10; step++)
    {
        RunPartitionedStep(originA, 10, participants, blockedA, g, wp, 0.05f);
        RunPartitionedStep(originB, 10, participants, blockedB, g, wp, 0.05f);
    }

    Equal(0.003f, wp[colonyE], "Evehope-like colony pollution untouched");
    Equal(0.50f, wp.Where(kv => kv.Key != colonyE).Sum(kv => kv.Value), "Two overlapping attractors conserve total pollution");
    Equal(0.20f, g[originA].Sum(n => wp[n]), "Left pollution went cleanly to Attractor A without tug-of-war");
    Equal(0.30f, g[originB].Sum(n => wp[n]), "Right pollution went cleanly to Attractor B without tug-of-war");
    // Clean tiles around Evehope on perpendicular rows must stay clean (no sideways smearing).
    Equal(0f, wp[1 * 11 + 5], "No sideways smear north of loaded colony");
    Equal(0f, wp[3 * 11 + 5], "No sideways smear south of loaded colony");
}

// 3. Active Saturation Storm (radius 1) protects its border ring from a nearby regional attractor, and dynamic handoff works once it stops.
{
    var g = BuildGrid(7, 3); // A=(0,1)=7 (regional r=10), B=(4,1)=11 (saturation storm r=1)
    int originA = 1 * 7 + 0;
    int originB = 1 * 7 + 4;
    int bBorderTowardA = 1 * 7 + 3; // d(B)=1, d(A)=3
    var blockedA = new HashSet<int> { originB };
    var withStorm = new[]
    {
        new AttractorParticipant(originA, 10),
        new AttractorParticipant(originB, 1)
    };
    var ownedWhileStorm = AttractorFlow.ComputeOwnedDistances(originA, 10, withStorm, blockedA, (t, dest) => dest.AddRange(g[t]));
    if (ownedWhileStorm.ContainsKey(bBorderTowardA))
        throw new Exception("Regional attractor must not steal a bordering tile from an active Saturation Storm.");

    // Once B's storm finishes, A dynamically expands to claim bBorderTowardA (still excluding originB itself).
    var afterStorm = new[] { new AttractorParticipant(originA, 10) };
    var ownedAfterStorm = AttractorFlow.ComputeOwnedDistances(originA, 10, afterStorm, blockedA, (t, dest) => dest.AddRange(g[t]));
    if (!ownedAfterStorm.ContainsKey(bBorderTowardA) || ownedAfterStorm.ContainsKey(originB))
        throw new Exception("Regional attractor should claim freed border tile after storm stops while still skipping loaded map originB.");
}
Console.WriteLine("All attractor-flow assertions passed.");

// FertilizerMath tests
void Assert(bool cond, string msg)
{
    if (!cond) throw new Exception("Assertion failed: " + msg);
}

// 1. Multi-strike charge math
Assert(!FertilizerChargeMath.ApplyHit(0, out int c1) && c1 == 1, "Strike 1 -> charge 1");
Assert(!FertilizerChargeMath.ApplyHit(1, out int c2) && c2 == 2, "Strike 2 -> charge 2");
Assert(FertilizerChargeMath.ApplyHit(2, out int c3) && c3 == 0, "Strike 3 -> transform & reset");

// 2. Terrain eligibility and progression
Assert(!FertilizerTerrainRules.CanConvert("SoilRich", true, false, false, false, false), "SoilRich not convertible");
Assert(!FertilizerTerrainRules.CanConvert("Riverbank", true, false, false, false, false), "Riverbank not convertible");
Assert(FertilizerTerrainRules.CanConvert("Granite_RoughHewn", false, false, false, false, false), "RoughHewn convertible even with natural=false");
Assert(!FertilizerTerrainRules.CanConvert("Soil", true, false, false, false, true), "Mineable rock blocks");
Assert(!FertilizerTerrainRules.CanConvert("WaterShallow", true, true, false, false, false), "Water blocks");
Assert(!FertilizerTerrainRules.CanConvert("Bridge", false, false, true, false, false), "Foundation blocks");
Assert(!FertilizerTerrainRules.CanConvert("WoodPlankFloor", false, false, false, true, false), "Floor blocks");

Assert(FertilizerTerrainRules.TargetDefNameFor("SoftSand", null) == "Sand", "SoftSand -> Sand");
Assert(FertilizerTerrainRules.TargetDefNameFor("Sand", null) == "Gravel", "Sand -> Gravel");
Assert(FertilizerTerrainRules.TargetDefNameFor("Gravel", null) == "MossyTerrain", "Gravel -> MossyTerrain");
Assert(FertilizerTerrainRules.TargetDefNameFor("MossyTerrain", null) == "MarshyTerrain", "MossyTerrain -> MarshyTerrain");
Assert(FertilizerTerrainRules.TargetDefNameFor("MarshyTerrain", null) == "Soil", "MarshyTerrain -> Soil");
Assert(FertilizerTerrainRules.TargetDefNameFor("Soil", null) == "SoilRich", "Soil -> SoilRich");
Assert(FertilizerTerrainRules.TargetDefNameFor("Limestone_Rough", null) == "Gravel", "Rough -> Gravel");
Assert(FertilizerTerrainRules.TargetDefNameFor("Mud", "Soil") == "Soil", "Mud driesTo Soil");

// 3. BFS traversal through SoilRich + 1 pack per pollution unit (6 strikes across 6 cells)
string[,] grid = new string[5, 5];
int[,] charges = new int[5, 5];
bool[,] rock = new bool[5, 5];
for (int z = 0; z < 5; z++)
    for (int x = 0; x < 5; x++)
        grid[x, z] = "Sand";

// Root at (0,0) is already SoilRich; wall of SoilRich at x=1; rock at (2,0)..(2,3) leaving gap at (2,4)
grid[0, 0] = "SoilRich";
for (int z = 0; z < 4; z++) rock[2, z] = true;

int strikes = FertilizerSpreadMath.GrowMany(
    0, 0, 5, 5,
    FertilizerSpreadMath.CellsImprovedPerPack,
    FertilizerSpreadMath.PacksPerPollutionUnit,
    (x, z) => !rock[x, z] && !FertilizerTerrainRules.IsImproved(grid[x, z]),
    (x, z) => !rock[x, z],
    (x, z) => FertilizerTerrainRules.SpreadScore(x, z, 0.0, FertilizerTerrainRules.TargetDefNameFor(grid[x, z], null)),
    (x, z) =>
    {
        if (FertilizerChargeMath.ApplyHit(charges[x, z], out int next))
        {
            charges[x, z] = 0;
            grid[x, z] = FertilizerTerrainRules.TargetDefNameFor(grid[x, z], null);
        }
        else
        {
            charges[x, z] = next;
        }
    });

Assert(strikes == 6, $"Expected 6 strikes for 1 pack, got {strikes}");
Assert(charges[0, 1] == 1, "Closest convertible cell (0,1) should be struck once per pack = 1");
Assert(charges[1, 0] == 1, "Cell (1,0) should be struck once");

// 3b. Fully enriched ground has nothing to strike, so the terraformer ejects its pack.
string[,] maxed = new string[3, 3];
for (int z = 0; z < 3; z++)
    for (int x = 0; x < 3; x++)
        maxed[x, z] = "SoilRich";

int maxedStrikes = FertilizerSpreadMath.GrowMany(
    1, 1, 3, 3,
    FertilizerSpreadMath.CellsImprovedPerPack,
    FertilizerSpreadMath.PacksPerPollutionUnit,
    (x, z) => !FertilizerTerrainRules.IsImproved(maxed[x, z]),
    (x, z) => true,
    (x, z) => FertilizerTerrainRules.SpreadScore(
        x, z, 0.0, FertilizerTerrainRules.TargetDefNameFor(maxed[x, z], null)),
    (x, z) => { });

Assert(maxedStrikes == 0, $"Fully enriched ground should yield 0 strikes, got {maxedStrikes}");

// Verify a single SoftSand cell reaches SoilRich in 18 strikes (6 steps * 3 strikes)
string[,] single = { { "SoftSand" } };
int[,] singleCharge = { { 0 } };
int totalSingleStrikes = 0;
for (int i = 0; i < 18; i++)
{
    totalSingleStrikes += FertilizerSpreadMath.GrowMany(
        0, 0, 1, 1, 6, 1,
        (x, z) => !FertilizerTerrainRules.IsImproved(single[x, z]),
        (x, z) => true,
        (x, z) => FertilizerTerrainRules.SpreadScore(x, z, 0.0, FertilizerTerrainRules.TargetDefNameFor(single[x, z], null)),
        (x, z) =>
        {
            if (FertilizerChargeMath.ApplyHit(singleCharge[x, z], out int next))
            {
                singleCharge[x, z] = 0;
                single[x, z] = FertilizerTerrainRules.TargetDefNameFor(single[x, z], null);
            }
            else
            {
                singleCharge[x, z] = next;
            }
        });
}
Assert(totalSingleStrikes == 18, $"Expected 18 strikes to reach SoilRich, got {totalSingleStrikes}");
Assert(single[0, 0] == "SoilRich", $"Expected SoilRich, got {single[0, 0]}");

// 4. Infinite marching bands: thicker bands on poorer terrain, radiating past r=87 without hard caps.
Assert(FertilizerTerrainRules.SpreadScore(45, 0, 0.0, "Gravel") >
       FertilizerTerrainRules.SpreadScore(10, 0, 0.0, "SoilRich"),
    "Distant Sand->Gravel should take priority over an inner Soil->SoilRich upgrade");
Assert(FertilizerTerrainRules.SpreadScore(5, 0, 0.0, "Sand") >
       FertilizerTerrainRules.SpreadScore(0, 0, 0.0, "Gravel"),
    "SoftSand->Sand should take priority over Sand->Gravel within its 6-tile head start");

const int stripLen = 160;
string[] strip = new string[stripLen];
int[] stripCharges = new int[stripLen];
for (int x = 0; x < stripLen; x++)
    strip[x] = "Sand";

void RunStripUntil(Func<bool> done, int maxSteps = 5000)
{
    for (int step = 0; step < maxSteps && !done(); step++)
    {
        FertilizerSpreadMath.GrowMany(
            0, 0, stripLen, 1, 1, 1,
            (x, _) => !FertilizerTerrainRules.IsImproved(strip[x]),
            (_, _) => true,
            (x, _) => FertilizerTerrainRules.SpreadScore(
                x, 0, 0.0, FertilizerTerrainRules.TargetDefNameFor(strip[x], null)),
            (x, _) =>
            {
                if (FertilizerChargeMath.ApplyHit(stripCharges[x], out stripCharges[x]))
                    strip[x] = FertilizerTerrainRules.TargetDefNameFor(strip[x], null);
            });
    }
}

// Snapshot 1: When Gravel reaches r=87, bands match the reference rule of thumb (8 / 15 / 14 / 20 / 30).
RunStripUntil(() => strip[87] == "Gravel");
Assert(strip[87] == "Gravel", "Gravel front should reach r=87");
for (int x = 0; x < stripLen; x++)
{
    string expected = x <= 7 ? "SoilRich" :
        x <= 22 ? "Soil" :
        x <= 36 ? "MarshyTerrain" :
        x <= 56 ? "MossyTerrain" :
        x <= 86 ? "Gravel" : "Sand";
    // At the exact tick x=87 flips, tied E=93 cells (x=8, 23, 37, 57, 87) may be at their prior or next tier depending on tie-break.
    if (x == 8 || x == 23 || x == 37 || x == 57 || x == 87)
        continue;
    Assert(strip[x] == expected, $"r=87 snapshot at x={x}: expected {expected}, got {strip[x]}");
}

// Snapshot 2: Keep going past r=87 — bands continue marching outward to r=122 with identical thicknesses.
RunStripUntil(() => strip[122] == "Gravel");
Assert(strip[122] == "Gravel", "Gravel front should march past r=87 to r=122");
for (int x = 0; x < stripLen; x++)
{
    string expected = x <= 42 ? "SoilRich" :
        x <= 57 ? "Soil" :
        x <= 71 ? "MarshyTerrain" :
        x <= 91 ? "MossyTerrain" :
        x <= 121 ? "Gravel" : "Sand";
    if (x == 43 || x == 58 || x == 72 || x == 92 || x == 122)
        continue;
    Assert(strip[x] == expected, $"r=122 snapshot at x={x}: expected {expected}, got {strip[x]}");
}

// 5. Existing Rich Soil beyond r=87 acts as a passable frontier: outer Sand converts before frontier Soil.
for (int x = 0; x < stripLen; x++)
{
    strip[x] = x <= 60 ? "SoilRich" : (x == 61 ? "Soil" : "Sand");
    stripCharges[x] = 0;
}
RunStripUntil(() => strip[61] == "SoilRich");
Assert(strip[61] == "SoilRich", "Frontier Soil at x=61 should eventually become SoilRich");
Assert(strip[97] != "Sand", $"Sand 36 tiles past the Rich Soil frontier (x=97) should convert before x=61 finishes, got {strip[97]}");
Assert(strip[60] == "SoilRich", "Existing Rich Soil should never be downgraded");
// 6. Bounded BFS + upper-bound pruning + reusable scratch matches unbounded GrowMany
//    while evaluating dramatically fewer cells.
{
    const int mapSize = 100;
    const int rootX = 50;
    const int rootZ = 50;
    string[,] terrain = new string[mapSize, mapSize];
    bool[,] blocked = new bool[mapSize, mapSize];
    for (int z = 0; z < mapSize; z++)
    {
        for (int x = 0; x < mapSize; x++)
        {
            int d = Math.Abs(x - rootX) + Math.Abs(z - rootZ);
            terrain[x, z] = d <= 3 ? "SoilRich" : (d <= 8 ? "Soil" : "Sand");
        }
    }
    for (int z = 46; z <= 54; z++)
        blocked[55, z] = true;

    double Variation(int x, int z) => ((x * 37 + z * 17) & 255) / 255.0;

    List<(int, int)> unboundedStruck = new List<(int, int)>();
    int unboundedScoreCalls = 0;
    FertilizerSpreadMath.GrowMany(
        rootX, rootZ, mapSize, mapSize,
        FertilizerSpreadMath.CellsImprovedPerPack, 1,
        (x, z) => !blocked[x, z] && !FertilizerTerrainRules.IsImproved(terrain[x, z]),
        (x, z) => !blocked[x, z],
        (x, z) =>
        {
            unboundedScoreCalls++;
            return FertilizerTerrainRules.SpreadScore(
                x - rootX, z - rootZ, Variation(x, z),
                FertilizerTerrainRules.TargetDefNameFor(terrain[x, z], null));
        },
        (x, z) => unboundedStruck.Add((x, z)));

    FertilizerSpreadScratch scratch = new FertilizerSpreadScratch();
    List<(int, int)> boundedStruck = new List<(int, int)>();
    int boundedScoreCalls = 0;
    FertilizerSpreadMath.GrowMany(
        rootX, rootZ, mapSize, mapSize,
        FertilizerSpreadMath.CellsImprovedPerPack, 1,
        (x, z) => !blocked[x, z] && !FertilizerTerrainRules.IsImproved(terrain[x, z]),
        (x, z) => !blocked[x, z],
        (x, z) =>
        {
            boundedScoreCalls++;
            return FertilizerTerrainRules.SpreadScore(
                x - rootX, z - rootZ, Variation(x, z),
                FertilizerTerrainRules.TargetDefNameFor(terrain[x, z], null));
        },
        (x, z) => boundedStruck.Add((x, z)),
        scoreUpperBoundAt: (x, z) => FertilizerTerrainRules.SpreadScore(
            x - rootX, z - rootZ, 0.0,
            FertilizerTerrainRules.TargetDefNameFor(terrain[x, z], null)),
        scratch: scratch,
        boundBfsBySpreadScore: true);

    Assert(boundedStruck.Count == unboundedStruck.Count && boundedStruck.Count == 6,
        $"Bounded GrowMany should strike 6 cells, got {boundedStruck.Count}");
    for (int i = 0; i < unboundedStruck.Count; i++)
    {
        Assert(boundedStruck[i] == unboundedStruck[i],
            $"Bounded strike {i} mismatch: got {boundedStruck[i]}, expected {unboundedStruck[i]}");
    }
    Assert(boundedScoreCalls * 5 < unboundedScoreCalls,
        $"Expected bounded GrowMany to prune >80% of scoreAt calls (bounded={boundedScoreCalls}, unbounded={unboundedScoreCalls})");

    // 7. Struct-source GrowMany<TSource> parity + minBandPenalty pruning.
    List<(int, int)> fastStruck = new List<(int, int)>();
    TestFertilizerSource fastSource = new TestFertilizerSource(terrain, blocked, fastStruck);
    FertilizerSpreadMath.GrowMany(
        rootX, rootZ, mapSize, mapSize,
        FertilizerSpreadMath.CellsImprovedPerPack, 1,
        ref fastSource,
        scratch,
        boundBfsBySpreadScore: true,
        minBandPenalty: FertilizerTerrainRules.BandPenalty("Gravel"));
    Assert(fastStruck.Count == unboundedStruck.Count,
        $"Fast GrowMany strike count mismatch: got {fastStruck.Count}, expected {unboundedStruck.Count}");
    for (int i = 0; i < unboundedStruck.Count; i++)
    {
        Assert(fastStruck[i] == unboundedStruck[i],
            $"Fast strike {i} mismatch: got {fastStruck[i]}, expected {unboundedStruck[i]}");
    }

    // Soil-only map: minBandPenalty=85 must match minBandPenalty=0 while visiting >85% fewer cells.
    const int soilMapSize = 160;
    const int soilRoot = 80;
    string[,] soilTerrain = new string[soilMapSize, soilMapSize];
    bool[,] soilBlocked = new bool[soilMapSize, soilMapSize];
    for (int z = 0; z < soilMapSize; z++)
        for (int x = 0; x < soilMapSize; x++)
            soilTerrain[x, z] = Math.Abs(x - soilRoot) + Math.Abs(z - soilRoot) <= 3 ? "SoilRich" : "Soil";

    List<(int, int)> soilZeroStruck = new List<(int, int)>();
    TestFertilizerSource soilZeroSource = new TestFertilizerSource(soilTerrain, soilBlocked, soilZeroStruck);
    FertilizerSpreadMath.GrowMany(
        soilRoot, soilRoot, soilMapSize, soilMapSize,
        FertilizerSpreadMath.CellsImprovedPerPack, 1,
        ref soilZeroSource,
        scratch,
        boundBfsBySpreadScore: true,
        minBandPenalty: 0);

    List<(int, int)> soilPrunedStruck = new List<(int, int)>();
    TestFertilizerSource soilPrunedSource = new TestFertilizerSource(soilTerrain, soilBlocked, soilPrunedStruck);
    FertilizerSpreadMath.GrowMany(
        soilRoot, soilRoot, soilMapSize, soilMapSize,
        FertilizerSpreadMath.CellsImprovedPerPack, 1,
        ref soilPrunedSource,
        scratch,
        boundBfsBySpreadScore: true,
        minBandPenalty: FertilizerTerrainRules.BandPenalty("SoilRich"));

    Assert(soilPrunedStruck.Count == soilZeroStruck.Count && soilPrunedStruck.Count == 6,
        $"Soil-pruned GrowMany should strike 6 cells, got {soilPrunedStruck.Count}");
    for (int i = 0; i < soilZeroStruck.Count; i++)
    {
        Assert(soilPrunedStruck[i] == soilZeroStruck[i],
            $"Soil-pruned strike {i} mismatch: got {soilPrunedStruck[i]}, expected {soilZeroStruck[i]}");
    }
    Assert(soilPrunedSource.InspectCalls * 10 < soilZeroSource.InspectCalls,
        $"Expected minBandPenalty=85 to cut inspected cells by >90% (pruned={soilPrunedSource.InspectCalls}, unpruned={soilZeroSource.InspectCalls})");
}
Console.WriteLine("All fertilizer-math assertions passed.");

// =========================================================================
// Imperial Waste Logistics tests
// =========================================================================

// 1. Goodwill (+49 rejected, +50 accepted) and >50% ground pollution threshold
Assert(
    ImperialEligibility.CheckRequestEligibility(
        ImperialFacilityRole.Dispatch, true, true, true, false, 49, true, 40000, 62500, false, false)
    == EligibilityRejectionReason.InsufficientGoodwill,
    "Goodwill +49 must be rejected");
Assert(
    ImperialEligibility.CheckRequestEligibility(
        ImperialFacilityRole.Dispatch, true, true, true, false, 50, true, 31250, 62500, false, false)
    == EligibilityRejectionReason.InsufficientMapPollution,
    "Exactly 50% (31,250 / 62,500) must be rejected");
Assert(
    ImperialEligibility.CheckRequestEligibility(
        ImperialFacilityRole.Dispatch, true, true, true, false, 50, true, 31251, 62500, false, false)
    == EligibilityRejectionReason.None,
    "Strictly >50% (31,251 / 62,500) at +50 goodwill must be accepted");

// 2. Receiving beacon succeeds at 0% pollution; one-per-map & role-exclusivity enforced
Assert(
    ImperialEligibility.CheckRequestEligibility(
        ImperialFacilityRole.Receiving, true, true, true, false, 50, true, 0, 62500, false, false)
    == EligibilityRejectionReason.None,
    "Receiving beacon succeeds on 0% polluted map");
Assert(
    ImperialEligibility.CheckRequestEligibility(
        ImperialFacilityRole.Receiving, true, true, true, false, 50, true, 0, 62500, true, false)
    == EligibilityRejectionReason.FacilityLimitReached,
    "Second receiving beacon/marker on same map rejected");
Assert(
    ImperialEligibility.CheckRequestEligibility(
        ImperialFacilityRole.Dispatch, true, true, true, false, 75, true, 50000, 62500, false, true)
    == EligibilityRejectionReason.ConflictingRoleOnMap,
    "Dispatch terminal rejected on map with receiving beacon (loop prevention)");
Assert(
    ImperialEligibility.CheckRequestEligibility(
        ImperialFacilityRole.Dispatch, true, false, true, false, 75, true, 50000, 62500, false, false)
    == EligibilityRejectionReason.RequiresRoyalty,
    "Biotech-only without Royalty rejects Imperial charter cleanly");

// 3. Operational service status after commissioning: cleaning <50% and goodwill +49 stay active; hostile suspends
Assert(
    ImperialEligibility.CheckOperationalServiceStatus(true, true, true, false)
    == EligibilityRejectionReason.None,
    "Commissioned terminal continues when non-hostile (independent of goodwill +49 or map pollution)");
Assert(
    ImperialEligibility.CheckOperationalServiceStatus(true, true, true, true)
    == EligibilityRejectionReason.EmpireHostile,
    "Hostile Empire suspends Imperial service safely");
Assert(
    ImperialEligibility.CheckOperationalServiceStatus(true, true, false, false)
    == EligibilityRejectionReason.NoEmpireFaction,
    "Missing Empire suspends Imperial service safely");

// 4. Shipment batch sizing: 249 never departs, 250 departs, 500 departs, 501 -> 500 + 1 remainder
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(249, 250, 1000, false) == 0, "249 never departs (auto)");
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(99, 250, 1000, true) == 0, "99 never departs (manual)");
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(100, 500, 1000, true) == 100, "100 departs on early manual launch");
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(249, 250, 1000, true) == 249, "249 departs on early manual launch");
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(250, 250, 1000, false) == 250, "250 departs at 250 threshold");
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(250, 500, 1000, false) == 0, "250 waits for 500 auto threshold");
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(250, 500, 1000, true) == 250, "250 departs on manual launch");
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(375, 350, 1000, false) == 350, "Custom threshold 350 respected");
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(500, 500, 1000, false) == 500, "500 departs");
int batchFrom501 = ImperialShipmentRules.ComputeDispatchBatchSize(501, 500, 1000, false);
Assert(batchFrom501 == 500 && (501 - batchFrom501) == 1, "501 splits into 500 shipped + 1 buffered remainder");
Assert(ImperialShipmentRules.ClampThreshold(100) == 250, "Threshold clamps minimum to 250");
Assert(ImperialShipmentRules.ClampThreshold(900) == 500, "Threshold clamps maximum to 500");

// 5. Destination validation: any other player-owned settlement is valid, beacon optional
Assert(ImperialEligibility.CanAssignDestination(1, 2, true, true, false), "Valid player settlement accepted");
Assert(!ImperialEligibility.CanAssignDestination(1, 1, true, true, false), "Origin settlement rejected");
Assert(!ImperialEligibility.CanAssignDestination(1, 2, false, true, false), "Non-player settlement rejected");
Assert(ImperialEligibility.CanAssignDestination(1, 2, true, false, false), "Settlement without beacon accepted");
Assert(ImperialEligibility.CanAssignDestination(1, 2, true, true, true), "Settlement with dispatch terminal accepted");

// 6. Simultaneous origins cannot overbook a single receiver + exact conservation + exactly-once delivery
var ledger = new ImperialShipmentLedger();
// Receiver settlement #2 has 200 packs in zone, limit 1000, physical free 800 -> 800 available
var ship1 = ledger.TryReserveAndCreateShipment(10, 2, 500, 200, 1000, 800, 1000, 2000);
Assert(ship1 != null && ship1.PackCount == 500, "Origin A reserves 500 packs");
Assert(ledger.ReservedInTransitFor(2) == 500, "500 reserved for receiver #2");

// Origin B tries to ship 400 simultaneously: only 300 capacity remains!
var ship2Over = ledger.TryReserveAndCreateShipment(11, 2, 400, 200, 1000, 800, 1000, 2000);
Assert(ship2Over == null, "Simultaneous Origin B cannot overbook receiver #2 with 400 packs");

// Origin B ships 300 (fits exact remaining capacity 300)
var ship2Fit = ledger.TryReserveAndCreateShipment(11, 2, 300, 200, 1000, 800, 1000, 2000);
Assert(ship2Fit != null && ship2Fit.PackCount == 300, "Origin B fits exact remaining 300 capacity");
Assert(ledger.ReservedInTransitFor(2) == 800, "Total reserved is 800");
Assert(ledger.TotalActivePacks() == 800, "Total active packs conserved at 800");

// 7. Save/reload ledger round-trip preserves IDs, states, and reservations
var reloaded = new ImperialShipmentLedger();
reloaded.LoadEntries(ledger.Entries, ledger.NextShipmentId);
Assert(reloaded.ReservedInTransitFor(2) == 800, "Reloaded ledger preserves 800 reserved packs");
Assert(reloaded.NextShipmentId == ledger.NextShipmentId, "Reloaded ledger preserves nextShipmentId");

// 8. Exactly-once delivery: first TryMarkDelivered succeeds, second is rejected (no duplication)
Assert(reloaded.TryMarkDelivered(ship1.ShipmentId), "First delivery succeeds");
Assert(!reloaded.TryMarkDelivered(ship1.ShipmentId), "Duplicate delivery rejected");
Assert(reloaded.ReservedInTransitFor(2) == 300, "Delivered shipment releases its 500 reservation");

// 9. Holding on destination full/destroyed + rerouting to another commissioned beacon
Assert(reloaded.TryMarkHolding(ship2Fit.ShipmentId, ImperialHoldReason.DestinationDestroyed, 0),
    "Active shipment transitions to Holding when destination is destroyed");
Assert(reloaded.TotalActivePacks() == 300, "Holding cargo remains 100% conserved");
Assert(!reloaded.TryRerouteHolding(ship2Fit.ShipmentId, 11, true, true, false, 3000, 4000),
    "Cannot reroute back to origin settlement");
Assert(reloaded.TryRerouteHolding(ship2Fit.ShipmentId, 3, true, true, false, 3000, 4000),
    "Reroute to valid commissioned receiving settlement #3 succeeds");
Assert(reloaded.ReservedInTransitFor(2) == 0 && reloaded.ReservedInTransitFor(3) == 300,
    "Reservation moves atomically from settlement #2 to #3");
Assert(reloaded.TryMarkDelivered(ship2Fit.ShipmentId), "Rerouted shipment delivers cleanly");
Assert(reloaded.TotalActivePacks() == 0, "All cargo accounted for after delivery");

// 10. Planet-wide flight timing has no 70-tile cap
Assert(ImperialShipmentRules.EstimateFlightTicks(0f) == ImperialLogisticsConstants.MinFlightTicks,
    "Short flight respects minimum flight ticks");
Assert(ImperialShipmentRules.EstimateFlightTicks(200f) == 24000,
    "200-tile planet-wide flight computes smoothly without 70-tile cap");

Console.WriteLine("All imperial-logistics assertions passed.");
ImperialCivicRulesTests.Run();
BiomeMealRewardRulesTests.Run();

// BiomeProgressionRules tests
{
    // 1. Terrain ground scoring and exclusions
    Assert(BiomeProgressionRules.TerrainGroundScore("Sand", 0f, true, false, false, false, false, out bool cSand) == 0.0 && cSand,
        "Sand counts as land with score 0");
    Assert(BiomeProgressionRules.TerrainGroundScore("Gravel", 0.7f, true, false, false, false, false, out bool cGravel) == 0.25 && cGravel,
        "Gravel scores 0.25");
    Assert(BiomeProgressionRules.TerrainGroundScore("MossyTerrain", 1.0f, true, false, false, false, false, out bool cMoss) == 0.50 && cMoss,
        "MossyTerrain scores 0.50");
    Assert(BiomeProgressionRules.TerrainGroundScore("MarshyTerrain", 1.0f, true, false, false, false, false, out bool cMarsh) == 0.75 && cMarsh,
        "MarshyTerrain scores 0.75");
    Assert(BiomeProgressionRules.TerrainGroundScore("Soil", 1.0f, true, false, false, false, false, out bool cSoil) == 0.90 && cSoil,
        "Soil scores 0.90");
    Assert(BiomeProgressionRules.TerrainGroundScore("SoilRich", 1.4f, true, false, false, false, false, out bool cRich) == 1.0 && cRich,
        "SoilRich scores 1.0");
    Assert(BiomeProgressionRules.TerrainGroundScore("Granite_Rough", 0f, false, false, false, false, false, out bool cRough) == 0.0 && cRough,
        "Rough stone counts as barren land");
    Assert(BiomeProgressionRules.TerrainGroundScore("WaterShallow", 0f, true, true, false, false, false, out bool cWater) == 0.0 && !cWater,
        "Water excluded from land count");
    Assert(BiomeProgressionRules.TerrainGroundScore("Soil", 1.0f, true, false, false, false, true, out bool cRock) == 0.0 && !cRock,
        "Mineable rock excluded from land count");
    Assert(BiomeProgressionRules.TerrainGroundScore("WoodPlankFloor", 0f, false, false, false, true, false, out bool cFloor) == 0.0 && !cFloor,
        "Artificial floor without natural under-terrain excluded");
    Assert(BiomeProgressionRules.TerrainGroundScore("Granite_Rough", 0f, false, false, false, false, false, isMountain: true, out bool cMountain) == 0.0 && !cMountain,
        "Mountain tile excluded from ground cover");
    Assert(BiomeProgressionRules.TerrainGroundScore("SoilRich", 1.4f, true, false, false, false, false, isMountain: true, out bool cMountainRich) == 0.0 && !cMountainRich,
        "Roofed mountain tile excluded from ground cover even when rich");

    // 2. Requires terraformer activity before changing any biome
    Assert(BiomeProgressionRules.EvaluateTargetBiome("ExtremeDesert", 20f, 0.95, 0.0, false) == null,
        "No biome transition without terraformer activity");

    // 3. Arid ladder steps cleanly with temperature-aware climax
    Assert(BiomeProgressionRules.EvaluateTargetBiome("ExtremeDesert", 20f, 0.24, 0.0, true) == null,
        "ExtremeDesert below 25% stays ExtremeDesert");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("ExtremeDesert", 20f, 0.25, 0.0, true) == "Desert",
        "ExtremeDesert at 25% becomes Desert");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("Desert", 20f, 0.50, 0.0, true) == "AridShrubland",
        "Desert at 50% becomes AridShrubland");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("AridShrubland", 18f, 0.75, 0.0, true) == "TemperateForest",
        "Mild AridShrubland at 75% becomes TemperateForest");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("AridShrubland", 28f, 0.75, 0.0, true) == "TropicalRainforest",
        "Hot AridShrubland at 75% becomes TropicalRainforest");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("AridShrubland", -5f, 0.75, 0.0, true) == "BorealForest",
        "Cold AridShrubland at 75% becomes BorealForest");

    // 4. Cold ladder
    Assert(BiomeProgressionRules.EvaluateTargetBiome("IceSheet", -20f, 0.25, 0.0, true) == "Tundra",
        "IceSheet at 25% becomes Tundra");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("Tundra", -8f, 0.65, 0.0, true) == "BorealForest",
        "Cold Tundra at 65% becomes BorealForest");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("Tundra", 12f, 0.65, 0.0, true) == "TemperateForest",
        "Warm Tundra at 65% becomes TemperateForest");

    // 5. Scarlands (Odyssey)
    Assert(BiomeProgressionRules.EvaluateTargetBiome("Scarlands", 16f, 0.65, 0.10, true) == "TemperateForest",
        "Clean Scarlands at 65% becomes TemperateForest");

    // 6. Pollution gating
    Assert(BiomeProgressionRules.EvaluateTargetBiome("AridShrubland", 18f, 0.85, 0.30, true) == null,
        "Forested climax blocked above 25% pollution");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("ExtremeDesert", 20f, 0.90, 0.40, true) == "AridShrubland",
        "Intermediate steps advance up to 50% pollution, but climax waits for <=25% pollution");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("ExtremeDesert", 20f, 0.90, 0.10, true) == "TemperateForest",
        "Heavily terraformed clean legacy map advances directly to final biome");

    // 7. Terminal and unsupported biomes stay untouched
    Assert(BiomeProgressionRules.EvaluateTargetBiome("TemperateForest", 18f, 1.0, 0.0, true) == null,
        "TemperateForest is terminal");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("SeaIce", -20f, 1.0, 0.0, true) == null,
        "SeaIce is not transitioned");
    Assert(BiomeProgressionRules.EvaluateTargetBiome("CustomModdedBiome", 18f, 1.0, 0.0, true) == null,
        "Unknown/modded biomes are left untouched");

    // 8. Fertilizer packs count as restoration even with no Polux tree.
    Assert(FertilizerTerrainRules.IsFertilizerAdvancement("Sand", "Gravel"),
        "A pack advances sand one step to gravel");
    Assert(FertilizerTerrainRules.IsFertilizerAdvancement("Soil", "SoilRich"),
        "A pack advances soil one step to rich soil");
    Assert(FertilizerTerrainRules.IsFertilizerAdvancement("Granite_Rough", "Gravel"),
        "A pack advances rough stone to gravel");
    Assert(!FertilizerTerrainRules.IsFertilizerAdvancement("Soil", "Marsh"),
        "A moisture pump is not a fertilizer step");
    Assert(!FertilizerTerrainRules.IsFertilizerAdvancement("Sand", "SoilRich"),
        "Skipping the fertilizer ladder is not one pack");
    Assert(!FertilizerTerrainRules.IsFertilizerAdvancement(null, "Gravel"),
        "Map generation from empty ground is not a pack");
    Assert(BiomeProgressionRules.TerrainShowsFertilizerWork("Desert", "SoilRich"),
        "Rich soil on a desert was placed by fertilizer");
    Assert(BiomeProgressionRules.TerrainShowsFertilizerWork("ExtremeDesert", "Soil"),
        "Soil on an extreme desert was placed by fertilizer");
    Assert(!BiomeProgressionRules.TerrainShowsFertilizerWork("Desert", "Soil"),
        "Deserts generate ordinary soil");
    Assert(!BiomeProgressionRules.TerrainShowsFertilizerWork("Desert", "Sand"),
        "Sand is natural desert ground");
    Assert(BiomeProgressionRules.TerrainShowsFertilizerWork("AridShrubland", "MossyTerrain"),
        "Mossy ground on arid shrubland was placed by fertilizer");
    Assert(!BiomeProgressionRules.TerrainShowsFertilizerWork("AridShrubland", "SoilRich"),
        "Arid shrubland generates rich soil");
    Assert(BiomeProgressionRules.TerrainShowsFertilizerWork("IceSheet", "Soil"),
        "Soil on an ice sheet was placed by fertilizer");
    Assert(!BiomeProgressionRules.TerrainShowsFertilizerWork("Tundra", "SoilRich"),
        "Tundra generates rich soil");
    Assert(!BiomeProgressionRules.TerrainShowsFertilizerWork("Tundra", "Gravel"),
        "Natural elevation can place gravel on tundra");
    Assert(!BiomeProgressionRules.RichSoilFractionShowsFertilizerWork("AridShrubland", 0.49),
        "A modest rich-soil tail is still natural arid shrubland");
    Assert(BiomeProgressionRules.RichSoilFractionShowsFertilizerWork("AridShrubland", 0.50),
        "Half the arid map as rich soil was fertilized");
    Assert(!BiomeProgressionRules.RichSoilFractionShowsFertilizerWork("Tundra", 1.0),
        "Tundra rich soil alone does not prove fertilizer");
    Assert(!BiomeProgressionRules.RichSoilFractionShowsFertilizerWork("Desert", 1.0),
        "Desert rich soil is recognized per cell, not by fraction");
}

Console.WriteLine("All biome-progression assertions passed.");

// Polux waste batch coverage is kept in PoluxWasteBatchRulesTests so it can
// run independently with the focused validator selector.
PoluxWasteBatchRulesTests.Run();

// =========================================================================
// Polux clean-zone radius tests
// =========================================================================
{
    var square1 = new List<(int dx, int dz)>();
    for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
            square1.Add((dx, dz));

    static bool[] Filled(int width, int height)
    {
        bool[] grid = new bool[width * height];
        for (int i = 0; i < grid.Length; i++)
            grid[i] = true;
        return grid;
    }

    static int TrueCount(bool[] grid)
    {
        int count = 0;
        for (int i = 0; i < grid.Length; i++)
            if (grid[i]) count++;
        return count;
    }

    // 1. Center clearing removes the whole 3x3 footprint.
    bool[] center = Filled(5, 5);
    Assert(PoluxCleanZoneRules.ClearRadialCells(center, 5, 5, 2, 2, square1) == 9,
        "Center footprint clears 9 cells");
    Assert(TrueCount(center) == 16, "Center leaves the other 16 cells designated");

    // 2. A corner footprint clips to the map edge instead of wrapping.
    bool[] corner = Filled(3, 3);
    Assert(PoluxCleanZoneRules.ClearRadialCells(corner, 3, 3, 0, 0, square1) == 4,
        "Corner footprint clears only the 4 in-bounds cells");
    Assert(TrueCount(corner) == 5, "Corner leaves the other 5 cells designated");

    // 3. An overlapping second tree clears only its newly covered cells.
    bool[] overlap = Filled(6, 5);
    Assert(PoluxCleanZoneRules.ClearRadialCells(overlap, 6, 5, 2, 2, square1) == 9,
        "First overlapping tree clears 9 cells");
    Assert(PoluxCleanZoneRules.ClearRadialCells(overlap, 6, 5, 3, 2, square1) == 3,
        "Second overlapping tree clears only the 3 new cells");

    // 4. Repeating the same pass is a no-op.
    Assert(PoluxCleanZoneRules.ClearRadialCells(overlap, 6, 5, 3, 2, square1) == 0,
        "Repeat pass reports no changes");
    Assert(PoluxCleanZoneRules.ClearRadialCells(overlap, 6, 5, 2, 2, square1) == 0,
        "Repeat pass on the first tree also reports no changes");

    // 5. Invalid inputs are ignored rather than throwing.
    Assert(PoluxCleanZoneRules.ClearRadialCells(null, 5, 5, 2, 2, square1) == 0,
        "Null grid clears nothing");
    Assert(PoluxCleanZoneRules.ClearRadialCells(center, 0, 5, 2, 2, square1) == 0,
        "Zero width clears nothing");
}

Console.WriteLine("All polux-clean-zone assertions passed.");

// =========================================================================
// Pollution cleaning speed tests
// =========================================================================
{
    // 1. Intellect curve, with clamping above level 20 and below zero
    Equal(0.60f, PollutionCleanSpeedRules.IntellectFactor(0), "Intellect 0 -> 60%");
    Equal(0.72f, PollutionCleanSpeedRules.IntellectFactor(2), "Intellect 2 -> 72%");
    Equal(1.02f, PollutionCleanSpeedRules.IntellectFactor(7), "Intellect 7 -> 102%");
    Equal(1.44f, PollutionCleanSpeedRules.IntellectFactor(14), "Intellect 14 -> 144%");
    Equal(1.80f, PollutionCleanSpeedRules.IntellectFactor(20), "Intellect 20 -> 180%");
    Equal(1.80f, PollutionCleanSpeedRules.IntellectFactor(99), "Intellect above 20 clamps to 180%");
    Equal(0.60f, PollutionCleanSpeedRules.IntellectFactor(-5), "Intellect below 0 clamps to 60%");

    // 2. Mechanoids (null skill) keep a neutral Intellect factor
    Equal(1f, PollutionCleanSpeedRules.ComputeSpeed(1f, null, 1f, false),
        "No skill tracker -> neutral Intellect factor");
    Equal(1.25f, PollutionCleanSpeedRules.ComputeSpeed(1f, null, 1.25f, false),
        "No skill tracker still applies Moving capacity");

    // 3. Moving capacity scaling
    Equal(0.51f, PollutionCleanSpeedRules.ComputeSpeed(1f, 7, 0.5f, false),
        "Half Moving halves the Intellect 7 speed");
    Equal(1.02f, PollutionCleanSpeedRules.ComputeSpeed(1f, 7, 1f, false),
        "Healthy Moving keeps the stat unchanged");
    Equal(1.275f, PollutionCleanSpeedRules.ComputeSpeed(1f, 7, 1.25f, false),
        "Bionic legs apply their Moving bonus");
    Equal(1.53f, PollutionCleanSpeedRules.ComputeSpeed(1f, 7, 1.5f, false),
        "Archotech legs apply their Moving bonus");

    // 4. Detoxifier presence bonus is flat and non-stacking
    Equal(1f, PollutionCleanSpeedRules.DetoxifierFactor(false), "No detoxifier -> x1");
    Equal(1.5f, PollutionCleanSpeedRules.DetoxifierFactor(true), "One detoxifier -> x1.5");
    Equal(1.5f, PollutionCleanSpeedRules.DetoxifierFactor(1), "One matched bionic -> x1.5");
    Equal(1.5f, PollutionCleanSpeedRules.DetoxifierFactor(2), "Two matched bionics stay x1.5");
    Equal(1.5f, PollutionCleanSpeedRules.DetoxifierFactor(4), "Four matched bionics stay x1.5");
    Equal(2.295f, PollutionCleanSpeedRules.ComputeSpeed(1f, 7, 1.5f, true),
        "Intellect, Moving, and detoxifier factors combine");

    // 5. Global work speed and the 10% floor
    Equal(0.51f, PollutionCleanSpeedRules.ComputeSpeed(1f, 7, 1f, false, 0.5f),
        "Global work speed multiplies the result");
    Equal(0.10f, PollutionCleanSpeedRules.ComputeSpeed(0.05f, 0, 0.5f, false),
        "Extremely slow combinations clamp to 10%");
    Equal(0.10f, PollutionCleanSpeedRules.ComputeSpeed(1f, 0, 0f, false),
        "Zero Moving capacity clamps to 10%");

    // 6. Official and modded Detoxifier names match; ordinary bionics do not
    Assert(PollutionCleanSpeedRules.MatchesDetoxifierToken("DetoxifierLung", null, "detoxifier lung"),
        "DetoxifierLung matches");
    Assert(PollutionCleanSpeedRules.MatchesDetoxifierToken("DetoxifierKidney", null, "detoxifier kidney"),
        "DetoxifierKidney matches");
    Assert(PollutionCleanSpeedRules.MatchesDetoxifierToken("DetoxifierStomach", null, "sterilizing stomach"),
        "Royalty DetoxifierStomach matches by defName");
    Assert(PollutionCleanSpeedRules.MatchesDetoxifierToken("ArchotechDetoxifierLiver", null, "archotech detoxifier liver"),
        "Modded archotech detoxifier matches");
    Assert(PollutionCleanSpeedRules.MatchesDetoxifierToken("ModdedLung", "DetoxifierLung", "special lung"),
        "Detoxifier spawnThingOnRemoved matches");
    Assert(!PollutionCleanSpeedRules.MatchesDetoxifierToken("BionicLung", null, "bionic lung"),
        "Ordinary bionic lung does not match");
    Assert(!PollutionCleanSpeedRules.MatchesDetoxifierToken("BionicHeart", null, "bionic heart"),
        "Ordinary bionic heart does not match");
    Assert(!PollutionCleanSpeedRules.MatchesDetoxifierToken("NaturalLung", null, "lung"),
        "Natural lung does not match");
    Assert(!PollutionCleanSpeedRules.MatchesDetoxifierToken(null, null, null),
        "Missing names do not match");

    // 7. The pre-tick offset composes exactly with vanilla's own gain
    const float workDone = 1234f;
    const int delta = 250;
    float fasterAdjustment = PollutionCleanSpeedRules.ComputeWorkDeltaAdjustment(1.8f, 1.02f, delta);
    Assert(Math.Abs(workDone + fasterAdjustment + 1.02f * delta - (workDone + 1.8f * delta)) < 0.001f,
        "Faster custom speed gains exactly effective * delta");
    float slowerAdjustment = PollutionCleanSpeedRules.ComputeWorkDeltaAdjustment(0.6f, 1.02f, delta);
    Assert(Math.Abs(workDone + slowerAdjustment + 1.02f * delta - (workDone + 0.6f * delta)) < 0.001f,
        "Slower custom speed gains exactly effective * delta");
}

Console.WriteLine("All pollution-clean-speed assertions passed.");

// =========================================================================
// Smart pollution cleanup spacing & suction batch tests
// =========================================================================
{
    // Build radial offsets sorted by squared distance (matching GenRadial.RadialPattern).
    var radialOffsets = new List<(int dx, int dz)>();
    for (int dz = -PollutionCleanSpacingRules.SuctionRadius; dz <= PollutionCleanSpacingRules.SuctionRadius; dz++)
    {
        for (int dx = -PollutionCleanSpacingRules.SuctionRadius; dx <= PollutionCleanSpacingRules.SuctionRadius; dx++)
        {
            if (dx * dx + dz * dz <= PollutionCleanSpacingRules.SuctionRadiusSquared)
                radialOffsets.Add((dx, dz));
        }
    }
    radialOffsets.Sort((a, b) =>
    {
        int cmp = (a.dx * a.dx + a.dz * a.dz).CompareTo(b.dx * b.dx + b.dz * b.dz);
        if (cmp != 0) return cmp;
        cmp = a.dx.CompareTo(b.dx);
        return cmp != 0 ? cmp : a.dz.CompareTo(b.dz);
    });

    const int width = 60;
    const int height = 60;
    int CellIdx(int x, int z) => z * width + x;

    // 1. Single 5-cell puddle claims all 5 cells and blocks Cleaners #2-#8.
    {
        bool[] polluted = new bool[width * height];
        bool[] clearArea = new bool[width * height];
        var puddle = new (int x, int z)[] { (10, 10), (11, 10), (9, 10), (10, 11), (10, 9) };
        foreach (var (x, z) in puddle)
        {
            int idx = CellIdx(x, z);
            polluted[idx] = true;
            clearArea[idx] = true;
        }

        int[] batch = new int[PollutionCleanSpacingRules.MaxCellsPerJob];
        int count = PollutionCleanSpacingRules.PredictSuctionBatch(
            10, 10, width, height, radialOffsets,
            idx => clearArea[idx],
            idx => polluted[idx],
            _ => true,
            _ => false,
            batch);

        Equal(5, count, "Single 5-cell puddle claims all 5 cells");
        Equal(CellIdx(10, 10), batch[0], "Claimed batch always starts with root cell");

        var claimed = new HashSet<int>();
        for (int i = 0; i < count; i++)
            claimed.Add(batch[i]);

        foreach (var (x, z) in puddle)
        {
            int idx = CellIdx(x, z);
            Assert(claimed.Contains(idx), $"Puddle cell ({x},{z}) is claimed by Cleaner #1");
            Assert(!PollutionCleanSpacingRules.CanAssignCell(
                isClaimedByOther: true,
                isWithinSpacingHalo: true,
                clusterCellCount: 5,
                anyUnclaimedOutsideSpacingHalo: false),
                "Other cleaners cannot be assigned any cell in Cleaner #1's 5-cell puddle");
        }
    }

    // 2. Threshold boundary: 31 enforces the 3x3 spacing halo, 30 suspends it.
    {
        var activeRoots = new List<(int x, int z)> { (10, 10) };

        Assert(PollutionCleanSpacingRules.ShouldEnforceSpacing(31, anyUnclaimedOutsideSpacingHalo: true),
            "31 cleanable polluted tiles with distant pockets enforces spacing");
        Assert(!PollutionCleanSpacingRules.ShouldEnforceSpacing(30, anyUnclaimedOutsideSpacingHalo: true),
            "30 cleanable polluted tiles suspends spacing");

        Assert(PollutionCleanSpacingRules.IsWithinSpacingHalo(9, 9, activeRoots),
            "Diagonal neighboring tile is inside the 3x3 spacing halo");
        Assert(PollutionCleanSpacingRules.IsWithinSpacingHalo(11, 11, activeRoots),
            "Far diagonal corner of the 3x3 square is inside the spacing halo");
        Assert(PollutionCleanSpacingRules.IsWithinSpacingHalo(10, 11, activeRoots),
            "Adjacent tile is inside the 3x3 spacing halo");
        Assert(!PollutionCleanSpacingRules.IsWithinSpacingHalo(12, 10, activeRoots),
            "A tile two steps east is outside the 3x3 spacing halo");
        Assert(!PollutionCleanSpacingRules.IsWithinSpacingHalo(10, 8, activeRoots),
            "A tile two steps south is outside the 3x3 spacing halo");

        Assert(!PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: false,
            isWithinSpacingHalo: true,
            clusterCellCount: 31,
            anyUnclaimedOutsideSpacingHalo: true),
            "At 31 tiles, unclaimed cells inside the 3x3 halo are deferred");
        Assert(PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: false,
            isWithinSpacingHalo: false,
            clusterCellCount: 31,
            anyUnclaimedOutsideSpacingHalo: true),
            "At 31 tiles, unclaimed cells outside the halo are assignable");
        Assert(PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: false,
            isWithinSpacingHalo: true,
            clusterCellCount: 30,
            anyUnclaimedOutsideSpacingHalo: true),
            "At 30 tiles, unclaimed cells inside the 3x3 halo become assignable");
        Assert(!PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: true,
            isWithinSpacingHalo: true,
            clusterCellCount: 30,
            anyUnclaimedOutsideSpacingHalo: true),
            "At 30 tiles, 6-cell batch claims remain protected");
    }

    // 3. Fast cleaner completion cannot unpollute any cell owned by a slower active cleaner.
    {
        Assert(!PollutionCleanSpacingRules.CanUnpolluteCell(vanillaCanUnpollute: true, isClaimedByOther: true),
            "CanUnpollute blocks cells claimed by another active cleaner even on Pass 3");
        Assert(PollutionCleanSpacingRules.CanUnpolluteCell(vanillaCanUnpollute: true, isClaimedByOther: false),
            "CanUnpollute allows own or unclaimed cells when vanilla permits");
        Assert(!PollutionCleanSpacingRules.CanUnpolluteCell(vanillaCanUnpollute: false, isClaimedByOther: false),
            "CanUnpollute preserves vanilla false results");
    }

    // 4. Room walls prevent cross-room batch claiming.
    {
        bool[] polluted = new bool[width * height];
        bool[] clearArea = new bool[width * height];
        int[] roomId = new int[width * height];

        // Room 1 at x <= 10 (3 cells), Room 2 at x >= 11 (3 cells) right next door.
        for (int x = 8; x <= 13; x++)
        {
            int idx = CellIdx(x, 10);
            polluted[idx] = true;
            clearArea[idx] = true;
            roomId[idx] = x <= 10 ? 1 : 2;
        }

        int rootIdx = CellIdx(10, 10);
        int[] batch = new int[PollutionCleanSpacingRules.MaxCellsPerJob];
        int count = PollutionCleanSpacingRules.PredictSuctionBatch(
            10, 10, width, height, radialOffsets,
            idx => clearArea[idx],
            idx => polluted[idx],
            idx => roomId[idx] == roomId[rootIdx],
            _ => false,
            batch);

        Equal(3, count, "Room boundary restricts suction batch to the 3 cells in Room 1");
        for (int i = 0; i < count; i++)
            Equal(1, roomId[batch[i]], "Every claimed cell stays in the root's room");
    }

    // 5. Compact >30-cell cluster (anyUnclaimedOutsideHalo == false) falls back cleanly.
    {
        Assert(!PollutionCleanSpacingRules.ShouldEnforceSpacing(35, anyUnclaimedOutsideSpacingHalo: false),
            "Compact cluster with no cells outside the halo falls back without deadlock");
        Assert(PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: false,
            isWithinSpacingHalo: true,
            clusterCellCount: 35,
            anyUnclaimedOutsideSpacingHalo: false),
            "Second cleaner can take an unclaimed cell inside the compact cluster");
        Assert(!PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: true,
            isWithinSpacingHalo: true,
            clusterCellCount: 35,
            anyUnclaimedOutsideSpacingHalo: false),
            "Fallback still respects existing 6-cell claims");
    }

    // 6. Two 6-cell puddles 8 tiles apart: Cleaner #1 and Cleaner #2 claim disjoint batches;
    //    Pass 1 (PollutionClear, distSq < 100) precedes Pass 2 (outside area or distSq == 100).
    {
        bool[] polluted = new bool[width * height];
        bool[] clearArea = new bool[width * height];
        var puddleA = new (int x, int z)[] { (10, 10), (11, 10), (9, 10), (10, 11), (10, 9), (11, 11) };
        var puddleB = new (int x, int z)[] { (18, 10), (19, 10), (17, 10), (18, 11), (18, 9), (19, 11) };

        foreach (var (x, z) in puddleA)
        {
            int idx = CellIdx(x, z);
            polluted[idx] = true;
            clearArea[idx] = true;
        }
        foreach (var (x, z) in puddleB)
        {
            int idx = CellIdx(x, z);
            polluted[idx] = true;
            clearArea[idx] = true;
        }

        int[] batchA = new int[PollutionCleanSpacingRules.MaxCellsPerJob];
        int countA = PollutionCleanSpacingRules.PredictSuctionBatch(
            10, 10, width, height, radialOffsets,
            idx => clearArea[idx],
            idx => polluted[idx],
            _ => true,
            _ => false,
            batchA);
        Equal(6, countA, "Cleaner #1 claims all 6 cells of Puddle A");

        var claimedByA = new HashSet<int>();
        for (int i = 0; i < countA; i++)
            claimedByA.Add(batchA[i]);

        int[] batchB = new int[PollutionCleanSpacingRules.MaxCellsPerJob];
        int countB = PollutionCleanSpacingRules.PredictSuctionBatch(
            18, 10, width, height, radialOffsets,
            idx => clearArea[idx],
            idx => polluted[idx],
            _ => true,
            idx => claimedByA.Contains(idx),
            batchB);
        Equal(6, countB, "Cleaner #2 claims all 6 cells of Puddle B");

        for (int i = 0; i < countB; i++)
            Assert(!claimedByA.Contains(batchB[i]), "Cleaner #1 and #2 batches are completely disjoint");

        // Pass 1 vs Pass 2 priority check: distant clearArea cell (distSq = 25 < 100) beats
        // adjacent non-clearArea cell (distSq = 1), and distSq == 100 is picked in Pass 2.
        Array.Clear(polluted, 0, polluted.Length);
        Array.Clear(clearArea, 0, clearArea.Length);
        int rIdx = CellIdx(20, 20);
        int nonAreaNear = CellIdx(21, 20);   // distSq = 1, outside PollutionClear
        int areaFar = CellIdx(25, 20);       // distSq = 25 < 100, inside PollutionClear
        int areaEdge10 = CellIdx(30, 20);    // distSq = 100, only eligible in Pass 2
        polluted[rIdx] = polluted[nonAreaNear] = polluted[areaFar] = polluted[areaEdge10] = true;
        clearArea[rIdx] = clearArea[areaFar] = clearArea[areaEdge10] = true;

        int[] passOrder = new int[PollutionCleanSpacingRules.MaxCellsPerJob];
        int passCount = PollutionCleanSpacingRules.PredictSuctionBatch(
            20, 20, width, height, radialOffsets,
            idx => clearArea[idx],
            idx => polluted[idx],
            _ => true,
            _ => false,
            passOrder);
        Equal(4, passCount, "Two-pass prediction collects root, Pass 1 cell, and Pass 2 cells");
        Equal(rIdx, passOrder[0], "Slot 0 is root");
        Equal(areaFar, passOrder[1], "Pass 1 picks PollutionClear cell with distSq < 100 before Pass 2");
        Equal(nonAreaNear, passOrder[2], "Pass 2 picks nearest remaining polluted cell");
        Equal(areaEdge10, passOrder[3], "Pass 2 includes distSq == 100 boundary cell");
    }

    // 7. Spacing is per cluster and the halo is a 3x3 square centered on the
    //    cleaner's tile, so a second cleaner can split a large blob just two
    //    tiles away instead of being pushed off the blob entirely.
    {
        bool[] halo = new bool[width * height];
        int[] owner = new int[width * height];
        for (int i = 0; i < owner.Length; i++)
            owner[i] = -1;

        int[] componentIds = new int[width * height];
        for (int i = 0; i < componentIds.Length; i++)
            componentIds[i] = PollutionCleanSpacingRules.ComponentNotCleanable;

        var labeled = new List<int>();
        var counts = new List<int>();
        var outside = new List<bool>();
        var stack = new List<int>();
        var cleanable = new List<int>();

        // Compact central blob (radius 8).
        const int blobX = 20, blobZ = 20, blobRadius = 8;
        for (int dz = -blobRadius; dz <= blobRadius; dz++)
        {
            for (int dx = -blobRadius; dx <= blobRadius; dx++)
            {
                if (dx * dx + dz * dz <= blobRadius * blobRadius)
                    cleanable.Add(CellIdx(blobX + dx, blobZ + dz));
            }
        }

        // Distant cluster (radius 4), far outside the blob's halo.
        const int farX = 50, farZ = 50, farRadius = 4;
        for (int dz = -farRadius; dz <= farRadius; dz++)
        {
            for (int dx = -farRadius; dx <= farRadius; dx++)
            {
                if (dx * dx + dz * dz <= farRadius * farRadius)
                    cleanable.Add(CellIdx(farX + dx, farZ + dz));
            }
        }

        // One cleaner's 3x3 halo around the blob's center.
        for (int dz = -PollutionCleanSpacingRules.SpacingHaloHalfWidth;
             dz <= PollutionCleanSpacingRules.SpacingHaloHalfWidth; dz++)
        {
            for (int dx = -PollutionCleanSpacingRules.SpacingHaloHalfWidth;
                 dx <= PollutionCleanSpacingRules.SpacingHaloHalfWidth; dx++)
            {
                halo[CellIdx(blobX + dx, blobZ + dz)] = true;
            }
        }

        owner[CellIdx(blobX, blobZ)] = 1;

        int componentCount = PollutionCleanSpacingRules.LabelSpacingClusters(
            width, height, cleanable, owner, halo, componentIds,
            labeled, counts, outside, stack);

        Equal(2, componentCount, "Compact blob and distant pocket label as two clusters");
        Equal(cleanable.Count, labeled.Count, "Every cleanable cell is labeled");

        int blobId = componentIds[CellIdx(blobX, blobZ)];
        int farId = componentIds[CellIdx(farX, farZ)];
        Assert(blobId >= 0 && blobId != farId, "The two clusters get different ids");
        Assert(counts[blobId] > PollutionCleanSpacingRules.SuspendSpacingThreshold,
            "The blob is larger than the spacing threshold");
        Assert(outside[blobId],
            "The blob has unclaimed cells outside the cleaner's 3x3 halo");
        Assert(outside[farId],
            "The distant cluster also has unclaimed cells outside the halo");

        var activeRoots = new List<(int x, int z)> { (blobX, blobZ) };
        Assert(PollutionCleanSpacingRules.IsWithinSpacingHalo(blobX + 1, blobZ + 1, activeRoots),
            "The diagonal corner of the 3x3 halo belongs to the cleaner");
        Assert(!PollutionCleanSpacingRules.IsWithinSpacingHalo(blobX + 2, blobZ, activeRoots),
            "A tile two steps from the cleaner is outside the halo");

        Assert(PollutionCleanSpacingRules.ShouldEnforceSpacing(counts[blobId], outside[blobId]),
            "A large cluster still enforces the small halo around active cleaners");
        Assert(!PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: false,
            isWithinSpacingHalo: true,
            clusterCellCount: counts[blobId],
            anyUnclaimedOutsideSpacingHalo: outside[blobId]),
            "A halo tile next to the cleaner stays deferred");
        Assert(PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: false,
            isWithinSpacingHalo: false,
            clusterCellCount: counts[blobId],
            anyUnclaimedOutsideSpacingHalo: outside[blobId]),
            "A tile two steps away is assignable to a second cleaner");
        Assert(counts[blobId] - 9 > PollutionCleanSpacingRules.SuspendSpacingThreshold,
            "The blob still has plenty of work outside the 3x3 halo for other cleaners");
    }
}

Console.WriteLine("All smart-pollution-cleanup assertions passed.");

// --- Automatic pollution cleanup sweep/bounds rules ---
{
    Equal(AutoPollutionCleanupRules.MinSquareSize, AutoPollutionCleanupRules.ClampSquareSize(0),
        "Square size below minimum clamps to 4");
    Equal(AutoPollutionCleanupRules.MinSquareSize, AutoPollutionCleanupRules.ClampSquareSize(3),
        "Square size 3 clamps to 4");
    Equal(16, AutoPollutionCleanupRules.ClampSquareSize(16),
        "Default square size 16 stays 16");
    Equal(AutoPollutionCleanupRules.MaxSquareSize, AutoPollutionCleanupRules.ClampSquareSize(64),
        "Square size above maximum clamps to 32");

    // Map-edge clipping keeps the desired area by widening the unclipped axis
    // (rounded down) instead of leaving a narrow strip.
    {
        const int mapW = 100;
        const int mapH = 100;
        const int size = 25;

        // Height clips to 20 while width stays 25 -> widen to 31 (625 / 20).
        AutoCleanSquare heightClipped = AutoPollutionCleanupRules.GetExpandedSquare(
            new AutoCleanCursor(25, 19), mapW, mapH, size);
        Equal(31, heightClipped.Width, "25x20 clipped square widens to 31 tiles");
        Equal(20, heightClipped.Height, "25x20 clipped square keeps its 20-tile height");
        Equal(620, heightClipped.CellCount, "31x20 preserves the area rounded down");
        Assert(heightClipped.Contains(25, 19), "Widened square still covers its original cells");

        // Width clips to 20 while height stays 25 -> heighten to 31.
        AutoCleanSquare widthClipped = AutoPollutionCleanupRules.GetExpandedSquare(
            new AutoCleanCursor(-5, 25), mapW, mapH, size);
        Equal(20, widthClipped.Width, "20x25 clipped square keeps its 20-tile width");
        Equal(31, widthClipped.Height, "20x25 clipped square heightens to 31 tiles");
        Equal(620, widthClipped.CellCount, "20x31 preserves the area rounded down");

        // Corner clipping widens the shorter side first.
        AutoCleanSquare cornerClipped = AutoPollutionCleanupRules.GetExpandedSquare(
            new AutoCleanCursor(-5, 19), mapW, mapH, size);
        Equal(31, cornerClipped.Width, "20x20 corner square widens to 31 tiles");
        Equal(20, cornerClipped.Height, "20x20 corner square keeps its 20-tile height");

        // Expansion never exceeds the maximum scan buffer width.
        AutoCleanSquare tinyStrip = AutoPollutionCleanupRules.GetExpandedSquare(
            new AutoCleanCursor(-5, 0), mapW, mapH, AutoPollutionCleanupRules.MaxSquareSize);
        Equal(AutoPollutionCleanupRules.MaxSquareSize, tinyStrip.Height,
            "Expansion caps an oversized rectangle at the maximum scan height");
        Assert(tinyStrip.Width <= AutoPollutionCleanupRules.MaxSquareSize
            && tinyStrip.Height <= AutoPollutionCleanupRules.MaxSquareSize,
            "Expanded square stays within the maximum scan buffer");
    }

    // Center-NW start and clockwise outward spiral on a 10x7 rectangular map
    // with clipped west, east, and south edges.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        // centerX = 5, centerZ = 3
        // X tiles: gx=-1 [-3..0 -> 0..0], gx=0 [1..4], gx=1 [5..8], gx=2 [9..12 -> 9..9]
        // Z tiles: gz=-1 [-1..2 -> 0..2], gz=0 [3..6]
        // Spiral order of in-bounds tiles:
        // (0,0) -> (1,0) -> (1,-1) -> (0,-1) -> (-1,-1) -> (-1,0) -> (2,0) -> (2,-1)

        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        Equal(1, cursor.X, "Sweep starts at center-NW tile (x = centerX - size = 1)");
        Equal(6, cursor.TopZ, "Sweep starts at center-NW tile (topZ = centerZ + size - 1 = 6)");
        Equal(8, AutoPollutionCleanupRules.TotalSquareCount(mapW, mapH, size),
            "10x7 map with center-aligned 4x4 squares has 4x2 = 8 clipped squares");

        var expectedSquares = new[]
        {
            new AutoCleanSquare(1, 4, 3, 6), // (0, 0) center-NW 4x4
            new AutoCleanSquare(5, 8, 3, 6), // (1, 0) center-NE 4x4
            new AutoCleanSquare(5, 8, 0, 2), // (1, -1) center-SE clipped south 4x3
            new AutoCleanSquare(1, 4, 0, 2), // (0, -1) center-SW clipped south 4x3
            new AutoCleanSquare(0, 0, 0, 2), // (-1, -1) clipped west & south 1x3
            new AutoCleanSquare(0, 0, 3, 6), // (-1, 0) clipped west 1x4
            new AutoCleanSquare(9, 9, 3, 6), // (2, 0) clipped east 1x4
            new AutoCleanSquare(9, 9, 0, 2)  // (2, -1) clipped east & south 1x3
        };

        var visitCounts = new int[mapW * mapH];
        for (int i = 0; i < expectedSquares.Length; i++)
        {
            Assert(AutoPollutionCleanupRules.IsValidCursor(cursor, mapW, mapH, size),
                $"Cursor {cursor} is valid on step {i}");
            AutoCleanSquare sq = AutoPollutionCleanupRules.GetClippedSquare(cursor, mapW, mapH, size);
            Assert(sq == expectedSquares[i], $"Step {i} square expected {expectedSquares[i]}, got {sq}");

            for (int z = sq.MinZ; z <= sq.MaxZ; z++)
                for (int x = sq.MinX; x <= sq.MaxX; x++)
                    visitCounts[z * mapW + x]++;

            cursor = AutoPollutionCleanupRules.AdvanceCursor(cursor, mapW, mapH, size, out bool wrapped);
            Assert((i == expectedSquares.Length - 1) == wrapped, $"Wrapped flag on step {i}");
        }

        Assert(cursor == AutoPollutionCleanupRules.StartCursor(mapW, mapH, size),
            "After final square, cursor wraps back to center-NW");
        for (int i = 0; i < visitCounts.Length; i++)
            Equal(1, visitCounts[i], $"Cell {i} is covered exactly once across a full sweep");

        Assert(!AutoPollutionCleanupRules.IsValidCursor(new AutoCleanCursor(2, 6), mapW, mapH, size),
            "Misaligned X cursor is rejected");
        Assert(!AutoPollutionCleanupRules.IsValidCursor(new AutoCleanCursor(1, 5), mapW, mapH, size),
            "Misaligned TopZ cursor is rejected");
        Assert(!AutoPollutionCleanupRules.IsValidCursor(new AutoCleanCursor(-7, 6), mapW, mapH, size),
            "Out-of-bounds negative X cursor is rejected");
        Assert(!AutoPollutionCleanupRules.IsValidCursor(new AutoCleanCursor(1, 10), mapW, mapH, size),
            "Out-of-bounds TopZ cursor is rejected");
    }

    // Full 4x4 clockwise spiral on a 16x16 map with size 4.
    {
        const int mapW = 16;
        const int mapH = 16;
        const int size = 4;
        // centerX = 8, centerZ = 8; gx in [-1..2], gz in [-2..1]
        var expectedOrder = new[]
        {
            new AutoCleanSquare(4, 7, 8, 11),   // 1: (0, 0) center-NW
            new AutoCleanSquare(8, 11, 8, 11),  // 2: (1, 0) center-NE
            new AutoCleanSquare(8, 11, 4, 7),   // 3: (1, -1) center-SE
            new AutoCleanSquare(4, 7, 4, 7),    // 4: (0, -1) center-SW
            new AutoCleanSquare(0, 3, 4, 7),    // 5: (-1, -1) W
            new AutoCleanSquare(0, 3, 8, 11),   // 6: (-1, 0) N
            new AutoCleanSquare(0, 3, 12, 15),  // 7: (-1, 1) N (NW corner)
            new AutoCleanSquare(4, 7, 12, 15),  // 8: (0, 1) E
            new AutoCleanSquare(8, 11, 12, 15), // 9: (1, 1) E
            new AutoCleanSquare(12, 15, 12, 15),// 10: (2, 1) E (NE corner)
            new AutoCleanSquare(12, 15, 8, 11), // 11: (2, 0) S
            new AutoCleanSquare(12, 15, 4, 7),  // 12: (2, -1) S
            new AutoCleanSquare(12, 15, 0, 3),  // 13: (2, -2) S (SE corner)
            new AutoCleanSquare(8, 11, 0, 3),   // 14: (1, -2) W
            new AutoCleanSquare(4, 7, 0, 3),    // 15: (0, -2) W
            new AutoCleanSquare(0, 3, 0, 3)     // 16: (-1, -2) W (SW corner)
        };

        Equal(16, AutoPollutionCleanupRules.TotalSquareCount(mapW, mapH, size),
            "16x16 map with 4x4 squares has 16 squares");
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        for (int i = 0; i < expectedOrder.Length; i++)
        {
            AutoCleanSquare sq = AutoPollutionCleanupRules.GetClippedSquare(cursor, mapW, mapH, size);
            Assert(sq == expectedOrder[i], $"16x16 spiral step {i} expected {expectedOrder[i]}, got {sq}");
            cursor = AutoPollutionCleanupRules.AdvanceCursor(cursor, mapW, mapH, size, out bool wrapped);
            Assert((i == expectedOrder.Length - 1) == wrapped, $"16x16 spiral wrapped on step {i}");
        }
        Assert(cursor == AutoPollutionCleanupRules.StartCursor(mapW, mapH, size),
            "16x16 spiral wraps back to center-NW");
    }

    // Empty squares skipped; partial squares collect only currently polluted eligible tiles.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        var polluted = new bool[mapW * mapH];
        // Put two polluted cells in center-SE [5..8, 0..2] (step 2) and one in clipped east [9..9, 3..6] (step 6).
        polluted[2 * mapW + 6] = true;
        polluted[0 * mapW + 8] = true;
        polluted[5 * mapW + 9] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome outcome1 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            AutoPollutionCleanupRules.MaxSearchCellsPerUpdate,
            AutoPollutionCleanupRules.MaxBatchAdditions,
            scanner);

        Assert(outcome1 == AutoCleanSweepOutcome.FoundSquare, "Skips two empty squares and finds center-SE square");
        Equal(2, scanner.Collected.Count, "Collects only the two polluted tiles in the center-SE square");
        Assert(scanner.Collected.Contains((6, 2)) && scanner.Collected.Contains((8, 0)),
            "Collected cells match the polluted cells in the center-SE square");
        Assert(cursor == new AutoCleanCursor(1, 2), "Cursor advances to center-SW square after center-SE square");
        Equal(0, scanned, "Scanned counter resets after finding a nonempty square");

        // Next sweep skips center-SW, clipped-SW, clipped-NW and picks up clipped-NE [9..9, 3..6].
        scanner.Collected.Clear();
        AutoCleanSweepOutcome outcome2 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            AutoPollutionCleanupRules.MaxSearchCellsPerUpdate,
            AutoPollutionCleanupRules.MaxBatchAdditions,
            scanner);

        Assert(outcome2 == AutoCleanSweepOutcome.FoundSquare, "Finds clipped-NE square next");
        Equal(1, scanner.Collected.Count, "Collects only the single polluted tile in clipped-NE square");
        Assert(scanner.Collected.Contains((9, 5)), "Collected cell is (9, 5)");
        Assert(cursor == new AutoCleanCursor(9, 2), "Cursor advances to clipped-SE square");
    }

    // Bounded search defers the next square whole when it does not fit in remaining budget,
    // resumes cleanly on the next update, and reports FullPassEmpty after scanning every square.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        var polluted = new bool[mapW * mapH]; // all clean
        var scanner = new TestAutoCleanScanner(mapW, polluted);

        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        // Budget 32 fits squares 0 (16 cells) and 1 (16 cells), defers square 2 (12 cells) whole.
        AutoCleanSweepOutcome step1 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 32, maxAdditions: 1024, scanner);
        Assert(step1 == AutoCleanSweepOutcome.DeferredByBudget, "Defers square 2 when 0 budget remains");
        Assert(cursor == new AutoCleanCursor(5, 2), "Cursor stays at deferred square 2 (center-SE)");
        Equal(2, scanned, "Two squares counted toward the pass");

        // Next update: budget 32 fits the area-preserving squares 2 (15) and
        // 3 (15), then defers square 4 (3) with 2 cells of budget left.
        AutoCleanSweepOutcome step2 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 32, maxAdditions: 1024, scanner);
        Assert(step2 == AutoCleanSweepOutcome.DeferredByBudget, "Defers square 4 when only 2 cells of budget remain");
        Assert(cursor == new AutoCleanCursor(-3, 2), "Cursor stays at deferred square 4 (clipped-SW)");
        Equal(4, scanned, "Four squares counted toward the pass");

        // Third update has enough budget to finish the remaining area-preserving
        // squares (4 through 7) and completes the full pass.
        AutoCleanSweepOutcome step3 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 64, maxAdditions: 1024, scanner);
        Assert(step3 == AutoCleanSweepOutcome.FullPassEmpty, "Reports FullPassEmpty after all 8 squares");
        Assert(cursor == AutoPollutionCleanupRules.StartCursor(mapW, mapH, size), "Cursor wrapped back to center-NW");
        Equal(0, scanned, "Scanned counter resets after full empty pass");
    }

    // Wraparound picks up new pollution behind the cursor before declaring a full pass empty.
    {
        const int mapW = 8;
        const int mapH = 8;
        const int size = 4;
        var polluted = new bool[mapW * mapH];
        // Cursor is at center-SW square (0, 3) (last square of 2x2), pollution appears behind it in center-NW (0, 7).
        polluted[7 * mapW + 1] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = new AutoCleanCursor(0, 3);
        int scanned = 0;

        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 64, maxAdditions: 1024, scanner);

        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Wraps around to find pollution behind cursor");
        Equal(1, scanner.Collected.Count, "Finds the polluted tile in center-NW square after wrapping");
        Assert(scanner.Collected.Contains((1, 7)), "Collected cell is (1, 7)");
        Assert(cursor == new AutoCleanCursor(4, 7), "Cursor advances past center-NW square to center-NE square");
    }

    // Radial grove exclusions filter candidate cells and charge exclusion work to the budget.
    {
        const int mapW = 12;
        const int mapH = 4;
        const int size = 4;
        // centerX = 6, centerZ = 2 -> tiles:
        // (0,0) [2..5, 2..3], (1,0) [6..9, 2..3], (1,-1) [6..9, 0..1], (0,-1) [2..5, 0..1], ...
        var polluted = new bool[mapW * mapH];
        polluted[2 * mapW + 3] = true; // inside tree radius in start square (0,0) [2..5, 2..3]
        polluted[1 * mapW + 8] = true; // outside tree radius in square (1,-1) [6..9, 0..1]

        var offsets = new List<(int dx, int dz)>
        {
            (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)
        };
        var scratch = new bool[size * size];

        // Verify AABB intersection helper
        AutoCleanSquare sq0 = new AutoCleanSquare(2, 5, 2, 3);
        AutoCleanSquare sq2 = new AutoCleanSquare(6, 9, 0, 1);
        Assert(AutoPollutionCleanupRules.SquareIntersectsBounds(sq0, 3, 2, 1),
            "Tree at (3,2) radius 1 intersects square 0");
        Assert(!AutoPollutionCleanupRules.SquareIntersectsBounds(sq2, 3, 2, 1),
            "Tree at (3,2) radius 1 does not intersect square 2");

        var scanner = new TestAutoCleanScanner(
            mapW,
            polluted,
            prepare: sq =>
            {
                Array.Clear(scratch, 0, sq.CellCount);
                if (!AutoPollutionCleanupRules.SquareIntersectsBounds(sq, 3, 2, 1))
                    return 0;
                return AutoPollutionCleanupRules.MarkRadialExclusionsInSquare(scratch, sq, 3, 2, offsets);
            },
            isExcluded: localIndex => scratch[localIndex]);

        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        // Budget 26: square 0 uses 16 + 5 (exclusion) = 21, leaving 5 < 16 -> defers square 1!
        AutoCleanSweepOutcome step1 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 26, maxAdditions: 1024, scanner);
        Assert(step1 == AutoCleanSweepOutcome.DeferredByBudget,
            "Exclusion work cost reduces remaining budget and defers square 1");
        Assert(cursor == new AutoCleanCursor(6, 5), "Square 0 was excluded and cursor advanced to square 1");
        Equal(0, scanner.Collected.Count, "Excluded polluted cell in square 0 was not collected");

        // Next update scans square 1 (empty) and finds square 2's unexcluded cell.
        AutoCleanSweepOutcome step2 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 40, maxAdditions: 1024, scanner);
        Assert(step2 == AutoCleanSweepOutcome.FoundSquare, "Finds unexcluded polluted cell in square 2");
        Equal(1, scanner.Collected.Count, "Collects cell (8, 1)");
        Assert(scanner.Collected.Contains((8, 1)), "Collected cell matches (8, 1)");
    }

    // ValidateOwnedIndices removes out-of-bounds and duplicate indices.
    {
        var owned = new List<int> { -1, 5, 10, 5, 100, 0, 99, 10 };
        AutoPollutionCleanupRules.ValidateOwnedIndices(owned, 100);
        Equal(4, owned.Count, "Keeps only unique in-bounds indices");
        Equal(5, owned[0], "First valid index preserved");
        Equal(10, owned[1], "Second valid index preserved");
        Equal(0, owned[2], "Zero index preserved");
        Equal(99, owned[3], "Max valid index preserved");
    }

    // GroupConnectedPockets groups 4-connected hidden cells and picks one deterministic representative per pocket.
    {
        const int mapW = 10;
        const int mapH = 10;
        var reps = new List<int>();

        // Empty input produces no representatives.
        AutoPollutionCleanupRules.GroupConnectedPockets(new List<int>(), mapW, mapH, reps);
        Equal(0, reps.Count, "Empty input yields zero pockets");

        // Pocket A: (2, 3) and (3, 3) (4-connected).
        // Pocket B: (4, 4) (diagonally adjacent to (3, 3), so separate pocket).
        // Pocket C: (8, 8) with duplicate and out-of-bounds noise.
        var input = new List<int>
        {
            3 * mapW + 3,
            3 * mapW + 2,
            4 * mapW + 4,
            8 * mapW + 8,
            8 * mapW + 8,
            -5,
            999
        };
        AutoPollutionCleanupRules.GroupConnectedPockets(input, mapW, mapH, reps);
        Equal(3, reps.Count, "Finds three distinct 4-connected pockets");
        Equal(3 * mapW + 2, reps[0], "Pocket A representative is min index (2, 3)");
        Equal(4 * mapW + 4, reps[1], "Pocket B representative is (4, 4)");
        Equal(8 * mapW + 8, reps[2], "Pocket C representative is (8, 8)");
    }

    // One to three fogged cells are a small pocket and are removed. Four or more
    // in the fogged neighborhood are kept so the player can be shown the pocket.
    {
        Assert(AutoPollutionCleanupRules.IsSmallFoggedPollutionPocket(0), "No fogged cells is small");
        Assert(AutoPollutionCleanupRules.IsSmallFoggedPollutionPocket(1), "One fogged cell is removed");
        Assert(AutoPollutionCleanupRules.IsSmallFoggedPollutionPocket(3), "Three fogged cells are removed");
        Assert(!AutoPollutionCleanupRules.IsSmallFoggedPollutionPocket(4), "Four fogged cells are kept");
    }

    // StepSweep stops with FoundHiddenOnlySquare when the scanner kept a fog pocket.
    // The map component clears one to three fogged cells before it reports any,
    // so this scanner stands in for a pocket large enough to keep.
    {
        const int mapW = 16;
        const int mapH = 4;
        const int size = 4;
        bool[] polluted = new bool[mapW * mapH];
        bool[] fogged = new bool[mapW * mapH];
        // Square 0 is centered at x=4..7 but its clipped height (2) widens it
        // to x=2..9. Only the fogged polluted cell at (5, 2) is inside it.
        polluted[2 * mapW + 5] = true;
        fogged[2 * mapW + 5] = true;
        // Square 1 (x=8..11): unfogged polluted cell at (10, 2), outside the
        // widened square 0.
        polluted[2 * mapW + 10] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted, fogged: fogged);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 64, maxAdditions: 1024, scanner);
        Assert(outcome == AutoCleanSweepOutcome.FoundHiddenOnlySquare,
            "Stops on hidden-only square instead of skipping past it");
        Equal(0, scanner.Collected.Count, "Does not collect fogged cell into unfogged batch");
        Equal(1, scanner.HiddenInCurrentSquare.Count, "Records the hidden cell in square 0");
        Assert(scanner.HiddenInCurrentSquare.Contains((5, 2)), "Hidden cell is (5, 2)");
        Assert(cursor == new AutoCleanCursor(8, 5), "Advances cursor to square 1 for after hidden pocket clears");
    }

    // SpiralRank strictly increases along the clockwise spiral traversal and
    // IsCellBeforeCursor partitions every cell on the map into already-cleaned
    // vs current-or-later squares (including clipped edge squares).
    {
        const int mapW = 13;
        const int mapH = 11;
        const int size = 4;
        int totalSquares = AutoPollutionCleanupRules.TotalSquareCount(mapW, mapH, size);
        var visited = new HashSet<(int x, int z)>();
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);

        for (int step = 0; step < totalSquares; step++)
        {
            for (int z = 0; z < mapH; z++)
            {
                for (int x = 0; x < mapW; x++)
                {
                    bool expectedBefore = visited.Contains((x, z));
                    bool actualBefore = AutoPollutionCleanupRules.IsCellBeforeCursor(
                        x, z, cursor, mapW, mapH, size);
                    Assert(expectedBefore == actualBefore,
                        $"IsCellBeforeCursor({x}, {z}) at step {step}");
                }
            }

            AutoCleanSquare sq = AutoPollutionCleanupRules.GetClippedSquare(cursor, mapW, mapH, size);
            for (int z = sq.MinZ; z <= sq.MaxZ; z++)
                for (int x = sq.MinX; x <= sq.MaxX; x++)
                    visited.Add((x, z));

            cursor = AutoPollutionCleanupRules.AdvanceCursor(cursor, mapW, mapH, size, out bool wrapped);
            Assert((step == totalSquares - 1) == wrapped, $"Wrapped at final step {step}");
        }

        // Out-of-bounds cells and invalid cursors return false.
        AutoCleanCursor second = AutoPollutionCleanupRules.AdvanceCursor(
            AutoPollutionCleanupRules.StartCursor(mapW, mapH, size), mapW, mapH, size, out _);
        Assert(!AutoPollutionCleanupRules.IsCellBeforeCursor(-1, 0, second, mapW, mapH, size),
            "Out-of-bounds negative X is not before cursor");
        Assert(!AutoPollutionCleanupRules.IsCellBeforeCursor(mapW, 0, second, mapW, mapH, size),
            "Out-of-bounds X >= mapWidth is not before cursor");
        Assert(!AutoPollutionCleanupRules.IsCellBeforeCursor(0, -1, second, mapW, mapH, size),
            "Out-of-bounds negative Z is not before cursor");
        Assert(!AutoPollutionCleanupRules.IsCellBeforeCursor(0, mapH, second, mapW, mapH, size),
            "Out-of-bounds Z >= mapHeight is not before cursor");
        Assert(!AutoPollutionCleanupRules.IsCellBeforeCursor(5, 5, new AutoCleanCursor(1, 1), mapW, mapH, size),
            "Invalid cursor returns false");

        // Verify SpiralRank against direct clockwise rings 0..3.
        Equal(0, AutoPollutionCleanupRules.SpiralRank(0, 0), "SpiralRank(0, 0)");
        Equal(1, AutoPollutionCleanupRules.SpiralRank(1, 0), "SpiralRank(1, 0)");
        Equal(2, AutoPollutionCleanupRules.SpiralRank(1, -1), "SpiralRank(1, -1)");
        Equal(3, AutoPollutionCleanupRules.SpiralRank(0, -1), "SpiralRank(0, -1)");
        Equal(4, AutoPollutionCleanupRules.SpiralRank(-1, -1), "SpiralRank(-1, -1)");
        Equal(5, AutoPollutionCleanupRules.SpiralRank(-1, 0), "SpiralRank(-1, 0)");
        Equal(6, AutoPollutionCleanupRules.SpiralRank(-1, 1), "SpiralRank(-1, 1)");
        Equal(7, AutoPollutionCleanupRules.SpiralRank(0, 1), "SpiralRank(0, 1)");
        Equal(8, AutoPollutionCleanupRules.SpiralRank(1, 1), "SpiralRank(1, 1)");
        Equal(9, AutoPollutionCleanupRules.SpiralRank(2, 1), "SpiralRank(2, 1)");
        Equal(24, AutoPollutionCleanupRules.SpiralRank(2, 2), "SpiralRank(2, 2)");
        Equal(25, AutoPollutionCleanupRules.SpiralRank(3, 2), "SpiralRank(3, 2)");
    }

    // Restarting cursor to StartCursor when pollution appears before cursor causes
    // the next sweep to clean the inner square before resuming outward.
    {
        const int mapW = 16;
        const int mapH = 16;
        const int size = 4;
        bool[] polluted = new bool[mapW * mapH];
        // Center-NW square (0,0) is x=4..7, z=8..11.
        // Center-NE square (1,0) is x=8..11, z=8..11.
        // Outer square (1,-1) is x=8..11, z=4..7.
        polluted[9 * mapW + 5] = true; // in (0,0)
        polluted[5 * mapW + 9] = true; // in (1,-1)

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        // Batch 1 cleans (0,0), advancing cursor to (1,0).
        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 256, maxAdditions: 1024, scanner);
        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "First batch finds center-NW square");
        polluted[9 * mapW + 5] = false;
        scanner.Collected.Clear();

        // Batch 2 skips clean (1,0) and cleans (1,-1), advancing cursor to (0,-1).
        outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 256, maxAdditions: 1024, scanner);
        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Second batch finds (1,-1)");
        polluted[5 * mapW + 9] = false;
        scanner.Collected.Clear();

        // Now add pollution in (1,0) (already passed) and in (0,-1) (at cursor).
        polluted[9 * mapW + 9] = true; // in (1,0) - before cursor
        polluted[5 * mapW + 5] = true; // in (0,-1) - at cursor
        Assert(AutoPollutionCleanupRules.IsCellBeforeCursor(9, 9, cursor, mapW, mapH, size),
            "Re-polluted cell in (1,0) is before cursor at (0,-1)");
        Assert(!AutoPollutionCleanupRules.IsCellBeforeCursor(5, 5, cursor, mapW, mapH, size),
            "Polluted cell at cursor (0,-1) is not before cursor");

        // Restarting cursor to StartCursor picks up (1,0) next.
        cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        scanned = 0;
        outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 256, maxAdditions: 1024, scanner);
        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Restarted sweep finds re-polluted inner square");
        Assert(scanner.Collected.Contains((9, 9)), "Cleans re-polluted inner cell (9, 9) first");
        Assert(!scanner.Collected.Contains((5, 5)), "Defers outer square (0,-1) until inner square is clean");
    }

    // 10. ComputeTargetPollutedCells and ClampMinCellsPerCleaner
    {
        Equal(0, AutoPollutionCleanupRules.ClampMinCellsPerCleaner(-5), "ClampMinCellsPerCleaner clamps below min");
        Equal(36, AutoPollutionCleanupRules.ClampMinCellsPerCleaner(100), "ClampMinCellsPerCleaner clamps above max");
        Equal(12, AutoPollutionCleanupRules.ClampMinCellsPerCleaner(12), "ClampMinCellsPerCleaner keeps in-range value");

        Equal(1, AutoPollutionCleanupRules.ComputeTargetPollutedCells(0, 6), "Zero cleaners falls back to 1 cell");
        Equal(1, AutoPollutionCleanupRules.ComputeTargetPollutedCells(8, 0), "Zero cells/cleaner uses legacy 1-cell mode");
        Equal(48, AutoPollutionCleanupRules.ComputeTargetPollutedCells(8, 6), "8 cleaners * 6 cells = 48 target cells");
        Equal(1024, AutoPollutionCleanupRules.ComputeTargetPollutedCells(500, 6, 1024), "Target caps at maxBatchAdditions");
        Equal(0, AutoPollutionCleanupRules.ComputeTargetPollutedCells(8, 6, 0), "Zero maxBatchAdditions returns 0");

        Assert(AutoPollutionCleanupRules.ShouldAllowSolidSquareDuringTopUp(0), "0 remaining allows solid top-up square");
        Assert(AutoPollutionCleanupRules.ShouldAllowSolidSquareDuringTopUp(1), "1 remaining allows solid top-up square");
        Assert(AutoPollutionCleanupRules.ShouldAllowSolidSquareDuringTopUp(4), "4 remaining allows solid top-up square");
        Assert(!AutoPollutionCleanupRules.ShouldAllowSolidSquareDuringTopUp(5), "5 remaining blocks solid top-up square");
        Assert(!AutoPollutionCleanupRules.ShouldAllowSolidSquareDuringTopUp(6), "6 remaining blocks solid top-up square");
    }

    // 11. Multi-square scattered accumulation up to minTargetCells
    {
        // 16x16 map with size 8 => 4 squares:
        // (0,0): [0..7, 8..15], (1,0): [8..15, 8..15], (1,-1): [8..15, 0..7], (0,-1): [0..7, 0..7]
        int mapW = 16, mapH = 16, size = 8;
        bool[] polluted = new bool[mapW * mapH];
        // Put 2 scattered cells in each of the first 3 squares (no 6-in-a-row)
        polluted[10 * mapW + 1] = true;
        polluted[12 * mapW + 3] = true;
        polluted[10 * mapW + 9] = true;
        polluted[12 * mapW + 11] = true;
        polluted[2 * mapW + 9] = true;
        polluted[4 * mapW + 11] = true;
        // And 2 in the 4th square
        polluted[2 * mapW + 1] = true;
        polluted[4 * mapW + 3] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 4096, maxAdditions: 1024, scanner,
            minTargetCells: 6, solidRunThreshold: 6, allowSolidSquare: true);
        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Accumulates across 3 sparse squares to reach 6 cells");
        Equal(6, scanner.Collected.Count, "Collects all 6 cells from first 3 scattered squares");
        Assert(!scanner.Collected.Contains((1, 2)), "Stops once minTargetCells is reached without taking 4th square");
        Assert(cursor == new AutoCleanCursor(0, 7), "Cursor rests at 4th square (0,-1)");
    }

    // 12. Solid horizontal row (6/6) stops scattered expansion and preserves cursor
    {
        int mapW = 16, mapH = 16, size = 8;
        bool[] polluted = new bool[mapW * mapH];
        // Square 0 (0,0): 2 scattered cells
        polluted[10 * mapW + 1] = true;
        polluted[12 * mapW + 4] = true;
        // Square 1 (1,0): solid horizontal row of 6/6 at z=10, x=8..13
        for (int x = 8; x < 14; x++)
            polluted[10 * mapW + x] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome outcome1 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 4096, maxAdditions: 1024, scanner,
            minTargetCells: 18, solidRunThreshold: 6, allowSolidSquare: true);
        Assert(outcome1 == AutoCleanSweepOutcome.FoundSquare, "Returns scattered cells collected before solid row");
        Equal(2, scanner.Collected.Count, "Discards solid-row square and returns only the 2 scattered cells");
        Assert(cursor == new AutoCleanCursor(8, 15), "Cursor remains on solid-row square (1,0) for next pass");

        // Next fresh pass starts at solid square (1,0) with totalCollected==0 => collects that 1 solid square and stops
        scanner.Collected.Clear();
        // Also put scattered cells in Square 2 (1,-1) to prove it stops after the 1 solid square
        polluted[2 * mapW + 9] = true;
        AutoCleanSweepOutcome outcome2 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 4096, maxAdditions: 1024, scanner,
            minTargetCells: 18, solidRunThreshold: 6, allowSolidSquare: true);
        Assert(outcome2 == AutoCleanSweepOutcome.FoundSquare, "Fresh pass collects the single solid square");
        Equal(6, scanner.Collected.Count, "Collects only the 6 cells of the solid square even though minTargetCells is 18");
        Assert(!scanner.Collected.Contains((9, 2)), "Does not expand past a solid square");
        Assert(cursor == new AutoCleanCursor(8, 7), "Cursor advances past solid square to (1,-1)");
    }

    // 13. Solid vertical column (6/6) stops scattered expansion and top-up mode
    {
        int mapW = 16, mapH = 16, size = 8;
        bool[] polluted = new bool[mapW * mapH];
        // Square 0 (0,0): 2 scattered cells
        polluted[9 * mapW + 1] = true;
        polluted[14 * mapW + 5] = true;
        // Square 1 (1,0): solid vertical column of 6/6 at x=9, z=9..14
        for (int z = 9; z < 15; z++)
            polluted[z * mapW + 9] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome outcome1 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 4096, maxAdditions: 1024, scanner,
            minTargetCells: 24, solidRunThreshold: 6, allowSolidSquare: true);
        Assert(outcome1 == AutoCleanSweepOutcome.FoundSquare, "Stops before solid vertical column");
        Equal(2, scanner.Collected.Count, "Only scattered cells from Square 0 are committed");
        Assert(cursor == new AutoCleanCursor(8, 15), "Cursor remains on solid-column square (1,0)");

        // Top-up mode (allowSolidSquare: false) hitting the solid square directly returns HitSolidBoundary
        scanner.Collected.Clear();
        AutoCleanSweepOutcome outcome2 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 4096, maxAdditions: 1024, scanner,
            minTargetCells: 12, solidRunThreshold: 6, allowSolidSquare: false);
        Assert(outcome2 == AutoCleanSweepOutcome.HitSolidBoundary, "Top-up mode refuses solid square and returns HitSolidBoundary");
        Equal(0, scanner.Collected.Count, "No cells collected when top-up hits solid boundary");
        Assert(cursor == new AutoCleanCursor(8, 15), "Cursor stays at solid square after HitSolidBoundary");
    }

    // 14. Full-pass wrap with fewer scattered cells than minTargetCells does not double-collect
    {
        int mapW = 16, mapH = 16, size = 8;
        bool[] polluted = new bool[mapW * mapH];
        polluted[10 * mapW + 1] = true;
        polluted[2 * mapW + 10] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 4096, maxAdditions: 1024, scanner,
            minTargetCells: 24, solidRunThreshold: 6, allowSolidSquare: true);
        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Returns FoundSquare after full pass with fewer than minTargetCells");
        Equal(2, scanner.Collected.Count, "Each scattered cell is collected exactly once without wrapping/duplicating");
    }

    // 15. Budget exhaustion after partial scattered collection returns FoundSquare
    {
        int mapW = 16, mapH = 16, size = 8;
        bool[] polluted = new bool[mapW * mapH];
        polluted[10 * mapW + 1] = true; // Square 0 (64 cells)
        polluted[10 * mapW + 9] = true; // Square 1 (64 cells)

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        // Budget of 64 allows Square 0 (1 cell) but not Square 1
        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 64, maxAdditions: 1024, scanner,
            minTargetCells: 12, solidRunThreshold: 6, allowSolidSquare: true);
        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Returns partial scattered batch when budget runs out mid-sweep");
        Equal(1, scanner.Collected.Count, "Commits the cell collected before budget ran out");
        Assert(cursor == new AutoCleanCursor(8, 15), "Cursor advances to Square 1 for the next update");
    }

    // 16. Widened squares overlap. Cells committed earlier in the sweep stay out of
    // later totals, so the batch still fills with distinct cells.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        bool[] polluted = new bool[mapW * mapH];
        // Center-SE widens to x=5..9, z=0..2 and commits the shared column plus (8,0).
        polluted[2 * mapW + 5] = true;
        polluted[1 * mapW + 5] = true;
        polluted[0 * mapW + 5] = true;
        polluted[0 * mapW + 8] = true;
        // The following center-SW square widens onto that same column.
        // Three further cells sit on the later west strip, x=0, z=3..5.
        polluted[5 * mapW + 0] = true;
        polluted[4 * mapW + 0] = true;
        polluted[3 * mapW + 0] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 4096, maxAdditions: 7, scanner,
            minTargetCells: 7, solidRunThreshold: 6, allowSolidSquare: true);
        Assert(outcome == AutoCleanSweepOutcome.FoundSquare,
            "Reaches the batch target after skipping overlap cells");
        Equal(7, scanner.Collected.Count, "Batch total counts each widened-square cell once");
        var seen = new HashSet<(int x, int z)>();
        for (int i = 0; i < scanner.Collected.Count; i++)
            Assert(seen.Add(scanner.Collected[i]), "Committed overlap cells are not staged twice");
        Assert(scanner.Collected.Contains((5, 2)) && scanner.Collected.Contains((5, 1))
            && scanner.Collected.Contains((5, 0)) && scanner.Collected.Contains((8, 0)),
            "Keeps the cells committed from the widened center-SE square");
        Assert(scanner.Collected.Contains((0, 5)) && scanner.Collected.Contains((0, 4))
            && scanner.Collected.Contains((0, 3)),
            "Fills the remaining target from the later west strip");
    }

    // A kept fog pocket after visible cells still commits its hidden records
    // and ends the sweep, so a later unfogged square is left for the next pass.
    // A pocket of one to three fogged cells never reaches this branch.
    {
        int mapW = 16, mapH = 16, size = 8;
        bool[] polluted = new bool[mapW * mapH];
        bool[] fogged = new bool[mapW * mapH];
        // Square 0 (0,0): one unfogged cell.
        polluted[10 * mapW + 1] = true;
        // Square 1 (1,0): fog only.
        polluted[10 * mapW + 9] = true;
        fogged[10 * mapW + 9] = true;
        // Square 2 (1,-1): unfogged cell that must stay out of this batch.
        polluted[2 * mapW + 9] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted, fogged: fogged);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            searchBudget: 4096, maxAdditions: 1024, scanner,
            minTargetCells: 18, solidRunThreshold: 6, allowSolidSquare: true);
        Assert(outcome == AutoCleanSweepOutcome.FoundSquare,
            "Keeps the visible batch when a later square is fog-only");
        Equal(1, scanner.Collected.Count, "Commits the visible cell from square 0");
        Assert(scanner.Collected.Contains((1, 10)), "Visible cell is (1, 10)");
        Equal(1, scanner.HiddenInCurrentSquare.Count, "Commits the fog-only square's hidden cell");
        Assert(scanner.HiddenInCurrentSquare.Contains((9, 10)), "Hidden cell is (9, 10)");
        Assert(!scanner.Collected.Contains((9, 2)), "Does not take the unfogged square after the fog-only square");
        Assert(cursor == new AutoCleanCursor(8, 7), "Cursor rests on the square after the fog-only square");
    }
}

Console.WriteLine("All auto-pollution-cleanup assertions passed.");

FertilizerPipelineTests.Run();
PoluxTeamworkRulesTests.Run();
SaturationStormRulesTests.Run();
PollutionHudCycleRulesTests.Run();
EcoQuestRulesTests.Run();
PoluxPlantSeedRulesTests.Run();

sealed class TestAutoCleanScanner : IAutoCleanSquareScanner
{
    private readonly int mapWidth;
    private readonly bool[] polluted;
    private readonly bool[] fogged;
    private readonly Func<AutoCleanSquare, int> prepare;
    private readonly Func<int, bool> isExcluded;

    private readonly List<(int x, int z)> stagedCells = new List<(int x, int z)>();
    private readonly List<(int x, int z)> stagedHidden = new List<(int x, int z)>();

    public readonly List<(int x, int z)> Collected = new List<(int x, int z)>();
    public readonly List<(int x, int z)> HiddenInCurrentSquare = new List<(int x, int z)>();

    public TestAutoCleanScanner(
        int mapWidth,
        bool[] polluted,
        Func<AutoCleanSquare, int> prepare = null,
        Func<int, bool> isExcluded = null,
        bool[] fogged = null)
    {
        this.mapWidth = mapWidth;
        this.polluted = polluted;
        this.fogged = fogged;
        this.prepare = prepare;
        this.isExcluded = isExcluded;
    }

    public int PrepareSquare(AutoCleanSquare square)
    {
        stagedCells.Clear();
        stagedHidden.Clear();
        HiddenInCurrentSquare.Clear();
        return prepare != null ? prepare(square) : 0;
    }

    public bool IsCellEligible(int x, int z, int localIndex)
    {
        if (isExcluded != null && isExcluded(localIndex))
            return false;
        int idx = z * mapWidth + x;
        if (!polluted[idx])
            return false;
        if (fogged != null && fogged[idx])
        {
            stagedHidden.Add((x, z));
            return false;
        }
        return true;
    }

    public void CollectCell(int x, int z) => stagedCells.Add((x, z));

    public void CommitSquare()
    {
        if (stagedCells.Count > 0)
        {
            Collected.AddRange(stagedCells);
            stagedCells.Clear();
        }
        if (stagedHidden.Count > 0)
        {
            HiddenInCurrentSquare.AddRange(stagedHidden);
            stagedHidden.Clear();
        }
    }

    public void DiscardSquare()
    {
        stagedCells.Clear();
        stagedHidden.Clear();
    }

    public bool HasHiddenCellsInCurrentSquare() => stagedHidden.Count > 0;
}

struct TestFertilizerSource : IFertilizerCellSource
{
    private readonly string[,] terrain;
    private readonly bool[,] blocked;
    private readonly List<(int, int)> struck;
    public int InspectCalls;

    public TestFertilizerSource(string[,] terrain, bool[,] blocked, List<(int, int)> struck)
    {
        this.terrain = terrain;
        this.blocked = blocked;
        this.struck = struck;
        InspectCalls = 0;
    }

    public bool InspectCell(int idx, int x, int z, out bool canImprove, out int bandPenalty)
    {
        InspectCalls++;
        if (blocked[x, z])
        {
            canImprove = false;
            bandPenalty = 0;
            return false;
        }
        string def = terrain[x, z];
        if (FertilizerTerrainRules.IsImproved(def))
        {
            canImprove = false;
            bandPenalty = 0;
            return true;
        }
        canImprove = true;
        bandPenalty = FertilizerTerrainRules.BandPenalty(
            FertilizerTerrainRules.TargetDefNameFor(def, null));
        return true;
    }

    public bool CanImprove(int idx, int x, int z, out int bandPenalty)
    {
        InspectCell(idx, x, z, out bool canImprove, out bandPenalty);
        return canImprove;
    }

    public double NoiseVariation(int x, int z) => ((x * 37 + z * 17) & 255) / 255.0;

    public void ApplyStrike(int idx, int x, int z) => struck.Add((x, z));
}
