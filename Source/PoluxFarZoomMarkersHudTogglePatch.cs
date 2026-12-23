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

using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

[HarmonyPatch(typeof(PlaySettings), nameof(PlaySettings.DoPlaySettingsGlobalControls))]
[StaticConstructorOnStartup]
internal static class PoluxFarZoomMarkersHudTogglePatch
{
    private const string PoluxTreeDefName = "Plant_TreePolux";
    private const string WastepackDefName = "Wastepack";
    private static readonly Texture2D cachedIcon;
    private static readonly Texture2D cachedPollutionHudIcon;

    static PoluxFarZoomMarkersHudTogglePatch()
    {
        cachedIcon = DefDatabase<ThingDef>.GetNamedSilentFail(PoluxTreeDefName)?.uiIcon;
        cachedPollutionHudIcon = DefDatabase<ThingDef>.GetNamedSilentFail(WastepackDefName)?.uiIcon;
    }

    private static void Postfix(WidgetRow row, bool worldView)
    {
        if (worldView || row == null || !ModsConfig.BiotechActive || PoluxKeeper.Settings == null)
            return;

        row.ToggleableIcon(
            ref PoluxKeeper.Settings.showFarZoomMarkers,
            ResolveIcon(),
            "PoluxKeeper_ShowMarkers".Translate(),
            SoundDefOf.Mouseover_ButtonToggle);

        row.ToggleableIcon(
            ref PoluxKeeper.Settings.showPollutionHud,
            ResolvePollutionHudIcon(),
            "PoluxKeeper_ShowPollutionHud".Translate(),
            SoundDefOf.Mouseover_ButtonToggle);

        row.ToggleableIcon(
            ref PoluxKeeper.Settings.showUnterraformedOverlay,
            TexButton.ShowFertilityOverlay,
            "PoluxKeeper_ShowUnterraformedOverlay".Translate(),
            SoundDefOf.Mouseover_ButtonToggle);
    }

    private static Texture2D ResolveIcon()
    {
        return cachedIcon ?? TexButton.ShowFertilityOverlay;
    }

    private static Texture2D ResolvePollutionHudIcon()
    {
        return cachedPollutionHudIcon ?? TexButton.ShowFertilityOverlay;
    }
}
