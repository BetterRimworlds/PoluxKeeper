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
    public static GameConditionDef ToxicRainWeather;

    static PoluxKeeperDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(PoluxKeeperDefOf));
    }
}

// The attractor def is marked MayRequire Royalty, so it is absent when that
// DLC is disabled. A DefOf entry would fail mod startup in that case.
public static class AttractorDef
{
    public static GameConditionDef Condition =>
        DefDatabase<GameConditionDef>.GetNamedSilentFail("ToxicRainAttractor");
}

// One percentage is rolled per toxic-rain entry. Most entries land in the
// 5-10% band, but the whole 1-20% range remains possible.
public static class ToxicRainEvent
{
    public const int MinPercent = 1;
    public const int MaxPercent = 20;

    // Index 0 is unused. Entries 1-20 sum to 100.
    private static readonly int[] PercentWeights =
    {
        0,
        2, 3, 3, 4,
        9, 10, 11, 11, 10, 9,
        6, 5, 4, 3, 3,
        2, 2, 1, 1, 1
    };

    // The duration curve is straight in log(percent) between these anchors.
    private static readonly float[] AnchorPercents = { 1f, 5f, 8f, 20f };
    private static readonly float[] AnchorDays = { 1f, 3f, 6f, 15f };

    public static int RollPercent()
    {
        int roll = Rand.RangeInclusive(0, 99);
        for (int percent = MinPercent; percent <= MaxPercent; percent++)
        {
            roll -= PercentWeights[percent];
            if (roll < 0)
                return percent;
        }

        return MaxPercent;
    }

    public static float RemovalFor(int percent)
    {
        return Mathf.Clamp(percent, MinPercent, MaxPercent) / 100f;
    }

    public static float DaysForPercent(int percent)
    {
        float clamped = Mathf.Clamp(percent, MinPercent, MaxPercent);
        for (int i = 0; i < AnchorPercents.Length - 1; i++)
        {
            if (clamped > AnchorPercents[i + 1])
                continue;

            float position = Mathf.Log(clamped / AnchorPercents[i]);
            float span = Mathf.Log(AnchorPercents[i + 1] / AnchorPercents[i]);
            return Mathf.Lerp(AnchorDays[i], AnchorDays[i + 1], position / span);
        }

        return AnchorDays[AnchorDays.Length - 1];
    }

    public static int TicksForPercent(int percent)
    {
        return Mathf.RoundToInt(DaysForPercent(percent) * 60000f);
    }
}

// World-hex pollution does not diffuse. The only honest way to take it off a
// bordering tile is to subtract Tile.pollution. PolluteWorldAtTile cannot do
// this: a tile already at 100% is skipped and the change is written onto some
// other hex instead.
public static class ToxicRainTransfer
{
    public const int WastepackHitPoints = 2;

    // The rolled percent is the amount of pollution removed, not a fraction of
    // whatever remains. A 5% roll takes five points off the tile; a tile with
    // less than five points left is cleansed to zero.
    public static bool HasPollutionToDrop(Map map)
    {
        CompProperties_DissolutionEffectPollution props =
            ThingDefOf.Wastepack.GetCompProperties<CompProperties_DissolutionEffectPollution>();
        if (props == null || props.tilePollutionPerDissolution <= 0f || map?.Tile.Valid != true
            || !map.Tile.Layer.IsRootSurface || !HasOpenGround(map))
            return false;

        List<PlanetTile> neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        for (int i = 0; i < neighbors.Count; i++)
        {
            Tile worldTile = Find.WorldGrid[neighbors[i]];
            if (worldTile == null || worldTile.pollution <= 0f)
                continue;

            float perPack = props.tilePollutionPerDissolution;
            if (worldTile.WaterCovered)
                perPack *= props.waterTilePollutionFactor;
            if (perPack > 0f)
                return true;
        }

        return false;
    }

    public static int Drop(Map map, int percent)
    {
        CompProperties_DissolutionEffectPollution props =
            ThingDefOf.Wastepack.GetCompProperties<CompProperties_DissolutionEffectPollution>();
        if (props == null || props.tilePollutionPerDissolution <= 0f || map?.Tile.Valid != true)
            return 0;

        float removal = ToxicRainEvent.RemovalFor(percent);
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

            float removedHere = Mathf.Min(worldTile.pollution, removal);
            int packs = Mathf.CeilToInt(removedHere / perPack - 0.0001f);
            if (packs <= 0)
                packs = 1;

            sources.Add(new Source(neighbors[i], packs, perPack));
        }

