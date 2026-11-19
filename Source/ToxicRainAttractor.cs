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
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// A weather controller the colony operates. The capacitor has to fill before
// the machine will run, and the grid draw is written onto CompPowerTrader.
// Setting the intensity starts charging toward that intensity. Charging takes
// every spare watt of grid generation, so a larger grid fills the capacitor
// faster. After the storm stops, the capacitor recharges to 2,000 watt-days
// on its own. The selected intensity then draws up to 10,000 W while it runs.
// A grid that cannot cover the draw pauses the work without draining charge.
public class Building_ToxicRainAttractor : Building
{
    public const int Radius = 25;
    public const float MaxRunWatts = 10000f;

    // Post-storm recharge, in watt-days. The readout shows this as 2 kW-days.
    public const float DefaultChargeWattDays = 2000f;

    private const float TicksPerDay = 60000f;
    private const float ChargeIntervalDays = GenTicks.TickRareInterval / TicksPerDay;

    private static Texture2D chargeIcon;
    private static Texture2D intensityIcon;
    private static Texture2D stopIcon;

    private CompPowerTrader power;
    private int percent = ToxicRainEvent.MinPercent;
    private float storedWattDays;
    private float chargeTargetWattDays;
    private float lastDrawWatts;
    private bool poweringUp;
    private bool rechargePending;
    private bool running;
    private bool weatherHeld;
    private bool warnedPower;
    private readonly ToxicRainCycle cycle = new ToxicRainCycle();

    private float RunWatts => MaxRunWatts * percent / ToxicRainEvent.MaxPercent;

    private float RequiredWattDays => RunWatts; // One day's worth of running power.

    private bool Meets(float target) => storedWattDays >= target - 0.01f;

    private bool Charged => Meets(RequiredWattDays);

    private bool TargetMet => Meets(chargeTargetWattDays);

    private bool HasGridPower => Spawned && power?.PowerNet != null && power.PowerOn
        && !Map.gameConditionManager.ElectricityDisabled(Map);

    private bool OnSurface => Map?.Tile.Valid == true && Map.Tile.Layer.IsRootSurface;

