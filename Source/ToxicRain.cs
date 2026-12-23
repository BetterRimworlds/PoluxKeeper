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
    public static GameConditionDef SaturationStorm;
    public static GameConditionDef SolarFlare;

    static PoluxKeeperDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(PoluxKeeperDefOf));
    }
}

public static class ToxicRainEvent
{
    public const int MinDays = 1;
    public const int MaxDays = 15;

    // The separate regional attractor mode still selects whole pollution points.
    public const int MinPercent = 1;
    public const int MaxPercent = 20;

    // The old roll weights grouped by their nearest whole-day duration.
    private static readonly int[] DayWeights =
    {
        0,
        2, 6, 13, 10, 11, 11, 10, 9, 6, 5, 7, 3, 4, 2, 1
    };

    // The duration curve is straight in log(percent) between these anchors.
    private static readonly float[] AnchorPercents = { 1f, 5f, 8f, 20f };
    private static readonly float[] AnchorDays = { 1f, 3f, 6f, 15f };

    public static int RollDays()
    {
        int roll = Rand.RangeInclusive(0, 99);
        for (int days = MinDays; days <= MaxDays; days++)
        {
            roll -= DayWeights[days];
            if (roll < 0)
                return days;
        }

        return MaxDays;
    }

    public static float RemovalPointsForDays(int days)
    {
        days = Mathf.Clamp(days, MinDays, MaxDays);
        return days * (days + 20) / 21f;
    }

    public static int TicksForDays(int days) => Mathf.Clamp(days, MinDays, MaxDays) * 60000;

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

    public const int MinDumpIntervalTicks = 30000;
    public const int MaxDumpIntervalTicks = 75000;

    public static int TicksForPercent(int percent)
    {
        return Mathf.RoundToInt(DaysForPercent(percent) * 60000f);
    }

    public static int RollDumpIntervalTicks(int remainingTicks)
    {
        if (remainingTicks <= 0)
            return 0;

        int max = Mathf.Min(MaxDumpIntervalTicks, remainingTicks);
        int min = Mathf.Min(MinDumpIntervalTicks, max);
        return Rand.RangeInclusive(min, max);
    }
}

// World-hex pollution does not diffuse. The only honest way to take it off a
// bordering tile is to subtract Tile.pollution. PolluteWorldAtTile cannot do
// this: a tile already at 100% is skipped and the change is written onto some
// other hex instead.
public static class ToxicRainTransfer
{
    public const int WastepackHitPoints = 2;

    // The removal budget is based on full tile capacity, not on what remains.
    public static bool HasPollutionToDrop(Map map)
    {
        if (map?.Tile.Valid != true || !map.Tile.Layer.IsRootSurface || !HasOpenGround(map))
            return false;

        List<PlanetTile> neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        for (int i = 0; i < neighbors.Count; i++)
        {
            if (AttractorPollution.IsLoadedMapTile(neighbors[i]))
                continue;

            Tile worldTile = Find.WorldGrid[neighbors[i]];
            if (worldTile != null && worldTile.pollution > 0f)
                return true;
        }

        return false;
    }

