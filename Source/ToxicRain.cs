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
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

[DefOf]
public static class PoluxKeeperDefOf
{
    public static GameConditionDef ToxicRain;

    static PoluxKeeperDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(PoluxKeeperDefOf));
    }
}

// World-hex pollution does not diffuse. The only honest way to take it off a
// bordering tile is to subtract Tile.pollution. PolluteWorldAtTile cannot do
// this: a tile already at 100% is skipped and the change is written onto some
// other hex instead.
public static class ToxicRainTransfer
{
    public const int WastepackHitPoints = 2;

    public static bool HasPollutionToDrop(Map map)
    {
        return CountAvailablePacks(map) > 0 && HasOpenGround(map);
    }

    public static int Drop(Map map)
    {
        CompProperties_DissolutionEffectPollution props =
            ThingDefOf.Wastepack.GetCompProperties<CompProperties_DissolutionEffectPollution>();
        if (props == null || props.tilePollutionPerDissolution <= 0f || map?.Tile.Valid != true)
            return 0;

        float fraction = Mathf.Clamp(PoluxKeeper.Settings.toxicRainPercent, 0.01f, 0.25f);
        List<PlanetTile> neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);

        var sources = new List<Source>();
        for (int i = 0; i < neighbors.Count; i++)
        {
            Tile worldTile = Find.WorldGrid[neighbors[i]];
            if (worldTile == null || worldTile.pollution <= 0f)
                continue;

            float perPack = props.tilePollutionPerDissolution;
            if (worldTile.WaterCovered)
                perPack *= props.waterTilePollutionFactor;
            if (perPack <= 0f)
                continue;

            int packs = Mathf.FloorToInt(worldTile.pollution * fraction / perPack);
            if (packs <= 0)
                continue;

            sources.Add(new Source(neighbors[i], packs, perPack));
        }

        if (sources.Count == 0)
            return 0;

        List<IntVec3> cells = OpenCells(map);
        if (cells.Count == 0)
            return 0;

        cells.Shuffle();
        int placed = 0;
        int cursor = 0;
        int cellIndex = 0;
        int stackLimit = Mathf.Max(1, ThingDefOf.Wastepack.stackLimit);
        while (placed < TotalPacks(sources) && cellIndex < cells.Count * stackLimit)
        {
            int guard = 0;
            while (sources[cursor].Placed >= sources[cursor].Packs && guard < sources.Count)
            {
                cursor = (cursor + 1) % sources.Count;
                guard++;
            }

            if (sources[cursor].Placed >= sources[cursor].Packs)
                break;

            IntVec3 cell = cells[cellIndex % cells.Count];
            if (!TryDropWastepack(map, cell))
            {
                cells.RemoveAt(cellIndex % cells.Count);
                if (cells.Count == 0)
                    break;
                continue;
            }

            sources[cursor].Placed++;
            placed++;
            cursor = (cursor + 1) % sources.Count;
            cellIndex++;
        }

        for (int i = 0; i < sources.Count; i++)
        {
            if (sources[i].Placed <= 0)
                continue;

            Tile worldTile = Find.WorldGrid[sources[i].Tile];
            worldTile.pollution = Mathf.Max(0f, worldTile.pollution - sources[i].Placed * sources[i].PerPack);
            Find.World.renderer.Notify_TilePollutionChanged(sources[i].Tile);
        }

        return placed;
    }

    private static int CountAvailablePacks(Map map)
    {
        CompProperties_DissolutionEffectPollution props =
            ThingDefOf.Wastepack.GetCompProperties<CompProperties_DissolutionEffectPollution>();
        if (props == null || props.tilePollutionPerDissolution <= 0f || map?.Tile.Valid != true || !map.Tile.Layer.IsRootSurface)
            return 0;

        float fraction = Mathf.Clamp(PoluxKeeper.Settings.toxicRainPercent, 0.01f, 0.25f);
        List<PlanetTile> neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        int packs = 0;
        for (int i = 0; i < neighbors.Count; i++)
        {
            Tile worldTile = Find.WorldGrid[neighbors[i]];
            if (worldTile == null || worldTile.pollution <= 0f)
                continue;

            float perPack = props.tilePollutionPerDissolution;
            if (worldTile.WaterCovered)
                perPack *= props.waterTilePollutionFactor;
            if (perPack <= 0f)
                continue;

            packs += Mathf.FloorToInt(worldTile.pollution * fraction / perPack);
        }

        return packs;
    }

    private static bool HasOpenGround(Map map)
    {
        foreach (IntVec3 cell in map.AllCells)
        {
            if (IsOpenGround(cell, map))
                return true;
        }

        return false;
    }

    private static List<IntVec3> OpenCells(Map map)
    {
        var cells = new List<IntVec3>();
        foreach (IntVec3 cell in map.AllCells)
        {
            if (IsOpenGround(cell, map))
                cells.Add(cell);
        }

        return cells;
    }

    private static bool IsOpenGround(IntVec3 cell, Map map)
    {
        if (!cell.Standable(map) || cell.Roofed(map))
            return false;

        TerrainDef terrain = cell.GetTerrain(map);
        if (terrain == null || terrain.IsWater)
            return false;

        return cell.GetEdifice(map) == null && cell.GetFirstItem(map) == null && cell.GetFirstPawn(map) == null;
    }

    private static bool TryDropWastepack(Map map, IntVec3 cell)
    {
        if (cell.GetFirstItem(map) is Thing existing
            && existing.def == ThingDefOf.Wastepack
            && existing.stackCount < existing.def.stackLimit
            && existing.HitPoints <= WastepackHitPoints)
        {
            existing.stackCount++;
            return true;
        }

        if (!IsOpenGround(cell, map))
            return false;

        Thing pack = ThingMaker.MakeThing(ThingDefOf.Wastepack);
        pack.stackCount = 1;
        GenSpawn.Spawn(pack, cell, map);
        pack.HitPoints = Mathf.Min(WastepackHitPoints, pack.MaxHitPoints);
        pack.SetForbidden(true, false);
        return true;
    }

    private static int TotalPacks(List<Source> sources)
    {
        int total = 0;
        for (int i = 0; i < sources.Count; i++)
            total += sources[i].Packs;
        return total;
    }

    private sealed class Source
    {
        public readonly PlanetTile Tile;
        public readonly int Packs;
        public readonly float PerPack;
        public int Placed;

        public Source(PlanetTile tile, int packs, float perPack)
        {
            Tile = tile;
            Packs = packs;
            PerPack = perPack;
        }
    }
}

