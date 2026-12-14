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

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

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

    // Rolling snapshots of maps that still exist. A final snapshot is normally
    // taken in MapRemoved, but keeping the latest one here means the numbers
    // survive a map that is removed without that callback ever running
    // (a force-quit while leaving, another mod removing the map, …).
    private List<AbandonedMapStats> mapSnapshots = new List<AbandonedMapStats>();

    public int Version { get; private set; }

    public PlanetRestoration(World world) : base(world) { }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref tiles, "tiles", LookMode.Deep);
        Scribe_Collections.Look(ref abandonedMaps, "abandonedMaps", LookMode.Deep);
        Scribe_Collections.Look(ref mapSnapshots, "mapSnapshots", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            if (tiles == null)
                tiles = new List<RestoredTile>();
            if (abandonedMaps == null)
                abandonedMaps = new List<AbandonedMapStats>();
            if (mapSnapshots == null)
                mapSnapshots = new List<AbandonedMapStats>();
            Version++;
        }
    }

    // Collected in MapRemoved, while the map's terrain and pollution grids
    // still exist. The map itself is not saved after abandonment.
    public void RecordAbandonedMap(AbandonedMapStats stats)
    {
        if (stats == null)
            return;

        Upsert(abandonedMaps, stats);

        // The map is gone now, so the rolling copy is no longer needed.
        mapSnapshots.RemoveAll(snapshot => snapshot != null && snapshot.uniqueId == stats.uniqueId);
        Version++;
    }

    // Refreshed while a map still exists. poluxgrove treats a snapshot as left
    // only when no live map carries the same uniqueId.
    public void RecordSnapshot(AbandonedMapStats stats)
    {
        Upsert(mapSnapshots, stats);
        Version++;
    }

    private static void Upsert(List<AbandonedMapStats> list, AbandonedMapStats stats)
    {
        if (stats == null)
            return;

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].uniqueId == stats.uniqueId)
            {
                list[i] = stats;
                return;
            }
        }

        list.Add(stats);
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
        Version++;
        Find.World?.GetComponent<AttractorPollution>()?.MarkDirty();
    }

    public float GetRemoved(PlanetTile tile)
    {
        if (!tile.Valid)
            return 0f;

        int layerId = tile.Layer.LayerID;
        for (int i = 0; i < tiles.Count; i++)
        {
            RestoredTile candidate = tiles[i];
            if (candidate != null && candidate.tileId == tile.tileId && candidate.layerId == layerId)
                return candidate.removed;
        }

        return 0f;
    }

    public void CopyTiles(List<RestoredTile> dest)
    {
        dest.Clear();
        for (int i = 0; i < tiles.Count; i++)
        {
            RestoredTile tile = tiles[i];
            if (tile != null && tile.removed > 0f)
                dest.Add(tile);
        }
    }

    // Abandoned entries first, then snapshots whose map is already gone.
    // Newest entries come first. A snapshot of a map that is still loaded
    // stays out of this list.
    public void CopyLeftMaps(List<AbandonedMapStats> dest)
    {
        dest.Clear();
        var seen = new HashSet<int>();
        AddLeftMaps(abandonedMaps, dest, seen, false);
        AddLeftMaps(mapSnapshots, dest, seen, true);
    }

    private static void AddLeftMaps(
        List<AbandonedMapStats> source,
        List<AbandonedMapStats> dest,
        HashSet<int> seen,
        bool skipLive)
    {
        for (int i = source.Count - 1; i >= 0; i--)
        {
            AbandonedMapStats stats = source[i];
            if (stats == null)
                continue;
            if (stats.uniqueId >= 0 && !seen.Add(stats.uniqueId))
                continue;
            if (skipLive && IsLive(stats.uniqueId))
                continue;
            dest.Add(stats);
        }
    }

    private static bool IsLive(int uniqueId)
    {
        List<Map> maps = Find.Maps;
        if (maps == null)
            return false;

        for (int i = 0; i < maps.Count; i++)
        {
            if (maps[i] != null && maps[i].uniqueID == uniqueId)
                return true;
        }

        return false;
    }
}

