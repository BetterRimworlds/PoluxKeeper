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

// 5. Destination validation & loop prevention
Assert(ImperialEligibility.CanAssignDestination(1, 2, true, true, false), "Valid player receiving hub accepted");
Assert(!ImperialEligibility.CanAssignDestination(1, 1, true, true, false), "Origin settlement rejected");
Assert(!ImperialEligibility.CanAssignDestination(1, 2, false, true, false), "Non-player settlement rejected");
Assert(!ImperialEligibility.CanAssignDestination(1, 2, true, false, false), "Settlement without commissioned beacon rejected");
Assert(!ImperialEligibility.CanAssignDestination(1, 2, true, true, true), "Settlement with dispatch terminal rejected (no loops)");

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

    // Grid squares tile the map. The first square is centered on the map center,
    // and each later square shares an edge with the grid instead of shifting.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        // center = (5, 3), origin = (3, 1)
        // gx in [-1, 1], gz in [-1, 1]
        var expectedSquares = new[]
        {
            new AutoCleanSquare(3, 6, 1, 4), // (0, 0) center
            new AutoCleanSquare(7, 9, 1, 4), // (1, 0) east
            new AutoCleanSquare(7, 9, 0, 0), // (1, -1) south-east
            new AutoCleanSquare(3, 6, 0, 0), // (0, -1) south
            new AutoCleanSquare(0, 2, 0, 0), // (-1, -1) south-west
            new AutoCleanSquare(0, 2, 1, 4), // (-1, 0) west
            new AutoCleanSquare(0, 2, 5, 6), // (-1, 1) north-west
            new AutoCleanSquare(3, 6, 5, 6), // (0, 1) north
            new AutoCleanSquare(7, 9, 5, 6)  // (1, 1) north-east
        };

        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        Equal(3, cursor.X, "Sweep starts at the center square's west edge");
        Equal(4, cursor.TopZ, "Sweep starts at the center square's north edge");
        Equal(9, AutoPollutionCleanupRules.TotalSquareCount(mapW, mapH, size),
            "10x7 map with a centered 4x4 grid has 9 squares");

        var visitCounts = new int[mapW * mapH];
        for (int i = 0; i < expectedSquares.Length; i++)
        {
            Assert(AutoPollutionCleanupRules.IsValidCursor(cursor, mapW, mapH, size),
                $"Cursor {cursor} is valid on step {i}");
            AutoCleanSquare sq = AutoPollutionCleanupRules.GetClippedSquare(cursor, mapW, mapH, size);
            Assert(sq == expectedSquares[i], $"Step {i} square expected {expectedSquares[i]}, got {sq}");
            if (i > 0)
            {
                AutoCleanSquare prev = expectedSquares[i - 1];
                bool sharesEdge =
                    (sq.MinX == prev.MaxX + 1 || prev.MinX == sq.MaxX + 1 || sq.MinX == prev.MinX)
                    && (sq.MinZ == prev.MaxZ + 1 || prev.MinZ == sq.MaxZ + 1 || sq.MinZ == prev.MinZ);
                Assert(sharesEdge, $"Step {i} stays on the grid next to {prev}, got {sq}");
            }

            for (int z = sq.MinZ; z <= sq.MaxZ; z++)
                for (int x = sq.MinX; x <= sq.MaxX; x++)
                    visitCounts[z * mapW + x]++;

            cursor = AutoPollutionCleanupRules.AdvanceCursor(cursor, mapW, mapH, size, out bool wrapped);
            Assert((i == expectedSquares.Length - 1) == wrapped, $"Wrapped flag on step {i}");
        }

        Assert(cursor == AutoPollutionCleanupRules.StartCursor(mapW, mapH, size),
            "After the final square, the cursor returns to the center square");
        for (int i = 0; i < visitCounts.Length; i++)
            Equal(1, visitCounts[i], $"Cell {i} is covered exactly once");
        Assert(expectedSquares[0].Contains(5, 3), "Center square contains the map center cell");
        Equal(expectedSquares[0].MaxX + 1, expectedSquares[1].MinX,
            "Center square and the east square share an edge");

        Assert(!AutoPollutionCleanupRules.IsValidCursor(new AutoCleanCursor(4, 4), mapW, mapH, size),
            "A cursor shifted off the grid is rejected");
        Assert(!AutoPollutionCleanupRules.IsValidCursor(new AutoCleanCursor(0, 0), mapW, mapH, size),
            "A per-cell search offset is not a grid cursor");
    }

    // 16x16 size 4: 5 by 5 squares, center square contains (8, 8).
    {
        const int mapW = 16;
        const int mapH = 16;
        const int size = 4;
        Equal(25, AutoPollutionCleanupRules.TotalSquareCount(mapW, mapH, size),
            "16x16 map with a centered 4x4 grid has 25 squares");
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        AutoCleanSquare center = AutoPollutionCleanupRules.GetClippedSquare(cursor, mapW, mapH, size);
        Assert(center == new AutoCleanSquare(6, 9, 6, 9), "Center square is [6..9, 6..9]");
        Assert(center.Contains(8, 8), "Center square contains (8, 8)");
        cursor = AutoPollutionCleanupRules.AdvanceCursor(cursor, mapW, mapH, size, out bool wrapped);
        Assert(!wrapped, "The second square does not wrap");
        AutoCleanSquare east = AutoPollutionCleanupRules.GetClippedSquare(cursor, mapW, mapH, size);
        Assert(east == new AutoCleanSquare(10, 13, 6, 9), "East square is [10..13, 6..9]");
        Equal(center.MaxX + 1, east.MinX, "East square starts on the next column");
    }

    // One polluted cell in the center square designates that grid square, then the cursor steps east.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        var polluted = new bool[mapW * mapH];
        polluted[3 * mapW + 5] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;
        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size,
            AutoPollutionCleanupRules.MaxSearchCellsPerUpdate,
            AutoPollutionCleanupRules.MaxBatchAdditions,
            scanner);

        Assert(outcome == AutoCleanSweepOutcome.FoundSquare,
            "One polluted center cell creates the center square");
        Equal(1, scanner.Collected.Count, "Collects the single center cell");
        Assert(scanner.Collected.Contains((5, 3)), "Collected cell is the map center");
        Assert(cursor == new AutoCleanCursor(7, 4), "Cursor steps to the east grid square");
    }

    // Later pollution stays in its grid square. Neighbors in that square are included.
    // A cell in another square waits.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        var polluted = new bool[mapW * mapH];
        polluted[3 * mapW + 8] = true; // east square [7..9, 1..4]
        polluted[3 * mapW + 9] = true;
        polluted[0 * mapW + 0] = true; // south-west square

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;
        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 100, maxAdditions: 1024, scanner);

        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Creates the east grid square");
        Equal(2, scanner.Collected.Count, "Collects both polluted cells in the east square");
        Assert(scanner.Collected.Contains((8, 3)) && scanner.Collected.Contains((9, 3)),
            "Collected cells are (8, 3) and (9, 3)");
        Assert(!scanner.Collected.Contains((0, 0)), "The south-west cell waits for its own grid square");
        Assert(cursor == new AutoCleanCursor(7, 0), "Cursor steps to the south-east grid square");
    }

    // Cells inside a Polux radius do not create a square. One cell outside it does.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        var polluted = new bool[mapW * mapH];
        polluted[3 * mapW + 5] = true; // center square, inside the tree
        polluted[3 * mapW + 6] = true;
        polluted[3 * mapW + 8] = true; // east square

        bool Excluded(int x, int z) => x >= 3 && x <= 6 && z >= 1 && z <= 4;

        var scanner = new TestAutoCleanScanner(mapW, polluted, isExcluded: Excluded);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;
        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 100, maxAdditions: 1024, scanner);

        Assert(outcome == AutoCleanSweepOutcome.FoundSquare,
            "One eligible cell outside the Polux radius creates its grid square");
        Equal(1, scanner.Collected.Count, "Collects only the cell outside the tree");
        Assert(scanner.Collected.Contains((8, 3)), "Collected cell is (8, 3)");
        Assert(cursor == new AutoCleanCursor(7, 0), "Cursor leaves the east grid square");
    }

    // A short budget defers the next whole square and a later pass finishes empty at the center.
    {
        const int mapW = 10;
        const int mapH = 7;
        const int size = 4;
        var scanner = new TestAutoCleanScanner(mapW, new bool[mapW * mapH]);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;

        AutoCleanSweepOutcome step1 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 16, maxAdditions: 1024, scanner);
        Assert(step1 == AutoCleanSweepOutcome.DeferredByBudget, "Defers the east square after the center square");
        Assert(cursor == new AutoCleanCursor(7, 4), "Cursor stays on the deferred east square");
        Equal(1, scanned, "The center square counts toward the pass");

        AutoCleanSweepOutcome step2 = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: mapW * mapH, maxAdditions: 1024, scanner);
        Assert(step2 == AutoCleanSweepOutcome.FullPassEmpty, "Reports FullPassEmpty after the remaining squares");
        Assert(cursor == AutoPollutionCleanupRules.StartCursor(mapW, mapH, size),
            "Cursor returns to the center square");
        Equal(0, scanned, "The pass counter resets");
    }

    // An invalid cursor restarts on the center square and still finds later pollution.
    {
        const int mapW = 8;
        const int mapH = 8;
        const int size = 4;
        var polluted = new bool[mapW * mapH];
        polluted[7 * mapW + 7] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted);
        AutoCleanCursor cursor = new AutoCleanCursor(100, -100);
        int scanned = 0;
        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 256, maxAdditions: 1024, scanner);

        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Invalid cursor restarts and finds the polluted cell");
        Assert(scanner.Collected.Contains((7, 7)), "Collected cell is (7, 7)");
        AutoCleanSquare northEast = new AutoCleanSquare(6, 7, 6, 7);
        Assert(northEast.Contains(7, 7), "(7, 7) belongs to the north-east grid square");
    }

    // Radial grove exclusions still mark cells, and a single outside cell uses its grid square.
    {
        const int mapW = 12;
        const int mapH = 4;
        const int size = 4;
        // center = (6, 2), origin = (4, 0). Center square is [4..7, 0..3].
        var polluted = new bool[mapW * mapH];
        polluted[2 * mapW + 5] = true; // inside the center square and the tree
        polluted[1 * mapW + 8] = true; // east square [8..11, 0..3]

        var offsets = new List<(int dx, int dz)>
        {
            (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)
        };
        var scratch = new bool[size * size];
        AutoCleanSquare centerSquare = AutoPollutionCleanupRules.GetClippedSquare(
            AutoPollutionCleanupRules.StartCursor(mapW, mapH, size), mapW, mapH, size);
        Array.Clear(scratch, 0, scratch.Length);
        AutoPollutionCleanupRules.MarkRadialExclusionsInSquare(scratch, centerSquare, 5, 2, offsets);

        Assert(AutoPollutionCleanupRules.SquareIntersectsBounds(centerSquare, 5, 2, 1),
            "Tree at (5,2) radius 1 intersects the center square");

        bool Excluded(int x, int z)
        {
            if (!centerSquare.Contains(x, z))
                return false;
            int local = (z - centerSquare.MinZ) * centerSquare.Width + (x - centerSquare.MinX);
            return scratch[local];
        }

        var scanner = new TestAutoCleanScanner(mapW, polluted, isExcluded: Excluded);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;
        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 64, maxAdditions: 1024, scanner);

        Assert(outcome == AutoCleanSweepOutcome.FoundSquare, "Finds the unexcluded polluted cell");
        Equal(1, scanner.Collected.Count, "Collects only the cell outside the tree");
        Assert(scanner.Collected.Contains((8, 1)), "Collected cell is (8, 1)");
        Assert(cursor == new AutoCleanCursor(0, 3), "Cursor advances to the west grid square");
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

    // Fog in the center square is handled there. A visible cell in the same square is
    // designated with it. A visible cell in a later square waits.
    {
        const int mapW = 8;
        const int mapH = 8;
        const int size = 4;
        bool[] polluted = new bool[mapW * mapH];
        bool[] fogged = new bool[mapW * mapH];
        // Center square is [2..5, 2..5]. (4, 4) and (5, 4) are inside it. (7, 4) is east.
        polluted[4 * mapW + 4] = true;
        fogged[4 * mapW + 4] = true;
        polluted[4 * mapW + 5] = true;
        polluted[4 * mapW + 7] = true;

        var scanner = new TestAutoCleanScanner(mapW, polluted, fogged: fogged);
        AutoCleanCursor cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        int scanned = 0;
        AutoCleanSweepOutcome outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 64, maxAdditions: 1024, scanner);

        Assert(outcome == AutoCleanSweepOutcome.FoundSquare,
            "Visible pollution inside the center square is designated");
        Assert(scanner.Collected.Contains((5, 4)), "Collects the visible neighbor in the center square");
        Assert(!scanner.Collected.Contains((7, 4)), "Does not take the east square's cell");
        Assert(scanner.HiddenInCurrentSquare.Contains((4, 4)), "Records the hidden center cell");
        Assert(cursor == new AutoCleanCursor(6, 5), "Cursor steps to the east grid square");

        polluted = new bool[mapW * mapH];
        fogged = new bool[mapW * mapH];
        polluted[4 * mapW + 4] = true;
        fogged[4 * mapW + 4] = true;
        polluted[0 * mapW + 0] = true;
        scanner = new TestAutoCleanScanner(mapW, polluted, fogged: fogged);
        cursor = AutoPollutionCleanupRules.StartCursor(mapW, mapH, size);
        scanned = 0;
        outcome = AutoPollutionCleanupRules.StepSweep(
            ref cursor, ref scanned, mapW, mapH, size, searchBudget: 64, maxAdditions: 1024, scanner);
        Assert(outcome == AutoCleanSweepOutcome.FoundHiddenOnlySquare,
            "Stops on a hidden center square instead of skipping ahead");
        Equal(0, scanner.Collected.Count, "Does not collect the fogged center cell");
        Assert(scanner.HiddenInCurrentSquare.Contains((4, 4)), "Records the hidden center cell");
        Assert(!scanner.Collected.Contains((0, 0)), "Does not designate the later square yet");
    }
}