    // Moves a requested amount of pollution off each tile directly onto the
    // map's pollution grid at a 1:1 ratio (1% world tile = 1% pollutable map
    // cells). A partial slice pollutes only whole cells; the closing slice
    // rounds the remainder up. Unroofed ground is polluted first, falling back
    // to roofed pollutable cells only after all outdoor ground is saturated.
    public static void MovePollution(Map map, List<PollutionPull> pulls, List<IntVec3> cells,
        bool recordCleanup = true)
    {
        PollutionGrid grid = map?.pollutionGrid;
        int pollutableCells = grid?.AllPollutableCells.Count ?? 0;
        if (grid == null || pollutableCells <= 0 || map.Tile.Valid != true
            || pulls == null || pulls.Count == 0)
            return;

        var sources = new List<Source>();
        for (int i = 0; i < pulls.Count; i++)
        {
            PollutionPull pull = pulls[i];
            pull.Removed = 0f;
            pull.Packs = 0;
            if (pull.Requested <= 0f || !pull.Tile.Valid || AttractorPollution.IsLoadedMapTile(pull.Tile))
                continue;

            Tile worldTile = Find.WorldGrid[pull.Tile];
            if (worldTile == null || worldTile.pollution <= 0f)
                continue;

            float removedHere = Mathf.Min(worldTile.pollution, pull.Requested);
            int targetCells = ToxicRainTransferRules.CellsForAllowance(
                worldTile.pollution,
                pull.Requested,
                pollutableCells,
                pull.FinalSlice);
            if (targetCells <= 0)
                continue;

            sources.Add(new Source(pull.Tile, targetCells, removedHere));
        }

        if (sources.Count == 0)
            return;

        List<IntVec3> candidateCells = cells ?? new List<IntVec3>();
        if (candidateCells.Count == 0)
            CollectPollutableCells(map, grid, roofed: false, candidateCells);

        Place(map, grid, pollutableCells, sources, candidateCells, recordCleanup);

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

    private static int Place(
        Map map,
        PollutionGrid grid,
        int pollutableCells,
        List<Source> sources,
        List<IntVec3> cells,
        bool recordCleanup)
    {
        if (sources == null || sources.Count == 0 || cells == null || map == null || grid == null)
            return 0;

        int placed = 0;
        int cursor = 0;
        int totalCells = TotalCells(sources);
        bool addedRoofedFallback = false;

        while (placed < totalCells)
        {
            if (cells.Count == 0)
            {
                if (addedRoofedFallback)
                    break;

                addedRoofedFallback = true;
                CollectPollutableCells(map, grid, roofed: true, cells);
                if (cells.Count == 0)
                    break;
            }

            int guard = 0;
            while (sources[cursor].Placed >= sources[cursor].Cells && guard < sources.Count)
            {
                cursor = (cursor + 1) % sources.Count;
                guard++;
            }

            if (sources[cursor].Placed >= sources[cursor].Cells)
                break;

            int pick = Rand.Range(0, cells.Count);
            IntVec3 cell = cells[pick];
            int last = cells.Count - 1;
            cells[pick] = cells[last];
            cells.RemoveAt(last);

            if (!grid.CanPollute(cell))
                continue;

            grid.SetPolluted(cell, isPolluted: true, silent: true);
            sources[cursor].Placed++;
            placed++;
            cursor = (cursor + 1) % sources.Count;
        }

        for (int i = 0; i < sources.Count; i++)
        {
            if (sources[i].Placed <= 0)
                continue;

            Tile worldTile = Find.WorldGrid[sources[i].Tile];
            float before = worldTile.pollution;
            float delta = ToxicRainTransferRules.WorldRemovalForCells(
                sources[i].Placed,
                pollutableCells,
                sources[i].MaxRemoval);
            worldTile.pollution = Mathf.Max(0f, before - delta);
            Find.World.renderer.Notify_TilePollutionChanged(sources[i].Tile);
            float removed = before - worldTile.pollution;
            sources[i].Removed = removed;
            bool leftClear = worldTile.pollution <= 0f;
            if (!recordCleanup)
                continue;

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
        PollutionGrid grid = map?.pollutionGrid;
        if (grid == null)
            return false;

        List<IntVec3> pollutable = grid.AllPollutableCells;
        for (int i = 0; i < pollutable.Count; i++)
        {
            if (grid.CanPollute(pollutable[i]))
                return true;
        }

        return false;
    }

    private static void CollectPollutableCells(Map map, PollutionGrid grid, bool roofed, List<IntVec3> dest)
    {
        List<IntVec3> pollutable = grid.AllPollutableCells;
        for (int i = 0; i < pollutable.Count; i++)
        {
            IntVec3 cell = pollutable[i];
            if (cell.Roofed(map) != roofed)
                continue;

            if (grid.CanPollute(cell))
                dest.Add(cell);
        }
    }

    private static int TotalCells(List<Source> sources)
    {
        int total = 0;
        for (int i = 0; i < sources.Count; i++)
            total += sources[i].Cells;
        return total;
    }

    private sealed class Source
    {
        public readonly PlanetTile Tile;
        public readonly int Cells;
        public readonly float MaxRemoval;
        public int Placed;
        public float Removed;

        public Source(PlanetTile tile, int cells, float maxRemoval = float.MaxValue)
        {
            Tile = tile;
            Cells = cells;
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

// Shared staggered dump schedule used by both normal Toxic Rain (radius 1)
// and the Toxic Rain Attractor (radius 25).
public sealed class ToxicRainCycle : IExposable
{
    public int radius = 1;
    private float removal;
    public int elapsedTicks;
    public int durationTicks;
    public int transferredTicks;
    public int nextDumpIntervalTicks;
    public int packsThisCycle;
    public List<AttractorSource> sources = new List<AttractorSource>();
    private readonly List<IntVec3> landingCells = new List<IntVec3>();

    public bool Active => sources != null && sources.Count > 0 && durationTicks > 0;

    public bool Start(Map map, float removal, int durationTicks, int radius, bool deliverToMap = true)
    {
        Clear();
        if (map?.Tile.Valid != true || radius <= 0)
            return false;

        List<AttractorSource> collected = AttractorPollution.CollectSources(map, removal, radius);
        if (!AttractorPollution.HasPollutedSource(collected, map, includeBorder: deliverToMap, radius: radius))
            return false;

        this.removal = removal;
        this.radius = radius;
        sources = collected;
        this.durationTicks = durationTicks;
        elapsedTicks = 0;
        transferredTicks = 0;
        nextDumpIntervalTicks = ToxicRainEvent.RollDumpIntervalTicks(durationTicks);
        packsThisCycle = 0;
        return true;
    }

    public void Step(Map map, int ticks, out bool dumped, out int packsAdded, out bool finished,
        bool deliverToMap = true)
    {
        dumped = false;
        packsAdded = 0;
        if (!Active || map == null)
        {
            finished = true;
            return;
        }

        elapsedTicks += ticks;
        finished = elapsedTicks >= durationTicks;
        int target = Mathf.Min(elapsedTicks, durationTicks);
        if (nextDumpIntervalTicks <= 0)
            nextDumpIntervalTicks = ToxicRainEvent.RollDumpIntervalTicks(durationTicks - transferredTicks);

        if (target - transferredTicks >= nextDumpIntervalTicks || finished)
        {
            int step = target - transferredTicks;
            if (step > 0 && durationTicks > 0)
            {
                float allowance = removal * step / durationTicks;
                if (deliverToMap)
                {
                    float totalDelivered = TotalDelivered();
                    float remainingBudget = Mathf.Max(0f, removal - totalDelivered);
                    allowance = finished ? remainingBudget : Mathf.Min(remainingBudget, allowance);
                }

                if (allowance > ToxicRainTransferRules.AllocationEpsilon)
                {
                    landingCells.Clear();
                    AttractorPollution attractorPollution = Find.World?.GetComponent<AttractorPollution>();
                    packsAdded = attractorPollution == null
                        ? 0
                        : attractorPollution.Transfer(
                            map, sources, allowance, landingCells, radius, deliverToMap, finished);
                }
            }

            transferredTicks = target;
            packsThisCycle += packsAdded;
            dumped = true;
            if (deliverToMap && removal - TotalDelivered() <= ToxicRainTransferRules.AllocationEpsilon)
                finished = true;
            if (!AttractorPollution.HasPollutedSource(sources, map, includeBorder: deliverToMap, radius: radius))
                finished = true;
            nextDumpIntervalTicks = finished
                ? 0
                : ToxicRainEvent.RollDumpIntervalTicks(durationTicks - transferredTicks);
        }
    }

    private float TotalDelivered()
    {
        float total = 0f;
        for (int i = 0; i < sources.Count; i++)
            total += sources[i].delivered;
        return total;
    }

    public void Clear()
    {
        sources.Clear();
        landingCells.Clear();
        elapsedTicks = 0;
        durationTicks = 0;
        transferredTicks = 0;
        nextDumpIntervalTicks = 0;
        packsThisCycle = 0;
        removal = 0f;
    }

    public void ExposeData()
    {
        int legacyPercent = ToxicRainEvent.MinPercent;
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Scribe_Values.Look(ref legacyPercent, "percent", ToxicRainEvent.MinPercent);
        Scribe_Values.Look(ref radius, "radius", 1);
        ExposeProgress(Mathf.Clamp(legacyPercent, ToxicRainEvent.MinPercent, ToxicRainEvent.MaxPercent) / 100f);
    }

    public void ExposeProgress(float legacyRemoval)
    {
        Scribe_Values.Look(ref removal, "removal", legacyRemoval, forceSave: true);
        Scribe_Values.Look(ref elapsedTicks, "elapsedTicks", 0);
        Scribe_Values.Look(ref durationTicks, "durationTicks", 0);
        Scribe_Values.Look(ref packsThisCycle, "packsThisCycle", 0);
        Scribe_Values.Look(ref transferredTicks, "transferredTicks", 0);
        Scribe_Values.Look(ref nextDumpIntervalTicks, "nextDumpIntervalTicks", 0);
        Scribe_Collections.Look(ref sources, "sources", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            if (sources == null)
                sources = new List<AttractorSource>();
        }
    }
}

// One record per map for a single toxic-rain visit, shared by the weather
// worker and GameCondition_ToxicRain.Init. It is saved with the map, so a save
// or load in the middle of the rain cannot dump a second time. The worker
// clears it when the rain ends, so switching away and back is a new visit.
public sealed class ToxicRainMapComponent : MapComponent
{
    private bool visitStarted;
    private int percentThisVisit;
    private int daysThisVisit;
    private int packsDroppedThisVisit;
    private ToxicRainCycle normalCycle = new ToxicRainCycle();
    private int lastNormalTick = -1;

    public ToxicRainMapComponent(Map map) : base(map) { }

    public bool VisitStarted => visitStarted;
    public int LegacyPercentThisVisit => percentThisVisit;
    public int DaysThisVisit => daysThisVisit;
    public int PacksDroppedThisVisit => packsDroppedThisVisit;
    public bool NormalCycleActive => normalCycle != null && normalCycle.Active;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref visitStarted, "visitStarted", false);
        Scribe_Values.Look(ref percentThisVisit, "percentThisVisit", 0);
        Scribe_Values.Look(ref daysThisVisit, "daysThisVisit", 0);
        Scribe_Values.Look(ref packsDroppedThisVisit, "packsDroppedThisVisit", 0);
        Scribe_Deep.Look(ref normalCycle, "normalCycle");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            if (normalCycle == null)
                normalCycle = new ToxicRainCycle();
        }
    }

    public bool BeginNormalVisit(int days)
    {
        visitStarted = true;
        percentThisVisit = 0;
        daysThisVisit = days;
        packsDroppedThisVisit = 0;
        lastNormalTick = -1;
        return normalCycle.Start(map, ToxicRainEvent.RemovalPointsForDays(days) / 100f,
            ToxicRainEvent.TicksForDays(days), 1);
    }

    public bool AdvanceNormalCycle(int ticks)
    {
        if (!NormalCycleActive)
            return false;

        int now = Find.TickManager?.TicksGame ?? -1;
        if (now >= 0 && now == lastNormalTick)
            return false;
        lastNormalTick = now;

        normalCycle.Step(map, ticks, out bool dumped, out _, out bool finished);
        if (dumped)
            packsDroppedThisVisit = normalCycle.packsThisCycle;
        if (finished)
            normalCycle.Clear();
        return finished;
    }

    public void EndVisit()
    {
        visitStarted = false;
        percentThisVisit = 0;
        daysThisVisit = 0;
        packsDroppedThisVisit = 0;
        normalCycle.Clear();
        lastNormalTick = -1;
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
        if (record == null)
            return;

        bool newVisit = !record.VisitStarted;
        if (newVisit)
        {
            record.BeginNormalVisit(ToxicRainEvent.RollDays());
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
                weatherCondition.RefreshVisit(record.DaysThisVisit, record.PacksDroppedThisVisit);
        }
        else if (incidentCondition != null)
        {
            if (newVisit)
                incidentCondition.RefreshVisit(record.DaysThisVisit, record.PacksDroppedThisVisit);
        }
        else
        {
            weatherCondition = (GameCondition_ToxicRain)GameConditionMaker.MakeCondition(
                PoluxKeeperDefOf.ToxicRainWeather);
            weatherCondition.rainDays = record.DaysThisVisit;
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
        record?.EndVisit();
    }
}

public class GameCondition_ToxicRain : GameCondition_ForceWeather
{
    public int packsDropped;
    private int rainPercent; // Saved by releases that rolled whole removal points.
    public int rainDays;

    public bool HasActiveCycle => SingleMap?.GetComponent<ToxicRainMapComponent>()?.NormalCycleActive == true;

    public override string Label
    {
        get
        {
            string baseLabel = base.Label;
            if (Permanent || TicksLeft <= 0)
                return baseLabel;

            return "PoluxKeeper_ToxicRainStatusLabel".Translate(
                baseLabel,
                TicksLeft.ToStringTicksToPeriod(allowSeconds: false, shortForm: true));
        }
    }

    public override string TooltipString
    {
        get
        {
            string text = base.TooltipString;
            if (Permanent || TicksLeft <= 0)
                return text;

            return text + "\n\n" + "PoluxKeeper_ToxicRainTimeLeft".Translate(
                TicksLeft.ToStringTicksToPeriod());
        }
    }

    public static TaggedString LetterLabelForMap(Map map)
    {
        string mapLabel = map?.Parent?.LabelCap;
        return mapLabel.NullOrEmpty()
            ? "PoluxKeeper_ToxicRainLetterLabel".Translate()
            : "PoluxKeeper_ToxicRainLetterLabelWithMap".Translate(mapLabel);
    }

    public override string LetterText
    {
        get
        {
            string mapLabel = SingleMap?.Parent?.LabelCap;
            if (mapLabel.NullOrEmpty())
                mapLabel = "PoluxKeeper_ToxicRainThisColony".Translate();

            return "PoluxKeeper_ToxicRainLetter".Translate(
                rainDays > 0 ? ToxicRainEvent.RemovalPointsForDays(rainDays).ToString("0.##") : rainPercent.ToString(),
                rainDays > 0 ? rainDays.ToString() : ToxicRainEvent.DaysForPercent(rainPercent).ToString("0.0"),
                mapLabel);
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref packsDropped, "packsDropped", 0);
        Scribe_Values.Look(ref rainPercent, "rainPercent", 0);
        Scribe_Values.Look(ref rainDays, "rainDays", 0);
    }

    public override void Init()
    {
        base.Init();
        Map map = SingleMap;
        if (map == null)
            return;

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        WeatherDef toxicRainWeather = def?.weatherDef;
        if (record != null && record.VisitStarted && toxicRainWeather != null
            && map.weatherManager.curWeather == toxicRainWeather)
        {
            // A weather entry, or an incident during one, already started the
            // staggered cycle for this visit. Reuse its percentage and pack count.
            packsDropped = record.PacksDroppedThisVisit;
            rainPercent = record.LegacyPercentThisVisit;
            rainDays = record.DaysThisVisit;
        }
        else
        {
            if (rainDays < ToxicRainEvent.MinDays || rainDays > ToxicRainEvent.MaxDays)
                rainDays = ToxicRainEvent.RollDays();
            rainPercent = 0;
            record?.BeginNormalVisit(rainDays);
            packsDropped = record?.PacksDroppedThisVisit ?? 0;
        }

        Duration = rainDays > 0 ? ToxicRainEvent.TicksForDays(rainDays) : ToxicRainEvent.TicksForPercent(rainPercent);
    }

    public void RefreshVisit(int days, int packs)
    {
        rainPercent = 0;
        rainDays = days;
        packsDropped = packs;
        Duration = TicksPassed + ToxicRainEvent.TicksForDays(days);
    }

    private Map cachedRecordMap;
    private ToxicRainMapComponent cachedRecord;

    public override void GameConditionTick()
    {
        base.GameConditionTick();

        Map map = SingleMap;
        if (!ReferenceEquals(map, cachedRecordMap))
        {
            cachedRecordMap = map;
            cachedRecord = map?.GetComponent<ToxicRainMapComponent>();
        }
        ToxicRainMapComponent record = cachedRecord;
        if (record != null && record.NormalCycleActive)
        {
            bool cycleFinished = record.AdvanceNormalCycle(1);
            packsDropped = record.PacksDroppedThisVisit;
            // The cycle also finishes when the bordering tiles run dry, not just
            // when a full-day storm spends its budget. End with it: the day-based
            // roll only sets the rainy-weather ceiling, not a minimum run length.
            if (cycleFinished && TicksPassed < Duration)
                Duration = TicksPassed;
        }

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

        if (wasCurrentWeather)
        {
            map.weatherDecider.StartNextWeather();
        }
        else
        {
            // An incident that dropped nothing never forced the weather, so its
            // visit record has to be cleared here instead of in OnWeatherEnd.
            map.GetComponent<ToxicRainMapComponent>()?.EndVisit();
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

        return ToxicRainTransfer.HasPollutionToDrop(map);
    }

    protected override bool TryExecuteWorker(IncidentParms parms)
    {
        if (parms.target is not Map map)
            return false;

        GameCondition condition = GameConditionMaker.MakeCondition(def.gameCondition);
        map.gameConditionManager.RegisterCondition(condition);

        if (condition is not GameCondition_ToxicRain toxic || !toxic.HasActiveCycle)
        {
            condition.suppressEndMessage = true;
            condition.End();
            return false;
        }

        parms.letterHyperlinkThingDefs = condition.def.letterHyperlinks;
        LookTargets lookTargets = map.Center.IsValid ? new LookTargets(map.Center, map) : LookTargets.Invalid;
        SendStandardLetter(
            GameCondition_ToxicRain.LetterLabelForMap(map),
            condition.LetterText,
            def.letterDef,
            parms,
            lookTargets);
        return true;
    }
}
