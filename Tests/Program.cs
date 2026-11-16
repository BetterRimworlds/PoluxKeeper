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
