/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxKeeper
 *
 * This file is licensed under the MIT License.
 */

using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Periodically designates one non-overlapping square of polluted ground at a
// time in the vanilla PollutionClear area, sweeping outward from the center-NW
// quadrant in a clockwise spiral. Retires its own finished batch before
// painting the next so vanilla and smart-cleanup job scans stay bounded to one
// active batch.
public sealed class AutoPollutionCleanupMapComponent : MapComponent, IAutoCleanSquareScanner
{
    private struct TreeCandidate
    {
        public Plant Tree;
        public CompProperties_PollutionPump Props;
        public int CenterX;
        public int CenterZ;
        public int RadiusCeil;
        public int RadialCount;
        // -1 = unchecked this update, 0 = not operational, 1 = operational
        public sbyte OperationalState;
    }

    private static WeatherDef toxicRainWeatherDef;
    private static WeatherDef saturationStormWeatherDef;
    private static bool toxicRainWeatherChecked;
    private static Material hiddenPollutionFillMat;
    private static Material targetedPollutionFillMat;
    private static readonly Color HiddenPollutionBorderColor = Color.magenta;
    private static readonly Color TargetedPollutionBorderColor = Color.yellow;

    private int cursorX;
    private int cursorTopZ = -1;
    private int appliedSquareSize;
    private int scannedSquaresInPass;
    private List<int> ownedCellIndices = new List<int>();
    private List<int> activeBatchHiddenCellIndices = new List<int>();
    private List<int> revealedHiddenCellIndices = new List<int>();

    private int nextUpdateTick = -1;
    private readonly List<GameCondition> activeConditionsBuffer = new List<GameCondition>();
    private readonly List<IntVec3> pendingBatchCells = new List<IntVec3>();
    private readonly List<IntVec3> pendingSquareCells = new List<IntVec3>();
    private readonly List<int> pendingBatchHiddenIndices = new List<int>();
    private readonly List<int> pendingSquareHiddenIndices = new List<int>();
    private readonly List<int> areaFoggedPollutedScratch = new List<int>();
    private readonly List<int> newlyRevealedScratch = new List<int>();
    private readonly List<int> pocketRepresentativeScratch = new List<int>();
    private readonly List<IntVec3> visibleHiddenCellsScratch = new List<IntVec3>();
    private readonly bool[] exclusionScratch =
        new bool[AutoPollutionCleanupRules.MaxSquareSize * AutoPollutionCleanupRules.MaxSquareSize];
    private readonly List<TreeCandidate> treeCandidates = new List<TreeCandidate>();

    private bool checkTreeExclusions;
    private bool squareExclusionsPrepared;
    private bool squareHasExclusions;
    private AutoCleanSquare currentSquare;
    private Area_PollutionClear activeArea;
    private PollutionGrid activePollutionGrid;
    private FogGrid activeFogGrid;
    private CellIndices activeCellIndices;

    private static WeatherDef ToxicRainWeatherDef
    {
        get
        {
            EnsureToxicWeatherDefsLoaded();
            return toxicRainWeatherDef;
        }
    }

    private static WeatherDef SaturationStormWeatherDef
    {
        get
        {
            EnsureToxicWeatherDefsLoaded();
            return saturationStormWeatherDef;
        }
    }

    private static void EnsureToxicWeatherDefsLoaded()
    {
        if (toxicRainWeatherChecked)
            return;

        toxicRainWeatherDef = DefDatabase<WeatherDef>.GetNamedSilentFail("ToxicRain");
        saturationStormWeatherDef = DefDatabase<WeatherDef>.GetNamedSilentFail("SaturationStorm");
        toxicRainWeatherChecked = true;
    }

    public AutoPollutionCleanupMapComponent(Map map) : base(map)
    {
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref cursorX, "poluxAutoCleanCursorX", 0);
        Scribe_Values.Look(ref cursorTopZ, "poluxAutoCleanCursorTopZ", -1);
        Scribe_Values.Look(ref appliedSquareSize, "poluxAutoCleanSquareSize", 0);
        Scribe_Values.Look(ref scannedSquaresInPass, "poluxAutoCleanScannedSquares", 0);
        Scribe_Collections.Look(ref ownedCellIndices, "poluxAutoCleanOwnedCells", LookMode.Value);
        Scribe_Collections.Look(ref activeBatchHiddenCellIndices, "poluxAutoCleanBatchHiddenCells", LookMode.Value);
        Scribe_Collections.Look(ref revealedHiddenCellIndices, "poluxAutoCleanRevealedHiddenCells", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            ValidateStateAfterLoad();
    }

    public override void FinalizeInit()
    {
        base.FinalizeInit();
        ValidateStateAfterLoad();
        RestartIfPollutedBeforeCursor();
        ScheduleInitialUpdate();
    }

