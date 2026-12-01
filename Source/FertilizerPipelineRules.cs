/*
 * This file is part of BetterRimworlds.PoluxKeeper.
 * Licensed under the MIT License.
 */

using System;
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

// Integer cells use x + z * width. Only cardinal neighbors connect.
// No game objects, ticks, or pathfinders are involved.
public static class FertilizerPipelineRules
{
    public static Dictionary<int, int> Components(
        int width, int height, HashSet<int> nodes)
    {
        var result = new Dictionary<int, int>(nodes.Count);
        var queue = new Queue<int>();
        int component = 0;
        foreach (int start in nodes)
        {
            if (result.ContainsKey(start))
                continue;
            result.Add(start, component);
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                for (int direction = 0; direction < 4; direction++)
                {
                    int next = Neighbor(cell, direction, width, height);
                    if (next < 0 || !nodes.Contains(next) || result.ContainsKey(next))
                        continue;
                    result.Add(next, component);
                    queue.Enqueue(next);
                }
            }
            component++;
        }
        return result;
    }

    // Runs only on a placement click. Existing/planned network costs 1;
    // new pipe costs 5. This favors shared trunks without arbitrarily long detours.
    // A negative cell cost blocks construction. Each cell's predicate runs once.
    public static List<int> Plan(int width, int height, int start, int end,
        Func<int, int> cellCost)
    {
        int count = checked(width * height);
        if (start < 0 || end < 0 || start >= count || end >= count)
            return null;
        var distances = new int[count];
        var previous = new int[count];
        var costs = new int[count];
        for (int i = 0; i < count; i++)
        {
            distances[i] = int.MaxValue;
            previous[i] = -1;
            costs[i] = int.MinValue;
        }
        var open = new SortedSet<(int cost, int cell)>();
        distances[start] = 0;
        open.Add((0, start));
        while (open.Count > 0)
        {
            var entry = open.Min;
            open.Remove(entry);
            if (entry.cell == end)
            {
                var path = new List<int>();
                for (int cell = end; cell != -1; cell = previous[cell])
                    path.Add(cell);
                path.Reverse();
                return path;
            }
            for (int direction = 0; direction < 4; direction++)
            {
                int next = Neighbor(entry.cell, direction, width, height);
                if (next < 0)
                    continue;
                if (costs[next] == int.MinValue)
                    costs[next] = cellCost(next);
                if (costs[next] <= 0)
                    continue;
                int distance = entry.cost + costs[next];
                if (distance >= distances[next])
                    continue;
                open.Remove((distances[next], next));
                distances[next] = distance;
                previous[next] = entry.cell;
                open.Add((distance, next));
            }
        }
        return null;
    }

    private static int Neighbor(int cell, int direction, int width, int height)
    {
        switch (direction)
        {
            case 0: return cell % width > 0 ? cell - 1 : -1;
            case 1: return cell % width + 1 < width ? cell + 1 : -1;
            case 2: return cell >= width ? cell - width : -1;
            default: return cell < width * (height - 1) ? cell + width : -1;
        }
    }
}
