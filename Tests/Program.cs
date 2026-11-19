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
Assert(FertilizerTerrainRules.TargetDefNameFor("MossyTerrain", null) == "MarshyTerrain", "MossyTerrain -> MarshyTerrain");
Assert(FertilizerTerrainRules.TargetDefNameFor("MarshyTerrain", null) == "Soil", "MarshyTerrain -> Soil");
Assert(FertilizerTerrainRules.TargetDefNameFor("Soil", null) == "SoilRich", "Soil -> SoilRich");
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

Assert(strikes == 12, $"Expected 12 strikes for 2 packs, got {strikes}");
Assert(charges[0, 1] == 2, "Closest convertible cell (0,1) should be struck once per pack = 2");
Assert(charges[1, 0] == 2, "Cell (1,0) should be struck twice");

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

// The full rings form on previously terraformed ground, without affecting the exterior.
const int center = 51;
const int testSize = 2 * center + 1;
string[,] rings = new string[testSize, testSize];
int[,] ringCharges = new int[testSize, testSize];
bool InSpreadArea(int x, int z) => FertilizerTerrainRules.IsWithinRadius(
    x - center, z - center, FertilizerTerrainRules.MaxSpreadRadius);
string RingTarget(int x, int z) => FertilizerTerrainRules.TargetDefNameFor(rings[x, z], null);
for (int z = 0; z < testSize; z++)
    for (int x = 0; x < testSize; x++)
        rings[x, z] = InSpreadArea(x, z) ? "Gravel" : "Sand";
rings[center + 40, center] = "SoilRich"; // Existing Rich Soil in the stony band stays intact.

Assert(FertilizerTerrainRules.SpreadScore(45, 0, 0.0, "Gravel") >
       FertilizerTerrainRules.SpreadScore(10, 0, 0.0, "SoilRich"),
    "Distant gravel should take priority over an inner rich soil upgrade");
FertilizerSpreadMath.GrowMany(
    center, center, testSize, testSize, FertilizerSpreadMath.CellsImprovedPerPack, 15000,
    (x, z) => !FertilizerTerrainRules.IsImproved(rings[x, z]) &&
        FertilizerTerrainRules.CanReachTarget(x - center, z - center, RingTarget(x, z)),
    InSpreadArea,
    (x, z) => FertilizerTerrainRules.SpreadScore(x - center, z - center, 0.0, RingTarget(x, z)),
    (x, z) =>
    {
        if (FertilizerChargeMath.ApplyHit(ringCharges[x, z], out ringCharges[x, z]))
            rings[x, z] = RingTarget(x, z);
    });
Assert(rings[center + 40, center] == "SoilRich", "Existing Rich Soil should not be downgraded");
for (int z = 0; z < testSize; z++)
    for (int x = 0; x < testSize; x++)
    {
        int dx = x - center, dz = z - center;
        if (dx == 40 && dz == 0)
            continue;
        int d2 = dx * dx + dz * dz;
        string expected = d2 <= 13 * 13 ? "SoilRich" :
            d2 <= 18 * 18 ? "Soil" :
            d2 <= 25 * 25 ? "MarshyTerrain" :
            d2 <= 35 * 35 ? "MossyTerrain" :
            d2 <= 50 * 50 ? "Gravel" : "Sand";
        Assert(rings[x, z] == expected, $"Ring at ({dx}, {dz}): expected {expected}, got {rings[x, z]}");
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
Assert(ImperialShipmentRules.ComputeDispatchBatchSize(249, 250, 1000, true) == 0, "249 never departs (manual)");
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