    public override void MapComponentUpdate()
    {
        base.MapComponentUpdate();

        if (map == null || Find.CurrentMap != map || WorldRendererUtility.WorldRendered)
            return;

        PollutionGrid pollutionGrid = map.pollutionGrid;
        if (pollutionGrid == null)
            return;

        CellIndices indices = map.cellIndices;
        int numGridCells = indices.NumGridCells;
        CellRect viewRect = Find.CameraDriver.CurrentViewRect.ExpandedBy(1);
        visibleHiddenCellsScratch.Clear();
        bool showTargetedOverlay = !(Find.DesignatorManager?.SelectedDesignator is Designator_AreaPollutionClear);
        if (showTargetedOverlay && ownedCellIndices != null)
        {
            for (int i = 0; i < ownedCellIndices.Count; i++)
            {
                int index = ownedCellIndices[i];
                if (index < 0 || index >= numGridCells)
                    continue;

                IntVec3 cell = indices.IndexToCell(index);
                if (viewRect.Contains(cell) && pollutionGrid.IsPolluted(cell))
                    visibleHiddenCellsScratch.Add(cell);
            }
        }

        int targetedCount = visibleHiddenCellsScratch.Count;
        if (revealedHiddenCellIndices != null)
        {
            for (int i = 0; i < revealedHiddenCellIndices.Count; i++)
            {
                int index = revealedHiddenCellIndices[i];
                if (index < 0 || index >= numGridCells)
                    continue;

                IntVec3 cell = indices.IndexToCell(index);
                if (viewRect.Contains(cell) && pollutionGrid.IsPolluted(cell))
                    visibleHiddenCellsScratch.Add(cell);
            }
        }

        if (visibleHiddenCellsScratch.Count == 0)
            return;

        // Draw automatic targets in yellow when the vanilla PollutionClear
        // area itself is not currently selected for display.
        if (targetedCount > 0)
            DrawPollutionOverlay(visibleHiddenCellsScratch, targetedCount, ref targetedPollutionFillMat,
                new Color(1f, 1f, 0f, 0.45f), TargetedPollutionBorderColor);
        if (targetedCount < visibleHiddenCellsScratch.Count)
            DrawPollutionOverlay(visibleHiddenCellsScratch, targetedCount,
                visibleHiddenCellsScratch.Count - targetedCount, ref hiddenPollutionFillMat,
                new Color(1f, 0f, 1f, 0.45f), HiddenPollutionBorderColor);
        visibleHiddenCellsScratch.Clear();
    }

    private static void DrawPollutionOverlay(List<IntVec3> cells, int count, ref Material material,
        Color fillColor, Color borderColor)
    {
        DrawPollutionOverlay(cells, 0, count, ref material, fillColor, borderColor);
    }

    private static void DrawPollutionOverlay(List<IntVec3> cells, int start, int count,
        ref Material material, Color fillColor, Color borderColor)
    {
        if (material == null)
        {
            material = MaterialPool.MatFrom(
                BaseContent.WhiteTex,
                ShaderDatabase.MetaOverlay,
                fillColor);
        }

        float altitude = AltitudeLayer.MetaOverlays.AltitudeFor();
        for (int i = start; i < start + count; i++)
        {
            Vector3 pos = cells[i].ToVector3Shifted();
            pos.y = altitude;
            Graphics.DrawMesh(
                MeshPool.plane10,
                Matrix4x4.TRS(pos, Quaternion.identity, Vector3.one),
                material,
                0);
        }

        if (start == 0 && count == cells.Count)
            GenDraw.DrawFieldEdges(cells, borderColor);
        else
        {
            List<IntVec3> borderCells = new List<IntVec3>(count);
            for (int i = start; i < start + count; i++)
                borderCells.Add(cells[i]);
            GenDraw.DrawFieldEdges(borderCells, borderColor);
        }
    }

    public override void MapComponentTick()
    {
        base.MapComponentTick();

        int now = Find.TickManager.TicksGame;
        if (nextUpdateTick < 0)
        {
            ScheduleInitialUpdate();
            if (now < nextUpdateTick)
                return;
        }
        else if (now < nextUpdateTick)
        {
            return;
        }

        nextUpdateTick = now + AutoPollutionCleanupRules.UpdateIntervalTicks;
        RunScheduledUpdate(now);
    }

    private void ScheduleInitialUpdate()
    {
        if (Find.TickManager == null)
        {
            nextUpdateTick = -1;
            return;
        }

        int uniqueId = map?.uniqueID ?? 0;
        int stagger = (int)((uint)(uniqueId * 131 + 17) % AutoPollutionCleanupRules.UpdateIntervalTicks);
        nextUpdateTick = Find.TickManager.TicksGame + stagger;
    }

    private void ValidateStateAfterLoad()
    {
        ownedCellIndices ??= new List<int>();
        activeBatchHiddenCellIndices ??= new List<int>();
        revealedHiddenCellIndices ??= new List<int>();
        if (map == null)
            return;

        int mapWidth = map.Size.x;
        int mapHeight = map.Size.z;
        int numGridCells = map.cellIndices.NumGridCells;
        AutoPollutionCleanupRules.ValidateOwnedIndices(ownedCellIndices, numGridCells);
        AutoPollutionCleanupRules.ValidateOwnedIndices(activeBatchHiddenCellIndices, numGridCells);
        AutoPollutionCleanupRules.ValidateOwnedIndices(revealedHiddenCellIndices, numGridCells);

        if (appliedSquareSize <= 0)
        {
            appliedSquareSize = AutoPollutionCleanupRules.ClampSquareSize(
                PoluxKeeper.Settings?.autoCleanSquareSize ?? AutoPollutionCleanupRules.DefaultSquareSize);
            ResetCursorToCenter();
            return;
        }

        appliedSquareSize = AutoPollutionCleanupRules.ClampSquareSize(appliedSquareSize);
        AutoCleanCursor cursor = new AutoCleanCursor(cursorX, cursorTopZ);
        if (!AutoPollutionCleanupRules.IsValidCursor(cursor, mapWidth, mapHeight, appliedSquareSize))
        {
            ResetCursorToCenter();
            return;
        }

        int totalSquares = AutoPollutionCleanupRules.TotalSquareCount(mapWidth, mapHeight, appliedSquareSize);
        if (scannedSquaresInPass < 0)
            scannedSquaresInPass = 0;
        else if (scannedSquaresInPass > totalSquares)
            scannedSquaresInPass = totalSquares;
    }

