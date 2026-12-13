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

    private readonly List<int> pollutedSpotScratch = new List<int>(PollutionHudCycleRules.MaxCycleSpots + 1);
    private readonly Action cycleAction;

    private int cachedPolluted = -1;
    private int cachedTotal = -1;
    private string cachedLabel = string.Empty;
    private Vector2 cachedSize;
    private Color cachedColor = VerdantGreen;
    private int lastVisitedSpotCellIndex = -1;

    public PollutionHudMapComponent(Map map) : base(map)
    {
        cycleAction = CycleNextPollutionSpot;
    }

    internal static bool WantsHud()
    {
        if (Current.ProgramState != ProgramState.Playing ||
            !ModsConfig.BiotechActive ||
            PoluxKeeper.Settings == null ||
            !PoluxKeeper.Settings.showPollutionHud ||
            WorldRendererUtility.WorldRendered ||
            Find.ScreenshotModeHandler?.Active == true)
        {
            return false;
        }

        Map current = Find.CurrentMap;
        if (current?.pollutionGrid == null || current.Area <= 0)
            return false;

        return current.pollutionGrid.TotalPollution > 0;
    }

    public override void MapComponentOnGUI()
    {
        if (!WantsHud() || Find.CurrentMap != map)
        {
            if (Find.CurrentMap == map)
                PollutionHudWindow.Dismiss();
            return;
        }

        int total = map.Area;
        int polluted = map.pollutionGrid.TotalPollution;
        GameFont oldFont = Text.Font;
        bool oldWordWrap = Text.WordWrap;
        try
        {
            Text.Font = GameFont.Medium;
            Text.WordWrap = false;

            if (polluted != cachedPolluted || total != cachedTotal)
            {
                cachedPolluted = polluted;
                cachedTotal = total;
                float ratio = (float)polluted / total;
                cachedLabel = "PoluxKeeper_PollutionHudReadout".Translate(
                    polluted.ToString("N0"),
                    (ratio * 100f).ToString("0.00")).ToString();
                cachedSize = Text.CalcSize(cachedLabel);
                cachedColor = ColorForRatio(ratio);
            }
        }
        finally
        {
            Text.Font = oldFont;
            Text.WordWrap = oldWordWrap;
        }

        bool canCycle = PollutionHudCycleRules.CanCycle(polluted);
        if (!canCycle)
            lastVisitedSpotCellIndex = -1;

        PollutionHudWindow.Present(cachedLabel, cachedColor, cachedSize, canCycle ? cycleAction : null);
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
