/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 * This file is licensed under the MIT License.
 */

using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public sealed class AttractorDeposit : IExposable
{
    public int tileId;
    public int layerId;
    public float amount;
    public float observed;
    public PlanetTile Tile => new PlanetTile(tileId, layerId);

    public void ExposeData()
    {
        Scribe_Values.Look(ref tileId, "tileId");
        Scribe_Values.Look(ref layerId, "layerId");
        Scribe_Values.Look(ref amount, "amount");
        Scribe_Values.Look(ref observed, "observed");
    }
}

// Attribution follows deposits, rather than painting all pre-existing pollution.
// Unrelated cleanup removes the attributed contribution first.
public sealed class AttractorPollution : WorldComponent
{
    private List<AttractorDeposit> deposits = new List<AttractorDeposit>();
    private bool showOverlay = true;
    private AttractorPollutionLayer overlay;
    private bool dirty = true;

    public AttractorPollution(World world) : base(world) { }
    public IEnumerable<AttractorDeposit> Deposits => deposits;
    public void MarkDirty() => dirty = true;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref deposits, "attractorDeposits", LookMode.Deep);
        Scribe_Values.Look(ref showOverlay, "showAttractorPollution", true);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            deposits ??= new List<AttractorDeposit>();
            dirty = true;
        }
    }

    private void Reconcile()
    {
        foreach (AttractorDeposit deposit in deposits)
        {
            float current = Find.WorldGrid[deposit.Tile].pollution;
            float amount = deposit.amount > 0f
                ? Mathf.Clamp(deposit.amount - Mathf.Max(0f, deposit.observed - current), 0f, current)
                : Mathf.Clamp(deposit.amount + Mathf.Max(0f, current - deposit.observed), -(1f - current), 0f);
            if (!Mathf.Approximately(amount, deposit.amount))
                dirty = true;
            deposit.amount = amount;
            deposit.observed = current;
        }
        if (deposits.RemoveAll(d => Mathf.Abs(d.amount) <= 0.0000001f) > 0)
            dirty = true;
    }

    private void Changed(PlanetTile tile, float delta, bool allowNegative = true)
    {
        if (Mathf.Abs(delta) <= 0.0000001f)
            return;

        AttractorDeposit deposit = deposits.Find(d => d.Tile == tile);
        if (deposit == null && (delta > 0f || allowNegative))
        {
            deposit = new AttractorDeposit { tileId = tile.tileId, layerId = tile.Layer.LayerID };
            deposits.Add(deposit);
        }
        if (deposit != null)
        {
            float current = Find.WorldGrid[tile].pollution;
            float minAmount = allowNegative ? -(1f - current) : 0f;
            deposit.amount = Mathf.Clamp(deposit.amount + delta, minAmount, current);
            deposit.observed = current;
            if (Mathf.Abs(deposit.amount) <= 0.0000001f)
                deposits.Remove(deposit);
        }
        Find.World.renderer.Notify_TilePollutionChanged(tile);
        dirty = true;
    }

    public static List<AttractorSource> CollectSources(Map map, float removal, int radius)
    {
        var collected = new List<AttractorSource>();
        if (map?.Tile.Valid != true || radius <= 0)
            return collected;

        map.Tile.Layer.Filler.FloodFill(
            map.Tile,
            _ => true,
            delegate(PlanetTile tile, int dist)
            {
                if (dist <= 0 || dist > radius)
                    return;

                Tile worldTile = Find.WorldGrid[tile];
                if (worldTile == null)
                    return;

                collected.Add(new AttractorSource
                {
                    tileId = tile.tileId,
                    layerId = tile.Layer.LayerID,
                    budget = removal
                });
            },
            Find.WorldGrid.TilesNumWithinTraversalDistance(radius));

        return collected;
    }

    public static bool HasPollutedSource(List<AttractorSource> sources, Map map = null, bool includeBorder = true)
    {
        if (sources == null || sources.Count == 0)
            return false;

        HashSet<PlanetTile> border = null;
        if (!includeBorder && map?.Tile.Valid == true)
        {
            var neighbors = new List<PlanetTile>();
            Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
            border = new HashSet<PlanetTile>(neighbors);
        }

        for (int i = 0; i < sources.Count; i++)
        {
            PlanetTile tile = new PlanetTile(sources[i].tileId, sources[i].layerId);
            if (border != null && border.Contains(tile))
                continue;

            Tile worldTile = Find.WorldGrid[tile];
            if (worldTile != null && worldTile.pollution > 0f)
                return true;
        }

        return false;
    }

    public int Transfer(Map map, List<AttractorSource> sources, float allowance, List<IntVec3> cells,
        int radius = Building_ToxicRainAttractor.Radius, bool deliverToMap = true, bool finalSlice = false)
    {
        if (map?.Tile.Valid != true || sources == null || sources.Count == 0 || allowance <= 0f || radius <= 0)
            return 0;

        Reconcile();
        if (deliverToMap && radius == 1)
            return TransferToMap(map, sources, allowance, cells, finalSlice);

        var distances = new Dictionary<PlanetTile, int>();
        map.Tile.Layer.Filler.FloodFill(map.Tile, _ => true,
            (tile, distance) => { if (distance <= radius) distances[tile] = distance; },
            Find.WorldGrid.TilesNumWithinTraversalDistance(radius));
        var snapshot = sources.ToDictionary(s => s.tileId,
            s => Find.WorldGrid[new PlanetTile(s.tileId, s.layerId)].pollution);
        var neighbors = new List<PlanetTile>();
        var routes = new Dictionary<int, List<int>>();
        foreach (AttractorSource source in sources)
        {
            Find.WorldGrid.GetTileNeighbors(new PlanetTile(source.tileId, source.layerId), neighbors);
            routes[source.tileId] = neighbors.Where(n => snapshot.ContainsKey(n.tileId)).Select(n => n.tileId).ToList();
        }
        var byId = sources.ToDictionary(s => s.tileId);
        int packs = 0;
        AttractorFlow.Move(snapshot, distances.ToDictionary(d => d.Key.tileId, d => d.Value), routes,
            sources.ToDictionary(s => s.tileId, s => s.budget - s.delivered), allowance,
            (sourceId, targetId, requested) =>
        {
            AttractorSource source = byId[sourceId];
            PlanetTile tile = new PlanetTile(source.tileId, source.layerId);
            if (targetId < 0)
            {
                if (!deliverToMap)
                    return 0f;
                var pull = new PollutionPull { Tile = tile, Requested = requested, FinalSlice = true };
                // Transfer records the net result for every tile below, so the
                // terminal slice must not write the same cleanup a second time.
                ToxicRainTransfer.MovePollution(
                    map, new List<PollutionPull> { pull }, cells, recordCleanup: false);
                source.delivered += pull.Removed;
                packs += pull.Packs;
                Changed(tile, -pull.Removed, allowNegative: false);
                return pull.Removed;
            }
            PlanetTile target = new PlanetTile(targetId, source.layerId);
            Find.WorldGrid[tile].pollution = Mathf.Max(0f, Find.WorldGrid[tile].pollution - requested);
            Find.WorldGrid[target].pollution = Mathf.Min(1f, Find.WorldGrid[target].pollution + requested);
            Changed(tile, -requested, allowNegative: true);
            Changed(target, requested, allowNegative: true);
            source.delivered += requested;
            return requested;
        }, deliverToColony: deliverToMap);
        RecordNetRemovals(map, sources, snapshot);
        return packs;
    }

    // Normal Toxic Rain (radius 1, deliverToMap = true): split the storm step's
    // total allowance evenly across all currently polluted bordering tiles,
    // redistributing unspent shares whenever a tile runs dry.
    private int TransferToMap(Map map, List<AttractorSource> sources, float allowance, List<IntVec3> cells,
        bool finalSlice)
    {
        var snapshot = new Dictionary<int, float>(sources.Count);
        var pollutions = new float[sources.Count];
        for (int i = 0; i < sources.Count; i++)
        {
            AttractorSource source = sources[i];
            Tile worldTile = Find.WorldGrid[new PlanetTile(source.tileId, source.layerId)];
            float p = worldTile?.pollution ?? 0f;
            snapshot[source.tileId] = p;
            pollutions[i] = p;
        }

        float[] allocations = ToxicRainTransferRules.DistributeBudget(pollutions, allowance);
        var pulls = new List<PollutionPull>(sources.Count);
        var pullSources = new List<AttractorSource>(sources.Count);
        for (int i = 0; i < sources.Count; i++)
        {
            float req = allocations[i];
            if (req <= ToxicRainTransferRules.AllocationEpsilon)
                continue;

            AttractorSource source = sources[i];
            PlanetTile tile = new PlanetTile(source.tileId, source.layerId);
            bool drainsTile = req >= pollutions[i] - ToxicRainTransferRules.AllocationEpsilon;
            pulls.Add(new PollutionPull
            {
                Tile = tile,
                Requested = req,
                FinalSlice = finalSlice || drainsTile
            });
            pullSources.Add(source);
        }

        if (pulls.Count == 0)
            return 0;

        // TransferToMap records net removals once below, so MovePollution must
        // not write duplicate entries to the restoration ledgers.
        ToxicRainTransfer.MovePollution(map, pulls, cells, recordCleanup: false);

        int packs = 0;
        for (int i = 0; i < pulls.Count; i++)
        {
            PollutionPull pull = pulls[i];
            pullSources[i].delivered += pull.Removed;
            packs += pull.Packs;
            Changed(pull.Tile, -pull.Removed, allowNegative: false);
        }

        RecordNetRemovals(map, sources, snapshot);
        return packs;
    }

    // AttractorFlow can touch the same tile several times in one transfer, and
    // the terminal slice goes through a different path. Record only the net
    // drop per tile, once, so the world ledger matches the overlay and does not
    // count a unit moved between two tiles as two cleanups.
    private static void RecordNetRemovals(Map map, List<AttractorSource> sources,
        Dictionary<int, float> before)
    {
        PlanetRestoration restoration = Find.World?.GetComponent<PlanetRestoration>();
        RestorationMapComponent mapLedger = map?.GetComponent<RestorationMapComponent>();
        if (restoration == null && mapLedger == null)
            return;

        for (int i = 0; i < sources.Count; i++)
        {
            AttractorSource source = sources[i];
            PlanetTile tile = new PlanetTile(source.tileId, source.layerId);
            Tile worldTile = Find.WorldGrid[tile];
            if (worldTile == null || !before.TryGetValue(source.tileId, out float was))
                continue;

            float removed = was - worldTile.pollution;
            if (removed <= 0.0000001f)
                continue;

            bool leftClear = worldTile.pollution <= 0f;
            restoration?.NoteRemoved(tile, removed, leftClear);
            mapLedger?.NoteAdjacentRemoved(tile, removed, leftClear);
        }
    }

    public static void WarnSettlements(PlanetTile home, List<AttractorSource> sources)
    {
        var affected = new HashSet<PlanetTile>(sources.Select(s => new PlanetTile(s.tileId, s.layerId)));
        List<string> names = Find.WorldObjects.Settlements.Where(s => s.Tile != home && affected.Contains(s.Tile))
            .Select(s => s.LabelCap.ToString()).ToList();
        if (names.Count > 0)
            Messages.Message("PoluxKeeper_AttractorSettlementWarning".Translate(string.Join(", ", names)), MessageTypeDefOf.CautionInput);
    }

    public override void WorldComponentTick()
    {
        if (Find.TickManager.TicksGame % 250 == 0)
            Reconcile();
    }

    public override void WorldComponentUpdate()
    {
        if (!WorldRendererUtility.WorldRendered || !showOverlay || PlanetLayer.Selected == null)
            return;
        if (overlay == null || overlay.planetLayer != PlanetLayer.Selected)
        {
            overlay?.Dispose();
            overlay = new AttractorPollutionLayer();
            overlay.Initialize(PlanetLayer.Selected);
            dirty = true;
        }
        if (dirty)
        {
            foreach (object ignored in overlay.Regenerate()) { }
            dirty = false;
        }
        overlay.Render();
    }

    public float ReducedFor(PlanetTile tile)
    {
        if (!tile.Valid)
            return 0f;

        AttractorDeposit deposit = deposits.Find(d => d.Tile == tile);
        if (deposit != null && deposit.amount > 0f)
            return 0f;

        float attractorReduced = deposit != null && deposit.amount < 0f ? -deposit.amount : 0f;
        float playerReduced = Find.World.GetComponent<PlanetRestoration>()?.GetRemoved(tile) ?? 0f;
        // New saves record attractor cleanup in both places. Older saves only
        // have the deposit, so take the larger value instead of adding them.
        return Mathf.Max(attractorReduced, playerReduced);
    }

    private PlanetRestoration cachedRestoration;

    private AttractorDeposit FindDeposit(PlanetTile tile)
    {
        for (int i = 0; i < deposits.Count; i++)
        {
            if (deposits[i].Tile == tile)
                return deposits[i];
        }
        return null;
    }

    public override void WorldComponentOnGUI()
    {
        if (!WorldRendererUtility.WorldRendered)
            return;
        Widgets.CheckboxLabeled(new Rect(15f, 125f, 230f, 30f), "PoluxKeeper_AttractorOverlay".Translate(), ref showOverlay);
        PlanetTile tile = GenWorld.MouseTile();
        if (!showOverlay || !tile.Valid)
            return;
        AttractorDeposit deposit = FindDeposit(tile);
        if (deposit != null && deposit.amount > 0f)
        {
            TooltipHandler.TipRegion(new Rect(Event.current.mousePosition.x, Event.current.mousePosition.y, 24f, 24f),
                "PoluxKeeper_AttractorTilePollution".Translate(Find.WorldGrid[tile].pollution.ToStringPercent(),
                    (deposit.amount * 100f).ToString("0.##")));
            return;
        }
        float attractorReduced = deposit != null && deposit.amount < 0f ? -deposit.amount : 0f;
        cachedRestoration ??= Find.World.GetComponent<PlanetRestoration>();
        float playerReduced = cachedRestoration?.GetRemoved(tile) ?? 0f;
        float reduced = Mathf.Max(attractorReduced, playerReduced);
        if (reduced > 0f)
        {
            TooltipHandler.TipRegion(new Rect(Event.current.mousePosition.x, Event.current.mousePosition.y, 24f, 24f),
                "PoluxKeeper_AttractorTileReduced".Translate(Find.WorldGrid[tile].pollution.ToStringPercent(),
                    (reduced * 100f).ToString("0.##")));
        }
    }
}

