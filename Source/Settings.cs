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
    public bool showUnterraformedOverlay = false;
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
    public bool enableBiomeMealRewards = true;
    public int biomeSurvivalMealBatch = BiomeMealRewardRules.DefaultSurvivalBatchMeals;
    public int biomeSurvivalMealCadenceDays = BiomeMealRewardRules.DefaultSurvivalCadenceDays;
    public int biomeLavishMealBatch = BiomeMealRewardRules.DefaultLavishBatchMeals;
    public int biomeLavishMealCadenceDays = BiomeMealRewardRules.DefaultLavishCadenceDays;

    private Vector2 settingsScrollPosition;
    private float settingsContentHeight = 620f;

    private static readonly int[] WastepacksPerMealOptions = { 0, 3, 5, 10 };

    public override void ExposeData()
    {
        Scribe_Values.Look(ref showFarZoomMarkers, "brw.BetterRimworlds.PoluxKeeper.showFarZoomMarkers", false);
        Scribe_Values.Look(ref showPollutionHud, "brw.BetterRimworlds.PoluxKeeper.showPollutionHud", true);
        Scribe_Values.Look(ref showUnterraformedOverlay, "brw.BetterRimworlds.PoluxKeeper.showUnterraformedOverlay", false);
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
        Scribe_Values.Look(ref enableBiomeMealRewards, "brw.BetterRimworlds.PoluxKeeper.enableBiomeMealRewards", true);
        Scribe_Values.Look(
            ref biomeSurvivalMealBatch,
            "brw.BetterRimworlds.PoluxKeeper.biomeSurvivalMealBatch",
            BiomeMealRewardRules.DefaultSurvivalBatchMeals);
        Scribe_Values.Look(
            ref biomeSurvivalMealCadenceDays,
            "brw.BetterRimworlds.PoluxKeeper.biomeSurvivalMealCadenceDays",
            BiomeMealRewardRules.DefaultSurvivalCadenceDays);
        Scribe_Values.Look(
            ref biomeLavishMealBatch,
            "brw.BetterRimworlds.PoluxKeeper.biomeLavishMealBatch",
            BiomeMealRewardRules.DefaultLavishBatchMeals);
        Scribe_Values.Look(
            ref biomeLavishMealCadenceDays,
            "brw.BetterRimworlds.PoluxKeeper.biomeLavishMealCadenceDays",
            BiomeMealRewardRules.DefaultLavishCadenceDays);
        autoCleanSquareSize = AutoPollutionCleanupRules.ClampSquareSize(autoCleanSquareSize);
        autoCleanCellsPerCleaner = AutoPollutionCleanupRules.ClampMinCellsPerCleaner(autoCleanCellsPerCleaner);
        wastepacksPerSurvivalMeal = NormalizeWastepacksPerMeal(wastepacksPerSurvivalMeal);
        biomeSurvivalMealBatch = BiomeMealRewardRules.SnapSurvivalBatch(biomeSurvivalMealBatch);
        biomeSurvivalMealCadenceDays = BiomeMealRewardRules.SnapCadenceDays(biomeSurvivalMealCadenceDays);
        biomeLavishMealBatch = BiomeMealRewardRules.SnapLavishBatch(biomeLavishMealBatch);
        biomeLavishMealCadenceDays = BiomeMealRewardRules.SnapCadenceDays(biomeLavishMealCadenceDays);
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
        Rect viewRect = new Rect(0f, 0f, inRect.width - 16f, Mathf.Max(settingsContentHeight, inRect.height));
        Widgets.BeginScrollView(inRect, ref settingsScrollPosition, viewRect);

        Listing_Standard listing_Standard = new Listing_Standard();
        listing_Standard.Begin(viewRect);

        listing_Standard.CheckboxLabeled("PoluxKeeper_ShowMarkers".Translate(), ref showFarZoomMarkers);
        listing_Standard.CheckboxLabeled("PoluxKeeper_ShowPollutionHud".Translate(), ref showPollutionHud);
        listing_Standard.CheckboxLabeled("PoluxKeeper_ShowUnterraformedOverlay".Translate(), ref showUnterraformedOverlay);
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

        listing_Standard.GapLine();
        listing_Standard.CheckboxLabeled(
            "PoluxKeeper_EnableBiomeMealRewards".Translate(),
            ref enableBiomeMealRewards,
            "PoluxKeeper_EnableBiomeMealRewardsDesc".Translate());

        if (enableBiomeMealRewards)
        {
            listing_Standard.Label(
                "PoluxKeeper_BiomeSurvivalMealBatch".Translate(biomeSurvivalMealBatch),
                tooltip: "PoluxKeeper_BiomeSurvivalMealBatchDesc".Translate());
            biomeSurvivalMealBatch = BiomeMealRewardRules.SnapSurvivalBatch(
                Mathf.RoundToInt(listing_Standard.Slider(
                    biomeSurvivalMealBatch,
                    BiomeMealRewardRules.MinSurvivalBatchMeals,
                    BiomeMealRewardRules.MaxSurvivalBatchMeals)));

            listing_Standard.Label(
                "PoluxKeeper_BiomeSurvivalMealCadenceDays".Translate(biomeSurvivalMealCadenceDays),
                tooltip: "PoluxKeeper_BiomeSurvivalMealCadenceDaysDesc".Translate());
            biomeSurvivalMealCadenceDays = BiomeMealRewardRules.SnapCadenceDays(
                Mathf.RoundToInt(listing_Standard.Slider(
                    biomeSurvivalMealCadenceDays,
                    BiomeMealRewardRules.MinCadenceDays,
                    BiomeMealRewardRules.MaxCadenceDays)));

            listing_Standard.Label(
                "PoluxKeeper_BiomeLavishMealBatch".Translate(biomeLavishMealBatch),
                tooltip: "PoluxKeeper_BiomeLavishMealBatchDesc".Translate());
            biomeLavishMealBatch = BiomeMealRewardRules.SnapLavishBatch(
                Mathf.RoundToInt(listing_Standard.Slider(
                    biomeLavishMealBatch,
                    BiomeMealRewardRules.MinLavishBatchMeals,
                    BiomeMealRewardRules.MaxLavishBatchMeals)));

            listing_Standard.Label(
                "PoluxKeeper_BiomeLavishMealCadenceDays".Translate(biomeLavishMealCadenceDays),
                tooltip: "PoluxKeeper_BiomeLavishMealCadenceDaysDesc".Translate());
            biomeLavishMealCadenceDays = BiomeMealRewardRules.SnapCadenceDays(
                Mathf.RoundToInt(listing_Standard.Slider(
                    biomeLavishMealCadenceDays,
                    BiomeMealRewardRules.MinCadenceDays,
                    BiomeMealRewardRules.MaxCadenceDays)));
        }

        settingsContentHeight = listing_Standard.CurHeight + 24f;
        listing_Standard.End();
        Widgets.EndScrollView();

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
