using System;
using System.Collections.Generic;
using BetterRimworlds.PoluxKeeper;

internal static class PoluxWasteBatchRulesTests
{
    public static void Run()
    {
        Assert(PoluxWasteBatchRules.ComputeBatchCapacity(5, 5) == 5, "batch cap");
        Assert(PoluxWasteBatchRules.ComputeBatchCapacity(10, 5) == 5, "batch hard cap");
        Assert(PoluxWasteBatchRules.ComputeBatchCapacity(5, 3) == 3, "partial source stack");
        Assert(PoluxWasteBatchRules.ComputeBatchCapacity(2, 5) == 2, "pawn carry cap");
        Assert(PoluxWasteBatchRules.ComputeBatchCapacity(0, 5) == 0, "zero carry");
        Assert(PoluxWasteBatchRules.ComputeBatchCapacity(5, 0) == 0, "zero source");
        Assert(PoluxWasteBatchRules.PreferredMinimumStack(5, 5) == 5, "preferred full stack");
        Assert(PoluxWasteBatchRules.PreferredMinimumStack(3, 5) == 3, "preferred partial stack");
        Assert(PoluxWasteBatchRules.PreferredMinimumStack(5, 2) == 2, "preferred batch cap");
        Assert(PoluxWasteBatchRules.RemainingPackCapacity(0, 6, 2, 197) == 2, "clean capacity");
        Assert(PoluxWasteBatchRules.RemainingPackCapacity(6, 6, 2, 197) == 1, "partly polluted capacity");
        Assert(PoluxWasteBatchRules.RemainingPackCapacity(7, 6, 2, 197) == 0, "buffer capacity");
        Assert(PoluxWasteBatchRules.RemainingPackCapacity(0, 6, 2, 10) == 1, "footprint capacity");
        Assert(!PoluxWasteBatchRules.ShouldDispatchBatch(1, 5, false), "nonurgent gate");
        Assert(!PoluxWasteBatchRules.ShouldDispatchBatch(4, 5, false), "incomplete nonurgent batch waits");
        Assert(PoluxWasteBatchRules.ShouldDispatchBatch(1, 5, true), "urgent gate");
        Assert(PoluxWasteBatchRules.ShouldDispatchBatch(5, 5, false), "full batch gate");
        Assert(PoluxWasteBatchRules.ShouldDispatchBatch(2, 2, false), "low carry gate");
        Assert(!PoluxWasteBatchRules.ShouldDispatchBatch(0, 5, true), "zero batch gate");

        var points = new List<PoluxRoutePoint>
        {
            new PoluxRoutePoint(0, 1, 0, false),
            new PoluxRoutePoint(1, 20, 0, true),
            new PoluxRoutePoint(2, 3, 0, false)
        };
        List<int> order = PoluxWasteBatchRules.OrderRoute(0, 0, points);
        Assert(order[0] == 1, "far primed stop precedes nearby cooldown stop");

        points = new List<PoluxRoutePoint>
        {
            new PoluxRoutePoint(0, 30, 0), new PoluxRoutePoint(1, 5, 0),
            new PoluxRoutePoint(2, 20, 0), new PoluxRoutePoint(3, 12, 0),
            new PoluxRoutePoint(4, 40, 0)
        };
        order = PoluxWasteBatchRules.OrderRoute(0, 0, points);
        Assert(order.Count == 5 && order[0] == 1 && order[1] == 3 && order[2] == 2 &&
            order[3] == 0 && order[4] == 4, "nearest route remains stable when all cooldown");

        points = new List<PoluxRoutePoint>
        {
            new PoluxRoutePoint(0, 1, 0, false),
            new PoluxRoutePoint(1, 2, 0, true),
            new PoluxRoutePoint(2, 30, 0, true)
        };
        order = PoluxWasteBatchRules.OrderRoute(0, 0, points);
        Assert(order[0] == 1 && order[1] == 2, "near primed beats near cooldown and far primed");

        points = new List<PoluxRoutePoint>
        {
            new PoluxRoutePoint(0, 50, 0, true),
            new PoluxRoutePoint(1, 10, 0, true),
            new PoluxRoutePoint(2, 20, 0, false)
        };
        order = PoluxWasteBatchRules.OrderRoute(0, 0, points);
        Assert(order[0] == 1 && order[1] == 0 && order[2] == 2, "primed stops remain distance ordered");

        points[0] = new PoluxRoutePoint(0, 1, 0, false);
        points[1] = new PoluxRoutePoint(1, 20, 0, false);
        order = PoluxWasteBatchRules.OrderRoute(0, 0, points);
        Assert(order[0] == 0, "all cooldown preserves nearest ordering");
        // A later wave must use new timer classifications, rather than reuse
        // the first wave's closest tree after it has consumed its prime.
        points[2] = new PoluxRoutePoint(2, 80, 0, true);
        order = PoluxWasteBatchRules.OrderRoute(0, 0, points);
        Assert(order[0] == 2, "second wave prefers remaining far primed tree");

        points = new List<PoluxRoutePoint>
        {
            new PoluxRoutePoint(7, 10, 0, true),
            new PoluxRoutePoint(3, -10, 0, true),
            new PoluxRoutePoint(0, 1, 0, false)
        };
        order = PoluxWasteBatchRules.OrderRoute(0, 0, points);
        Assert(order[0] == 3 && order[1] == 7 && order[2] == 0,
            "equal-distance primed ties use stable index before nearby cooldown");
        Assert(PoluxWasteBatchRules.OrderRoute(0, 0, null).Count == 0,
            "no destinations leaves route empty");
        Console.WriteLine("All polux-waste-batch assertions passed.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }
}