        if (sources.Count == 0)
            return 0;

        List<IntVec3> cells = OpenCells(map);
        cells.Shuffle();
        return Place(map, sources, cells);
    }

    // Moves a requested amount of pollution off each tile, as whole wastepacks.
    // A partial slice places only whole packs. The closing slice rounds the
    // remainder up the same way a toxic-rain visit does. Cells is reused and
    // filled once so a long attractor run does not rescan the map every tick.
    public static void MovePollution(Map map, List<PollutionPull> pulls, List<IntVec3> cells)
    {
        CompProperties_DissolutionEffectPollution props =
            ThingDefOf.Wastepack.GetCompProperties<CompProperties_DissolutionEffectPollution>();
        if (props == null || props.tilePollutionPerDissolution <= 0f || map?.Tile.Valid != true
            || pulls == null || pulls.Count == 0)
            return;

        var sources = new List<Source>();
        for (int i = 0; i < pulls.Count; i++)
        {
            PollutionPull pull = pulls[i];
            pull.Removed = 0f;
            pull.Packs = 0;
            if (pull.Requested <= 0f || !pull.Tile.Valid)
                continue;

            Tile worldTile = Find.WorldGrid[pull.Tile];
            if (worldTile == null || worldTile.pollution <= 0f)
                continue;

            float perPack = props.tilePollutionPerDissolution;
            if (worldTile.WaterCovered)
                perPack *= props.waterTilePollutionFactor;
            if (perPack <= 0f)
                continue;

            float removedHere = Mathf.Min(worldTile.pollution, pull.Requested);
            int packs = pull.FinalSlice
                ? Mathf.CeilToInt(removedHere / perPack - 0.0001f)
                : Mathf.FloorToInt(removedHere / perPack + 0.0001f);
            if (packs <= 0)
                continue;

            sources.Add(new Source(pull.Tile, packs, perPack, removedHere));
        }

        if (cells != null && cells.Count == 0)
        {
            List<IntVec3> open = OpenCells(map);
            open.Shuffle();
            cells.AddRange(open);
        }

        Place(map, sources, cells ?? OpenCells(map));

        for (int i = 0; i < sources.Count; i++)
        {
            for (int j = 0; j < pulls.Count; j++)
            {
                if (pulls[j].Tile != sources[i].Tile)
                    continue;

                pulls[j].Removed = sources[i].Removed;
                pulls[j].Packs = sources[i].Placed;
                break;
            }
        }
    }

    private static int Place(Map map, List<Source> sources, List<IntVec3> cells)
    {
        if (sources == null || sources.Count == 0 || cells == null || cells.Count == 0 || map == null)
            return 0;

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
            float before = worldTile.pollution;
            worldTile.pollution = Mathf.Max(0f, before - Mathf.Min(sources[i].MaxRemoval, sources[i].Placed * sources[i].PerPack));
            Find.World.renderer.Notify_TilePollutionChanged(sources[i].Tile);
            float removed = before - worldTile.pollution;
            sources[i].Removed = removed;
            bool leftClear = worldTile.pollution <= 0f;
            // Record the pollution that actually left this world tile.
            // Years of visits add onto the same records, and abandon keeps the
            // world-level total even after this map's own record is gone.
            Find.World?.GetComponent<PlanetRestoration>()
                ?.NoteRemoved(sources[i].Tile, removed, leftClear);
            map.GetComponent<RestorationMapComponent>()
                ?.NoteAdjacentRemoved(sources[i].Tile, removed, leftClear);
        }

        return placed;
    }

    public static bool HasOpenGround(Map map)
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
        public readonly float MaxRemoval;
        public int Placed;
        public float Removed;

        public Source(PlanetTile tile, int packs, float perPack, float maxRemoval = float.MaxValue)
        {
            Tile = tile;
            Packs = packs;
            PerPack = perPack;
            MaxRemoval = maxRemoval;
        }
    }
}

