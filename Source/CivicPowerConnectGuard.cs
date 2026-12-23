/*
 * This file is part of BetterRimworlds.PoluxKeeper.
 * Licensed under the MIT License.
 */

using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Vanilla TryConnectToAnyPowerNet dereferences GetWallAttachedTo(parent).Position
// for every wall attachment. A lamp facing a door (doors do not support attachments)
// throws, and the exception is inside Map.MapUpdate before the delayed power action
// is removed, so the map update dies on every frame and the map stays black.
[HarmonyPatch(typeof(PowerConnectionMaker), nameof(PowerConnectionMaker.TryConnectToAnyPowerNet))]
internal static class CivicPowerConnectGuard
{
    private static bool Prefix(CompPower pc)
    {
        if (pc?.parent == null || pc.parent.Destroyed)
            return false;

        BuildingProperties props = pc.parent.def?.building;
        if (props == null || !props.isAttachment)
            return true;

        return GenConstruct.GetWallAttachedTo(pc.parent) != null;
    }
}