// Watches one map's ground pollution and adds each drop to that map's world
// tile. The first sample is only a baseline, so loading an old colony does
// not invent cleaning that happened before the ledger existed.
public sealed class RestorationMapComponent : MapComponent
{
    // Five in-game days. The final snapshot is still taken in MapRemoved; this
    // only keeps a recent copy in case that callback never runs.
    private const int SnapshotInterval = 300000;

    private int baselineCells = -1;
    private bool haveBaseline;
    private int atGenCells = -1;
    private int pendingCleanedCells;
    private bool groundCleanedOnce;
    private List<RestoredTile> adjacentTiles = new List<RestoredTile>();

    public RestorationMapComponent(Map map) : base(map) { }

    public int PollutionAtGenCells => atGenCells >= 0 ? atGenCells : ReadPollutionAtGen(map);

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref baselineCells, "baselineCells", -1);
        Scribe_Values.Look(ref haveBaseline, "haveBaseline", false);
        Scribe_Values.Look(ref atGenCells, "atGenCells", -1);
        Scribe_Values.Look(ref pendingCleanedCells, "pendingCleanedCells", 0);
        Scribe_Values.Look(ref groundCleanedOnce, "groundCleanedOnce", false);
        Scribe_Collections.Look(ref adjacentTiles, "adjacentTiles", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit && adjacentTiles == null)
            adjacentTiles = new List<RestoredTile>();
    }

    public void NoteCellCleaned()
    {
        if (!haveBaseline)
            return;

        if (!(PollutionBaggingScope.IsActive && groundCleanedOnce))
            pendingCleanedCells++;

        if (map?.pollutionGrid != null && map.pollutionGrid.TotalPollution == 0)
            groundCleanedOnce = true;
    }

    // Keep toxic-rain cleanup with the map that caused it, as well as in the
    // world ledger. This lets the saved map retain its contribution by neighbor.
    public void NoteAdjacentRemoved(PlanetTile tile, float amount, bool leftClear)
    {
        if (!tile.Valid || amount <= 0f)
            return;

        int layerId = tile.Layer.LayerID;
        RestoredTile record = null;
        for (int i = 0; i < adjacentTiles.Count; i++)
        {
            RestoredTile candidate = adjacentTiles[i];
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
            adjacentTiles.Add(record);
        }

        record.removed += amount;
        if (leftClear)
            record.cleared = true;
    }

    public override void MapGenerated()
    {
        base.MapGenerated();
        CaptureBaseline();
        if (map.pollutionGrid != null)
        {
            atGenCells = map.pollutionGrid.TotalPollution;
            if (atGenCells == 0)
                groundCleanedOnce = true;
        }
    }

    public override void FinalizeInit()
    {
        base.FinalizeInit();
        if (!haveBaseline)
            CaptureBaseline();
        if (atGenCells < 0)
            atGenCells = ReadPollutionAtGen(map);
        // Born-clean maps have already used their first full cleanup, even when
        // pollution is on the ground now. Only set the flag; a saved true stays
        // set. Maps that started polluted still earn it once the ground hits zero.
        if (atGenCells == 0
            || (map?.pollutionGrid != null && map.pollutionGrid.TotalPollution == 0))
            groundCleanedOnce = true;
        RecordSnapshot();
    }

    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (map.IsHashIntervalTick(250))
            Sample();
        if (map.IsHashIntervalTick(SnapshotInterval))
            RecordSnapshot();
    }

    public override void MapRemoved()
    {
        Sample();
        RecordAbandonedMap();
        base.MapRemoved();
    }

    internal void RecordSnapshot()
    {
        try
        {
            Find.World?.GetComponent<PlanetRestoration>()
                ?.RecordSnapshot(CaptureStats(isRemoval: false));
        }
        catch (Exception ex)
        {
            // A terrain rebuild must never break ticking for the map.
            Log.Warning("PoluxKeeper could not snapshot map " + map.uniqueID + ": " + ex);
        }
    }

    private void RecordAbandonedMap()
    {
        try
        {
            Find.World?.GetComponent<PlanetRestoration>()
                ?.RecordAbandonedMap(CaptureStats(isRemoval: true));
        }
        catch (Exception ex)
        {
            // Leaving a camp or a quest map must still finish removing that map.
            Log.Warning("PoluxKeeper could not record map " + map.uniqueID + ": " + ex);
        }
    }

    private AbandonedMapStats CaptureStats(bool isRemoval)
    {
        float atGen = atGenCells >= 0 ? atGenCells : ReadPollutionAtGen(map);
        return AbandonedMapStats.Capture(map, atGen, isRemoval);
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
        if (now == 0)
            groundCleanedOnce = true;

        int cleaned;
        if (PollutionGridSetPollutedPatch.IsApplied)
        {
            cleaned = pendingCleanedCells;
            pendingCleanedCells = 0;
            baselineCells = now;
        }
        else
        {
            cleaned = baselineCells - now;
            baselineCells = now;
        }

        if (cleaned <= 0)
            return;

        int pollutable = map.pollutionGrid.AllPollutableCells.Count;
        if (pollutable <= 0)
            return;

        Find.World?.GetComponent<PlanetRestoration>()
            ?.NoteRemoved(map.Tile, (float)cleaned / pollutable, now == 0);
    }

    // One obliterated wastepack is worth the cells that pack would dissolve
    // into. Once a map has reached 0% ground pollution, bagging is no longer
    // credited there, so only actual destruction (atomizers, Polux trees,
    // toxic rain) scores from that point on.
    public void NoteAtomizedCells(int cells)
    {
        if (cells <= 0 || map?.pollutionGrid == null || map.Tile.Valid != true)
            return;

        int pollutable = map.pollutionGrid.AllPollutableCells.Count;
        if (pollutable <= 0)
            return;

        Find.World?.GetComponent<PlanetRestoration>()
            ?.NoteRemoved(map.Tile, (float)cells / pollutable, map.pollutionGrid.TotalPollution == 0);
    }
}