// One requested subtraction for ToxicRainTransfer.MovePollution.
public sealed class PollutionPull
{
    public PlanetTile Tile;
    public float Requested;
    public bool FinalSlice;
    public float Removed;
    public int Packs;
}

// One record per map for a single toxic-rain visit, shared by the weather
// worker and GameCondition_ToxicRain.Init. It is saved with the map, so a save
// or load in the middle of the rain cannot dump a second time. The worker
// clears it when the rain ends, so switching away and back is a new visit.
public sealed class ToxicRainMapComponent : MapComponent
{
    private bool visitStarted;
    private int percentThisVisit;
    private int packsDroppedThisVisit;
    private bool attractorVisit;
    private bool localVisit;
    private int attractorDurationTicks;

    public ToxicRainMapComponent(Map map) : base(map) { }

    public bool VisitStarted => visitStarted;
    public int PercentThisVisit => percentThisVisit;
    public int PacksDroppedThisVisit => packsDroppedThisVisit;
    public bool AttractorVisit => attractorVisit;
    public bool LocalVisit => localVisit;
    public int AttractorDurationTicks => attractorDurationTicks;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref visitStarted, "visitStarted", false);
        Scribe_Values.Look(ref percentThisVisit, "percentThisVisit", 0);
        Scribe_Values.Look(ref packsDroppedThisVisit, "packsDroppedThisVisit", 0);
        Scribe_Values.Look(ref attractorVisit, "attractorVisit", false);
        Scribe_Values.Look(ref localVisit, "localVisit", false);
        Scribe_Values.Look(ref attractorDurationTicks, "attractorDurationTicks", 0);
    }

    public void BeginVisit(int percent)
    {
        visitStarted = true;
        percentThisVisit = percent;
        packsDroppedThisVisit = 0;
        localVisit = false;
    }

    // The attractor owns this visit. Weather entry and the incident must not
    // take a second share off the neighboring tiles while it is set.
    public void BeginAttractorVisit(int percent, int durationTicks)
    {
        visitStarted = true;
        percentThisVisit = percent;
        packsDroppedThisVisit = 0;
        attractorVisit = true;
        localVisit = false;
        attractorDurationTicks = durationTicks;
    }

    // The local action also suppresses a second drop, but its rain uses the
    // ordinary ToxicRain condition and keeps the selected intensity.
    public void BeginLocalVisit(int percent, int durationTicks)
    {
        BeginAttractorVisit(percent, durationTicks);
        localVisit = true;
    }

    public void SetAttractorRemaining(int ticks)
    {
        attractorDurationTicks = ticks;
    }

    public void RecordDump(int packs)
    {
        packsDroppedThisVisit = packs;
    }

    public void EndVisit()
    {
        visitStarted = false;
        percentThisVisit = 0;
        packsDroppedThisVisit = 0;
        attractorVisit = false;
        localVisit = false;
        attractorDurationTicks = 0;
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
        if ((record != null && record.AttractorVisit)
            || (AttractorDef.Condition != null && map.gameConditionManager.GetActiveCondition(AttractorDef.Condition) != null))
            return;

        if (record == null)
        {
            ToxicRainTransfer.Drop(map, ToxicRainEvent.RollPercent());
            return;
        }

        bool newVisit = !record.VisitStarted;
        if (newVisit)
        {
            int percent = ToxicRainEvent.RollPercent();
            record.BeginVisit(percent);
            record.RecordDump(ToxicRainTransfer.Drop(map, percent));
        }

        GameCondition_ToxicRain weatherCondition =
            map.gameConditionManager.GetActiveCondition(PoluxKeeperDefOf.ToxicRainWeather)
                as GameCondition_ToxicRain;
        GameCondition_ToxicRain incidentCondition =
            map.gameConditionManager.GetActiveCondition(PoluxKeeperDefOf.ToxicRain)
                as GameCondition_ToxicRain;

        if (weatherCondition != null)
        {
            if (newVisit)
                weatherCondition.RefreshVisit(record.PercentThisVisit, record.PacksDroppedThisVisit);
        }
        else if (incidentCondition != null)
        {
            if (newVisit)
                incidentCondition.RefreshVisit(record.PercentThisVisit, record.PacksDroppedThisVisit);
        }
        else
        {
            weatherCondition = (GameCondition_ToxicRain)GameConditionMaker.MakeCondition(
                PoluxKeeperDefOf.ToxicRainWeather);
            weatherCondition.rainPercent = record.PercentThisVisit;
            weatherCondition.suppressEndMessage = true;
            map.gameConditionManager.RegisterCondition(weatherCondition);
        }
    }

    public override void OnWeatherEnd(Map map)
    {
        base.OnWeatherEnd(map);

        // TransitionTo has already installed the next weather. A transition to
        // the same def does not call OnWeatherStart, so keep this visit's record.
        if (map.weatherManager.curWeather == weatherDef)
            return;

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        if (record != null && !record.AttractorVisit)
            record.EndVisit();
    }
}

