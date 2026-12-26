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
using System.Text;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

[HarmonyLib.HarmonyPatch(typeof(SettlementAbandonUtility), "Abandon")]
internal static class EcoQuestAbandonPatch
{
    private static void Prefix(MapParent __0)
    {
        Map home = __0.Map;
        if (home?.IsPlayerHome != true)
            return;

        home.GetComponent<EcoQuestMapComponent>()?.OnAbandon();
        home.GetComponent<BiomeMealRewardMapComponent>()?.ForwardPendingMeals();
    }
}

public sealed class EcoQuestMapComponent : MapComponent
{
    private bool ecoQuestCreated;
    private bool ecoQuestCompleted;
    private Quest mapQuest;

    private long baselineRemainingSteps = -1;
    private double baselineGroundScore = -1.0;
    private int baselineFertileCells = -1;
    private int baselineRichSoilCells = -1;
    private int baselineLandCells = -1;

    private int biomeSurvivalMealsDelivered;
    private int biomeLavishMealsDelivered;
    private int freightSurvivalMealsDelivered;

    private long poluxCellsCleaned;
    private int packsRupturedAtPolux;
    private int packsAtomized;

    private const int DirtyResampleCooldownTicks = 250;
    private const int ReportCacheDurationTicks = 60;

    // Cached live terrain sample
    private long currentRemainingSteps;
    private double currentGroundScore;
    private int currentFertileCells;
    private int currentRichSoilCells;
    private int currentLandCells;
    private long fertilizerOnlyTerrainSteps;
    private bool terrainDirty = true;
    private int lastSampleTick = -1;

    // Cached formatted report text to avoid per-frame OnGUI allocations
    private string cachedReportText;
    private int cachedReportTick = -1;

    // Unfinished terrain visualization caches (Option B: visual only, does not change quest math)
    private readonly List<int> unfinishedCellIndices = new List<int>();
    private readonly List<int> sealedUnfinishedCellIndices = new List<int>();
    private readonly List<IntVec3> visibleReachableScratch = new List<IntVec3>();
    private readonly List<IntVec3> visibleSealedScratch = new List<IntVec3>();
    private readonly List<int> cycleSpotScratch = new List<int>(PollutionHudCycleRules.MaxCycleSpots + 1);
    private bool[] rockBlockedScratch;
    private bool[] edgeReachableScratch;
    private int[] bfsQueueScratch;
    private int lastVisitedUnfinishedCellIndex = -1;
    private static Material reachableBrownFillMat;
    private static Material sealedBrownFillMat;

    private static readonly Color ReachableBrownFillColor = new Color(0.55f, 0.34f, 0.16f, 0.48f);
    private static readonly Color ReachableBrownBorderColor = new Color(0.38f, 0.20f, 0.06f, 0.90f);
    private static readonly Color SealedBrownFillColor = new Color(0.52f, 0.28f, 0.10f, 0.58f);
    private static readonly Color SealedBrownBorderColor = new Color(0.92f, 0.32f, 0.08f, 0.95f);
    private static readonly Color HudBackdropColor = new Color(0.18f, 0.10f, 0.04f, 0.80f);
    private static readonly Color HudTextColor = new Color(0.96f, 0.82f, 0.62f, 1.0f);

    public EcoQuestMapComponent(Map map) : base(map)
    {
    }

    public bool EcoQuestCreated => ecoQuestCreated;
    public Quest MapQuest => mapQuest;
    public int UnfinishedCellCount => unfinishedCellIndices.Count;
    public int SealedUnfinishedCellCount => sealedUnfinishedCellIndices.Count;

    public void NotifyTerrainImproved()
    {
        terrainDirty = true;
    }

    public void NoteBiomeMealsDelivered(bool isLavish, int count)
    {
        if (count <= 0)
            return;

        if (isLavish)
            biomeLavishMealsDelivered += count;
        else
            biomeSurvivalMealsDelivered += count;
    }

    public void NoteFreightMealsDelivered(int count)
    {
        if (count > 0)
            freightSurvivalMealsDelivered += count;
    }

    public void NotePoluxCellCleaned()
    {
        poluxCellsCleaned++;
    }

    public void NotePackRupturedAtPolux(int count = 1)
    {
        if (count > 0)
            packsRupturedAtPolux += count;
    }

    public void NotePackAtomized(int count = 1)
    {
        if (count > 0)
            packsAtomized += count;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref ecoQuestCreated, "poluxEcoQuestCreated", false);
        Scribe_Values.Look(ref ecoQuestCompleted, "poluxEcoQuestCompleted", false);
        Scribe_References.Look(ref mapQuest, "poluxEcoMapQuest");

        Scribe_Values.Look(ref baselineRemainingSteps, "poluxEcoBaselineRemainingSteps", -1L);
        Scribe_Values.Look(ref baselineGroundScore, "poluxEcoBaselineGroundScore", -1.0);
        Scribe_Values.Look(ref baselineFertileCells, "poluxEcoBaselineFertileCells", -1);
        Scribe_Values.Look(ref baselineRichSoilCells, "poluxEcoBaselineRichSoilCells", -1);
        Scribe_Values.Look(ref baselineLandCells, "poluxEcoBaselineLandCells", -1);

        Scribe_Values.Look(ref biomeSurvivalMealsDelivered, "poluxEcoBiomeSurvivalMealsDelivered", 0);
        Scribe_Values.Look(ref biomeLavishMealsDelivered, "poluxEcoBiomeLavishMealsDelivered", 0);
        Scribe_Values.Look(ref freightSurvivalMealsDelivered, "poluxEcoFreightSurvivalMealsDelivered", 0);

