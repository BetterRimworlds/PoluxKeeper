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
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace BetterRimworlds.PoluxKeeper;

public sealed class PollutionHudMapComponent : MapComponent
{
    private static readonly Color VerdantGreen = new Color(0.20f, 0.95f, 0.35f);
    private static readonly Color OrangeColor = new Color(1.00f, 0.60f, 0.10f);
    private static readonly Color RedColor = new Color(1.00f, 0.22f, 0.22f);
    private static readonly Color DarkRedColor = new Color(0.72f, 0.08f, 0.08f);
    private static readonly Color CivicLightBlue = new Color(0.45f, 0.80f, 1.00f);

    private const int CivicRefreshIntervalTicks = 30;

    private readonly List<int> pollutedSpotScratch = new List<int>(PollutionHudCycleRules.MaxCycleSpots + 1);
    private readonly Action cycleAction;

    private int cachedPolluted = -1;
    private int cachedTotal = -1;
    private string cachedLabel = string.Empty;
    private Vector2 cachedSize;
    private Color cachedColor = VerdantGreen;
    private int lastVisitedSpotCellIndex = -1;

    private int lastCivicCheckTick = -1;
    private int lastCivicPolluted = -1;
    private bool cachedCivicWithinReach;
    private int currentCivicShipped;
    private int currentCivicThreshold;
    private int cachedCivicShipped = -1;
    private int cachedCivicThreshold = -1;
    private string cachedCivicLabel = string.Empty;
    private Vector2 cachedCivicSize;

    public PollutionHudMapComponent(Map map) : base(map)
    {
        cycleAction = CycleNextPollutionSpot;
    }

    private static bool CanShowHud()
    {
        return Current.ProgramState == ProgramState.Playing &&
            ModsConfig.BiotechActive &&
            PoluxKeeper.Settings != null &&
            PoluxKeeper.Settings.showPollutionHud &&
            !WorldRendererUtility.WorldRendered &&
            Find.ScreenshotModeHandler?.Active != true;
    }

    internal static bool WantsHud()
    {
        if (!CanShowHud())
            return false;

        Map current = Find.CurrentMap;
        if (current?.pollutionGrid == null || current.Area <= 0)
            return false;

        if (current.pollutionGrid.TotalPollution > 0)
            return true;

        PollutionHudMapComponent comp = current.GetComponent<PollutionHudMapComponent>();
        return comp != null && comp.IsCivicHudActive();
    }

    private bool IsCivicHudActive()
    {
        if (map?.pollutionGrid == null || map.Area <= 0)
            return false;

        RefreshCivicState(map.pollutionGrid.TotalPollution, map.Area);
        return cachedCivicWithinReach;
    }

