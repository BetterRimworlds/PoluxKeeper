/*
 * This file is part of BetterRimworlds.PoluxStats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxStats
 *
 * This file is licensed under the MIT License.
 */

using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxStats;

public class Settings : ModSettings
{
    public bool showFarZoomMarkers = true;
    public bool autoHarvestSeeds = true;

    public override void ExposeData()
    {
        Scribe_Values.Look(ref showFarZoomMarkers, "brw.BetterRimworlds.PoluxStats.showFarZoomMarkers", true);
        Scribe_Values.Look(ref autoHarvestSeeds, "brw.BetterRimworlds.PoluxStats.autoHarvestSeeds", true);
    }

    public void DoSettingsWindowContents(Rect inRect)
    {
        Listing_Standard listing_Standard = new Listing_Standard();
        listing_Standard.Begin(inRect);

        listing_Standard.CheckboxLabeled("PoluxStats_ShowMarkers".Translate(), ref showFarZoomMarkers);
        listing_Standard.CheckboxLabeled("PoluxStats_AutoHarvestSeeds".Translate(), ref autoHarvestSeeds);

        listing_Standard.End();

    }
}