Console.WriteLine("All auto-pollution-cleanup assertions passed.");

FertilizerPipelineTests.Run();
PoluxTeamworkRulesTests.Run();
SaturationStormRulesTests.Run();

sealed class TestAutoCleanScanner : IAutoCleanSquareScanner
{
    private readonly int mapWidth;
    private readonly bool[] polluted;
    private readonly bool[] fogged;
    private readonly Func<int, int, bool> isExcluded;

    public readonly List<(int x, int z)> Collected = new List<(int x, int z)>();
    public readonly List<(int x, int z)> HiddenInCurrentSquare = new List<(int x, int z)>();
    public int Classified;

    public TestAutoCleanScanner(
        int mapWidth,
        bool[] polluted,
        Func<int, int, bool> isExcluded = null,
        bool[] fogged = null)
    {
        this.mapWidth = mapWidth;
        this.polluted = polluted;
        this.fogged = fogged;
        this.isExcluded = isExcluded;
    }

    public int PrepareSquare(AutoCleanSquare square)
    {
        HiddenInCurrentSquare.Clear();
        return 0;
    }

    public AutoCleanCellKind ClassifyCell(int x, int z)
    {
        Classified++;
        if (isExcluded != null && isExcluded(x, z))
            return AutoCleanCellKind.Ignore;
        int idx = z * mapWidth + x;
        if (!polluted[idx])
            return AutoCleanCellKind.Ignore;
        if (fogged != null && fogged[idx])
            return AutoCleanCellKind.Hidden;
        return AutoCleanCellKind.Eligible;
    }

    public void CollectCell(int x, int z) => Collected.Add((x, z));

    public void RecordHiddenCell(int x, int z) => HiddenInCurrentSquare.Add((x, z));

    public bool HasHiddenCellsInCurrentSquare() => HiddenInCurrentSquare.Count > 0;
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