    private void ResetCursorToCenter()
    {
        if (map == null)
            return;
        int size = AutoPollutionCleanupRules.ClampSquareSize(
            appliedSquareSize > 0
                ? appliedSquareSize
                : (PoluxKeeper.Settings?.autoCleanSquareSize ?? AutoPollutionCleanupRules.DefaultSquareSize));
        AutoCleanCursor start = AutoPollutionCleanupRules.StartCursor(map.Size.x, map.Size.z, size);
        cursorX = start.X;
        cursorTopZ = start.TopZ;
        scannedSquaresInPass = 0;
    }

    public void NoteCellPolluted(IntVec3 cell)
    {
        if (map == null || appliedSquareSize <= 0)
            return;

        Area_PollutionClear area = map.areaManager?.PollutionClear;
        if (area != null && area[cell])
            return;

        AutoCleanCursor cursor = new AutoCleanCursor(cursorX, cursorTopZ);
        if (AutoPollutionCleanupRules.IsCellBeforeCursor(
            cell.x, cell.z, cursor, map.Size.x, map.Size.z, appliedSquareSize))
        {
            ResetCursorToCenter();
        }
    }

    private void RestartIfPollutedBeforeCursor()
    {
        if (map == null || appliedSquareSize <= 0)
            return;

        PollutionGrid pollutionGrid = map.pollutionGrid;
        if (pollutionGrid == null || pollutionGrid.TotalPollution <= 0)
            return;

        int mapWidth = map.Size.x;
        int mapHeight = map.Size.z;
        AutoCleanCursor current = new AutoCleanCursor(cursorX, cursorTopZ);
        AutoCleanCursor start = AutoPollutionCleanupRules.StartCursor(mapWidth, mapHeight, appliedSquareSize);
        if (current == start)
            return;

        Area_PollutionClear area = map.areaManager?.PollutionClear;
        AutoCleanCursor scan = start;
        while (scan != current)
        {
            AutoCleanSquare square = AutoPollutionCleanupRules.GetClippedSquare(
                scan, mapWidth, mapHeight, appliedSquareSize);
            for (int z = square.MinZ; z <= square.MaxZ; z++)
            {
                for (int x = square.MinX; x <= square.MaxX; x++)
                {
                    IntVec3 cell = new IntVec3(x, 0, z);
                    if (pollutionGrid.IsPolluted(cell) && (area == null || !area[cell]))
                    {
                        ResetCursorToCenter();
                        return;
                    }
                }
            }

            scan = AutoPollutionCleanupRules.AdvanceCursor(
                scan, mapWidth, mapHeight, appliedSquareSize, out bool wrapped);
            if (wrapped)
                break;
        }
    }