public sealed class AttractorPollutionLayer : WorldDrawLayer
{
    public override System.Collections.IEnumerable Regenerate()
    {
        foreach (object item in base.Regenerate())
            yield return item;
        var vertices = new List<Vector3>();
        var increased = new Dictionary<int, float>();
        var reduced = new Dictionary<int, float>();

        PlanetRestoration restoration = Find.World.GetComponent<PlanetRestoration>();
        if (restoration != null)
        {
            var restored = new List<RestoredTile>();
            restoration.CopyTiles(restored);
            for (int i = 0; i < restored.Count; i++)
            {
                RestoredTile tile = restored[i];
                if (tile.layerId != planetLayer.LayerID || tile.removed <= 0f)
                    continue;
                reduced[tile.tileId] = reduced.TryGetValue(tile.tileId, out float existing)
                    ? Mathf.Max(existing, tile.removed)
                    : tile.removed;
            }
        }

        AttractorPollution attractor = Find.World.GetComponent<AttractorPollution>();
        if (attractor != null)
        {
            foreach (AttractorDeposit deposit in attractor.Deposits)
            {
                if (deposit.layerId != planetLayer.LayerID)
                    continue;
                if (deposit.amount > 0f)
                {
                    increased[deposit.tileId] = deposit.amount;
                    reduced.Remove(deposit.tileId);
                }
                else if (deposit.amount < 0f)
                {
                    float drop = -deposit.amount;
                    reduced[deposit.tileId] = reduced.TryGetValue(deposit.tileId, out float existing)
                        ? Mathf.Max(existing, drop)
                        : drop;
                }
            }
        }

        foreach (KeyValuePair<int, float> entry in increased)
        {
            float strength = Mathf.Ceil(Mathf.Clamp01(entry.Value) * 20f) / 20f;
            Color color = new Color(1f, 0.08f, 0.04f, Mathf.Lerp(0.08f, 0.55f, strength));
            AddTile(new PlanetTile(entry.Key, planetLayer.LayerID), color, vertices);
        }

        foreach (KeyValuePair<int, float> entry in reduced)
        {
            float strength = Mathf.Ceil(Mathf.Clamp01(entry.Value) * 20f) / 20f;
            Color color = new Color(0.08f, 0.95f, 0.22f, Mathf.Lerp(0.08f, 0.55f, strength));
            AddTile(new PlanetTile(entry.Key, planetLayer.LayerID), color, vertices);
        }

        FinalizeMesh(MeshParts.All);
    }

    private void AddTile(PlanetTile tile, Color color, List<Vector3> vertices)
    {
        Material material = MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.WorldOverlayTransparentLit, color, 3520);
        LayerSubMesh mesh = GetSubMesh(material);
        Find.WorldGrid.GetTileVertices(tile, vertices);
        int start = mesh.verts.Count;
        for (int i = 0; i < vertices.Count; i++)
        {
            mesh.verts.Add(vertices[i] + vertices[i].normalized * 0.025f);
            mesh.uvs.Add(Vector2.zero);
            if (i < vertices.Count - 2)
            {
                mesh.tris.Add(start + i + 2);
                mesh.tris.Add(start + i + 1);
                mesh.tris.Add(start);
            }
        }
    }
}