public class GameCondition_ToxicRain : GameCondition_ForceWeather
{
    public int packsDropped;
    public int rainPercent;

    public override string LetterText => "PoluxKeeper_ToxicRainLetter".Translate(packsDropped);

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref packsDropped, "packsDropped", 0);
        Scribe_Values.Look(ref rainPercent, "rainPercent", 0);
    }

    public override void Init()
    {
        base.Init();
        Map map = SingleMap;
        if (map == null)
            return;

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        if (record != null && record.AttractorVisit)
        {
            // The building moves pollution across the cycle. Another condition
            // that starts during the cycle must not take the neighboring tiles.
            rainPercent = record.PercentThisVisit;
            packsDropped = 0;
            if (record.LocalVisit)
            {
                // A local action is a normal toxic rain event whose amount and
                // duration come from the attractor's selected intensity.
                Duration = Mathf.Max(GenTicks.TickRareInterval * 2, record.AttractorDurationTicks);
                return;
            }

            GameConditionDef attractor = AttractorDef.Condition;
            Duration = attractor != null && def == attractor
                ? Mathf.Max(GenTicks.TickRareInterval * 2, record.AttractorDurationTicks)
                : 1;
            return;
        }

        WeatherDef toxicRainWeather = def?.weatherDef;
        if (record != null && record.VisitStarted && toxicRainWeather != null
            && map.weatherManager.curWeather == toxicRainWeather)
        {
            // A weather entry, or an incident during one, already ran the one
            // transfer for this visit. Reuse its percentage and pack count.
            packsDropped = record.PacksDroppedThisVisit;
            rainPercent = record.PercentThisVisit;
        }
        else
        {
            int percent = rainPercent >= ToxicRainEvent.MinPercent
                && rainPercent <= ToxicRainEvent.MaxPercent
                ? rainPercent
                : ToxicRainEvent.RollPercent();

            record?.BeginVisit(percent);
            packsDropped = ToxicRainTransfer.Drop(map, percent);
            record?.RecordDump(packsDropped);
            rainPercent = percent;
        }

        Duration = ToxicRainEvent.TicksForPercent(rainPercent);
    }

    public void RefreshVisit(int percent, int packs)
    {
        rainPercent = percent;
        packsDropped = packs;
        Duration = TicksPassed + ToxicRainEvent.TicksForPercent(percent);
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
        bool wasCurrentWeather = map != null && def?.weatherDef != null
            && map.weatherManager.curWeather == def.weatherDef;

        base.End();
        if (map == null)
            return;

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        // Ending the incident or a weather entry must not clear rain the
        // attractor is still holding on this map.
        GameConditionDef attractor = AttractorDef.Condition;
        bool attractorHolds = attractor != null
            && def != attractor
            && record?.AttractorVisit == true
            && map.gameConditionManager.ConditionIsActive(attractor);

        if (wasCurrentWeather && !attractorHolds)
        {
            map.weatherDecider.StartNextWeather();
        }
        else if (!wasCurrentWeather && record?.AttractorVisit != true)
        {
            // An incident that dropped nothing never forced the weather, so its
            // visit record has to be cleared here instead of in OnWeatherEnd.
            record?.EndVisit();
        }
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

        // A local or attractor cycle already owns this map's toxic rain.
        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        if (record != null && record.AttractorVisit)
            return false;

        return ToxicRainTransfer.HasPollutionToDrop(map);
    }

    protected override bool TryExecuteWorker(IncidentParms parms)
    {
        if (parms.target is not Map map)
            return false;

        GameCondition condition = GameConditionMaker.MakeCondition(def.gameCondition);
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