    private void RunScheduledUpdate(int now)
    {
        if (!ModsConfig.BiotechActive)
            return;

        if (map == null || !map.IsPlayerHome)
            return;

        PollutionGrid pollutionGrid = map.pollutionGrid;
        Area_PollutionClear area = map.areaManager?.PollutionClear;
        if (pollutionGrid == null || area == null)
            return;

        PruneCleanedRevealedCells(pollutionGrid);

        Settings settings = PoluxKeeper.Settings;
        if (settings == null || !settings.autoExpandPollutionClearArea)
            return;

        // Gate 1: at least one spawned free colonist on this map.
        if (map.mapPawns == null || map.mapPawns.FreeColonistsSpawnedCount <= 0)
            return;

        // Gate 2: no active Toxic Rain (weather or condition) on this map.
        if (IsToxicRainActive())
            return;

        FogGrid fogGrid = map.fogGrid;
        DestroyFoggedWastepacks(fogGrid);
        ClearSparsePollutionInList(revealedHiddenCellIndices, pollutionGrid, fogGrid);
        ClearSparsePollutionInList(activeBatchHiddenCellIndices, pollutionGrid, fogGrid);

        int totalPollution = pollutionGrid.TotalPollution;

        // Do not expand the cleaning area while any spawned wastepack is
        // outside an accepting storage group (for example, waiting on the
        // ground to be hauled).
        InspectSpawnedWastepacks(out bool hasSpawnedWastepacks, out bool hasUnstoredWastepacks);
        if (hasUnstoredWastepacks)
            return;

        // Gate 3: when spawned wastepacks exist on the map, require at least
        // one wastepack-accepting storage slot (or active Imperial dispatch
        // terminal) with room for hauled packs. When zero wastepacks exist on
        // the map, allow expansion even without storage space.
        if (totalPollution > 0 && hasSpawnedWastepacks && !HasWastepackStorageSpace())
            return;

        int cleanerCount = CountPollutionCleaners();
        int targetCells = AutoPollutionCleanupRules.ComputeTargetPollutedCells(
            cleanerCount,
            settings.autoCleanCellsPerCleaner,
            AutoPollutionCleanupRules.MaxBatchAdditions);

        // Gate 4: check remaining polluted cells in PollutionClear against the
        // cleaner-scaled target. When enough unfogged polluted cells remain,
        // wait. When some remain but fewer than targetCells, prune already-clean
        // owned cells and top up with additional scattered squares (stopping at
        // solid 6-in-a-row/col frontiers). When all unfogged cells are clean
        // and only hidden (fogged) polluted cells remain, alert the player,
        // highlight them in magenta, and pause automode until exposed/cleaned.
        int unfoggedPollutedCount = 0;
        if (totalPollution > 0 && area.TrueCount > 0)
        {
            areaFoggedPollutedScratch.Clear();
            unfoggedPollutedCount = InspectAreaPollution(
                map, area, pollutionGrid, fogGrid, map.cellIndices, map.Size.x, map.Size.z, targetCells, areaFoggedPollutedScratch);
            if (unfoggedPollutedCount >= targetCells)
            {
                areaFoggedPollutedScratch.Clear();
                return;
            }

            if (unfoggedPollutedCount == 0 && areaFoggedPollutedScratch.Count > 0)
            {
                RevealHiddenPollutedCells(areaFoggedPollutedScratch, pollutionGrid, fogGrid);
                areaFoggedPollutedScratch.Clear();
                return;
            }

            areaFoggedPollutedScratch.Clear();
        }

        if (unfoggedPollutedCount > 0)
        {
            PruneCleanOwnedCells(area, pollutionGrid);
            int neededCells = targetCells - unfoggedPollutedCount;
            int remainingCapacity = AutoPollutionCleanupRules.MaxBatchAdditions - ownedCellIndices.Count;
            if (neededCells > 0 && remainingCapacity > 0)
            {
                FindAndPaintNextSquare(
                    now,
                    settings,
                    area,
                    pollutionGrid,
                    fogGrid,
                    Math.Min(neededCells, remainingCapacity),
                    remainingCapacity,
                    allowSolidSquare: AutoPollutionCleanupRules.ShouldAllowSolidSquareDuringTopUp(unfoggedPollutedCount));
            }
            return;
        }

        // If the active auto-clean block still has hidden (fogged) polluted
        // cells, pause automode here: promote any newly unfogged ones into
        // PollutionClear so colonists clean them, or reveal still-fogged ones
        // with a neutral letter and magenta highlight.
        if (activeBatchHiddenCellIndices.Count > 0)
        {
            if (HandleActiveBatchHiddenCells(area, pollutionGrid, fogGrid))
                return;
        }

        // All gates passed. Retire the finished automatic batch before painting
        // a new square or applying a square-size reset.
        if (ownedCellIndices.Count > 0)
        {
            RetireOwnedBatch(area);
            if (ownedCellIndices.Count > 0)
                return;
        }

        int desiredSize = AutoPollutionCleanupRules.ClampSquareSize(settings.autoCleanSquareSize);
        if (appliedSquareSize != desiredSize)
        {
            appliedSquareSize = desiredSize;
            ResetCursorToCenter();
        }

        if (totalPollution <= 0)
        {
            ResetCursorToCenter();
            return;
        }

        FindAndPaintNextSquare(
            now,
            settings,
            area,
            pollutionGrid,
            fogGrid,
            targetCells,
            AutoPollutionCleanupRules.MaxBatchAdditions,
            allowSolidSquare: true);
    }

    private int CountPollutionCleaners()
    {
        IReadOnlyList<Pawn> pawns = map.mapPawns?.AllPawnsSpawned;
        if (pawns == null || pawns.Count == 0)
            return 0;

        int count = 0;
        for (int i = 0; i < pawns.Count; i++)
        {
            Pawn pawn = pawns[i];
            if (pawn == null || pawn.Dead || pawn.Downed)
                continue;

            if (pawn.IsColonistPlayerControlled || pawn.IsSlaveOfColony)
            {
                if (pawn.workSettings != null
                    && pawn.workSettings.EverWork
                    && !pawn.WorkTypeIsDisabled(WorkTypeDefOf.Cleaning)
                    && pawn.workSettings.WorkIsActive(WorkTypeDefOf.Cleaning))
                {
                    count++;
                }
            }
            else if (pawn.IsColonyMechPlayerControlled
                && pawn.RaceProps?.mechEnabledWorkTypes != null
                && pawn.RaceProps.mechEnabledWorkTypes.Contains(WorkTypeDefOf.Cleaning))
            {
                count++;
            }
        }

        return count;
    }

    private void PruneCleanOwnedCells(Area_PollutionClear area, PollutionGrid pollutionGrid)
    {
        if (ownedCellIndices.Count == 0)
            return;

        CellIndices indices = map.cellIndices;
        int numGridCells = indices.NumGridCells;
        int write = 0;
        for (int read = 0; read < ownedCellIndices.Count; read++)
        {
            int index = ownedCellIndices[read];
            if (index < 0 || index >= numGridCells)
                continue;

            IntVec3 cell = indices.IndexToCell(index);
            if (!pollutionGrid.IsPolluted(cell))
            {
                if (area[cell])
                    area[cell] = false;
                continue;
            }

            ownedCellIndices[write++] = index;
        }

        if (write < ownedCellIndices.Count)
            ownedCellIndices.RemoveRange(write, ownedCellIndices.Count - write);
    }