// One record per map for a single toxic-rain visit, shared by the weather
// worker and GameCondition_ToxicRain.Init. It is saved with the map, so a save
// or load in the middle of the rain cannot dump a second time. The worker
// clears it when the rain ends, so switching away and back is a new visit.
public sealed class ToxicRainMapComponent : MapComponent
{
    private bool dumpedThisVisit;
    private int packsDroppedThisVisit;

    public ToxicRainMapComponent(Map map) : base(map) { }

    public bool DumpedThisVisit => dumpedThisVisit;
    public int PacksDroppedThisVisit => packsDroppedThisVisit;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref dumpedThisVisit, "dumpedThisVisit", false);
        Scribe_Values.Look(ref packsDroppedThisVisit, "packsDroppedThisVisit", 0);
    }

    public void RecordDump(int packs)
    {
        dumpedThisVisit = packs > 0;
        packsDroppedThisVisit = packs;
    }

    public void EndVisit()
    {
        dumpedThisVisit = false;
        packsDroppedThisVisit = 0;
    }
}

public class WeatherWorker_ToxicRain : WeatherWorker
{
    private readonly WeatherDef weatherDef;

    public WeatherWorker_ToxicRain(WeatherDef def) : base(def)
    {
        weatherDef = def;
    }

    public override void OnWeatherStart(Map map)
    {
        base.OnWeatherStart(map);

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        if (record != null && record.DumpedThisVisit)
            return;

        record?.RecordDump(ToxicRainTransfer.Drop(map));
    }

    public override void OnWeatherEnd(Map map)
    {
        base.OnWeatherEnd(map);

        // TransitionTo has already installed the next weather. A transition to
        // the same def does not call OnWeatherStart, so keep this visit's record.
        if (map.weatherManager.curWeather != weatherDef)
            map.GetComponent<ToxicRainMapComponent>()?.EndVisit();
    }
}

public class GameCondition_ToxicRain : GameCondition_ForceWeather
{
    public int packsDropped;

    public override string LetterText => "PoluxKeeper_ToxicRainLetter".Translate(packsDropped);

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref packsDropped, "packsDropped", 0);
    }

    public override void Init()
    {
        base.Init();
        Map map = SingleMap;
        if (map == null)
            return;

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        WeatherDef toxicRainWeather = def?.weatherDef;
        if (record != null && record.DumpedThisVisit && toxicRainWeather != null
            && map.weatherManager.curWeather == toxicRainWeather)
        {
            // An incident can land during an already dumped rain visit. Reuse
            // that count so its letter reports the one dump without repeating it.
            packsDropped = record.PacksDroppedThisVisit;
            return;
        }

        packsDropped = ToxicRainTransfer.Drop(map);
        record?.RecordDump(packsDropped);
    }

    public override void GameConditionTick()
    {
        base.GameConditionTick();
        if (Find.TickManager.TicksGame % ToxicUtility.CheckInterval != 0)
            return;

        List<Map> affectedMaps = AffectedMaps;
        for (int i = 0; i < affectedMaps.Count; i++)
            PoisonPawns(affectedMaps[i]);
    }

    public override void End()
    {
        Map map = SingleMap;
        base.End();
        if (packsDropped <= 0 || map == null)
            return;

        map.weatherDecider.StartNextWeather();
    }

    // Same airborne toxic-buildup tick Toxic Fallout uses.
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

// A normal misc condition, including on Peaceful and Community Builder.
// baseChance and minRefireDays are set so it lands about three times as
// often as a heat wave. The extra gate is polluted neighbors.
public class IncidentWorker_ToxicRain : IncidentWorker_MakeGameCondition
{
    protected override bool CanFireNowSub(IncidentParms parms)
    {
        if (!base.CanFireNowSub(parms))
            return false;
        if (parms.target is not Map map)
            return false;
        if (!map.Tile.Valid || !map.Tile.Layer.IsRootSurface)
            return false;

        return ToxicRainTransfer.HasPollutionToDrop(map);
    }

    protected override bool TryExecuteWorker(IncidentParms parms)
    {
        if (parms.target is not Map map)
            return false;

        int duration = Mathf.RoundToInt(def.durationDays.RandomInRange * 60000f);
        GameCondition condition = GameConditionMaker.MakeCondition(def.gameCondition, duration);
        map.gameConditionManager.RegisterCondition(condition);

        if (condition is not GameCondition_ToxicRain toxic || toxic.packsDropped <= 0)
        {
            condition.suppressEndMessage = true;
            condition.End();
            return false;
        }

        parms.letterHyperlinkThingDefs = condition.def.letterHyperlinks;
        SendStandardLetter(def.letterLabel, condition.LetterText, def.letterDef, parms, LookTargets.Invalid);
        return true;
    }
}
