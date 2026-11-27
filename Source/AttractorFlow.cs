/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 * This file is licensed under the MIT License.
 */

using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterRimworlds.PoluxKeeper;

// Pure daily routing: the snapshot prevents today's receipts taking a second hop.
public static class AttractorFlow
{
    public static void Move(Dictionary<int, float> pollution, Dictionary<int, int> distances,
        Dictionary<int, List<int>> neighbors, Dictionary<int, float> budgets, float allowance,
        Func<int, int, float, float> transfer, bool deliverToColony = true)
    {
        var snapshot = new Dictionary<int, float>(pollution);
        foreach (int source in snapshot.Keys.OrderBy(t => distances[t]).ThenBy(t => t))
        {
            float available = Math.Min(snapshot[source], Math.Min(allowance, budgets[source]));
            if (available <= 0f)
                continue;
            if (distances[source] == 1)
            {
                if (!deliverToColony)
                    continue;
                float moved = transfer(source, -1, available);
                pollution[source] -= moved;
                continue;
            }
            List<int> targets = neighbors[source].Where(t => distances.ContainsKey(t)
                && distances[t] == distances[source] - 1 && pollution[t] < 1f).ToList();
            while (available > 0.0000001f && targets.Count > 0)
            {
                float share = available / targets.Count;
                float movedThisPass = 0f;
                foreach (int target in targets)
                {
                    float requested = Math.Min(share, 1f - pollution[target]);
                    float moved = transfer(source, target, requested);
                    pollution[source] -= moved;
                    pollution[target] += moved;
                    available -= moved;
                    movedThisPass += moved;
                }
                targets.RemoveAll(t => pollution[t] >= 1f);
                if (movedThisPass <= 0.0000001f)
                    break;
            }
        }
    }
}
