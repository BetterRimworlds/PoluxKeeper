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
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public sealed class SaturationTileState : IExposable
{
    public int tileId = -1;
    public int layerId;
    public float pendingAllowance;

    public PlanetTile Tile => new PlanetTile(tileId, layerId);

    public void ExposeData()
    {
        Scribe_Values.Look(ref tileId, "tileId", -1);
        Scribe_Values.Look(ref layerId, "layerId", 0);
        Scribe_Values.Look(ref pendingAllowance, "pendingAllowance", 0f);
    }
}

// Driven continuously by Building_ToxicRainAttractor. Pulls all bordering world
// pollution onto the map at 10% per 12 hours with thunder and lightning until
// the map hits 100.0% pollution, all bordering pollution reaches 0.00%, or a
// solar flare or power outage stops the machine.
public class GameCondition_SaturationStorm : GameCondition_ForceWeather
{
    public int elapsedTicks;
    public int ticksSinceLastDrop;
    public int packsDropped;
    private List<SaturationTileState> tiles = new List<SaturationTileState>();

    private readonly List<IntVec3> landingCells = new List<IntVec3>();
    private readonly List<PollutionPull> pullBuffer = new List<PollutionPull>();
    private Building_ToxicRainAttractor cachedAttractor;
    private int powerGraceTicks = 2;
    private bool stoppedByAttractor;
    private bool ending;

