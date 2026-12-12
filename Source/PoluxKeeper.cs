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
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public class PoluxKeeper : Mod
{
    public static Settings Settings;

    public PoluxKeeper(ModContentPack content) : base(content)
    {
        Settings = GetSettings<Settings>();
        var harmony = new Harmony("BetterRimworlds.PoluxKeeper");
        ApplyPatch(harmony, typeof(PoluxTerraformerConstructionPatch));
        ApplyPatch(harmony, typeof(PoluxTerraformerSpawnPatch));
        ApplyPatch(harmony, typeof(PoluxTerraformerSelectPatch));
        ApplyPatch(harmony, typeof(PoluxTerrainFloorPlacementPatch));
        ApplyPatch(harmony, typeof(PoluxTerrainLoadPatch));
        ApplyPatch(harmony, typeof(PoluxTerrainFinishFramePatch));
        ApplyPatch(harmony, typeof(PoluxTerrainCanConstructPatch));
        ApplyPatch(harmony, typeof(WorkGiverPlantSeedHasJobPatch));
        ApplyPatch(harmony, typeof(WorkGiverPlantSeedPatch));
        ApplyPatch(harmony, typeof(JobDriverClearPollutionSpeedPatch));
        ApplyPatch(harmony, typeof(WorkGiverClearPollutionShouldSkipPatch));
        ApplyPatch(harmony, typeof(WorkGiverClearPollutionHasJobPatch));
        ApplyPatch(harmony, typeof(JobDriverClearPollutionClaimPatch));
        ApplyPatch(harmony, typeof(JobDriverClearPollutionFinishPatch));
        ApplyPatch(harmony, typeof(JobDriverClearPollutionCanUnpollutePatch));
        ApplyPatch(harmony, typeof(PoluxSeedPlantHotkeyPatch));
        ApplyPatch(harmony, typeof(PoluxFarZoomMarkersHudTogglePatch));
        ApplyPatch(harmony, typeof(PoluxPipelineIdeoBuildPatch));
        ApplyPatch(harmony, typeof(ImperialShuttleSelectAllColonistsPatch));
        ApplyPatch(harmony, typeof(ImperialShuttleIncludeAssistedPatch));
        ApplyPatch(harmony, typeof(ImperialShuttleCarryJobGiverPatch));
        ApplyPatch(harmony, typeof(ImperialShuttleEnterJobGiverPatch));
        ApplyPatch(harmony, typeof(ImperialShuttleVanillaHaulFilterPatch));
        ApplyPatch(harmony, typeof(ImperialShuttleAutoloadPatch));
        ApplyPatch(harmony, typeof(ImperialShuttlePreserveCurrentJobPatch));
        ApplyPatch(harmony, typeof(ImperialShuttleFinishCurrentJobPatch));

        ApplyPatch(harmony, typeof(CompPollutionPumpSuccessPatch));
        ApplyPatch(harmony, typeof(PoluxFertilizerTerrainChangePatch));
        ApplyPatch(harmony, typeof(PoluxFertilizerEdificeChangePatch));
        PollutionGridSetPollutedPatch.IsApplied = ApplyPatch(harmony, typeof(PollutionGridSetPollutedPatch));
        ApplyPatch(harmony, typeof(CompAtomizerDoAtomizePatch));
        ApplyPatch(harmony, typeof(CompPollutionPumpBaggingPatch));
        ApplyPatch(harmony, typeof(JobDriverClearPollutionBaggingPatch));
    }

    private static bool ApplyPatch(Harmony harmony, Type patch)
    {
        try
        {
            harmony.CreateClassProcessor(patch).Patch();
            return true;
        }
        catch (Exception exception)
        {
            Log.Error($"[PoluxKeeper] Could not apply {patch.Name}: {exception}");
            return false;
        }
    }

    public override void DoSettingsWindowContents(Rect inRect)
    {
        base.DoSettingsWindowContents(inRect);
        Settings.DoSettingsWindowContents(inRect);
    }

    public override string SettingsCategory()
    {
        return "PoluxKeeper";
    }
}
