using BetterRimworlds.PoluxKeeper;

static void Equal(float expected, float actual, string label)
{
    if (Math.Abs(expected - actual) > 0.000001f)
        throw new Exception($"{label}: expected {expected}, got {actual}");
}

static float Step(Dictionary<int, float> pollution, Dictionary<int, int> distances,
    Dictionary<int, List<int>> routes, float allowance, bool sinkOpen = true,
    Dictionary<int, float> budgets = null)
{
    budgets ??= pollution.Keys.ToDictionary(t => t, _ => 1f);
    float delivered = 0f;
    AttractorFlow.Move(pollution, distances, routes, budgets, allowance, (source, target, requested) =>
    {
        if (target < 0 && !sinkOpen)
            return 0f;
        if (target < 0)
            delivered += requested;
        return requested;
    });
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
Assert(FertilizerTerrainRules.TargetDefNameFor("MossyTerrain", null) == "Soil", "MossyTerrain -> Soil");
Assert(FertilizerTerrainRules.TargetDefNameFor("Soil", null) == "SoilRich", "Soil -> SoilRich");
Assert(FertilizerTerrainRules.TargetDefNameFor("MarshyTerrain", null) == "Gravel", "MarshyTerrain -> Gravel");
Assert(FertilizerTerrainRules.TargetDefNameFor("Limestone_Rough", null) == "Gravel", "Rough -> Gravel");
Assert(FertilizerTerrainRules.TargetDefNameFor("Mud", "Soil") == "Soil", "Mud driesTo Soil");

// 3. BFS traversal through SoilRich + 2 packs per pollution unit (12 strikes across 6 cells)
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
    (x, z) => FertilizerTerrainRules.SpreadScore(x, z, 0.0, grid[x, z]),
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

Assert(strikes == 12, $"Expected 12 strikes for 2 packs, got {strikes}");
Assert(charges[0, 1] == 2, "Closest convertible cell (0,1) should be struck once per pack = 2");
Assert(charges[1, 0] == 2, "Cell (1,0) should be struck twice");

// Verify a single SoftSand cell reaches SoilRich in 15 strikes (5 steps * 3 strikes)
string[,] single = { { "SoftSand" } };
int[,] singleCharge = { { 0 } };
int totalSingleStrikes = 0;
for (int i = 0; i < 15; i++)
{
    totalSingleStrikes += FertilizerSpreadMath.GrowMany(
        0, 0, 1, 1, 6, 1,
        (x, z) => !FertilizerTerrainRules.IsImproved(single[x, z]),
        (x, z) => true,
        (x, z) => FertilizerTerrainRules.SpreadScore(x, z, 0.0, single[x, z]),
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
Assert(totalSingleStrikes == 15, $"Expected 15 strikes to reach SoilRich, got {totalSingleStrikes}");
Assert(single[0, 0] == "SoilRich", $"Expected SoilRich, got {single[0, 0]}");
Console.WriteLine("All fertilizer-math assertions passed.");
