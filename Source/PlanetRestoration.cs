/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxKeeper
 *
 * This file is licensed under the MIT License.
 *
 */

using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// One world tile we have taken pollution off. The amount only grows. Later
// decay, dumps, and new pollution do not erase a tile we already cleaned.
public sealed class RestoredTile : IExposable
{
    public int tileId = -1;
    public int layerId;
    public float removed;
    public bool cleared;

    public void ExposeData()
    {
        Scribe_Values.Look(ref tileId, "tileId", -1);
        Scribe_Values.Look(ref layerId, "layerId", 0);
        Scribe_Values.Look(ref removed, "removed", 0f);
        Scribe_Values.Look(ref cleared, "cleared", false);
    }
}

// Saved with the world, so abandoning a colony keeps every tile toxic rain
// and ground cleaning have already drawn down.
public sealed class PlanetRestoration : WorldComponent
{
    private List<RestoredTile> tiles = new List<RestoredTile>();
    private List<AbandonedMapStats> abandonedMaps = new List<AbandonedMapStats>();

    public PlanetRestoration(World world) : base(world) { }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref tiles, "tiles", LookMode.Deep);
        Scribe_Collections.Look(ref abandonedMaps, "abandonedMaps", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            if (tiles == null)
                tiles = new List<RestoredTile>();
            if (abandonedMaps == null)
                abandonedMaps = new List<AbandonedMapStats>();
        }
    }

    // Collected in MapRemoved, while the map's terrain and pollution grids
    // still exist. The map itself is not saved after abandonment.
    public void RecordAbandonedMap(AbandonedMapStats stats)
    {
        if (stats == null)
            return;

        for (int i = 0; i < abandonedMaps.Count; i++)
        {
            if (abandonedMaps[i].uniqueId == stats.uniqueId)
            {
                abandonedMaps[i] = stats;
                return;
            }
        }

        abandonedMaps.Add(stats);
    }

    // `leftClear` stays set once this write left the tile with nothing on it.
    // The stored pollution percent is not read back later, because decay and
    // other colonies keep moving that value.
    public void NoteRemoved(PlanetTile tile, float amount, bool leftClear)
    {
        if (!tile.Valid || amount <= 0f)
            return;

        int layerId = tile.Layer.LayerID;
        RestoredTile record = null;
        for (int i = 0; i < tiles.Count; i++)
        {
            RestoredTile candidate = tiles[i];
            if (candidate.tileId == tile.tileId && candidate.layerId == layerId)
            {
                record = candidate;
                break;
            }
        }

        if (record == null)
        {
            record = new RestoredTile
            {
                tileId = tile.tileId,
                layerId = layerId
            };
            tiles.Add(record);
        }

        record.removed += amount;
        if (leftClear)
            record.cleared = true;
    }
}

// Watches one map's ground pollution and adds each drop to that map's world
// tile. The first sample is only a baseline, so loading an old colony does
// not invent cleaning that happened before the ledger existed.
public sealed class RestorationMapComponent : MapComponent
{
    private int baselineCells = -1;
    private bool haveBaseline;
    private int atGenCells = -1;

    public RestorationMapComponent(Map map) : base(map) { }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref baselineCells, "baselineCells", -1);
        Scribe_Values.Look(ref haveBaseline, "haveBaseline", false);
        Scribe_Values.Look(ref atGenCells, "atGenCells", -1);
    }

    public override void MapGenerated()
    {
        base.MapGenerated();
        CaptureBaseline();
        if (map.pollutionGrid != null)
            atGenCells = map.pollutionGrid.TotalPollution;
    }

    public override void FinalizeInit()
    {
        base.FinalizeInit();
        if (!haveBaseline)
            CaptureBaseline();
        if (atGenCells < 0)
            atGenCells = ReadPollutionAtGen(map);
    }

    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (map.IsHashIntervalTick(250))
            Sample();
    }

    public override void MapRemoved()
    {
        RecordAbandonedMap();
        Sample();
        base.MapRemoved();
    }

    private void RecordAbandonedMap()
    {
        if (!map.IsPlayerHome)
            return;

        float atGen = atGenCells >= 0 ? atGenCells : ReadPollutionAtGen(map);
        AbandonedMapStats stats = AbandonedMapStats.Capture(map, atGen);
        Find.World?.GetComponent<PlanetRestoration>()?.RecordAbandonedMap(stats);
    }

    // PollutionInfo keeps this private, and only an old colony needs the
    // fallback: new colonies capture the value in MapGenerated.
    private static int ReadPollutionAtGen(Map map)
    {
        PollutionInfo info = map.GetComponent<PollutionInfo>();
        if (info == null)
            return -1;

        FieldInfo field = typeof(PollutionInfo).GetField(
            "pollutionAtGen",
            BindingFlags.Instance | BindingFlags.NonPublic);
        object value = field?.GetValue(info);
        return value is float cells ? (int)cells : -1;
    }

    private void CaptureBaseline()
    {
        if (map?.pollutionGrid == null || map.Tile.Valid != true)
            return;

        baselineCells = map.pollutionGrid.TotalPollution;
        haveBaseline = true;
    }

    private void Sample()
    {
        if (map?.pollutionGrid == null || map.Tile.Valid != true)
            return;

        if (!haveBaseline)
        {
            CaptureBaseline();
            return;
        }

        int now = map.pollutionGrid.TotalPollution;
        int delta = baselineCells - now;
        if (delta <= 0)
        {
            // An increase, from dissolved wastepacks or a dump, moves the
            // baseline up and does not take anything back off the ledger.
            baselineCells = now;
            return;
        }

        int pollutable = map.pollutionGrid.AllPollutableCells.Count;
        if (pollutable <= 0)
            return;

        baselineCells = now;
        Find.World?.GetComponent<PlanetRestoration>()
            ?.NoteRemoved(map.Tile, (float)delta / pollutable, now == 0);
    }
}
