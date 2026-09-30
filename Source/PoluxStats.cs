/*
 * This file is part of BetterRimworlds.PoluxStats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxStats
 *
 * This file is licensed under the MIT License.
 *
 */

using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxStats;

public class PoluxStats : Mod
{
    public static Settings Settings;

    public PoluxStats(ModContentPack content) : base(content)
    {
        Settings = GetSettings<Settings>();
    }

    public override void DoSettingsWindowContents(Rect inRect)
    {
        base.DoSettingsWindowContents(inRect);
        Settings.DoSettingsWindowContents(inRect);
    }

    public override string SettingsCategory()
    {
        return "PoluxStats";
    }
}