    private bool IsToxicRainActive()
    {
        WeatherDef curWeather = map.weatherManager?.curWeather;
        WeatherDef rainWeather = ToxicRainWeatherDef;
        if (rainWeather != null && curWeather == rainWeather)
            return true;
        WeatherDef stormWeather = SaturationStormWeatherDef;
        if (stormWeather != null && curWeather == stormWeather)
            return true;

        GameConditionManager conditionManager = map.gameConditionManager;
        if (conditionManager == null)
            return false;

        GameConditionDef incidentDef = PoluxKeeperDefOf.ToxicRain;
        GameConditionDef weatherDef = PoluxKeeperDefOf.ToxicRainWeather;
        GameConditionDef saturationDef = PoluxKeeperDefOf.SaturationStorm;

        activeConditionsBuffer.Clear();
        try
        {
            conditionManager.GetAllGameConditionsAffectingMap(map, activeConditionsBuffer);
            for (int i = 0; i < activeConditionsBuffer.Count; i++)
            {
                GameConditionDef def = activeConditionsBuffer[i]?.def;
                if (def == null)
                    continue;
                if ((incidentDef != null && def == incidentDef)
                    || (weatherDef != null && def == weatherDef)
                    || (saturationDef != null && def == saturationDef))
                {
                    return true;
                }
            }
        }
        finally
        {
            activeConditionsBuffer.Clear();
        }

        return false;
    }

    // Fast, intentionally approximate check for whether any wastepack-accepting
    // storage slot or active Imperial dispatch terminal still has room. Skips
    // reachability, reservations, and forbid checks to stay cheap.
    private bool HasWastepackStorageSpace()
    {
        Building_ImperialDispatchTerminal terminal =
            ImperialLogisticsUtility.FindDispatchTerminalOnMap(map);
        if (terminal != null && terminal.CanAcceptWastepackLoading)
            return true;

        ThingDef wastepackDef = PoluxWasteUtility.WastepackDef;
        if (wastepackDef == null)
            return true;

        HaulDestinationManager haulManager = map.haulDestinationManager;
        ThingGrid thingGrid = map.thingGrid;
        if (haulManager == null || thingGrid == null)
            return false;

        int stackLimit = wastepackDef.stackLimit;
        List<SlotGroup> groups = haulManager.AllGroupsListForReading;
        for (int i = 0; i < groups.Count; i++)
        {
            SlotGroup group = groups[i];
            ISlotGroupParent parent = group?.parent;
            if (parent == null || !parent.HaulDestinationEnabled)
                continue;

            StorageSettings settings = group.Settings;
            if (settings == null || !settings.AllowedToAccept(wastepackDef))
                continue;

            int maxItems = parent is Building building ? building.MaxItemsInCell : 1;
            if (maxItems <= 0)
                continue;

            List<IntVec3> cells = group.CellsList;
            if (cells == null)
                continue;

            for (int c = 0; c < cells.Count; c++)
            {
                List<Thing> things = thingGrid.ThingsListAtFast(cells[c]);
                int itemCount = 0;
                for (int t = 0; t < things.Count; t++)
                {
                    Thing thing = things[t];
                    if (thing.def.category != ThingCategory.Item)
                        continue;

                    if (thing.def == wastepackDef && thing.stackCount < stackLimit)
                        return true;

                    itemCount++;
                }

                if (itemCount < maxItems)
                    return true;
            }
        }

        return false;
    }

    private void DestroyFoggedWastepacks(FogGrid fogGrid)
    {
        if (fogGrid == null || map.listerThings == null)
            return;

        ThingDef wastepackDef = PoluxWasteUtility.WastepackDef;
        if (wastepackDef == null)
            return;

        List<Thing> packs = map.listerThings.ThingsOfDef(wastepackDef);
        if (packs == null || packs.Count == 0)
            return;

        for (int i = packs.Count - 1; i >= 0; i--)
        {
            Thing pack = packs[i];
            if (pack == null || !pack.Spawned || pack.Map != map)
                continue;

            if (fogGrid.IsFogged(pack.Position))
                pack.Destroy(DestroyMode.Vanish);
        }
    }

    private void ClearSparsePollutionInList(
        List<int> cellIndices, PollutionGrid pollutionGrid, FogGrid fogGrid)
    {
        if (fogGrid == null || cellIndices == null || cellIndices.Count == 0)
            return;

        CellIndices indices = map.cellIndices;
        int numGridCells = indices.NumGridCells;
        int mapWidth = map.Size.x;
        int mapHeight = map.Size.z;
        int write = 0;

        for (int read = 0; read < cellIndices.Count; read++)
        {
            int index = cellIndices[read];
            if (index < 0 || index >= numGridCells)
                continue;

            IntVec3 cell = indices.IndexToCell(index);
            if (!pollutionGrid.IsPolluted(cell))
                continue;

            if (fogGrid.IsFogged(cell)
                && AutoPollutionCleanupRules.IsSmallFoggedPollutionPocket(
                    CountFoggedPollutedIn3x3(pollutionGrid, fogGrid, cell.x, cell.z, mapWidth, mapHeight)))
            {
                pollutionGrid.SetPolluted(cell, false);
                continue;
            }

            cellIndices[write++] = index;
        }

        if (write < cellIndices.Count)
            cellIndices.RemoveRange(write, cellIndices.Count - write);
    }

