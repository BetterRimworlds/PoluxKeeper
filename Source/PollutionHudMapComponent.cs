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

using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public sealed class PollutionHudMapComponent : MapComponent
{
    private const float RightMargin = 14f;
    private const float TopMargin = 10f;
    private const float HorizontalPadding = 10f;
    private const float VerticalPadding = 4f;

    private static readonly Color BackdropColor = new Color(0f, 0f, 0f, 0.58f);
    private static readonly Color VerdantGreen = new Color(0.20f, 0.95f, 0.35f);
    private static readonly Color OrangeColor = new Color(1.00f, 0.60f, 0.10f);
    private static readonly Color RedColor = new Color(1.00f, 0.22f, 0.22f);
    private static readonly Color DarkRedColor = new Color(0.72f, 0.08f, 0.08f);

    private int cachedPolluted = -1;
    private int cachedTotal = -1;
    private string cachedLabel = string.Empty;
    private Vector2 cachedSize;
    private Color cachedColor = VerdantGreen;

    public PollutionHudMapComponent(Map map) : base(map) { }

    public override void MapComponentOnGUI()
    {
        if (Event.current.type != EventType.Repaint ||
            !ModsConfig.BiotechActive ||
            PoluxKeeper.Settings == null ||
            !PoluxKeeper.Settings.showPollutionHud ||
            Find.CurrentMap != map ||
            WorldRendererUtility.WorldRendered ||
            Find.ScreenshotModeHandler?.Active == true ||
            map?.pollutionGrid == null)
        {
            return;
        }

        int total = map.Area;
        if (total <= 0)
            return;

        int polluted = map.pollutionGrid.TotalPollution;
        if (polluted <= 0)
            return;

        GameFont oldFont = Text.Font;
        TextAnchor oldAnchor = Text.Anchor;
        bool oldWordWrap = Text.WordWrap;
        Color oldColor = GUI.color;
        try
        {
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleRight;
            Text.WordWrap = false;

            if (polluted != cachedPolluted || total != cachedTotal)
            {
                cachedPolluted = polluted;
                cachedTotal = total;
                float ratio = (float)polluted / total;
                cachedLabel = "PoluxKeeper_PollutionHudReadout".Translate(
                    polluted.ToString("N0"),
                    total.ToString("N0"),
                    (ratio * 100f).ToString("0.00")).ToString();
                cachedSize = Text.CalcSize(cachedLabel);
                cachedColor = ColorForRatio(ratio);
            }

            float boxWidth = cachedSize.x + HorizontalPadding * 2f;
            float boxHeight = cachedSize.y + VerticalPadding * 2f;
            Rect boxRect = new Rect(
                UI.screenWidth - RightMargin - boxWidth,
                TopMargin,
                boxWidth,
                boxHeight);
            Rect labelRect = new Rect(
                boxRect.x + HorizontalPadding,
                boxRect.y + VerticalPadding,
                cachedSize.x,
                cachedSize.y);

            Widgets.DrawBoxSolid(boxRect, BackdropColor);
            GUI.color = cachedColor;
            Widgets.Label(labelRect, cachedLabel);
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWordWrap;
            GUI.color = oldColor;
        }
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
