using BetterRimworlds.PoluxKeeper;
using System.Diagnostics;

static class FertilizerPipelineTests
{
    static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception("Pipeline: " + message);
    }

    public static void Run()
    {
        // A shared trunk, branch, isolated diagonal, and opposite map edges.
        var nodes = new HashSet<int> { 0, 1, 2, 7, 12, 13, 14, 19, 20, 24 };
        var labels = FertilizerPipelineRules.Components(5, 5, nodes);
        Check(labels[0] == labels[14], "branched sources share a network");
        Check(labels[19] == labels[24], "vertical edges connect");
        Check(labels[19] != labels[20], "map rows never wrap");
        nodes.Remove(7);
        labels = FertilizerPipelineRules.Components(5, 5, nodes);
        Check(labels[0] != labels[12], "destroying the trunk splits its network");
        nodes.Add(7);
        Check(FertilizerPipelineRules.Components(5, 5, nodes)[0] ==
              FertilizerPipelineRules.Components(5, 5, nodes)[12], "repair reconnects");
        labels = FertilizerPipelineRules.Components(3, 3, new HashSet<int> { 0, 4, 8 });
        Check(labels.Values.Distinct().Count() == 3, "diagonals do not connect");

        int[] costs = Enumerable.Repeat(5, 25).ToArray();
        // Cheap shared trunk along the second row beats a new straight pipe.
        foreach (int cell in new[] { 5, 6, 7, 8, 9, 4 })
            costs[cell] = 1;
        var path = FertilizerPipelineRules.Plan(5, 5, 0, 4, i => costs[i]);
        Check(path.SequenceEqual(new[] { 0, 5, 6, 7, 8, 9, 4 }), "reuses shared pipes");
        Check(FertilizerPipelineRules.Plan(5, 5, 0, 24,
            i => i / 5 == 2 ? -1 : 5) == null, "blocked route fails");
        Check(FertilizerPipelineRules.Plan(5, 5, 0, 0, _ => -1).SequenceEqual(new[] { 0 }),
            "same cell needs no route");

        // Compare weighted plans against independent repeated relaxation.
        var random = new Random(943);
        for (int trial = 0; trial < 200; trial++)
        {
            const int width = 9, height = 7;
            int count = width * height;
            int[] terrain = Enumerable.Range(0, count)
                .Select(_ => random.Next(4) == 0 ? -1 : random.Next(2) == 0 ? 1 : 5).ToArray();
            int start = random.Next(count), end = random.Next(count);
            terrain[end] = 1;
            int[] distances = Enumerable.Repeat(100000, count).ToArray();
            distances[start] = 0;
            for (int pass = 0; pass < count; pass++)
                for (int cell = 0; cell < count; cell++)
                    foreach (int next in new[] { cell - 1, cell + 1, cell - width, cell + width })
                    {
                        if (next < 0 || next >= count || terrain[next] <= 0 ||
                            Math.Abs(cell % width - next % width) +
                            Math.Abs(cell / width - next / width) != 1)
                            continue;
                        distances[next] = Math.Min(distances[next], distances[cell] + terrain[next]);
                    }
            var visits = new int[count];
            path = FertilizerPipelineRules.Plan(width, height, start, end, i =>
            {
                Check(++visits[i] == 1, "buildability evaluated at most once per cell");
                return terrain[i];
            });
            Check((path == null) == (distances[end] == 100000), "reachability agrees");
            if (path == null)
                continue;
            Check(path[0] == start && path[^1] == end, "correct endpoints");
            Check(path.Skip(1).Sum(i => terrain[i]) == distances[end], "minimum weighted cost");
            for (int i = 1; i < path.Count; i++)
                Check(Math.Abs(path[i] % width - path[i - 1] % width) +
                      Math.Abs(path[i] / width - path[i - 1] / width) == 1,
                    "every planned segment joins cardinally");
        }

        var watch = Stopwatch.StartNew();
        int checkedCells = 0;
        path = FertilizerPipelineRules.Plan(250, 250, 0, 62499, _ =>
        {
            checkedCells++;
            return 5;
        });
        Check(path.Count == 499 && checkedCells <= 62500, "full-map route stays bounded");
        Console.WriteLine($"Pipeline 250x250 placement: {watch.Elapsed.TotalMilliseconds:F1} ms, " +
                          $"{checkedCells} cell checks (not a game/TPS benchmark).");
        Console.WriteLine("All fertilizer-pipeline assertions passed.");
    }
}