    private void RefreshCivicState(int polluted, int total)
    {
        int nowTick = Find.TickManager?.TicksGame ?? 0;
        if (lastCivicCheckTick >= 0 &&
            polluted == lastCivicPolluted &&
            nowTick >= lastCivicCheckTick &&
            (nowTick - lastCivicCheckTick) < CivicRefreshIntervalTicks)
        {
            return;
        }

        lastCivicCheckTick = nowTick;
        lastCivicPolluted = polluted;

        bool serviceOperational = ImperialLogisticsUtility.FeatureAvailable &&
            ImperialLogisticsUtility.CheckOperationalServiceStatus() == EligibilityRejectionReason.None;
        Settlement origin = ImperialLogisticsUtility.SettlementForMap(map);
        bool isPlayerSettlement = origin != null && origin.Faction == Faction.OfPlayer && !origin.Destroyed;
        ImperialLogisticsWorldComponent logistics = isPlayerSettlement ? ImperialLogisticsUtility.WorldLogistics : null;
        ImperialCivicProgressRecord civic = logistics != null ? logistics.GetCivicProgress(origin.ID) : null;
        int shipped = civic != null ? civic.cumulativeShippedPacks : 0;
        CivicTier unlockedTier = ImperialCivicRules.ComputeUnlockedTier(shipped, total);
        CivicTier nextTier = ImperialCivicRules.GetNextTier(unlockedTier);
        bool allTiersUnlocked = nextTier == CivicTier.None;

        if (!serviceOperational || !isPlayerSettlement || allTiersUnlocked)
        {
            cachedCivicWithinReach = false;
            return;
        }

        bool hasReceiving = ImperialLogisticsUtility.HasFacilityOrMarkerOfRole(map, ImperialFacilityRole.Receiving);
        if (hasReceiving)
        {
            cachedCivicWithinReach = false;
            return;
        }

        bool hasDispatch = ImperialLogisticsUtility.HasFacilityOrMarkerOfRole(map, ImperialFacilityRole.Dispatch);
        if (!hasDispatch && !ImperialEligibility.IsStrictlyOverHalfPolluted(polluted, total))
        {
            cachedCivicWithinReach = false;
            return;
        }

        int threshold = ImperialLogisticsWorldComponent.GetCivicThresholdForMap(map, nextTier);
        int inTransit = logistics != null ? logistics.Ledger.ActivePacksFrom(origin.ID) : 0;
        Building_ImperialDispatchTerminal terminal = hasDispatch
            ? ImperialLogisticsUtility.FindDispatchTerminalOnMap(map)
            : null;
        int buffered = terminal != null ? terminal.BufferedWastepackCount : 0;

        // Fast path: check reachability before scanning spawned wastepack stacks on the map.
        bool withinReach = ImperialCivicRules.IsCivicCenterWithinReach(
            serviceOperational,
            isPlayerSettlement,
            allTiersUnlocked,
            hasReceiving,
            hasDispatch,
            polluted,
            total,
            shipped,
            inTransit,
            buffered,
            spawnedPacksOnMap: 0,
            threshold);

        if (!withinReach)
        {
            int spawnedPacks = CountSpawnedWastepacks(map);
            if (spawnedPacks > 0)
            {
                withinReach = ImperialCivicRules.IsCivicCenterWithinReach(
                    serviceOperational,
                    isPlayerSettlement,
                    allTiersUnlocked,
                    hasReceiving,
                    hasDispatch,
                    polluted,
                    total,
                    shipped,
                    inTransit,
                    buffered,
                    spawnedPacks,
                    threshold);
            }
        }

        cachedCivicWithinReach = withinReach;
        if (!withinReach)
            return;

        currentCivicShipped = shipped;
        currentCivicThreshold = threshold;
    }

    private static int CountSpawnedWastepacks(Map map)
    {
        ThingDef packDef = PoluxWasteUtility.WastepackDef;
        if (map?.listerThings == null || packDef == null)
            return 0;

        List<Thing> stacks = map.listerThings.ThingsOfDef(packDef);
        int total = 0;
        for (int i = 0; i < stacks.Count; i++)
        {
            Thing t = stacks[i];
            if (t != null && !t.Destroyed)
                total += t.stackCount;
        }
        return total;
    }