    // The grid uses watts; translated readouts use kilowatts.
    private static string InKiloUnits(float value) => (value / 1000f).ToString("0.###");

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        power = GetComp<CompPowerTrader>();
        percent = Mathf.Clamp(percent, ToxicRainEvent.MinPercent, ToxicRainEvent.MaxPercent);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref percent, "percent", ToxicRainEvent.MinPercent);
        // Reuse the old key and numeric scale so existing saves retain their charging progress.
        Scribe_Values.Look(ref storedWattDays, "storedKwDays", 0f);
        Scribe_Values.Look(ref chargeTargetWattDays, "chargeTargetWattDays", 0f);
        Scribe_Values.Look(ref poweringUp, "poweringUp", false);
        Scribe_Values.Look(ref rechargePending, "rechargePending", false);
        Scribe_Values.Look(ref running, "running", false);
        Scribe_Values.Look(ref weatherHeld, "weatherHeld", false);
        cycle.percent = percent;
        cycle.radius = Radius;
        cycle.ExposeProgress();
        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            bool legacyLocalCycle = false;
            Scribe_Values.Look(ref legacyLocalCycle, "localCycle", false);
            if (legacyLocalCycle)
            {
                running = false;
                weatherHeld = false;
                cycle.Clear();
            }
        }
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            percent = Mathf.Clamp(percent, ToxicRainEvent.MinPercent, ToxicRainEvent.MaxPercent);
            cycle.percent = percent;
            cycle.radius = Radius;
            if (running && !cycle.Active)
                running = false;
            // Saves from before automatic charging stored no target. Keep filling
            // toward the intensity those saves were already charging for.
            if (poweringUp && chargeTargetWattDays <= 0f)
                chargeTargetWattDays = RequiredWattDays;
        }
    }

    public override void Destroy(DestroyMode mode)
    {
        if (Spawned)
            StopCycle(keepFinalRain: false, recharge: false);
        base.Destroy(mode);
    }

    public override void TickRare()
    {
        base.TickRare();
        if (power == null)
            return;

        if (running)
        {
            bool drawHeld = lastDrawWatts == RunWatts;
            SetDraw(RunWatts);

            // The grid answers the new draw on the next rare tick. Do not
            // treat that first tick as a shortfall.
            if (!drawHeld)
                return;

            if (!HasGridPower || power.PowerOutput >= 0f)
            {
                HoldWeather();
                return;
            }

            warnedPower = false;
            if (weatherHeld)
                ResumeWeather();
            AdvanceCycle();
            return;
        }

        // Local toxic rain spends the capacitor when it starts. Refill only
        // once that storm has left the map.
        if (rechargePending)
        {
            if (IsLocalRainActive(Map))
            {
                SetDraw(0f);
                return;
            }

            BeginDefaultRecharge();
        }

        if (poweringUp && chargeTargetWattDays > 0f && !TargetMet && HasGridPower)
        {
            // Credit the draw already held over the last interval, not the
            // rate we're about to request. PowerOutput is zero when EMP-stunned.
            float activeDraw = Mathf.Max(0f, -power.PowerOutput);
            float previousDraw = Mathf.Min(activeDraw, lastDrawWatts);
            storedWattDays = Mathf.Min(chargeTargetWattDays, storedWattDays + previousDraw * ChargeIntervalDays);

            if (!TargetMet)
            {
                // The net already subtracts our draw. Add it back to recover
                // the spare generation, without budgeting any stored battery
                // energy. Drawing the whole surplus makes the charge rate scale
                // with the grid instead of sitting on a fixed 2,000 W cap.
                float surplus = power.PowerNet.CurrentEnergyGainRate() / CompPower.WattsToWattDaysPerTick + activeDraw;
                float remaining = (chargeTargetWattDays - storedWattDays) / ChargeIntervalDays;
                SetDraw(Mathf.Clamp(surplus, 0f, remaining));
                return;
            }
        }

        if (poweringUp && TargetMet)
        {
            storedWattDays = chargeTargetWattDays;
            poweringUp = false;
        }
        SetDraw(0f);
    }

    private void SetDraw(float watts)
    {
        lastDrawWatts = watts;
        power.PowerOutput = -watts;
    }

    public override string GetInspectString()
    {
        string text = base.GetInspectString();
        if (!text.NullOrEmpty())
            text += "\n";

        float shownTarget = poweringUp ? chargeTargetWattDays : RequiredWattDays;
        text += "PoluxKeeper_AttractorChargeReadout".Translate(
            InKiloUnits(storedWattDays),
            InKiloUnits(shownTarget));

        if (running)
        {
            float days = cycle.durationTicks / TicksPerDay;
            float done = cycle.durationTicks <= 0 ? 0f : 100f * cycle.elapsedTicks / cycle.durationTicks;
            text += "\n" + "PoluxKeeper_AttractorRunning".Translate(
                percent,
                days.ToString("0.0"),
                done.ToString("0"),
                InKiloUnits(RunWatts),
                cycle.packsThisCycle);
            if (weatherHeld)
                text += "\n" + "PoluxKeeper_AttractorWaiting".Translate(InKiloUnits(RunWatts));
        }
        else if (poweringUp)
        {
            float draw = HasGridPower ? -power.PowerOutput : 0f;
            text += "\n" + (draw > 0f
                ? "PoluxKeeper_AttractorCharging".Translate(InKiloUnits(draw))
                : "PoluxKeeper_AttractorWaitingForSurplus".Translate());
        }
        else if (Charged)
        {
            text += "\n" + "PoluxKeeper_AttractorReady".Translate(
                percent,
                ToxicRainEvent.DaysForPercent(percent).ToString("0.0"));
        }
        else if (Meets(DefaultChargeWattDays))
        {
            text += "\n" + "PoluxKeeper_AttractorDefaultCharge".Translate(percent);
        }

        return text;
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos())
            yield return gizmo;

        // Save loading can construct buildings off-thread. Load textures only when building the UI.
        chargeIcon ??= TexCommand.DesirePower;
        intensityIcon ??= ContentFinder<Texture2D>.Get("UI/Commands/SetTargetFuelLevel");
        stopIcon ??= ContentFinder<Texture2D>.Get("UI/Designators/Cancel");

        Command_Action intensity = new Command_Action();
        intensity.defaultLabel = "PoluxKeeper_AttractorIntensity".Translate(percent);
        intensity.defaultDesc = "PoluxKeeper_AttractorFlowIntensityDesc".Translate(
            percent,
            ToxicRainEvent.DaysForPercent(percent).ToString("0.0"),
            InKiloUnits(RunWatts));
        intensity.icon = intensityIcon;
        intensity.action = OpenIntensity;
        intensity.Disabled = running;
        intensity.disabledReason = "PoluxKeeper_AttractorIntensityLocked".Translate();
        yield return intensity;

        if (running)
        {
            Command_Action stop = new Command_Action();
            stop.defaultLabel = "PoluxKeeper_AttractorShutdown".Translate();
            stop.defaultDesc = "PoluxKeeper_AttractorShutdownDesc".Translate();
            stop.icon = stopIcon;
            stop.action = StopCycle;
            yield return stop;
            yield break;
        }

        Command_Action start = new Command_Action();
        start.defaultLabel = "PoluxKeeper_AttractorStart".Translate();
        start.defaultDesc = "PoluxKeeper_AttractorFlowStartDesc".Translate(
            percent,
            ToxicRainEvent.DaysForPercent(percent).ToString("0.0"),
            InKiloUnits(RunWatts),
            Radius);
        start.icon = chargeIcon;
        start.Disabled = !Charged || !OnSurface;
        start.disabledReason = !OnSurface
            ? "PoluxKeeper_AttractorNotSurface".Translate()
            : "PoluxKeeper_AttractorNeedCharge".Translate();
        start.action = StartCycle;
        yield return start;

        Command_Action local = new Command_Action();
        local.defaultLabel = "PoluxKeeper_AttractorLocalStart".Translate();
        local.defaultDesc = "PoluxKeeper_AttractorLocalStartDesc".Translate(
            percent,
            ToxicRainEvent.DaysForPercent(percent).ToString("0.0"));
        local.icon = chargeIcon;
        bool localPollution = HasLocalPollution();
        bool localActive = IsLocalRainActive(Map);
        local.Disabled = !Charged || !OnSurface || localActive || !localPollution;
        local.disabledReason = !OnSurface
            ? "PoluxKeeper_AttractorNotSurface".Translate()
            : localActive
                ? "PoluxKeeper_AttractorLocalActive".Translate()
                : !localPollution
                    ? "PoluxKeeper_AttractorLocalNoPollution".Translate()
                    : "PoluxKeeper_AttractorNeedCharge".Translate();
        local.action = StartLocalRain;
        yield return local;
    }

    private static bool IsLocalRainActive(Map map)
    {
        if (map == null)
            return false;
        if (PoluxKeeperDefOf.ToxicRain != null
            && map.gameConditionManager.ConditionIsActive(PoluxKeeperDefOf.ToxicRain))
            return true;
        if (PoluxKeeperDefOf.ToxicRainWeather != null
            && map.gameConditionManager.ConditionIsActive(PoluxKeeperDefOf.ToxicRainWeather))
            return true;
        return false;
    }

    // Only the world tiles that border this map, the same sources a natural
    // toxic rain draws from.
    private bool HasLocalPollution() => MaxLocalPollution() > 0f;

    private float MaxLocalPollution()
    {
        Map map = Map;
        if (map?.Tile.Valid != true)
            return 0f;

        float max = 0f;
        var neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        for (int i = 0; i < neighbors.Count; i++)
        {
            Tile worldTile = Find.WorldGrid[neighbors[i]];
            if (worldTile != null && worldTile.pollution > max)
                max = worldTile.pollution;
        }

        return max;
    }

    private void OpenIntensity()
    {
        if (running)
            return;

        Find.WindowStack.Add(new Dialog_Slider(
            value => (string)"PoluxKeeper_AttractorSlider".Translate(
                value,
                ToxicRainEvent.DaysForPercent(value).ToString("0.0")),
            ToxicRainEvent.MinPercent,
            ToxicRainEvent.MaxPercent,
            ApplyPercent,
            percent));
    }

    private void ApplyPercent(int value)
    {
        if (running)
            return;

        percent = Mathf.Clamp(value, ToxicRainEvent.MinPercent, ToxicRainEvent.MaxPercent);
        // Choosing an intensity is the charge command. A storm that is still
        // waiting to end should not overwrite this target with the default.
        rechargePending = false;
        SetChargeTarget(RequiredWattDays);
    }

    private void SetChargeTarget(float target)
    {
        chargeTargetWattDays = Mathf.Max(0f, target);
        if (storedWattDays > chargeTargetWattDays)
            storedWattDays = chargeTargetWattDays;
        poweringUp = chargeTargetWattDays > 0f && !TargetMet;
    }

    // After a storm the capacitor refills to 2,000 watt-days without another
    // intensity choice. A stronger storm still waits for the player to set
    // the intensity, which raises the target to that setting.
    private void BeginDefaultRecharge()
    {
        rechargePending = false;
        if (!Spawned)
            return;

        storedWattDays = 0f;
        lastDrawWatts = 0f;
        if (power != null)
            power.PowerOutput = 0f;
        SetChargeTarget(DefaultChargeWattDays);
    }

    private void StartLocalRain()
    {
        Map map = Map;
        if (map == null || running)
            return;
        if (!OnSurface)
        {
            Messages.Message("PoluxKeeper_AttractorNotSurface".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!Charged)
        {
            Messages.Message("PoluxKeeper_AttractorNeedCharge".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (IsLocalRainActive(map))
        {
            Messages.Message("PoluxKeeper_AttractorLocalActive".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        float maxPollution = MaxLocalPollution();
        if (maxPollution <= 0f)
        {
            Messages.Message("PoluxKeeper_AttractorLocalNoPollution".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!ToxicRainTransfer.HasOpenGround(map))
        {
            Messages.Message("PoluxKeeper_AttractorNoGround".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (PoluxKeeperDefOf.ToxicRain == null)
            return;

        int neededPercent = Mathf.Max(ToxicRainEvent.MinPercent, Mathf.CeilToInt(maxPollution * 100f));
        GameCondition_ToxicRain condition = (GameCondition_ToxicRain)GameConditionMaker.MakeCondition(
            PoluxKeeperDefOf.ToxicRain);
        condition.rainPercent = Mathf.Min(percent, neededPercent);
        map.gameConditionManager.RegisterCondition(condition);

        if (!condition.HasActiveCycle)
        {
            condition.suppressEndMessage = true;
            condition.End();
            Messages.Message("PoluxKeeper_AttractorLocalNoPollution".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }

        poweringUp = false;
        storedWattDays = 0f;
        chargeTargetWattDays = 0f;
        lastDrawWatts = 0f;
        if (power != null)
            power.PowerOutput = 0f;
        rechargePending = true;

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_ToxicRainLetterLabel".Translate(),
            condition.LetterText,
            PoluxKeeperDefOf.ToxicRain.letterDef ?? LetterDefOf.NegativeEvent,
            this);
    }

    private void StartCycle()
    {
        Map map = Map;
        if (map == null || running)
            return;
        if (!OnSurface)
        {
            Messages.Message("PoluxKeeper_AttractorNotSurface".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!Charged)
        {
            Messages.Message("PoluxKeeper_AttractorNeedCharge".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!cycle.Start(map, percent, Radius))
        {
            Messages.Message("PoluxKeeper_AttractorNoPollution".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        if (record == null)
        {
            cycle.Clear();
            return;
        }

        running = true;
        weatherHeld = false;
        warnedPower = false;
        poweringUp = false;
        storedWattDays = 0f;
        chargeTargetWattDays = 0f;
        rechargePending = true;

        record.BeginAttractorVisit(percent, cycle.durationTicks);
        AttractorPollution.WarnSettlements(map.Tile, cycle.sources);

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_AttractorLetterLabel".Translate(),
            "PoluxKeeper_AttractorFlowLetter".Translate(
                percent,
                ToxicRainEvent.DaysForPercent(percent).ToString("0.0"),
                Radius,
                cycle.sources.Count),
            LetterDefOf.NeutralEvent,
            this);
    }

    private void AdvanceCycle()
    {
        cycle.Step(Map, GenTicks.TickRareInterval, out bool dumped, out _, out bool final);
        if (dumped)
        {
            Map.GetComponent<ToxicRainMapComponent>()?.RecordDump(cycle.packsThisCycle);
            if (!cycle.receivingPollution)
                ReleaseWeather(announce: false);
        }

        if (final)
        {
            // Let the final delivery produce rain before closing the run.
            bool finalDelivery = cycle.receivingPollution;
            if (finalDelivery)
                EnsureWeatherFor(ToxicRainEvent.RollDumpIntervalTicks(ToxicRainEvent.MaxDumpIntervalTicks));
            StopCycle(finalDelivery);
            return;
        }

        EnsureWeather();
    }

    private void EnsureWeather()
    {
        if (!cycle.receivingPollution)
            return;
        EnsureWeatherFor(Mathf.Max(GenTicks.TickRareInterval, cycle.TicksUntilNextDump));
    }

    private void EnsureWeatherFor(int remaining)
    {
        Map map = Map;
        if (map == null)
            return;

        GameConditionDef conditionDef = AttractorDef.Condition;
        if (conditionDef == null)
            return;

        GameCondition condition = map.gameConditionManager.GetActiveCondition(conditionDef);
        if (condition != null)
        {
            condition.Duration = condition.TicksPassed + remaining + GenTicks.TickRareInterval;
            weatherHeld = false;
            return;
        }

        map.GetComponent<ToxicRainMapComponent>()?.SetAttractorRemaining(remaining);
        GameCondition created = GameConditionMaker.MakeCondition(conditionDef, remaining);
        if (created != null)
            map.gameConditionManager.RegisterCondition(created);
        weatherHeld = false;
    }

    private void HoldWeather()
    {
        if (!weatherHeld)
        {
            weatherHeld = true;
            ReleaseWeather(announce: false);
            if (!warnedPower)
            {
                warnedPower = true;
                Messages.Message(
                    "PoluxKeeper_AttractorPowerLost".Translate(InKiloUnits(RunWatts)),
                    this,
                    MessageTypeDefOf.NegativeEvent);
            }
        }
    }

    private void ResumeWeather()
    {
        weatherHeld = false;
        EnsureWeather();
    }

    private void StopCycle() => StopCycle(keepFinalRain: false);

    private void StopCycle(bool keepFinalRain) => StopCycle(keepFinalRain, recharge: true);

    private void StopCycle(bool keepFinalRain, bool recharge)
    {
        bool wasRunning = running;
        running = false;
        weatherHeld = false;
        poweringUp = false;
        storedWattDays = 0f;
        chargeTargetWattDays = 0f;
        lastDrawWatts = 0f;
        if (power != null)
            power.PowerOutput = 0f;

        if (!wasRunning && !cycle.Active)
            return;

        cycle.Clear();
        Map?.GetComponent<ToxicRainMapComponent>()?.EndVisit();
        if (!keepFinalRain)
            ReleaseWeather(announce: wasRunning);

        if (recharge && wasRunning)
            BeginDefaultRecharge();
    }

    private void ReleaseWeather(bool announce)
    {
        Map map = Map;
        GameConditionDef conditionDef = AttractorDef.Condition;
        if (map == null || conditionDef == null)
            return;

        GameCondition condition = map.gameConditionManager.GetActiveCondition(conditionDef);
        if (condition == null)
            return;

        condition.suppressEndMessage = !announce;
        condition.End();
    }
}

public sealed class AttractorSource : IExposable
{
    public int tileId = -1;
    public int layerId;
    public float budget;
    public float delivered;

    public void ExposeData()
    {
        Scribe_Values.Look(ref tileId, "tileId", -1);
        Scribe_Values.Look(ref layerId, "layerId", 0);
        Scribe_Values.Look(ref budget, "budget", 0f);
        Scribe_Values.Look(ref delivered, "delivered", 0f);
    }
}

// The defs keep the same English as a fallback. After they load, these keys
// replace that copy so a translation of the key is what players read.
[StaticConstructorOnStartup]
public static class ToxicRainAttractorText
{
    static ToxicRainAttractorText()
    {
        ThingDef thing = DefDatabase<ThingDef>.GetNamedSilentFail("ToxicRainAttractor");
        if (thing != null)
        {
            thing.label = Text("PoluxKeeper_AttractorBuildingLabel", thing.label);
            thing.description = Text("PoluxKeeper_AttractorFlowBuildingDesc", thing.description);
            ClearLabel(thing);
        }

        GameConditionDef condition = DefDatabase<GameConditionDef>.GetNamedSilentFail("ToxicRainAttractor");
        if (condition != null)
        {
            condition.label = Text("PoluxKeeper_AttractorConditionLabel", condition.label);
            condition.description = Text("PoluxKeeper_AttractorFlowConditionDesc", condition.description);
            condition.endMessage = Text("PoluxKeeper_AttractorEnded", condition.endMessage);
            ClearLabel(condition);
        }
    }

    private static string Text(string key, string fallback)
    {
        string text = key.Translate();
        return text == key ? fallback : text;
    }

    private static void ClearLabel(Def def)
    {
        System.Reflection.FieldInfo cache = typeof(Def).GetField(
            "cachedLabelCap",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        cache?.SetValue(def, null);
    }
}

public class PlaceWorker_OneToxicRainAttractor : PlaceWorker
{
    public override AcceptanceReport AllowsPlacing(
        BuildableDef checkingDef,
        IntVec3 loc,
        Rot4 rot,
        Map map,
        Thing thingToIgnore = null,
        Thing thing = null)
    {
        if (checkingDef is not ThingDef thingDef)
            return true;

        if (AlreadyPlaced(map, thingDef, thingToIgnore))
            return new AcceptanceReport("PoluxKeeper_AttractorOnePerMap".Translate());
        if (thingDef.frameDef != null && AlreadyPlaced(map, thingDef.frameDef, thingToIgnore))
            return new AcceptanceReport("PoluxKeeper_AttractorOnePerMap".Translate());
        if (thingDef.blueprintDef != null && AlreadyPlaced(map, thingDef.blueprintDef, thingToIgnore))
            return new AcceptanceReport("PoluxKeeper_AttractorOnePerMap".Translate());

        return true;
    }

    private static bool AlreadyPlaced(Map map, ThingDef def, Thing thingToIgnore)
    {
        List<Thing> things = map.listerThings.ThingsOfDef(def);
        for (int i = 0; i < things.Count; i++)
        {
            if (things[i] != thingToIgnore)
                return true;
        }

        return false;
    }
}