    private static int CountFoggedPollutedIn3x3(
        PollutionGrid pollutionGrid, FogGrid fogGrid, int x, int z, int mapWidth, int mapHeight)
    {
        int minX = x > 0 ? x - 1 : 0;
        int maxX = x + 1 < mapWidth ? x + 1 : mapWidth - 1;
        int minZ = z > 0 ? z - 1 : 0;
        int maxZ = z + 1 < mapHeight ? z + 1 : mapHeight - 1;

        int count = 0;
        for (int nz = minZ; nz <= maxZ; nz++)
        {
            for (int nx = minX; nx <= maxX; nx++)
            {
                IntVec3 neighbor = new IntVec3(nx, 0, nz);
                if (!pollutionGrid.IsPolluted(neighbor))
                    continue;
                if (fogGrid != null && fogGrid.IsFogged(neighbor))
                    count++;
            }
        }
        return count;
    }

    private void InspectSpawnedWastepacks(out bool hasAnySpawned, out bool hasUnstored)
    {
        hasAnySpawned = false;
        hasUnstored = false;

        ThingDef wastepackDef = PoluxWasteUtility.WastepackDef;
        if (wastepackDef == null || map.listerThings == null)
            return;

        List<Thing> packs = map.listerThings.ThingsOfDef(wastepackDef);
        HaulDestinationManager haulManager = map.haulDestinationManager;
        for (int i = 0; i < packs.Count; i++)
        {
            Thing pack = packs[i];
            if (pack == null || !pack.Spawned || pack.Map != map)
                continue;

            hasAnySpawned = true;
            SlotGroup group = haulManager?.SlotGroupAt(pack.Position);
            StorageSettings settings = group?.Settings;
            if (settings == null || !settings.AllowedToAccept(wastepackDef))
            {
                hasUnstored = true;
                return;
            }
        }
    }

    private static int InspectAreaPollution(
        Map map,
        Area_PollutionClear area,
        PollutionGrid pollutionGrid,
        FogGrid fogGrid,
        CellIndices indices,
        int mapWidth,
        int mapHeight,
        int stopAtCount,
        List<int> foggedPollutedOut)
    {
        int unfoggedCount = 0;
        int limit = stopAtCount > 0 ? stopAtCount : 1;
        foreach (IntVec3 cell in area.ActiveCells)
        {
            if (!pollutionGrid.IsPolluted(cell))
                continue;

            if (fogGrid != null && fogGrid.IsFogged(cell))
            {
                if (AutoPollutionCleanupRules.IsSmallFoggedPollutionPocket(
                    CountFoggedPollutedIn3x3(pollutionGrid, fogGrid, cell.x, cell.z, mapWidth, mapHeight)))
                {
                    pollutionGrid.SetPolluted(cell, false);
                    continue;
                }

                foggedPollutedOut.Add(indices.CellToIndex(cell));
            }
            else
            {
                // Stock RimWorld colonists cannot clean pollution beneath
                // impassable things (such as walls or toxifier generators).
                if (map != null && cell.Impassable(map))
                    continue;

                unfoggedCount++;
                if (unfoggedCount >= limit)
                    return unfoggedCount;
            }
        }
        return unfoggedCount;
    }

    private void PruneCleanedRevealedCells(PollutionGrid pollutionGrid)
    {
        if (revealedHiddenCellIndices.Count == 0)
            return;

        CellIndices indices = map.cellIndices;
        int numGridCells = indices.NumGridCells;
        int write = 0;
        for (int read = 0; read < revealedHiddenCellIndices.Count; read++)
        {
            int index = revealedHiddenCellIndices[read];
            if (index < 0 || index >= numGridCells)
                continue;

            IntVec3 cell = indices.IndexToCell(index);
            if (!pollutionGrid.IsPolluted(cell))
                continue;

            revealedHiddenCellIndices[write++] = index;
        }

        if (write < revealedHiddenCellIndices.Count)
            revealedHiddenCellIndices.RemoveRange(write, revealedHiddenCellIndices.Count - write);
    }

    private bool HandleActiveBatchHiddenCells(
        Area_PollutionClear area, PollutionGrid pollutionGrid, FogGrid fogGrid)
    {
        CellIndices indices = map.cellIndices;
        int numGridCells = indices.NumGridCells;
        bool promotedUnfogged = false;
        int write = 0;

        for (int read = 0; read < activeBatchHiddenCellIndices.Count; read++)
        {
            int index = activeBatchHiddenCellIndices[read];
            if (index < 0 || index >= numGridCells)
                continue;

            IntVec3 cell = indices.IndexToCell(index);
            if (!pollutionGrid.IsPolluted(cell))
                continue;

            if (fogGrid == null || !fogGrid.IsFogged(cell))
            {
                if (!area[cell])
                {
                    area[cell] = true;
                    ownedCellIndices.Add(index);
                }
                promotedUnfogged = true;
                continue;
            }

            activeBatchHiddenCellIndices[write++] = index;
        }

        if (write < activeBatchHiddenCellIndices.Count)
            activeBatchHiddenCellIndices.RemoveRange(write, activeBatchHiddenCellIndices.Count - write);

        if (promotedUnfogged)
            return true;

        if (activeBatchHiddenCellIndices.Count > 0)
        {
            RevealHiddenPollutedCells(activeBatchHiddenCellIndices, pollutionGrid, fogGrid);
            return true;
        }

        return false;
    }