        Scribe_Values.Look(ref poluxCellsCleaned, "poluxEcoPoluxCellsCleaned", 0L);
        Scribe_Values.Look(ref packsRupturedAtPolux, "poluxEcoPacksRupturedAtPolux", 0);
        Scribe_Values.Look(ref packsAtomized, "poluxEcoPacksAtomized", 0);
    }

    public override void MapGenerated()
    {
        base.MapGenerated();
        SampleCurrentTerrain(force: true);
        baselineRemainingSteps = currentRemainingSteps;
        baselineGroundScore = currentGroundScore;
        baselineFertileCells = currentFertileCells;
        baselineRichSoilCells = currentRichSoilCells;
        baselineLandCells = currentLandCells;
    }

    public override void FinalizeInit()
    {
        base.FinalizeInit();
        BackfillLegacySaveIfNeeded();
        EvaluateQuestEligibility();
    }

    public override void MapComponentTick()
    {
        if (!map.IsHashIntervalTick(EcoQuestConstants.CheckIntervalTicks))
            return;

        EvaluateQuestEligibility();
    }

    public override void MapComponentUpdate()
    {
        if (!ShouldDrawUnterraformedOverlay())
            return;

        EnsureFreshTerrainSample(force: false);
        if (unfinishedCellIndices.Count == 0 && sealedUnfinishedCellIndices.Count == 0)
            return;

        CellIndices indices = map.cellIndices;
        int numGridCells = indices.NumGridCells;
        CellRect viewRect = Find.CameraDriver.CurrentViewRect.ExpandedBy(1);

        visibleReachableScratch.Clear();
        for (int i = 0; i < unfinishedCellIndices.Count; i++)
        {
            int idx = unfinishedCellIndices[i];
            if ((uint)idx >= (uint)numGridCells)
                continue;
            IntVec3 cell = indices.IndexToCell(idx);
            if (viewRect.Contains(cell))
                visibleReachableScratch.Add(cell);
        }

        visibleSealedScratch.Clear();
        for (int i = 0; i < sealedUnfinishedCellIndices.Count; i++)
        {
            int idx = sealedUnfinishedCellIndices[i];
            if ((uint)idx >= (uint)numGridCells)
                continue;
            IntVec3 cell = indices.IndexToCell(idx);
            if (viewRect.Contains(cell))
                visibleSealedScratch.Add(cell);
        }

        if (visibleReachableScratch.Count > 0)
        {
            DrawBrownTileOverlay(
                visibleReachableScratch,
                ref reachableBrownFillMat,
                ReachableBrownFillColor,
                ReachableBrownBorderColor);
        }

        if (visibleSealedScratch.Count > 0)
        {
            DrawBrownTileOverlay(
                visibleSealedScratch,
                ref sealedBrownFillMat,
                SealedBrownFillColor,
                SealedBrownBorderColor);
        }

        visibleReachableScratch.Clear();
        visibleSealedScratch.Clear();
    }

    public override void MapComponentOnGUI()
    {
        if (!ShouldDrawUnterraformedOverlay())
            return;

        EnsureFreshTerrainSample(force: false);
        int totalUnfinished = unfinishedCellIndices.Count + sealedUnfinishedCellIndices.Count;
        if (totalUnfinished <= 0)
            return;

        int sealedCount = sealedUnfinishedCellIndices.Count;
        string readout = sealedCount > 0
            ? "PoluxKeeper_UnterraformedHudReadoutSealed".Translate(totalUnfinished.ToString("N0"), sealedCount.ToString("N0")).ToString()
            : "PoluxKeeper_UnterraformedHudReadout".Translate(totalUnfinished.ToString("N0")).ToString();

        bool canCycle = PollutionHudCycleRules.CanCycle(sealedCount > 0 ? sealedCount : totalUnfinished);
        GameFont oldFont = Text.Font;
        TextAnchor oldAnchor = Text.Anchor;
        bool oldWordWrap = Text.WordWrap;
        Color oldColor = GUI.color;
        try
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            Text.WordWrap = false;
            Vector2 size = Text.CalcSize(readout);
            float w = size.x + 20f;
            float h = size.y + 8f;
            // Anchor near bottom-left, raised ~200px above the bottom edge.
            float x = 8f;
            float y = Mathf.Max(0f, UI.screenHeight - h - 200f);
            Rect rect = new Rect(x, y, w, h).Rounded();
            Widgets.DrawBoxSolid(rect, HudBackdropColor);
            Widgets.DrawHighlightIfMouseover(rect);
            GUI.color = HudTextColor;
            Widgets.Label(rect, readout);

            if (canCycle)
            {
                if (Mouse.IsOver(rect))
                    TooltipHandler.TipRegion(rect, "PoluxKeeper_UnterraformedHudCycleTooltip".Translate());
                if (Widgets.ButtonInvisible(rect))
                    CycleNextUnfinishedCell();
            }
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWordWrap;
            GUI.color = oldColor;
        }
    }

    private bool ShouldDrawUnterraformedOverlay()
    {
        return Current.ProgramState == ProgramState.Playing
            && Find.CurrentMap == map
            && PoluxKeeper.Settings != null
            && PoluxKeeper.Settings.showUnterraformedOverlay
            && !WorldRendererUtility.WorldRendered
            && Find.ScreenshotModeHandler?.Active != true
            && Find.CameraDriver != null;
    }

    private void CycleNextUnfinishedCell()
    {
        List<int> source = sealedUnfinishedCellIndices.Count > 0
            ? sealedUnfinishedCellIndices
            : unfinishedCellIndices;

        if (!PollutionHudCycleRules.CanCycle(source.Count))
        {
            lastVisitedUnfinishedCellIndex = -1;
            return;
        }

        cycleSpotScratch.Clear();
        for (int i = 0; i < source.Count; i++)
            cycleSpotScratch.Add(source[i]);
        cycleSpotScratch.Sort();

        if (!PollutionHudCycleRules.TryGetNextCellIndex(
                cycleSpotScratch,
                lastVisitedUnfinishedCellIndex,
                out int nextCellIndex))
        {
            lastVisitedUnfinishedCellIndex = -1;
            return;
        }

        lastVisitedUnfinishedCellIndex = nextCellIndex;
        IntVec3 targetCell = map.cellIndices.IndexToCell(nextCellIndex);
        CameraJumper.TryJump(targetCell, map);
    }

    private static void DrawBrownTileOverlay(
        List<IntVec3> cells,
        ref Material material,
        Color fillColor,
        Color borderColor)
    {
        if (material == null)
        {
            material = MaterialPool.MatFrom(
                BaseContent.WhiteTex,
                ShaderDatabase.MetaOverlay,
                fillColor);
        }

        float altitude = AltitudeLayer.MetaOverlays.AltitudeFor();
        for (int i = 0; i < cells.Count; i++)
        {
            Vector3 pos = cells[i].ToVector3Shifted();
            pos.y = altitude;
            Graphics.DrawMesh(
                MeshPool.plane10,
                Matrix4x4.TRS(pos, Quaternion.identity, Vector3.one),
                material,
                0);
        }

        GenDraw.DrawFieldEdges(cells, borderColor);
    }

    internal void OnAbandon()
    {
        if (!ecoQuestCreated)
            return;

        Quest q = mapQuest ?? PersistentEcoQuestFactory.FindExistingMapQuest(map, includeHistorical: true);
        if (q != null)
        {
            QuestPart_PersistentEcoStatus part = PersistentEcoQuestFactory.FindStatusPart(q);
            string finalSummary = BuildLiveReportDescription(isFinalSnapshot: true);
            bool wasCompleted = ecoQuestCompleted;
            bool completed = wasCompleted || IsEcoQuestComplete();
            PersistentEcoQuestFactory.FinalizeQuest(
                q,
                part,
                PersistentEcoQuestFactory.MapDisplayName(map),
                finalSummary,
                completed);
            if (completed && !wasCompleted)
            {
                ecoQuestCompleted = true;
                PersistentEcoQuestFactory.SendCompletionPopup(map, q, BuildCompletionSummary());
            }
        }
    }

    public double GetTerraformingDoneFraction()
    {
        EnsureFreshTerrainSample();
        bool anyActivity = map.GetComponent<BiomeTransitionMapComponent>()?.HasRestorationActivity == true
            || currentRemainingSteps < baselineRemainingSteps;
        return EcoQuestRules.ComputeTerraformingFraction(baselineRemainingSteps, currentRemainingSteps, anyActivity);
    }

    private void EnsureFreshTerrainSample(bool force = false)
    {
        int now = Find.TickManager?.TicksGame ?? 0;
        if (force || lastSampleTick < 0)
        {
            SampleCurrentTerrain(force: true);
            return;
        }

        int elapsed = now - lastSampleTick;
        if (elapsed >= EcoQuestConstants.CheckIntervalTicks
            || (terrainDirty && elapsed >= DirtyResampleCooldownTicks))
        {
            SampleCurrentTerrain(force: true);
        }
    }

    private void SampleCurrentTerrain(bool force)
    {
        if (!force && !terrainDirty && lastSampleTick >= 0)
            return;

        if (map?.terrainGrid == null)
            return;

        BiomeTransitionMapComponent biomeComp = map.GetComponent<BiomeTransitionMapComponent>();
        string generationBiome = biomeComp?.OriginalBiomeDefName ?? map.Biome?.defName;

        int width = map.Size.x;
        int height = map.Size.z;
        int totalCells = width * height;
        if (rockBlockedScratch == null || rockBlockedScratch.Length < totalCells)
        {
            rockBlockedScratch = new bool[totalCells];
            edgeReachableScratch = new bool[totalCells];
            bfsQueueScratch = new int[totalCells];
        }
        else
        {
            Array.Clear(rockBlockedScratch, 0, totalCells);
        }

        unfinishedCellIndices.Clear();
        sealedUnfinishedCellIndices.Clear();

        long remainingSteps = 0;
        double scoreSum = 0.0;
        int landCells = 0;
        int fertileCells = 0;
        int richSoilCells = 0;
        long fertSteps = 0;

        for (int z = 0; z < height; z++)
        {
            int rowStart = z * width;
            for (int x = 0; x < width; x++)
            {
                int idx = rowStart + x;
                IntVec3 cell = new IntVec3(x, 0, z);
                TerrainDef ground = PoluxFertilizerSpread.GroundAt(map, cell);
                if (ground == null)
                    continue;

                bool hasRock = PoluxFertilizerSpread.HasMineableRock(map, cell);
                if (hasRock)
                    rockBlockedScratch[idx] = true;

                bool isFoundation = ground.isFoundation;
                bool isFloor = ground.IsFloor;
                bool isMountain = PoluxFertilizerSpread.IsMountainCell(map, cell);

                int stepIdx = EcoQuestRules.TerrainStepIndex(
                    ground.defName,
                    ground.fertility,
                    ground.natural,
                    ground.IsWater,
                    isFoundation,
                    isFloor,
                    hasRock,
                    isMountain,
                    out bool countsTowardLand);

                if (!countsTowardLand)
                    continue;

                landCells++;
                int cellRemaining = EcoQuestRules.RemainingStepsForIndex(stepIdx);
                remainingSteps += cellRemaining;
                if (cellRemaining > 0)
                    unfinishedCellIndices.Add(idx);

                double cellScore = BiomeProgressionRules.TerrainGroundScore(
                    ground.defName,
                    ground.fertility,
                    ground.natural,
                    ground.IsWater,
                    isFoundation,
                    isFloor,
                    hasRock,
                    isMountain,
                    out _);
                scoreSum += cellScore;

                if (stepIdx >= 5)
                    fertileCells++;
                if (stepIdx >= 6)
                    richSoilCells++;

                if (!string.IsNullOrEmpty(generationBiome)
                    && BiomeProgressionRules.TerrainShowsFertilizerWork(generationBiome, ground.defName))
                {
                    fertSteps += Math.Max(0, stepIdx - 1);
                }
            }
        }

        // Classify unfinished cells as edge-reachable vs sealed inside rock (visual overlay only).
        if (unfinishedCellIndices.Count > 0)
        {
            EcoQuestRules.MarkEdgeConnectedNonRockCells(
                width,
                height,
                rockBlockedScratch,
                edgeReachableScratch,
                bfsQueueScratch);

            int writeIdx = 0;
            for (int i = 0; i < unfinishedCellIndices.Count; i++)
            {
                int cellIdx = unfinishedCellIndices[i];
                if (edgeReachableScratch[cellIdx])
                    unfinishedCellIndices[writeIdx++] = cellIdx;
                else
                    sealedUnfinishedCellIndices.Add(cellIdx);
            }
            unfinishedCellIndices.RemoveRange(writeIdx, unfinishedCellIndices.Count - writeIdx);
        }

        currentRemainingSteps = remainingSteps;
        currentLandCells = landCells;
        currentFertileCells = fertileCells;
        currentRichSoilCells = richSoilCells;
        currentGroundScore = landCells > 0 ? scoreSum / landCells : 0.0;
        fertilizerOnlyTerrainSteps = fertSteps;
        terrainDirty = false;
        lastSampleTick = Find.TickManager?.TicksGame ?? 0;
    }

    private void BackfillLegacySaveIfNeeded()
    {
        EnsureFreshTerrainSample(force: true);

        BiomeTransitionMapComponent biomeComp = map.GetComponent<BiomeTransitionMapComponent>();
        string generationBiome = biomeComp?.OriginalBiomeDefName ?? map.Biome?.defName;

        if (baselineRemainingSteps < 0)
        {
            bool reconstructedFromWorld = false;
            int worldSeed = Find.World?.info?.Seed ?? 0;
            if (!string.IsNullOrEmpty(generationBiome) && map.Tile.Valid && map.TileInfo != null)
            {
                TerrainGreening rebuilt = null;
                try
                {
                    int mapSeed = Gen.HashCombineInt(worldSeed, map.Tile.GetHashCode());
                    byte hilliness = (byte)map.TileInfo.HillinessForElevationGen;
                    int sizeX = map.Size.x;
                    rebuilt = TerrainRebuild.Analyze(
                        mapSeed,
                        sizeX,
                        map.Size.z,
                        hilliness,
                        generationBiome,
                        index => AbandonedMapStats.Classify(
                            PoluxFertilizerSpread.GroundAt(map, new IntVec3(index % sizeX, 0, index / sizeX))),
                        index =>
                        {
                            IntVec3 cell = new IntVec3(index % sizeX, 0, index / sizeX);
                            TerrainDef ground = PoluxFertilizerSpread.GroundAt(map, cell);
                            if (ground == null)
                                return true;

                            EcoQuestRules.TerrainStepIndex(
                                ground.defName,
                                ground.fertility,
                                ground.natural,
                                ground.IsWater,
                                ground.isFoundation,
                                ground.IsFloor,
                                PoluxFertilizerSpread.HasMineableRock(map, cell),
                                PoluxFertilizerSpread.IsMountainCell(map, cell),
                                out bool countsTowardLand);
                            return !countsTowardLand;
                        });
                }
                catch (Exception ex)
                {
                    Log.Warning("PoluxKeeper: EcoQuest could not rebuild terrain baseline for map "
                        + map.uniqueID + ": " + ex.Message);
                }

                if (rebuilt?.atGen != null && rebuilt.now != null)
                {
                    TerrainMix g = rebuilt.atGen;
                    TerrainMix n = rebuilt.now;
                    long atGenSteps = EcoQuestRules.RemainingStepsFromCounts(
                        g.softSand, g.sand, g.rock, g.gravel, g.mossy, g.mud, g.marshy, g.soil, g.richSoil, g.other);
                    long nowSteps = EcoQuestRules.RemainingStepsFromCounts(
                        n.softSand, n.sand, n.rock, n.gravel, n.mossy, n.mud, n.marshy, n.soil, n.richSoil, n.other);
                    long gainedSteps = Math.Max(0L, atGenSteps - nowSteps);

                    baselineRemainingSteps = currentRemainingSteps + gainedSteps;
                    baselineLandCells = currentLandCells;
                    baselineFertileCells = Math.Max(0, Math.Min(currentLandCells, currentFertileCells - Math.Max(0, rebuilt.growableGained)));
                    baselineRichSoilCells = Math.Max(0, Math.Min(baselineFertileCells, currentRichSoilCells - Math.Max(0, rebuilt.richGained)));
                    reconstructedFromWorld = true;
                }
            }

            if (!reconstructedFromWorld)
            {
                int totalEnricherPacks = SumEnricherPacksApplied();
                int transitions = biomeComp?.TransitionsApplied ?? 0;
                long completed = EcoQuestRules.EstimateFallbackCompletedSteps(
                    totalEnricherPacks,
                    fertilizerOnlyTerrainSteps,
                    transitions,
                    currentRemainingSteps);
                baselineRemainingSteps = currentRemainingSteps + completed;
            }
        }

        // Backfill biome meal deliveries if save already had transitions before EcoQuest existed
        if (biomeSurvivalMealsDelivered == 0 && biomeLavishMealsDelivered == 0 && biomeComp != null && biomeComp.TransitionsApplied > 0)
        {
            string orig = biomeComp.OriginalBiomeDefName;
            string cur = map.Biome?.defName;
            if (!string.IsNullOrEmpty(orig) && !string.IsNullOrEmpty(cur) && map.Tile.Valid && Find.WorldGrid != null)
            {
                float temp = Find.WorldGrid[map.Tile].temperature;
                BiomeMealReward earned = BiomeMealRewardRules.RewardForTransition(orig, cur, temp);
                BiomeMealRewardMapComponent mealComp = map.GetComponent<BiomeMealRewardMapComponent>();
                int remSurvival = mealComp?.SurvivalMealsRemaining ?? 0;
                int remLavish = mealComp?.LavishMealsRemaining ?? 0;
                biomeSurvivalMealsDelivered = Math.Max(0, earned.SurvivalMeals - remSurvival);
                biomeLavishMealsDelivered = Math.Max(0, earned.LavishMeals - remLavish);
            }
        }

        // Backfill Polux cleaned cells from existing Root Enrichers if not yet tracked
        if (poluxCellsCleaned == 0)
        {
            long sumProcessed = SumEnricherPollutionProcessed();
            if (sumProcessed > 0)
                poluxCellsCleaned = sumProcessed;
        }
    }

    private void EvaluateQuestEligibility()
    {
        if (map == null || !map.IsPlayerHome || ecoQuestCompleted)
            return;

        if (mapQuest?.State == QuestState.EndedSuccess)
        {
            ecoQuestCompleted = true;
            return;
        }

        EnsureFreshTerrainSample(force: terrainDirty);
        double fraction = GetTerraformingDoneFraction();

        if (!ecoQuestCreated)
        {
            if (!EcoQuestRules.MeetsQualificationThreshold(fraction))
                return;

            Quest quest = PersistentEcoQuestFactory.MakeOrRecoverMapQuest(map, out _);
            if (quest == null)
                return;

            mapQuest = quest;
            ecoQuestCreated = true;
            string summary = BuildLiveReportDescription(isFinalSnapshot: false);
            PersistentEcoQuestFactory.SendActivationLetter(map, quest, fraction * 100.0, summary);
        }

        // Ensure quest exists (idempotent recovery if needed) and keep settlement title synced
        if (mapQuest == null || mapQuest.Historical)
        {
            Quest recovered = PersistentEcoQuestFactory.MakeOrRecoverMapQuest(map, out _);
            if (recovered != null)
                mapQuest = recovered;
        }

        if (mapQuest != null)
        {
            PersistentEcoQuestFactory.SyncQuestTitle(mapQuest, map);
            if (IsEcoQuestComplete())
            {
                string finalSummary = BuildLiveReportDescription(isFinalSnapshot: true);
                PersistentEcoQuestFactory.FinalizeQuest(
                    mapQuest,
                    PersistentEcoQuestFactory.FindStatusPart(mapQuest),
                    PersistentEcoQuestFactory.MapDisplayName(map),
                    finalSummary,
                    completed: true);
                ecoQuestCompleted = true;
                PersistentEcoQuestFactory.SendCompletionPopup(map, mapQuest, BuildCompletionSummary());
            }
        }
    }

    private bool IsEcoQuestComplete()
    {
        int remainingPollutionCells = map?.pollutionGrid?.TotalPollution ?? int.MaxValue;
        double fraction = GetTerraformingDoneFraction();
        return currentRemainingSteps == 0 && EcoQuestRules.IsCompleted(fraction, remainingPollutionCells);
    }

    public string BuildCompletionSummary()
    {
        EnsureFreshTerrainSample(force: true);
        var sb = new StringBuilder(1024);
        PlanetTile tile = map.Tile;

        AppendTerraformingSection(sb);
        sb.AppendLine();
        AppendPollutionSection(sb, tile);
        sb.AppendLine();
        AppendWastepackDisposalSection(sb);
        sb.AppendLine();
        AppendRewardsSection(sb);

        return sb.ToString().TrimEnd();
    }

    private void AppendRewardsSection(StringBuilder sb)
    {
        BiomeMealRewardMapComponent mealComp = map.GetComponent<BiomeMealRewardMapComponent>();
        int queuedSurvival = mealComp?.SurvivalMealsRemaining ?? 0;
        int queuedLavish = mealComp?.LavishMealsRemaining ?? 0;
        int queuedTotal = queuedSurvival + queuedLavish;
        int totalGiven = biomeSurvivalMealsDelivered + biomeLavishMealsDelivered + freightSurvivalMealsDelivered;

        sb.AppendLine("Rewards");
        sb.AppendLine($"• Total meals rewarded: {totalGiven:N0}");
        sb.AppendLine($"• Biome restoration stipends delivered: {biomeSurvivalMealsDelivered:N0} packaged survival, {biomeLavishMealsDelivered:N0} lavish"
            + (queuedTotal > 0 ? $" ({queuedTotal:N0} still queued)" : string.Empty));
        sb.AppendLine($"• Imperial waste-freight rewards delivered: {freightSurvivalMealsDelivered:N0} packaged survival");
    }

    public string BuildLiveReportDescription(bool isFinalSnapshot = false)
    {
        int nowTick = Find.TickManager?.TicksGame ?? 0;
        if (!isFinalSnapshot
            && cachedReportText != null
            && cachedReportTick >= 0
            && nowTick - cachedReportTick < ReportCacheDurationTicks)
        {
            return cachedReportText;
        }

        EnsureFreshTerrainSample(force: isFinalSnapshot);

        var sb = new StringBuilder(1024);
        PlanetTile tile = map.Tile;

        AppendNextMealDeliverySection(sb, nowTick, tile, isFinalSnapshot);
        sb.AppendLine();
        AppendGivenMealsSection(sb);
        sb.AppendLine();
        AppendTerraformingSection(sb);
        sb.AppendLine();
        AppendPollutionSection(sb, tile);
        sb.AppendLine();
        AppendCivicCenterSection(sb);
        sb.AppendLine();
        AppendWastepackDisposalSection(sb);

        string report = sb.ToString().TrimEnd();
        if (!isFinalSnapshot)
        {
            cachedReportText = report;
            cachedReportTick = nowTick;
        }

        return report;
    }

    private void AppendNextMealDeliverySection(StringBuilder sb, int nowTick, PlanetTile tile, bool isFinalSnapshot)
    {
        sb.AppendLine("Next Meal Delivery");

        BiomeMealRewardMapComponent mealComp = map.GetComponent<BiomeMealRewardMapComponent>();
        Settings settings = PoluxKeeper.Settings;

        int survivalRem = mealComp?.SurvivalMealsRemaining ?? 0;
        int lavishRem = mealComp?.LavishMealsRemaining ?? 0;
        int nextSurvivalTick = mealComp?.NextSurvivalDropTick ?? -1;
        int nextLavishTick = mealComp?.NextLavishDropTick ?? -1;

        int survivalBatch = BiomeMealRewardRules.SnapSurvivalBatch(settings?.biomeSurvivalMealBatch ?? 1000);
        int lavishBatch = BiomeMealRewardRules.SnapLavishBatch(settings?.biomeLavishMealBatch ?? 100);
        int survivalCadence = BiomeMealRewardRules.SnapCadenceDays(
            settings?.biomeSurvivalMealCadenceDays ?? BiomeMealRewardRules.DefaultSurvivalCadenceDays);
        int lavishCadence = BiomeMealRewardRules.SnapCadenceDays(
            settings?.biomeLavishMealCadenceDays ?? BiomeMealRewardRules.DefaultLavishCadenceDays);
        bool rewardsEnabled = settings?.enableBiomeMealRewards ?? true;

        Faction empire = ImperialLogisticsUtility.GetEmpireFaction();
        bool empireHostile = empire != null && empire.HostileTo(Faction.OfPlayer);

        string weatherLabel = null;
        int weatherTicksLeft = -1;
        bool weatherBlocked = mealComp != null && mealComp.TryGetBlockingWeatherInfo(out weatherLabel, out weatherTicksLeft);

        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        int settlementId = map.Parent?.ID ?? -1;
        bool hasBeacon = HasSpawnedDef(ImperialLogisticsUtility.ReceivingBeaconDef);
        int packsPerMeal = settings?.wastepacksPerSurvivalMeal ?? 0;
        ImperialShipmentEntry inboundEntry = null;
        bool hasInboundFreight = hasBeacon
            && packsPerMeal > 0
            && logistics != null
            && logistics.TryGetNextInboundShipmentFor(settlementId, out inboundEntry);

        float avgTemp = tile.Valid && Find.WorldGrid != null ? Find.WorldGrid[tile].temperature : 15f;
        string currentBiomeDef = map.Biome?.defName;
        BiomeStep? maybeNextStep = BiomeProgressionRules.NextStepFor(currentBiomeDef, avgTemp);
        BiomeMealReward nextBiomeReward = maybeNextStep.HasValue
            ? BiomeMealRewardRules.RewardForStep(currentBiomeDef)
            : default;

        int forecastFreightPacks = hasInboundFreight
            ? (inboundEntry?.PackCount ?? 0) + (logistics?.PendingSurvivalMealWastepacks ?? 0)
            : 0;

        NextMealDeliveryInfo info = EcoQuestRules.ResolveNextMealDelivery(
            nowTick,
            survivalRem,
            lavishRem,
            nextSurvivalTick,
            nextLavishTick,
            survivalBatch,
            lavishBatch,
            rewardsEnabled,
            empireHostile,
            weatherBlocked,
            hasInboundFreight,
            inboundEntry?.ArrivalTick ?? 0,
            forecastFreightPacks,
            packsPerMeal,
            maybeNextStep.HasValue,
            nextBiomeReward.SurvivalMeals,
            nextBiomeReward.LavishMeals);

        if (isFinalSnapshot)
        {
            sb.AppendLine("• Final quest snapshot.");
            return;
        }

        string primaryMealDesc = FormatPrimaryMealBatch(info);

        switch (info.Kind)
        {
            case MealDeliveryScheduleKind.DisabledSettingsHold:
                sb.AppendLine($"• Next delivery: Paused (biome meal rewards are disabled in mod settings; {primaryMealDesc} queued)");
                break;

            case MealDeliveryScheduleKind.HostileHoldBiomeDrop:
                sb.AppendLine($"• Next delivery: On hold — Empire is hostile ({primaryMealDesc} queued until hostility ends)");
                break;

            case MealDeliveryScheduleKind.WeatherDelayedBiomeDrop:
                if (weatherTicksLeft > 0)
                {
                    sb.AppendLine($"• Next delivery: Delayed by toxic rain (~{weatherTicksLeft.ToStringTicksToPeriod()} left) — {primaryMealDesc} drop as soon as skies clear");
                }
                else
                {
                    string wLabel = string.IsNullOrEmpty(weatherLabel) ? "toxic weather" : weatherLabel;
                    sb.AppendLine($"• Next delivery: Delayed while {wLabel} is active — {primaryMealDesc} drop as soon as skies clear");
                }
                break;

            case MealDeliveryScheduleKind.ImminentBiomeDrop:
                sb.AppendLine($"• Next delivery: Imminent (within moments) — {primaryMealDesc}");
                break;

            case MealDeliveryScheduleKind.ScheduledBiomeDrop:
            {
                string countdown = info.TicksUntilDue.ToStringTicksToPeriod();
                string date = PersistentEcoQuestFactory.FormatGameTickDate(info.PrimaryDueTick, tile);
                string weatherNote = weatherBlocked ? " (will hold if toxic rain is still active)" : string.Empty;
                sb.AppendLine($"• Next delivery: in {countdown} ({date}) — {primaryMealDesc}{weatherNote}");
                break;
            }

            case MealDeliveryScheduleKind.InboundFreightReward:
            {
                string countdown = info.TicksUntilDue.ToStringTicksToPeriod();
                string date = PersistentEcoQuestFactory.FormatGameTickDate(info.PrimaryDueTick, tile);
                sb.AppendLine($"• Next delivery: in {countdown} ({date}) — +{info.ExpectedFreightMeals:N0} packaged survival meals from inbound freight #{inboundEntry.ShipmentId} ({inboundEntry.PackCount:N0} wastepacks)");
                break;
            }

            case MealDeliveryScheduleKind.AwaitingNextBiomeMilestone:
            {
                BiomeStep step = maybeNextStep.Value;
                BiomeDef nextBiome = DefDatabase<BiomeDef>.GetNamedSilentFail(step.TargetBiomeDefName);
                string nextLabel = nextBiome?.LabelCap.ToString() ?? step.TargetBiomeDefName;
                double groundPct = currentGroundScore * 100.0;
                double reqGroundPct = step.RequiredGroundScore * 100.0;
                double pollPct = GetProgressionPollutionPct();
                double maxPollPct = step.MaxPollutionFraction * 100.0;
                string pollNote = pollPct > maxPollPct ? $", pollution {pollPct:0.0}% / <={maxPollPct:0}%" : string.Empty;
                int firstSurv = Math.Min(nextBiomeReward.SurvivalMeals, survivalBatch);
                int firstLav = Math.Min(nextBiomeReward.LavishMeals, lavishBatch);
                sb.AppendLine($"• Next delivery: None queued yet — unlocks at {nextLabel} ({groundPct:0.0}% / {reqGroundPct:0}% ground cover{pollNote}), queuing {nextBiomeReward.SurvivalMeals:N0} survival + {nextBiomeReward.LavishMeals:N0} lavish meals (first {firstSurv:N0} survival drop immediately; first {firstLav:N0} lavish 1 day later)");
                break;
            }

            case MealDeliveryScheduleKind.AllBiomeStipendsComplete:
                sb.AppendLine("• Next delivery: All biome restoration meal stipends delivered");
                break;
        }

        string dueNowLabel = !rewardsEnabled || empireHostile
            ? "on hold"
            : (weatherBlocked ? "delayed by toxic weather" : "due now");

        if (survivalRem > 0)
        {
            int ticksLeft = Math.Max(0, nextSurvivalTick - nowTick);
            string date = PersistentEcoQuestFactory.FormatGameTickDate(nextSurvivalTick, tile);
            string when = ticksLeft == 0 ? dueNowLabel : $"in {ticksLeft.ToStringTicksToPeriod()} ({date})";
            sb.AppendLine($"• Survival stipend queue: next {info.NextSurvivalBatch:N0} {when} · {survivalRem:N0} remaining (every {survivalCadence}d)");
        }

        if (lavishRem > 0)
        {
            int ticksLeft = Math.Max(0, nextLavishTick - nowTick);
            string date = PersistentEcoQuestFactory.FormatGameTickDate(nextLavishTick, tile);
            string when = ticksLeft == 0 ? dueNowLabel : $"in {ticksLeft.ToStringTicksToPeriod()} ({date})";
            sb.AppendLine($"• Lavish stipend queue: next {info.NextLavishBatch:N0} {when} · {lavishRem:N0} remaining (every {lavishCadence}d)");
        }

        if (info.HasPendingBiomeDrops && info.ExpectedFreightMeals > 0 && inboundEntry != null)
        {
            int fTicks = Math.Max(0, inboundEntry.ArrivalTick - nowTick);
            string fDate = PersistentEcoQuestFactory.FormatGameTickDate(inboundEntry.ArrivalTick, tile);
            sb.AppendLine($"• Inbound freight meal reward: in {fTicks.ToStringTicksToPeriod()} ({fDate}) — +{info.ExpectedFreightMeals:N0} packaged survival meals on delivery of shipment #{inboundEntry.ShipmentId} ({inboundEntry.PackCount:N0} wastepacks)");
        }
    }

    private static string FormatPrimaryMealBatch(NextMealDeliveryInfo info)
    {
        if (info.PrimaryIncludesSurvival && info.PrimaryIncludesLavish)
            return $"{info.NextSurvivalBatch:N0} packaged survival + {info.NextLavishBatch:N0} lavish meals";
        if (info.PrimaryIncludesSurvival)
            return $"{info.NextSurvivalBatch:N0} packaged survival meals";
        if (info.PrimaryIncludesLavish)
            return $"{info.NextLavishBatch:N0} lavish meals";
        return "meals";
    }

    private void AppendGivenMealsSection(StringBuilder sb)
    {
        BiomeMealRewardMapComponent mealComp = map.GetComponent<BiomeMealRewardMapComponent>();
        int queuedTotal = (mealComp?.SurvivalMealsRemaining ?? 0) + (mealComp?.LavishMealsRemaining ?? 0);
        int totalGiven = biomeSurvivalMealsDelivered + biomeLavishMealsDelivered + freightSurvivalMealsDelivered;

        sb.AppendLine("Given Meals");
        sb.AppendLine($"• Total meals given on this map: {totalGiven:N0}");
        sb.AppendLine($"• Biome restoration stipends delivered: {biomeSurvivalMealsDelivered:N0} packaged survival, {biomeLavishMealsDelivered:N0} lavish ({queuedTotal:N0} still queued)");
        sb.AppendLine($"• Imperial waste-freight rewards delivered: {freightSurvivalMealsDelivered:N0} packaged survival");
    }

    private void AppendTerraformingSection(StringBuilder sb)
    {
        double doneFraction = GetTerraformingDoneFraction();
        double donePct = doneFraction * 100.0;
        long completedSteps = Math.Max(0L, baselineRemainingSteps - currentRemainingSteps);

        double fertilePct = currentLandCells > 0 ? (double)currentFertileCells * 100.0 / currentLandCells : 0.0;
        double richPct = currentLandCells > 0 ? (double)currentRichSoilCells * 100.0 / currentLandCells : 0.0;

        sb.AppendLine("Terraforming");
        sb.AppendLine($"• Terraforming completed: {donePct:0.0}% toward full Rich Soil ({completedSteps:N0} / {Math.Max(0L, baselineRemainingSteps):N0} steps)");

        if (baselineLandCells > 0 && baselineFertileCells >= 0 && baselineRichSoilCells >= 0)
        {
            double genFertilePct = (double)baselineFertileCells * 100.0 / baselineLandCells;
            double genRichPct = (double)baselineRichSoilCells * 100.0 / baselineLandCells;
            sb.AppendLine($"• Ground fertility: {fertilePct:0.0}% fertile ({currentFertileCells:N0} / {currentLandCells:N0} land cells; {richPct:0.0}% Rich Soil) — at generation: {genFertilePct:0.0}% fertile ({genRichPct:0.0}% Rich Soil)");
        }
        else
        {
            sb.AppendLine($"• Ground fertility: {fertilePct:0.0}% fertile ({currentFertileCells:N0} / {currentLandCells:N0} land cells; {richPct:0.0}% Rich Soil)");
        }

        BiomeTransitionMapComponent biomeComp = map.GetComponent<BiomeTransitionMapComponent>();
        string currentBiomeName = map.Biome?.LabelCap.ToString() ?? "Unknown";
        string origDefName = biomeComp?.OriginalBiomeDefName;
        int transitions = biomeComp?.TransitionsApplied ?? 0;
        float avgTemp = map.Tile.Valid && Find.WorldGrid != null ? Find.WorldGrid[map.Tile].temperature : 15f;
        BiomeStep? nextStep = BiomeProgressionRules.NextStepFor(map.Biome?.defName, avgTemp);

        string biomePrefix;
        if (!string.IsNullOrEmpty(origDefName) && transitions > 0)
        {
            BiomeDef origDef = DefDatabase<BiomeDef>.GetNamedSilentFail(origDefName);
            string origLabel = origDef?.LabelCap.ToString() ?? origDefName;
            biomePrefix = $"{origLabel} → {currentBiomeName} ({transitions} transition{(transitions == 1 ? string.Empty : "s")})";
        }
        else
        {
            biomePrefix = currentBiomeName;
        }

        if (nextStep.HasValue)
        {
            BiomeDef nextDef = DefDatabase<BiomeDef>.GetNamedSilentFail(nextStep.Value.TargetBiomeDefName);
            string nextLabel = nextDef?.LabelCap.ToString() ?? nextStep.Value.TargetBiomeDefName;
            double groundPct = currentGroundScore * 100.0;
            double reqPct = nextStep.Value.RequiredGroundScore * 100.0;
            double pollPct = GetProgressionPollutionPct();
            double maxPollPct = nextStep.Value.MaxPollutionFraction * 100.0;
            string pollWarn = pollPct > maxPollPct
                ? $" (pollution gate: {pollPct:0.0}% / <={maxPollPct:0}%)"
                : string.Empty;
            sb.AppendLine($"• Biome progression: {biomePrefix} · {groundPct:0.0}% / {reqPct:0}% ground cover toward {nextLabel}{pollWarn}");
        }
        else
        {
            sb.AppendLine($"• Biome progression: {biomePrefix} · Lush target biome reached");
        }

        int poluxTrees = CountSpawnedDef(PoluxWasteUtility.TreeDef);
        int enrichers = CountSpawnedDef(PoluxTerraformerUtility.BuildingDef);
        int packsApplied = SumEnricherPacksApplied();
        int packsEjected = SumEnricherPacksEjected();
        sb.AppendLine($"• Polux network: {poluxTrees:N0} Polux tree(s), {enrichers:N0} Root Enricher(s) ({packsApplied:N0} fertilizer packs applied, {packsEjected:N0} ejected)");
    }

    private double GetProgressionPollutionPct()
    {
        if (!ModsConfig.BiotechActive || map.pollutionGrid == null)
            return 0.0;

        int pollutable = map.pollutionGrid.AllPollutableCells.Count;
        return pollutable > 0
            ? (double)map.pollutionGrid.TotalPollution * 100.0 / pollutable
            : 0.0;
    }

    private void AppendPollutionSection(StringBuilder sb, PlanetTile tile)
    {
        int mapArea = map.Area;
        int pollutedCells = map.pollutionGrid?.TotalPollution ?? 0;
        double pollutedPct = mapArea > 0 ? (double)pollutedCells * 100.0 / mapArea : 0.0;

        sb.AppendLine("Pollution");
        sb.AppendLine($"• Map ground pollution: {pollutedPct:0.00}% ({pollutedCells:N0} / {mapArea:N0} cells)");

        RestorationMapComponent restComp = map.GetComponent<RestorationMapComponent>();
        if (restComp != null)
        {
            int atGen = restComp.PollutionAtGenCells;
            double atGenPct = mapArea > 0 ? (double)atGen * 100.0 / mapArea : 0.0;
            int netDelta = atGen - pollutedCells;
            string deltaStr = netDelta >= 0
                ? $"net removed {netDelta:N0} cells"
                : $"net added {Math.Abs(netDelta):N0} cells (neighboring toxic rain)";
            sb.AppendLine($"• Since map generation: {atGenPct:0.0}% ({atGen:N0} cells) → {deltaStr}");
        }

        PlanetRestoration worldRest = Find.World?.GetComponent<PlanetRestoration>();
        if (tile.Valid && Find.WorldGrid != null)
        {
            float tilePoll = Find.WorldGrid[tile].pollution;
            float removedUnits = worldRest?.GetRemoved(tile) ?? 0f;
            sb.AppendLine($"• World tile #{tile.tileId}: {tilePoll * 100f:0.0}% current pollution · {removedUnits * 100f:0.0}% tile-units cleaned");
        }

        BiomeMealRewardMapComponent mealComp = map.GetComponent<BiomeMealRewardMapComponent>();
        if (mealComp != null && mealComp.TryGetBlockingWeatherInfo(out string activeWeatherLabel, out int activeWeatherTicksLeft))
        {
            string label = string.IsNullOrEmpty(activeWeatherLabel) ? "Toxic weather" : activeWeatherLabel;
            if (activeWeatherTicksLeft > 0)
                sb.AppendLine($"• Active toxic weather: {label} (~{activeWeatherTicksLeft.ToStringTicksToPeriod()} remaining)");
            else
                sb.AppendLine($"• Active toxic weather: {label}");
        }
    }

    private void AppendCivicCenterSection(StringBuilder sb)
    {
        sb.AppendLine("Civic Center Progress");

        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        int settlementId = map.Parent?.ID ?? -1;
        ImperialCivicProgressRecord record = logistics?.GetCivicProgress(settlementId);

        bool hasDispatch = HasSpawnedDef(ImperialLogisticsUtility.DispatchTerminalDef);
        bool hasBeacon = HasSpawnedDef(ImperialLogisticsUtility.ReceivingBeaconDef);
        Building_ImperialCivicSite activeSite = FirstSpawnedOf<Building_ImperialCivicSite>(ImperialLogisticsUtility.CivicSiteDef);
        bool hasCharter = HasSpawnedDef(ImperialLogisticsUtility.CivicCharterDef);
        ImperialCivicReclamationMapComponent reclamation = map.GetComponent<ImperialCivicReclamationMapComponent>();

        if (!hasDispatch && (record == null || record.cumulativeShippedPacks == 0) && activeSite == null && !hasCharter && (reclamation == null || !reclamation.HasCompound))
        {
            if (hasBeacon)
                sb.AppendLine("• Facility role: Imperial Waste Receiving Hub");
            else
                sb.AppendLine("• Status: No Imperial Dispatch Terminal commissioned");
            return;
        }

        int shipped = record?.cumulativeShippedPacks ?? 0;
        int builtTier = reclamation?.HighestBuiltTier ?? 0;
        CivicTier unlockedTier = ImperialCivicRules.ComputeUnlockedTier(shipped, map.Area);
        int unlockedNum = (int)unlockedTier;

        string unlockedLabel = unlockedTier != CivicTier.None
            ? $"Tier {unlockedNum}/5 ({ImperialCivicConstructionUtility.TierLabel(unlockedTier)})"
            : "Tier 0/5 (None)";
        string builtLabel = builtTier > 0
            ? $"Tier {builtTier}/5 ({ImperialCivicConstructionUtility.TierLabel((CivicTier)builtTier)})"
            : "Tier 0/5 (None)";
        sb.AppendLine($"• Milestone status: Unlocked {unlockedLabel} · Built {builtLabel}");

        if (activeSite != null)
        {
            string targetLabel = ImperialCivicConstructionUtility.TierLabel((CivicTier)activeSite.ActiveTargetTier);
            int workPct = Mathf.RoundToInt(activeSite.WorkCompletionFraction * 100f);
            sb.AppendLine($"• Active site: Tier {activeSite.ActiveTargetTier} ({targetLabel}) — {workPct}% complete ({activeSite.CompletedStepCount}/{activeSite.TotalStepCount} steps, phase: {activeSite.CurrentPhaseSummaryLabel})");
        }
        else if (hasCharter)
        {
            sb.AppendLine("• Civic Charter on map — ready for placement");
        }

        CivicTier nextTier = ImperialCivicRules.GetNextTier(unlockedTier);
        if (nextTier != CivicTier.None)
        {
            int nextThreshold = ImperialCivicRules.ComputeTierThreshold(map.Area, nextTier);
            double pct = nextThreshold > 0 ? Math.Min(100.0, (double)shipped * 100.0 / nextThreshold) : 0.0;
            int inTransit = logistics?.Ledger?.ActivePacksFrom(settlementId) ?? 0;
            int buffered = SumDispatchBufferedPacks();
            string extra = string.Empty;
            if (inTransit > 0 || buffered > 0)
                extra = $" (+{inTransit:N0} in transit, +{buffered:N0} buffered)";
            sb.AppendLine($"• Next expansion: Tier {(int)nextTier} ({ImperialCivicConstructionUtility.TierLabel(nextTier)}) — {shipped:N0} / {nextThreshold:N0} wastepacks shipped ({pct:0.0}%){extra}");
        }
        else
        {
            sb.AppendLine($"• All 5 Civic Center tiers unlocked ({shipped:N0} wastepacks shipped)");
        }

        if (reclamation != null && reclamation.ReclamationStatus != CivicReclamationStatus.None)
            sb.AppendLine($"• Zero-pollution reclamation: {reclamation.ReclamationStatus}");
    }

    private void AppendWastepackDisposalSection(StringBuilder sb)
    {
        int cellsPerPack = PoluxWasteUtility.CellsPerDissolution;
        double poluxEq = EcoQuestRules.ComputePoluxWastepackEquivalents(poluxCellsCleaned, cellsPerPack);

        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        int settlementId = map.Parent?.ID ?? -1;
        int shippedDelivered = logistics?.GetCivicProgress(settlementId)?.cumulativeShippedPacks ?? 0;
        int inTransit = logistics?.Ledger?.ActivePacksFrom(settlementId) ?? 0;
        int buffered = SumDispatchBufferedPacks();

        double totalDisposed = EcoQuestRules.ComputeTotalDisposedWastepackEquivalents(
            poluxCellsCleaned,
            packsAtomized,
            shippedDelivered,
            cellsPerPack);

        int storedOnMap = CountWastepacksOnMap();

        sb.AppendLine("Wastepacks Disposed Of");
        sb.AppendLine($"• Total eliminated or shipped: {totalDisposed:N0} wastepack eq. ({storedOnMap:N0} packs currently stored on map)");
        sb.AppendLine($"• Absorbed by Polux trees: {poluxEq:N1} wastepack eq. ({poluxCellsCleaned:N0} polluted cells cleaned; {packsRupturedAtPolux:N0} packs fed to trees)");
        sb.AppendLine($"• Atomized on-site: {packsAtomized:N0} wastepacks");
        sb.AppendLine($"• Shipped via Imperial Dispatch: {shippedDelivered:N0} delivered (+{inTransit:N0} in transit, +{buffered:N0} buffered)");
    }

    private bool HasSpawnedDef(ThingDef def)
    {
        return CountSpawnedDef(def) > 0;
    }

    private int CountSpawnedDef(ThingDef def)
    {
        if (map == null || def == null)
            return 0;
        List<Thing> list = map.listerThings?.ThingsOfDef(def);
        return list?.Count ?? 0;
    }

    private T FirstSpawnedOf<T>(ThingDef def) where T : Thing
    {
        if (map == null || def == null)
            return null;
        List<Thing> list = map.listerThings?.ThingsOfDef(def);
        if (list == null)
            return null;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is T typed && typed.Spawned)
                return typed;
        }
        return null;
    }

    private int SumEnricherPacksApplied()
    {
        ThingDef def = PoluxTerraformerUtility.BuildingDef;
        if (map == null || def == null)
            return 0;
        List<Thing> list = map.listerThings?.ThingsOfDef(def);
        if (list == null)
            return 0;
        int sum = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is Building_PoluxRootEnricher enricher)
                sum += enricher.TotalPacksApplied;
        }
        return sum;
    }

    private int SumEnricherPacksEjected()
    {
        ThingDef def = PoluxTerraformerUtility.BuildingDef;
        if (map == null || def == null)
            return 0;
        List<Thing> list = map.listerThings?.ThingsOfDef(def);
        if (list == null)
            return 0;
        int sum = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is Building_PoluxRootEnricher enricher)
                sum += enricher.TotalPacksEjected;
        }
        return sum;
    }

    private long SumEnricherPollutionProcessed()
    {
        ThingDef def = PoluxTerraformerUtility.BuildingDef;
        if (map == null || def == null)
            return 0;
        List<Thing> list = map.listerThings?.ThingsOfDef(def);
        if (list == null)
            return 0;
        long sum = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is Building_PoluxRootEnricher enricher)
                sum += enricher.TotalPollutionProcessed;
        }
        return sum;
    }

    private int SumDispatchBufferedPacks()
    {
        ThingDef def = ImperialLogisticsUtility.DispatchTerminalDef;
        if (map == null || def == null)
            return 0;
        List<Thing> list = map.listerThings?.ThingsOfDef(def);
        if (list == null)
            return 0;
        int sum = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is Building_ImperialDispatchTerminal terminal)
                sum += terminal.BufferedWastepackCount;
        }
        return sum;
    }

    private int CountWastepacksOnMap()
    {
        ThingDef def = PoluxWasteUtility.WastepackDef;
        if (map == null || def == null)
            return 0;
        List<Thing> list = map.listerThings?.ThingsOfDef(def);
        if (list == null)
            return 0;
        int sum = 0;
        for (int i = 0; i < list.Count; i++)
        {
            Thing t = list[i];
            if (t != null && t.Spawned)
                sum += t.stackCount;
        }
        return sum;
    }
}