// Tracks per-cell pollution transitions on a map:
// - unpolluted cells credit ground cleanup effort even when simultaneous rain
//   or wastepacks keep net pollution rising;
// - newly polluted cells notify automatic pollution cleanup so it restarts the
//   spiral if pollution appears inside the area already cleaned.
[HarmonyPatch(typeof(PollutionGrid), nameof(PollutionGrid.SetPolluted))]
internal static class PollutionGridSetPollutedPatch
{
    private const byte TransitionNone = 0;
    private const byte TransitionCleaned = 1;
    private const byte TransitionPolluted = 2;

    private static readonly AccessTools.FieldRef<PollutionGrid, Map> MapRef =
        AccessTools.FieldRefAccess<PollutionGrid, Map>("map");

    public static bool IsApplied;

    public static void Prefix(PollutionGrid __instance, IntVec3 cell, bool isPolluted, out byte __state)
    {
        if (__instance == null)
        {
            __state = TransitionNone;
            return;
        }

        bool wasPolluted = __instance.IsPolluted(cell);
        if (!isPolluted && wasPolluted)
            __state = TransitionCleaned;
        else if (isPolluted && !wasPolluted)
            __state = TransitionPolluted;
        else
            __state = TransitionNone;
    }

    public static void Postfix(PollutionGrid __instance, IntVec3 cell, byte __state)
    {
        if (__state == TransitionNone || __instance == null)
            return;

        if (__state == TransitionCleaned)
        {
            if (__instance.IsPolluted(cell))
                return;

            Map map = MapRef(__instance);
            map?.GetComponent<RestorationMapComponent>()?.NoteCellCleaned();
        }
        else if (__state == TransitionPolluted)
        {
            if (!__instance.IsPolluted(cell))
                return;

            Map map = MapRef(__instance);
            map?.GetComponent<AutoPollutionCleanupMapComponent>()?.NoteCellPolluted(cell);
        }
    }
}