    private void RevealHiddenPollutedCells(
        List<int> candidateIndices, PollutionGrid pollutionGrid, FogGrid fogGrid)
    {
        if (candidateIndices == null || candidateIndices.Count == 0)
            return;

        CellIndices indices = map.cellIndices;
        int numGridCells = indices.NumGridCells;
        newlyRevealedScratch.Clear();

        for (int i = 0; i < candidateIndices.Count; i++)
        {
            int index = candidateIndices[i];
            if (index < 0 || index >= numGridCells)
                continue;

            IntVec3 cell = indices.IndexToCell(index);
            if (!pollutionGrid.IsPolluted(cell))
                continue;
            if (fogGrid != null && !fogGrid.IsFogged(cell))
                continue;

            if (revealedHiddenCellIndices.Contains(index))
                continue;

            revealedHiddenCellIndices.Add(index);
            newlyRevealedScratch.Add(index);
        }

        if (newlyRevealedScratch.Count == 0)
            return;

        AutoPollutionCleanupRules.GroupConnectedPockets(
            newlyRevealedScratch, map.Size.x, map.Size.z, pocketRepresentativeScratch);

        List<GlobalTargetInfo> targets = new List<GlobalTargetInfo>(pocketRepresentativeScratch.Count);
        for (int i = 0; i < pocketRepresentativeScratch.Count; i++)
        {
            IntVec3 cell = indices.IndexToCell(pocketRepresentativeScratch[i]);
            targets.Add(new GlobalTargetInfo(cell, map));
        }

        Find.LetterStack?.ReceiveLetter(
            "PoluxKeeper_HiddenPollutionLetterLabel".Translate(),
            "PoluxKeeper_HiddenPollutionLetter".Translate(newlyRevealedScratch.Count, targets.Count),
            LetterDefOf.NeutralEvent,
            new LookTargets(targets));

        newlyRevealedScratch.Clear();
        pocketRepresentativeScratch.Clear();
    }

    private void RetireOwnedBatch(Area_PollutionClear area)
    {
        CellIndices indices = map.cellIndices;
        int numGridCells = indices.NumGridCells;
        int retired = 0;

        while (ownedCellIndices.Count > 0 && retired < AutoPollutionCleanupRules.MaxRetireCellsPerUpdate)
        {
            int last = ownedCellIndices.Count - 1;
            int index = ownedCellIndices[last];
            ownedCellIndices.RemoveAt(last);
            retired++;

            if (index >= 0 && index < numGridCells)
            {
                IntVec3 cell = indices.IndexToCell(index);
                if (area[cell])
                    area[cell] = false;
            }
        }
    }

    private void FindAndPaintNextSquare(
        int now,
        Settings settings,
        Area_PollutionClear area,
        PollutionGrid pollutionGrid,
        FogGrid fogGrid,
        int minTargetCells,
        int maxAdditions,
        bool allowSolidSquare)
    {
        pendingBatchCells.Clear();
        pendingSquareCells.Clear();
        pendingBatchHiddenIndices.Clear();
        pendingSquareHiddenIndices.Clear();
        treeCandidates.Clear();
        checkTreeExclusions = settings.clearPollutionAreaInPoluxRadius;

        if (checkTreeExclusions)
            CollectLiveTreeCandidates();

        activeArea = area;
        activePollutionGrid = pollutionGrid;
        activeFogGrid = fogGrid;
        activeCellIndices = map.cellIndices;

        AutoCleanCursor cursor = new AutoCleanCursor(cursorX, cursorTopZ);
        AutoCleanSweepOutcome outcome;
        try
        {
            outcome = AutoPollutionCleanupRules.StepSweep(
                ref cursor,
                ref scannedSquaresInPass,
                map.Size.x,
                map.Size.z,
                appliedSquareSize,
                AutoPollutionCleanupRules.MaxSearchCellsPerUpdate,
                maxAdditions,
                this,
                minTargetCells,
                AutoPollutionCleanupRules.SolidRowThreshold,
                allowSolidSquare);
        }
        finally
        {
            activeArea = null;
            activePollutionGrid = null;
            activeFogGrid = null;
            activeCellIndices = default;
            treeCandidates.Clear();
            squareExclusionsPrepared = false;
            squareHasExclusions = false;
        }

        cursorX = cursor.X;
        cursorTopZ = cursor.TopZ;

        if (outcome == AutoCleanSweepOutcome.FoundSquare)
        {
            CellIndices indices = map.cellIndices;
            for (int i = 0; i < pendingBatchCells.Count; i++)
            {
                IntVec3 cell = pendingBatchCells[i];
                if (!area[cell])
                {
                    area[cell] = true;
                    ownedCellIndices.Add(indices.CellToIndex(cell));
                }
            }

            if (pendingBatchHiddenIndices.Count > 0)
                activeBatchHiddenCellIndices.AddRange(pendingBatchHiddenIndices);
        }
        else if (outcome == AutoCleanSweepOutcome.FoundHiddenOnlySquare)
        {
            if (pendingBatchHiddenIndices.Count > 0)
            {
                activeBatchHiddenCellIndices.AddRange(pendingBatchHiddenIndices);
                RevealHiddenPollutedCells(activeBatchHiddenCellIndices, pollutionGrid, fogGrid);
            }
        }
        else if (outcome == AutoCleanSweepOutcome.DeferredByBudget)
        {
            nextUpdateTick = now + AutoPollutionCleanupRules.DeferredSearchIntervalTicks;
        }
        else if (outcome == AutoCleanSweepOutcome.FullPassEmpty)
        {
            nextUpdateTick = now + AutoPollutionCleanupRules.IdleRetryIntervalTicks;
        }

        pendingBatchCells.Clear();
        pendingSquareCells.Clear();
        pendingBatchHiddenIndices.Clear();
        pendingSquareHiddenIndices.Clear();
    }

