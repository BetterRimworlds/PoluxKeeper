/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 * Licensed under the MIT License.
 */

using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Vanilla clears every boarding colonist's current job when the manifest is
// accepted, so selected colonists drop their work mid-task and walk straight to
// the ramp. Their boarding duty is already set, so keeping the current job lets
// them finish it first and board when the job ends.
[HarmonyPatch(typeof(Dialog_LoadTransporters), "TryAccept")]
internal static class ImperialShuttlePreserveCurrentJobPatch
{
    private static int preserveDepth;

    internal static bool Preserving => preserveDepth > 0;

    private static void Prefix(
        List<CompTransporter> ___transporters, out bool __state)
    {
        __state = ContainsImperialPassengerShuttle(___transporters);
        if (__state)
            preserveDepth++;
    }

    private static Exception Finalizer(Exception __exception, bool __state)
    {
        if (__state && preserveDepth > 0)
            preserveDepth--;
        return __exception;
    }

    private static bool ContainsImperialPassengerShuttle(
        List<CompTransporter> transporters)
    {
        if (transporters == null)
            return false;

        for (int i = 0; i < transporters.Count; i++)
        {
            if (transporters[i]?.parent?
                    .TryGetComp<CompImperialPassengerShuttle>() != null)
                return true;
        }
        return false;
    }
}

[HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.EndCurrentJob))]
internal static class ImperialShuttleFinishCurrentJobPatch
{
    private static bool Prefix(Pawn ___pawn, JobCondition condition)
    {
        if (!ImperialShuttlePreserveCurrentJobPatch.Preserving ||
            condition != JobCondition.InterruptForced)
            return true;

        Pawn pawn = ___pawn;
        if (pawn == null || pawn.CurJob == null || !pawn.Spawned ||
            pawn.Dead || pawn.Downed || pawn.InMentalState)
            return true;

        return false;
    }
}