    public override string LetterText => "PoluxKeeper_SaturationStormLetter".Translate(
        (Building_ToxicRainAttractor.MaxRunWatts / 1000f).ToString("0.###"));

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref elapsedTicks, "elapsedTicks", 0);
        Scribe_Values.Look(ref ticksSinceLastDrop, "ticksSinceLastDrop", 0);
        Scribe_Values.Look(ref packsDropped, "packsDropped", 0);
        Scribe_Collections.Look(ref tiles, "tiles", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            tiles ??= new List<SaturationTileState>();
            powerGraceTicks = 2;
        }
    }

    public override void Init()
    {
        base.Init();
        Permanent = true;
        powerGraceTicks = 2;
        EnsureBorderTiles(SingleMap);
    }

    public void StopFromAttractor()
    {
        if (ending)
            return;

        stoppedByAttractor = true;
        suppressEndMessage = true;
        End();
    }

    public override void GameConditionTick()
    {
        base.GameConditionTick();
        if (ending)
            return;

        Map map = SingleMap;
        if (map == null)
        {
            End();
            return;
        }

        if (powerGraceTicks > 0)
            powerGraceTicks--;

        elapsedTicks++;
        ticksSinceLastDrop++;

        if (elapsedTicks % GenTicks.TickRareInterval == 0)
        {
            if (StepRare(map))
                return;
        }

        if (Find.TickManager.TicksGame % ToxicUtility.CheckInterval != 0)
            return;

        List<Map> affectedMaps = AffectedMaps;
        for (int i = 0; i < affectedMaps.Count; i++)
            PoisonPawns(affectedMaps[i]);
    }

    // Returns true if the storm ended during this rare tick.
    private bool StepRare(Map map)
    {
        EnsureBorderTiles(map);
        Building_ToxicRainAttractor attractor = FindAttractor(map);
        bool attractorAvailable = attractor != null && attractor.Spawned && !attractor.Destroyed
            && attractor.IsRunningSaturationStorm;
        bool solarFlare = Building_ToxicRainAttractor.IsSolarFlareActive(map);
        bool hasPower = powerGraceTicks > 0
            ? attractorAvailable && !map.gameConditionManager.ElectricityDisabled(map)
            : attractorAvailable && attractor.HasPowerForSaturationStorm();

        GetMapPollutionCounts(map, out int pollutedCells, out int pollutableCells);
        float maxBorder = MaxBorderPollution();

        SaturationStopReason reason = SaturationStormRules.EvaluateStopReason(
            attractorAvailable,
            solarFlare,
            hasPower,
            pollutedCells,
            pollutableCells,
            maxBorder);
        if (reason != SaturationStopReason.None)
        {
            StopWithReason(reason, map, attractor);
            return true;
        }

        if (ticksSinceLastDrop >= SaturationStormRules.DropIntervalTicks)
        {
            DropBatch(map, ticksSinceLastDrop);
            ticksSinceLastDrop = 0;

            GetMapPollutionCounts(map, out pollutedCells, out pollutableCells);
            maxBorder = MaxBorderPollution();
            reason = SaturationStormRules.EvaluateStopReason(
                attractorAvailable,
                solarFlare,
                hasPower,
                pollutedCells,
                pollutableCells,
                maxBorder);
            if (reason != SaturationStopReason.None)
            {
                StopWithReason(reason, map, attractor);
                return true;
            }
        }

        return false;
    }

    public override void End()
    {
        if (ending)
            return;

        ending = true;
        Map map = SingleMap;
        bool wasCurrentWeather = map != null && def?.weatherDef != null
            && map.weatherManager.curWeather == def.weatherDef;

        base.End();
        if (map == null)
            return;

        if (wasCurrentWeather)
            map.weatherDecider.StartNextWeather();

        if (!stoppedByAttractor)
            FindAttractor(map)?.NotifySaturationStormEnded();
    }

    private void EnsureBorderTiles(Map map)
    {
        if (tiles.Count > 0 || map?.Tile.Valid != true)
            return;

        var neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        for (int i = 0; i < neighbors.Count; i++)
        {
            PlanetTile neighbor = neighbors[i];
            if (!neighbor.Valid)
                continue;

            tiles.Add(new SaturationTileState
            {
                tileId = neighbor.tileId,
                layerId = neighbor.Layer.LayerID,
                pendingAllowance = 0f
            });
        }
    }

    private float MaxBorderPollution()
    {
        float max = 0f;
        for (int i = 0; i < tiles.Count; i++)
        {
            PlanetTile tile = tiles[i].Tile;
            if (AttractorPollution.IsLoadedMapTile(tile))
                continue;

            Tile worldTile = Find.WorldGrid[tile];
            if (worldTile != null && worldTile.pollution > max)
                max = worldTile.pollution;
        }

        return max;
    }

    private void DropBatch(Map map, int ticks)
    {
        pullBuffer.Clear();
        for (int i = 0; i < tiles.Count; i++)
        {
            SaturationTileState state = tiles[i];
            PlanetTile tile = state.Tile;
            if (AttractorPollution.IsLoadedMapTile(tile))
            {
                state.pendingAllowance = 0f;
                continue;
            }

            Tile worldTile = Find.WorldGrid[tile];
            if (worldTile == null || worldTile.pollution <= SaturationStormRules.BorderCleanEpsilon)
            {
                state.pendingAllowance = 0f;
                continue;
            }

            float requested = SaturationStormRules.NextPendingAllowance(state.pendingAllowance, ticks);
            bool finalSlice = SaturationStormRules.ShouldUseFinalSlice(worldTile.pollution, requested);
            pullBuffer.Add(new PollutionPull
            {
                Tile = tile,
                Requested = requested,
                FinalSlice = finalSlice
            });
        }

        if (pullBuffer.Count == 0)
            return;

        landingCells.Clear();
        ToxicRainTransfer.MovePollution(map, pullBuffer, landingCells, recordCleanup: true);
        landingCells.Clear();

        bool anyRemoved = false;
        for (int i = 0; i < pullBuffer.Count; i++)
        {
            PollutionPull pull = pullBuffer[i];
            packsDropped += pull.Packs;
            if (pull.Removed > 0f)
                anyRemoved = true;

            Tile worldTile = Find.WorldGrid[pull.Tile];
            float after = worldTile?.pollution ?? 0f;
            if (worldTile != null && after > 0f && after <= SaturationStormRules.BorderCleanEpsilon)
            {
                worldTile.pollution = 0f;
                Find.World.renderer.Notify_TilePollutionChanged(pull.Tile);
                after = 0f;
            }

            for (int j = 0; j < tiles.Count; j++)
            {
                if (tiles[j].Tile == pull.Tile)
                {
                    tiles[j].pendingAllowance = SaturationStormRules.RemainingPendingAfterTransfer(
                        pull.Requested,
                        pull.Removed,
                        after);
                    break;
                }
            }
        }

        if (anyRemoved)
            Find.World?.GetComponent<AttractorPollution>()?.MarkDirty();
    }

    private void StopWithReason(
        SaturationStopReason reason,
        Map map,
        Building_ToxicRainAttractor attractor)
    {
        LookTargets target = attractor != null && attractor.Spawned
            ? new LookTargets(attractor)
            : LookTargets.Invalid;

        switch (reason)
        {
            case SaturationStopReason.MapSaturated:
                Messages.Message(
                    "PoluxKeeper_SaturationStormStoppedSaturated".Translate(),
                    target,
                    MessageTypeDefOf.NeutralEvent);
                break;
            case SaturationStopReason.BorderClean:
                Messages.Message(
                    "PoluxKeeper_SaturationStormStoppedClean".Translate(),
                    target,
                    MessageTypeDefOf.PositiveEvent);
                break;
            case SaturationStopReason.SolarFlare:
                Messages.Message(
                    "PoluxKeeper_SaturationStormStoppedSolarFlare".Translate(),
                    target,
                    MessageTypeDefOf.NegativeEvent);
                break;
            case SaturationStopReason.PowerLost:
                Messages.Message(
                    "PoluxKeeper_SaturationStormStoppedPowerLost".Translate(),
                    target,
                    MessageTypeDefOf.NegativeEvent);
                break;
        }

        suppressEndMessage = true;
        End();
    }

    private Building_ToxicRainAttractor FindAttractor(Map map)
    {
        if (cachedAttractor != null && cachedAttractor.Spawned && cachedAttractor.Map == map)
            return cachedAttractor;

        cachedAttractor = null;
        if (map == null)
            return null;

        ThingDef attractorDef = DefDatabase<ThingDef>.GetNamedSilentFail("ToxicRainAttractor");
        if (attractorDef == null)
            return null;

        List<Thing> things = map.listerThings.ThingsOfDef(attractorDef);
        for (int i = 0; i < things.Count; i++)
        {
            if (things[i] is Building_ToxicRainAttractor found && found.Spawned)
            {
                cachedAttractor = found;
                return found;
            }
        }

        return null;
    }

    private static void GetMapPollutionCounts(Map map, out int pollutedCells, out int pollutableCells)
    {
        PollutionGrid grid = map?.pollutionGrid;
        if (grid == null)
        {
            pollutedCells = 0;
            pollutableCells = 0;
            return;
        }

        pollutedCells = grid.TotalPollution;
        pollutableCells = grid.AllPollutableCells.Count;
    }

    private static void PoisonPawns(Map map)
    {
        IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < pawns.Count; i++)
        {
            if (!pawns[i].kindDef.immuneToGameConditionEffects)
                ToxicUtility.DoAirbornePawnToxicDamage(pawns[i]);
        }
    }
}
