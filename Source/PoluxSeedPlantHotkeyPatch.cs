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

using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Vanilla CompPlantable adds a "Plant" gizmo without a hotkey. Give that gizmo
// the generic Misc1 (B) key on Polux seeds only, so selecting a seed and
// pressing B starts the vanilla planting targeter.
[HarmonyPatch(typeof(CompPlantable), nameof(CompPlantable.CompGetGizmosExtra))]
internal static class PoluxSeedPlantHotkeyPatch
{
    private const string PoluxSeedDefName = "PoluxSeed";

    private static void Postfix(CompPlantable __instance, ref IEnumerable<Gizmo> __result)
    {
        if (__instance?.parent?.def?.defName != PoluxSeedDefName || __result == null)
            return;

        __result = AddPlantHotkey(__instance, __result);
    }

    private static IEnumerable<Gizmo> AddPlantHotkey(
        CompPlantable comp, IEnumerable<Gizmo> gizmos)
    {
        string plantLabel = "PlantThing".Translate(comp.Props.plantDefToSpawn);
        foreach (Gizmo gizmo in gizmos)
        {
            if (gizmo is Command_Action command &&
                command.hotKey == null &&
                command.defaultLabel == plantLabel)
            {
                command.hotKey = KeyBindingDefOf.Misc1;
            }
            yield return gizmo;
        }
    }
}