    private void CollectLiveTreeCandidates()
    {
        PoluxTreeMapComponent treeComp = map.GetComponent<PoluxTreeMapComponent>();
        if (treeComp == null)
            return;

        foreach (Plant plant in treeComp.LiveTrees())
        {
            CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(plant);
            if (props == null || props.radius <= 0f)
                continue;

            int radialCount = GenRadial.NumCellsInRadius(props.radius);
            if (radialCount <= 0)
                continue;

            treeCandidates.Add(new TreeCandidate
            {
                Tree = plant,
                Props = props,
                CenterX = plant.Position.x,
                CenterZ = plant.Position.z,
                RadiusCeil = Mathf.CeilToInt(props.radius),
                RadialCount = radialCount,
                OperationalState = -1
            });
        }
    }

    int IAutoCleanSquareScanner.PrepareSquare(AutoCleanSquare square)
    {
        pendingSquareCells.Clear();
        pendingSquareHiddenIndices.Clear();
        currentSquare = square;
        squareExclusionsPrepared = false;
        squareHasExclusions = false;
        return 0;
    }

    private void EnsureSquareExclusionsPrepared()
    {
        if (squareExclusionsPrepared)
            return;

        squareExclusionsPrepared = true;
        squareHasExclusions = false;
        if (!checkTreeExclusions || treeCandidates.Count == 0)
            return;

        AutoCleanSquare square = currentSquare;
        int width = square.Width;

        for (int i = 0; i < treeCandidates.Count; i++)
        {
            TreeCandidate candidate = treeCandidates[i];
            if (!AutoPollutionCleanupRules.SquareIntersectsBounds(
                square, candidate.CenterX, candidate.CenterZ, candidate.RadiusCeil))
                continue;

            if (candidate.OperationalState < 0)
            {
                candidate.OperationalState =
                    PoluxWasteUtility.IsOperational(map, candidate.Tree, candidate.Props) ? (sbyte)1 : (sbyte)0;
                treeCandidates[i] = candidate;
            }

            if (candidate.OperationalState == 0)
                continue;

            if (!squareHasExclusions)
            {
                Array.Clear(exclusionScratch, 0, square.CellCount);
                squareHasExclusions = true;
            }

            int count = candidate.RadialCount;
            int centerX = candidate.CenterX;
            int centerZ = candidate.CenterZ;
            for (int n = 0; n < count; n++)
            {
                IntVec3 offset = GenRadial.RadialPattern[n];
                int x = centerX + offset.x;
                int z = centerZ + offset.z;
                if (x < square.MinX || x > square.MaxX || z < square.MinZ || z > square.MaxZ)
                    continue;

                int localIndex = (z - square.MinZ) * width + (x - square.MinX);
                exclusionScratch[localIndex] = true;
            }
        }
    }

    bool IAutoCleanSquareScanner.IsCellEligible(int x, int z, int localIndex)
    {
        IntVec3 cell = new IntVec3(x, 0, z);
        if (!activePollutionGrid.IsPolluted(cell))
            return false;
        if (activeArea[cell])
            return false;

        if (checkTreeExclusions && treeCandidates.Count > 0)
        {
            EnsureSquareExclusionsPrepared();
            if (squareHasExclusions && exclusionScratch[localIndex])
                return false;
        }

        if (activeFogGrid != null && activeFogGrid.IsFogged(cell))
        {
            // One to three fogged cells are removed, even when unfogged
            // pollution sits beside them. A larger fogged pocket is recorded.
            if (AutoPollutionCleanupRules.IsSmallFoggedPollutionPocket(
                CountFoggedPollutedIn3x3(
                    activePollutionGrid, activeFogGrid, x, z, map.Size.x, map.Size.z)))
            {
                activePollutionGrid.SetPolluted(cell, false);
                return false;
            }

            pendingSquareHiddenIndices.Add(activeCellIndices.CellToIndex(cell));
            return false;
        }

        if (map != null && cell.Impassable(map))
            return false;

        return true;
    }

    void IAutoCleanSquareScanner.CollectCell(int x, int z)
    {
        pendingSquareCells.Add(new IntVec3(x, 0, z));
    }

    void IAutoCleanSquareScanner.CommitSquare()
    {
        if (pendingSquareCells.Count > 0)
        {
            pendingBatchCells.AddRange(pendingSquareCells);
            pendingSquareCells.Clear();
        }

        if (pendingSquareHiddenIndices.Count > 0)
        {
            pendingBatchHiddenIndices.AddRange(pendingSquareHiddenIndices);
            pendingSquareHiddenIndices.Clear();
        }
    }

    void IAutoCleanSquareScanner.DiscardSquare()
    {
        pendingSquareCells.Clear();
        pendingSquareHiddenIndices.Clear();
    }

    bool IAutoCleanSquareScanner.HasHiddenCellsInCurrentSquare()
    {
        return pendingSquareHiddenIndices.Count > 0;
    }
}
