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

public readonly struct AttractorParticipant
{
    public readonly int OriginTileId;
    public readonly int Radius;

    public AttractorParticipant(int originTileId, int radius)
    {
        OriginTileId = originTileId;
        Radius = radius;
    }
}

// Pure daily routing: the snapshot prevents today's receipts taking a second hop.
public static class AttractorFlow
{
    // Partitions tiles around active attractors by minimum (distance, originTileId)
    // using a single multi-source BFS while routing around blockedTiles (such as
    // other loaded colony maps). Returns the distances (1..targetRadius) of tiles
    // owned by targetOriginTileId. Every owned tile at distance d >= 2 is guaranteed
    // to have at least one owned neighbor at distance d - 1, preventing both
    // loaded-map cloning and multi-attractor tug-of-war.
    public static Dictionary<int, int> ComputeOwnedDistances(
        int targetOriginTileId,
        int targetRadius,
        IReadOnlyList<AttractorParticipant> activeParticipants,
        ISet<int> blockedTiles,
        Action<int, List<int>> getNeighbors)
    {
        var owned = new Dictionary<int, int>();
        if (targetRadius <= 0 || getNeighbors == null)
            return owned;

        var originRadii = new Dictionary<int, int>();
        if (activeParticipants != null)
        {
            for (int i = 0; i < activeParticipants.Count; i++)
            {
                AttractorParticipant p = activeParticipants[i];
                if (p.Radius <= 0)
                    continue;
                if (!originRadii.TryGetValue(p.OriginTileId, out int existing) || p.Radius > existing)
                    originRadii[p.OriginTileId] = p.Radius;
            }
        }

        if (!originRadii.TryGetValue(targetOriginTileId, out int targetExisting) || targetRadius > targetExisting)
            originRadii[targetOriginTileId] = targetRadius;

        var sortedOrigins = new List<int>(originRadii.Keys);
        sortedOrigins.Sort();

        var ownerOf = new Dictionary<int, int>();
        var distOf = new Dictionary<int, int>();
        var queue = new Queue<(int tile, int dist, int owner, int maxRadius)>();

        for (int i = 0; i < sortedOrigins.Count; i++)
        {
            int originId = sortedOrigins[i];
            ownerOf[originId] = originId;
            distOf[originId] = 0;
            queue.Enqueue((originId, 0, originId, originRadii[originId]));
        }

        var neighbors = new List<int>(8);
        while (queue.Count > 0)
        {
            var (current, dist, owner, maxRadius) = queue.Dequeue();
            if (dist >= maxRadius)
                continue;

            neighbors.Clear();
            getNeighbors(current, neighbors);
            int nextDist = dist + 1;
            for (int i = 0; i < neighbors.Count; i++)
            {
                int next = neighbors[i];
                if (blockedTiles != null && blockedTiles.Contains(next))
                    continue;
                if (ownerOf.ContainsKey(next))
                    continue;

                ownerOf[next] = owner;
                distOf[next] = nextDist;
                queue.Enqueue((next, nextDist, owner, maxRadius));
            }
        }

        foreach (KeyValuePair<int, int> entry in ownerOf)
        {
            if (entry.Value != targetOriginTileId)
                continue;

            int d = distOf[entry.Key];
            if (d > 0 && d <= targetRadius)
                owned[entry.Key] = d;
        }

        return owned;
    }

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
