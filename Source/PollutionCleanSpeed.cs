using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Applies the flat 1.5x bonus when the pawn has at least one installed
// Detoxifier bionic. Multiple detoxifier organs deliberately do not stack.
public class StatPart_DetoxifierBionic : StatPart
{
    public override void TransformValue(StatRequest req, ref float val)
    {
        if (req.Thing is Pawn pawn && PollutionCleanSpeedUtility.HasDetoxifierBionic(pawn))
            val *= PollutionCleanSpeedRules.DetoxifierMultiplier;
    }

    public override string ExplanationPart(StatRequest req)
    {
        if (!(req.Thing is Pawn pawn))
            return null;

        List<Hediff> bionics = PollutionCleanSpeedUtility.GetDetoxifierBionics(pawn);
        if (bionics.Count == 0)
            return null;

        string names = string.Join(", ", bionics
            .Select(hediff => hediff.def.label ?? hediff.def.defName)
            .Distinct()
            .ToArray());

        return "PoluxKeeper_StatsReport_DetoxifierBionic".Translate(names)
            + ": x" + PollutionCleanSpeedRules.DetoxifierMultiplier.ToStringPercent();
    }

    public override IEnumerable<Dialog_InfoCard.Hyperlink> GetInfoCardHyperlinks(StatRequest req)
    {
        if (!(req.Thing is Pawn pawn))
            yield break;

        List<Def> seen = new List<Def>();
        foreach (Hediff hediff in PollutionCleanSpeedUtility.GetDetoxifierBionics(pawn))
        {
            if (hediff.def == null || seen.Contains(hediff.def))
                continue;

            seen.Add(hediff.def);
            yield return new Dialog_InfoCard.Hyperlink(hediff.def);
        }
    }
}

public static class PollutionCleanSpeedUtility
{
    private const string StatDefName = "PoluxKeeper_PollutionClearSpeed";

    private static StatDef cachedStat;
    private static bool lookedUpStat;

    public static StatDef PollutionClearSpeedDef
    {
        get
        {
            if (!lookedUpStat)
            {
                lookedUpStat = true;
                cachedStat = DefDatabase<StatDef>.GetNamedSilentFail(StatDefName);
            }

            return cachedStat;
        }
    }

    public static float GetEffectiveCleanSpeed(Pawn pawn)
    {
        if (pawn == null)
            return 1f;

        float vanillaSpeed = pawn.GetStatValue(StatDefOf.GeneralLaborSpeed);
        if (!ModsConfig.BiotechActive
            || PoluxKeeper.Settings == null
            || !PoluxKeeper.Settings.scalePollutionCleaningSpeed)
            return vanillaSpeed;

        StatDef stat = PollutionClearSpeedDef;
        if (stat != null)
            return pawn.GetStatValue(stat);

        return ComputeFallbackSpeed(pawn);
    }

    public static bool HasDetoxifierBionic(Pawn pawn)
    {
        return TryFindDetoxifierBionic(pawn, out _);
    }

    public static List<Hediff> GetDetoxifierBionics(Pawn pawn)
    {
        List<Hediff> result = new List<Hediff>();
        List<Hediff> hediffs = pawn?.health?.hediffSet?.hediffs;
        if (hediffs == null)
            return result;

        for (int i = 0; i < hediffs.Count; i++)
        {
            if (IsDetoxifierBionic(hediffs[i]))
                result.Add(hediffs[i]);
        }

        return result;
    }

    private static bool TryFindDetoxifierBionic(Pawn pawn, out Hediff found)
    {
        found = null;
        List<Hediff> hediffs = pawn?.health?.hediffSet?.hediffs;
        if (hediffs == null)
            return false;

        for (int i = 0; i < hediffs.Count; i++)
        {
            if (!IsDetoxifierBionic(hediffs[i]))
                continue;

            found = hediffs[i];
            return true;
        }

        return false;
    }

    private static bool IsDetoxifierBionic(Hediff hediff)
    {
        if (hediff?.def == null)
            return false;

        if (!(hediff is Hediff_AddedPart)
            && !(hediff is Hediff_Implant)
            && hediff.def.addedPartProps == null
            && !hediff.def.countsAsAddedPartOrImplant)
            return false;

        HediffDef def = hediff.def;
        return PollutionCleanSpeedRules.MatchesDetoxifierToken(
            def.defName,
            def.spawnThingOnRemoved?.defName,
            def.label);
    }

    private static float ComputeFallbackSpeed(Pawn pawn)
    {
        int? intellectLevel = null;
        if (pawn.skills != null)
            intellectLevel = pawn.skills.GetSkill(SkillDefOf.Intellectual).Level;

        float movingCapacity = pawn.health?.capacities?.GetLevel(PawnCapacityDefOf.Moving) ?? 1f;
        float globalWorkSpeed = pawn.GetStatValue(StatDefOf.WorkSpeedGlobal);

        return PollutionCleanSpeedRules.ComputeSpeed(
            1f,
            intellectLevel,
            movingCapacity,
            HasDetoxifierBionic(pawn),
            globalWorkSpeed);
    }
}

// Wraps the work toil's tick action instead of transpiling compiler-generated
// closures, whose names differ between Mono (1.6, net48) and Roslyn (1.7,
// net10.0). The pre-tick offset brings the total gain to the custom stat while
// vanilla still performs its own completion, wastepack spawn, and next toil.
[HarmonyPatch(typeof(JobDriver_ClearPollution), "MakeNewToils")]
public static class JobDriverClearPollutionSpeedPatch
{
    private static readonly FieldInfo WorkDoneField =
        AccessTools.Field(typeof(JobDriver_ClearPollution), "workDone");

    [HarmonyPostfix]
    public static IEnumerable<Toil> WrapTickInterval(IEnumerable<Toil> __result, JobDriver_ClearPollution __instance)
    {
        if (__result == null || __instance == null)
            return __result;

        return Wrap(__result, __instance);
    }

    private static IEnumerable<Toil> Wrap(IEnumerable<Toil> toils, JobDriver_ClearPollution driver)
    {
        foreach (Toil toil in toils)
        {
            Action<int> vanillaTick = toil.tickIntervalAction;
            if (vanillaTick != null)
                toil.tickIntervalAction = delta => Tick(driver, vanillaTick, delta);

            yield return toil;
        }
    }

    private static void Tick(JobDriver_ClearPollution driver, Action<int> vanillaTick, int delta)
    {
        Pawn pawn = driver.pawn;
        if (pawn != null)
        {
            float effectiveSpeed = PollutionCleanSpeedUtility.GetEffectiveCleanSpeed(pawn);
            float vanillaSpeed = pawn.GetStatValue(StatDefOf.GeneralLaborSpeed);
            float adjustment = PollutionCleanSpeedRules.ComputeWorkDeltaAdjustment(
                effectiveSpeed, vanillaSpeed, delta);

            if (adjustment != 0f && WorkDoneField != null)
            {
                float workDone = (float)WorkDoneField.GetValue(driver);
                WorkDoneField.SetValue(driver, workDone + adjustment);
            }
        }

        vanillaTick(delta);
    }
}
