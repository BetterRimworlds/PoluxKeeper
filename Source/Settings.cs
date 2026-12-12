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

using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public class Settings : ModSettings
{
    public bool showFarZoomMarkers = false;
    public bool showPollutionHud = true;
    public bool pollutionHudPositionSet;
    public float pollutionHudAnchorX;
    public float pollutionHudAnchorY;
    public bool showTerraformerTendrils = true;
    public bool enableBiomeTransition = true;
    public bool clearPollutionAreaInPoluxRadius = true;
    public bool scalePollutionCleaningSpeed = true;
    public bool smartPollutionCleanup = true;
    public bool autoExpandPollutionClearArea = false;
    public int autoCleanSquareSize = AutoPollutionCleanupRules.DefaultSquareSize;
    public int autoCleanCellsPerCleaner = AutoPollutionCleanupRules.DefaultMinCellsPerCleaner;
    public int wastepacksPerSurvivalMeal = 5;

    private static readonly int[] WastepacksPerMealOptions = { 0, 3, 5, 10 };

    public override void ExposeData()
    {
        Scribe_Values.Look(ref showFarZoomMarkers, "brw.BetterRimworlds.PoluxKeeper.showFarZoomMarkers", false);
        Scribe_Values.Look(ref showPollutionHud, "brw.BetterRimworlds.PoluxKeeper.showPollutionHud", true);
        Scribe_Values.Look(ref pollutionHudPositionSet, "brw.BetterRimworlds.PoluxKeeper.pollutionHudPositionSet", false);
        Scribe_Values.Look(ref pollutionHudAnchorX, "brw.BetterRimworlds.PoluxKeeper.pollutionHudAnchorX", 0f);
        Scribe_Values.Look(ref pollutionHudAnchorY, "brw.BetterRimworlds.PoluxKeeper.pollutionHudAnchorY", 0f);
        if (float.IsNaN(pollutionHudAnchorX) || float.IsNaN(pollutionHudAnchorY))
            pollutionHudPositionSet = false;
        Scribe_Values.Look(ref showTerraformerTendrils, "brw.BetterRimworlds.PoluxKeeper.showTerraformerTendrils", true);
        Scribe_Values.Look(ref enableBiomeTransition, "brw.BetterRimworlds.PoluxKeeper.enableBiomeTransition", true);
        Scribe_Values.Look(ref clearPollutionAreaInPoluxRadius, "brw.BetterRimworlds.PoluxKeeper.clearPollutionAreaInPoluxRadius", true);
        Scribe_Values.Look(ref scalePollutionCleaningSpeed, "brw.BetterRimworlds.PoluxKeeper.scalePollutionCleaningSpeed", true);
        Scribe_Values.Look(ref smartPollutionCleanup, "brw.BetterRimworlds.PoluxKeeper.smartPollutionCleanup", true);
        Scribe_Values.Look(ref autoExpandPollutionClearArea, "brw.BetterRimworlds.PoluxKeeper.autoExpandPollutionClearArea", false);
        Scribe_Values.Look(ref autoCleanSquareSize, "brw.BetterRimworlds.PoluxKeeper.autoCleanSquareSize", AutoPollutionCleanupRules.DefaultSquareSize);
        Scribe_Values.Look(ref autoCleanCellsPerCleaner, "brw.BetterRimworlds.PoluxKeeper.autoCleanCellsPerCleaner", AutoPollutionCleanupRules.DefaultMinCellsPerCleaner);
        Scribe_Values.Look(ref wastepacksPerSurvivalMeal, "brw.BetterRimworlds.PoluxKeeper.wastepacksPerSurvivalMeal", 5);
        autoCleanSquareSize = AutoPollutionCleanupRules.ClampSquareSize(autoCleanSquareSize);
        autoCleanCellsPerCleaner = AutoPollutionCleanupRules.ClampMinCellsPerCleaner(autoCleanCellsPerCleaner);
        wastepacksPerSurvivalMeal = NormalizeWastepacksPerMeal(wastepacksPerSurvivalMeal);
    }

    private static int NormalizeWastepacksPerMeal(int value)
    {
        for (int i = 0; i < WastepacksPerMealOptions.Length; i++)
        {
            if (WastepacksPerMealOptions[i] == value)
                return value;
        }
        return 5;
    }

    private static string FormatWastepacksPerMealLabel(int value)
    {
        return value <= 0
            ? "PoluxKeeper_WastepacksPerSurvivalMeal_None".Translate().ToString()
            : "PoluxKeeper_WastepacksPerSurvivalMeal_Option".Translate(value).ToString();
    }

    public void DoSettingsWindowContents(Rect inRect)
    {
        Listing_Standard listing_Standard = new Listing_Standard();
        listing_Standard.Begin(inRect);

        listing_Standard.CheckboxLabeled("PoluxKeeper_ShowMarkers".Translate(), ref showFarZoomMarkers);
        listing_Standard.CheckboxLabeled("PoluxKeeper_ShowPollutionHud".Translate(), ref showPollutionHud);
        listing_Standard.CheckboxLabeled("PoluxKeeper_ShowTerraformerTendrils".Translate(), ref showTerraformerTendrils);
        listing_Standard.CheckboxLabeled("PoluxKeeper_EnableBiomeTransition".Translate(), ref enableBiomeTransition);
        listing_Standard.CheckboxLabeled("PoluxKeeper_ClearPollutionAreaInPoluxRadius".Translate(), ref clearPollutionAreaInPoluxRadius);
        listing_Standard.CheckboxLabeled("PoluxKeeper_ScalePollutionCleaningSpeed".Translate(), ref scalePollutionCleaningSpeed);
        listing_Standard.CheckboxLabeled("PoluxKeeper_SmartPollutionCleanup".Translate(), ref smartPollutionCleanup);
        listing_Standard.CheckboxLabeled(
            "PoluxKeeper_AutoExpandPollutionClearArea".Translate(),
            ref autoExpandPollutionClearArea,
            "PoluxKeeper_AutoExpandPollutionClearAreaDesc".Translate());
        listing_Standard.Label(
            "PoluxKeeper_AutoCleanSquareSize".Translate(autoCleanSquareSize),
            tooltip: "PoluxKeeper_AutoCleanSquareSizeDesc".Translate());
        autoCleanSquareSize = AutoPollutionCleanupRules.ClampSquareSize(
            Mathf.RoundToInt(listing_Standard.Slider(
                autoCleanSquareSize,
                AutoPollutionCleanupRules.MinSquareSize,
                AutoPollutionCleanupRules.MaxSquareSize)));
        listing_Standard.Label(
            "PoluxKeeper_AutoCleanCellsPerCleaner".Translate(autoCleanCellsPerCleaner),
            tooltip: "PoluxKeeper_AutoCleanCellsPerCleanerDesc".Translate());
        autoCleanCellsPerCleaner = AutoPollutionCleanupRules.ClampMinCellsPerCleaner(
            Mathf.RoundToInt(listing_Standard.Slider(
                autoCleanCellsPerCleaner,
                AutoPollutionCleanupRules.MinCellsPerCleaner,
                AutoPollutionCleanupRules.MaxCellsPerCleaner)));

        if (listing_Standard.ButtonTextLabeled(
            "PoluxKeeper_WastepacksPerSurvivalMeal".Translate(),
            FormatWastepacksPerMealLabel(wastepacksPerSurvivalMeal),
            tooltip: "PoluxKeeper_WastepacksPerSurvivalMealDesc".Translate()))
        {
            var options = new System.Collections.Generic.List<FloatMenuOption>();
            foreach (int opt in WastepacksPerMealOptions)
            {
                int captured = opt;
                options.Add(new FloatMenuOption(FormatWastepacksPerMealLabel(captured), () =>
                {
                    wastepacksPerSurvivalMeal = captured;
                }));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }

        listing_Standard.End();

    }

    public bool TryGetPollutionHudAnchor(out Vector2 anchor)
    {
        anchor = new Vector2(pollutionHudAnchorX, pollutionHudAnchorY);
        return pollutionHudPositionSet;
    }

    public void RememberPollutionHudAnchor(Vector2 topLeft)
    {
        if (UI.screenWidth <= 0 || UI.screenHeight <= 0)
            return;

        pollutionHudPositionSet = true;
        pollutionHudAnchorX = topLeft.x / UI.screenWidth;
        pollutionHudAnchorY = topLeft.y / UI.screenHeight;
    }
}