    public override void MapComponentOnGUI()
    {
        if (Find.CurrentMap != map)
            return;

        if (!CanShowHud() || map?.pollutionGrid == null || map.Area <= 0)
        {
            PollutionHudWindow.Dismiss();
            return;
        }

        int total = map.Area;
        int polluted = map.pollutionGrid.TotalPollution;
        RefreshCivicState(polluted, total);

        bool showPollution = polluted > 0;
        bool showCivic = cachedCivicWithinReach;
        if (!showPollution && !showCivic)
        {
            PollutionHudWindow.Dismiss();
            return;
        }

        if (showPollution && (polluted != cachedPolluted || total != cachedTotal))
        {
            GameFont oldFont = Text.Font;
            bool oldWordWrap = Text.WordWrap;
            try
            {
                Text.Font = GameFont.Medium;
                Text.WordWrap = false;
                cachedPolluted = polluted;
                cachedTotal = total;
                float ratio = (float)polluted / total;
                cachedLabel = "PoluxKeeper_PollutionHudReadout".Translate(
                    polluted.ToString("N0"),
                    (ratio * 100f).ToString("0.00")).ToString();
                cachedSize = Text.CalcSize(cachedLabel);
                cachedColor = ColorForRatio(ratio);
            }
            finally
            {
                Text.Font = oldFont;
                Text.WordWrap = oldWordWrap;
            }
        }

        if (showCivic && (currentCivicShipped != cachedCivicShipped || currentCivicThreshold != cachedCivicThreshold))
        {
            GameFont oldFont = Text.Font;
            bool oldWordWrap = Text.WordWrap;
            try
            {
                Text.Font = GameFont.Small;
                Text.WordWrap = false;
                cachedCivicShipped = currentCivicShipped;
                cachedCivicThreshold = currentCivicThreshold;
                float pct = currentCivicThreshold > 0
                    ? Mathf.Clamp01((float)currentCivicShipped / currentCivicThreshold) * 100f
                    : 0f;
                cachedCivicLabel = "PoluxKeeper_PollutionHudCivicReadout".Translate(
                    currentCivicShipped.ToString("N0"),
                    currentCivicThreshold.ToString("N0"),
                    pct.ToString("0.0")).ToString();
                cachedCivicSize = Text.CalcSize(cachedCivicLabel);
            }
            finally
            {
                Text.Font = oldFont;
                Text.WordWrap = oldWordWrap;
            }
        }

        bool canCycle = showPollution && PollutionHudCycleRules.CanCycle(polluted);
        if (!canCycle)
            lastVisitedSpotCellIndex = -1;

        PollutionHudWindow.Present(
            showPollution ? cachedLabel : null,
            cachedColor,
            showPollution ? cachedSize : Vector2.zero,
            canCycle ? cycleAction : null,
            showCivic ? cachedCivicLabel : null,
            CivicLightBlue,
            showCivic ? cachedCivicSize : Vector2.zero);
    }

    private void CycleNextPollutionSpot()
    {
        if (map?.pollutionGrid == null || Find.CurrentMap != map)
            return;

        int totalPollution = map.pollutionGrid.TotalPollution;
        if (!PollutionHudCycleRules.CanCycle(totalPollution))
        {
            lastVisitedSpotCellIndex = -1;
            return;
        }

        pollutedSpotScratch.Clear();
        CellIndices cellIndices = map.cellIndices;
        PollutionGrid pollutionGrid = map.pollutionGrid;
        int area = map.Area;
        for (int i = 0; i < area; i++)
        {
            if (!pollutionGrid.IsPolluted(cellIndices.IndexToCell(i)))
                continue;

            pollutedSpotScratch.Add(i);
            if (pollutedSpotScratch.Count > PollutionHudCycleRules.MaxCycleSpots)
            {
                lastVisitedSpotCellIndex = -1;
                return;
            }

            if (pollutedSpotScratch.Count == totalPollution)
                break;
        }

        if (!PollutionHudCycleRules.TryGetNextCellIndex(
                pollutedSpotScratch,
                lastVisitedSpotCellIndex,
                out int nextCellIndex))
        {
            lastVisitedSpotCellIndex = -1;
            return;
        }

        lastVisitedSpotCellIndex = nextCellIndex;
        IntVec3 targetCell = cellIndices.IndexToCell(nextCellIndex);
        SoundDefOf.Click.PlayOneShotOnCamera();
        CameraJumper.TryJump(targetCell, map);
    }

    internal static Color ColorForRatio(float ratio)
    {
        if (ratio > 0.75f)
            return DarkRedColor;
        if (ratio > 0.50f)
            return RedColor;
        if (ratio > 0.25f)
            return OrangeColor;
        return VerdantGreen;
    }
}