// CompAtomizer.DoAtomize deletes one pack and leaves the pollution grid
// unchanged, so the ground-cleanup sample never sees it.
[HarmonyPatch(typeof(CompAtomizer), "DoAtomize")]
internal static class CompAtomizerDoAtomizePatch
{
    public static void Postfix(CompAtomizer __instance)
    {
        if (__instance?.parent == null)
            return;

        ThingDef accepted = __instance.Props?.thingDef;
        ThingDef wastepack = PoluxWasteUtility.WastepackDef;
        if (accepted == null || wastepack == null || accepted != wastepack)
            return;

        int cells = PoluxWasteUtility.CellsPerDissolution;
        if (cells <= 0)
            return;

        __instance.parent.MapHeld
            ?.GetComponent<RestorationMapComponent>()
            ?.NoteAtomizedCells(cells);
        __instance.parent.MapHeld
            ?.GetComponent<EcoQuestMapComponent>()
            ?.NotePackAtomized(1);
    }
}

// Tracks whether the current call stack is bagging ground pollution into
// wastepacks (colonist/mech ClearPollution or a Pollution Pump building)
// rather than destroying pollution directly (Polux tree).
internal static class PollutionBaggingScope
{
    [ThreadStatic]
    private static int depth;

    public static bool IsActive => depth > 0;

    public static void Enter()
    {
        depth++;
    }

    public static void Exit()
    {
        if (depth > 0)
            depth--;
    }
}

// Pollution Pump buildings have pumpsPerWastepack > 0 and bag ground pollution
// into wastepacks; Polux trees have pumpsPerWastepack == 0 and destroy
// pollution directly.
[HarmonyPatch(typeof(CompPollutionPump), "Pump")]
internal static class CompPollutionPumpBaggingPatch
{
    public static void Prefix(CompPollutionPump __instance, out bool __state)
    {
        __state = __instance?.Props != null && __instance.Props.pumpsPerWastepack > 0;
        if (__state)
            PollutionBaggingScope.Enter();
    }

    public static void Finalizer(bool __state)
    {
        if (__state)
            PollutionBaggingScope.Exit();
    }
}

// Wraps ClearPollution toil tick actions so ground cells bagged by colonists
// or Cleansweeper mechs run inside PollutionBaggingScope without patching
// compiler-generated closures that differ between RimWorld 1.6 and 1.7.
[HarmonyPatch(typeof(JobDriver_ClearPollution), "MakeNewToils")]
internal static class JobDriverClearPollutionBaggingPatch
{
    [HarmonyPostfix]
    public static IEnumerable<Toil> Postfix(IEnumerable<Toil> __result)
    {
        if (__result == null)
            return __result;

        return Wrap(__result);
    }

    private static IEnumerable<Toil> Wrap(IEnumerable<Toil> toils)
    {
        foreach (Toil toil in toils)
        {
            if (toil != null)
            {
                Action<int> vanillaTickInterval = toil.tickIntervalAction;
                if (vanillaTickInterval != null)
                {
                    toil.tickIntervalAction = delta =>
                    {
                        PollutionBaggingScope.Enter();
                        try
                        {
                            vanillaTickInterval(delta);
                        }
                        finally
                        {
                            PollutionBaggingScope.Exit();
                        }
                    };
                }

                Action vanillaTick = toil.tickAction;
                if (vanillaTick != null)
                {
                    toil.tickAction = () =>
                    {
                        PollutionBaggingScope.Enter();
                        try
                        {
                            vanillaTick();
                        }
                        finally
                        {
                            PollutionBaggingScope.Exit();
                        }
                    };
                }
            }

            yield return toil;
        }
    }
}
