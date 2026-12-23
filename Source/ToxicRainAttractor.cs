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

// A pollution controller the colony operates. The capacitor has to fill before
// the machine will run, and the grid draw is written onto CompPowerTrader.
// Setting the intensity starts charging toward that intensity. Charging takes
// every spare watt of grid generation, so a larger grid fills the capacitor
// faster. After a run stops, the capacitor recharges to 2,000 watt-days on its
// own. The selected intensity then draws up to 10,000 W while it runs. A grid
// that cannot cover the draw pauses the work without draining charge.
// Attract pollution migrates world pollution inward up to the tiles bordering
// the colony without dropping wastepacks or forcing rain; the separate local
// toxic rain action pulls bordering tiles onto the map as standard toxic rain.
[StaticConstructorOnStartup]
public class Building_ToxicRainAttractor : Building
{
    public const int Radius = 25;
    public const float MaxRunWatts = 10000f;

    // Post-run recharge, in watt-days. The readout shows this as 2 kW-days.
    public const float DefaultChargeWattDays = 2000f;

    private const float TicksPerDay = 60000f;
    private const float ChargeIntervalDays = GenTicks.TickRareInterval / TicksPerDay;

    private static readonly Texture2D chargeIcon = TexCommand.DesirePower;
    private static readonly Texture2D saturationIcon =
        ContentFinder<Texture2D>.Get("UI/Commands/SaturationStorm", reportFailure: false) ?? chargeIcon;
    private static readonly Texture2D intensityIcon =
        ContentFinder<Texture2D>.Get("UI/Commands/SetTargetFuelLevel");
    private static readonly Texture2D stopIcon =
        ContentFinder<Texture2D>.Get("UI/Designators/Cancel");

    private CompPowerTrader power;
    private int percent = ToxicRainEvent.MinPercent;
    private float storedWattDays;
    private float chargeTargetWattDays;
    private float lastDrawWatts;
    private bool poweringUp;
    private bool rechargePending;
    private bool running;
    private bool saturationStorm;
    private bool warnedPower;
    private readonly ToxicRainCycle cycle = new ToxicRainCycle();

    public bool IsRunningSaturationStorm => running && saturationStorm;

    public bool IsRunningRegionalFlow => running && !saturationStorm && cycle.Active;

    public int ActiveFlowRadius => cycle.radius > 0 ? cycle.radius : Radius;

    public bool HasPowerForSaturationStorm()
    {
        return HasGridPower && power != null && power.PowerOutput < 0f;
    }

    public static bool IsSolarFlareActive(Map map)
    {
        return map != null
            && PoluxKeeperDefOf.SolarFlare != null
            && map.gameConditionManager.ConditionIsActive(PoluxKeeperDefOf.SolarFlare);
    }

    public static bool IsMapSaturated(Map map)
    {
        PollutionGrid grid = map?.pollutionGrid;
        if (grid == null)
            return false;

        return SaturationStormRules.IsMapSaturated(grid.TotalPollution, grid.AllPollutableCells.Count);
    }

    private float RunWatts => MaxRunWatts * percent / ToxicRainEvent.MaxPercent;

    private float ActiveRunWatts => saturationStorm ? MaxRunWatts : RunWatts;

    private float RequiredWattDays => RunWatts; // One day's worth of running power.

    private bool Meets(float target) => storedWattDays >= target - 0.01f;

    private bool Charged => Meets(RequiredWattDays);

    private bool SaturationCharged => Charged || Meets(DefaultChargeWattDays);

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
        if (running && saturationStorm && power != null)
            SetDraw(MaxRunWatts);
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
        Scribe_Values.Look(ref saturationStorm, "saturationStorm", false);
        cycle.radius = Radius;
        cycle.ExposeProgress(Mathf.Clamp(percent, ToxicRainEvent.MinPercent, ToxicRainEvent.MaxPercent) / 100f);
        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            bool legacyLocalCycle = false;
            Scribe_Values.Look(ref legacyLocalCycle, "localCycle", false);
            if (legacyLocalCycle)
            {
                running = false;
                cycle.Clear();
            }
        }
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            percent = Mathf.Clamp(percent, ToxicRainEvent.MinPercent, ToxicRainEvent.MaxPercent);
            cycle.radius = Radius;
            if (running && !saturationStorm && !cycle.Active)
                running = false;
            if (!running)
                saturationStorm = false;
            // Saves from before automatic charging stored no target. Keep filling
            // toward the intensity those saves were already charging for.
            if (poweringUp && chargeTargetWattDays <= 0f)
                chargeTargetWattDays = RequiredWattDays;
        }
    }

    public override void Destroy(DestroyMode mode)
    {
        if (Spawned)
            StopCycle(recharge: false);
        base.Destroy(mode);
    }

    public override void TickRare()
    {
        base.TickRare();
        if (power == null)
            return;

        if (running)
        {
            if (saturationStorm)
            {
                bool stormDrawHeld = lastDrawWatts == MaxRunWatts;
                SetDraw(MaxRunWatts);

                if (PoluxKeeperDefOf.SaturationStorm == null
                    || !Map.gameConditionManager.ConditionIsActive(PoluxKeeperDefOf.SaturationStorm))
                {
                    StopCycle();
                    return;
                }

                if (stormDrawHeld && (IsSolarFlareActive(Map) || !HasGridPower || power.PowerOutput >= 0f))
                {
                    StopCycle();
                }
                return;
            }

            bool drawHeld = lastDrawWatts == RunWatts;
            SetDraw(RunWatts);

            // The grid answers the new draw on the next rare tick. Do not
            // treat that first tick as a shortfall.
            if (!drawHeld)
                return;

            if (!HasGridPower || power.PowerOutput >= 0f)
            {
                if (!warnedPower)
                {
                    warnedPower = true;
                    Messages.Message(
                        "PoluxKeeper_AttractorPowerLost".Translate(InKiloUnits(RunWatts)),
                        this,
                        MessageTypeDefOf.NegativeEvent);
                }
                return;
            }

            warnedPower = false;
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

        if (running && saturationStorm)
        {
            GameCondition_SaturationStorm storm = PoluxKeeperDefOf.SaturationStorm == null
                ? null
                : Map?.gameConditionManager.GetActiveCondition(PoluxKeeperDefOf.SaturationStorm)
                    as GameCondition_SaturationStorm;
            int dropped = storm?.packsDropped ?? 0;
            text += "\n" + "PoluxKeeper_AttractorSaturationRunning".Translate(
                InKiloUnits(ActiveRunWatts),
                dropped);
        }
        else if (running)
        {
            float days = cycle.durationTicks / TicksPerDay;
            float done = cycle.durationTicks <= 0 ? 0f : 100f * cycle.elapsedTicks / cycle.durationTicks;
            text += "\n" + "PoluxKeeper_AttractorRunning".Translate(
                percent,
                days.ToString("0.0"),
                done.ToString("0"),
                InKiloUnits(RunWatts));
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
        float totalLocalPollution = TotalLocalPollution();
        int localRainDays = LocalRainDays(totalLocalPollution);
        local.defaultLabel = "PoluxKeeper_AttractorLocalStart".Translate();
        local.defaultDesc = "PoluxKeeper_AttractorLocalStartDesc".Translate(
            ToxicRainEvent.RemovalPointsForDays(localRainDays).ToString("0.##"),
            localRainDays,
            InKiloUnits(RunWatts));
        local.icon = chargeIcon;
        bool localPollution = totalLocalPollution > 0f;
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

        Command_Action saturation = new Command_Action();
        saturation.defaultLabel = "PoluxKeeper_AttractorSaturationStart".Translate();
        saturation.defaultDesc = "PoluxKeeper_AttractorSaturationStartDesc".Translate(
            InKiloUnits(MaxRunWatts));
        saturation.icon = saturationIcon;
        bool mapSaturated = IsMapSaturated(Map);
        bool solarFlare = IsSolarFlareActive(Map);
        bool hasPower = HasGridPower;
        bool saturationCharged = SaturationCharged;
        saturation.Disabled = !OnSurface || localActive || !localPollution || mapSaturated
            || solarFlare || !hasPower || !saturationCharged;
        saturation.disabledReason = !OnSurface
            ? "PoluxKeeper_AttractorNotSurface".Translate()
            : localActive
                ? "PoluxKeeper_AttractorLocalActive".Translate()
                : !localPollution
                    ? "PoluxKeeper_AttractorLocalNoPollution".Translate()
                    : mapSaturated
                        ? "PoluxKeeper_AttractorMapSaturated".Translate()
                        : solarFlare
                            ? "PoluxKeeper_AttractorSolarFlare".Translate()
                            : !hasPower
                                ? "PoluxKeeper_AttractorNeedPower".Translate(InKiloUnits(MaxRunWatts))
                                : "PoluxKeeper_AttractorNeedCharge".Translate();
        saturation.action = StartSaturationStorm;
        yield return saturation;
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
        if (PoluxKeeperDefOf.SaturationStorm != null
            && map.gameConditionManager.ConditionIsActive(PoluxKeeperDefOf.SaturationStorm))
            return true;
        return false;
    }

    // Only the world tiles that border this map, the same sources a natural
    // toxic rain draws from.
    private bool HasLocalPollution() => TotalLocalPollution() > 0f;

    private int LocalRainDays(float totalPollution)
    {
        int selectedDays = Mathf.RoundToInt(ToxicRainEvent.DaysForPercent(percent));
        int days = ToxicRainEvent.MinDays;
        while (days < selectedDays && ToxicRainEvent.RemovalPointsForDays(days) < totalPollution * 100f)
            days++;
        return days;
    }

    private float TotalLocalPollution()
    {
        Map map = Map;
        if (map?.Tile.Valid != true)
            return 0f;

        float total = 0f;
        var neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        for (int i = 0; i < neighbors.Count; i++)
        {
            if (AttractorPollution.IsLoadedMapTile(neighbors[i]))
                continue;

            Tile worldTile = Find.WorldGrid[neighbors[i]];
            if (worldTile != null && worldTile.pollution > 0f)
                total += worldTile.pollution;
        }

        return total;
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

    // After a run the capacitor refills to 2,000 watt-days without another
    // intensity choice. A stronger run still waits for the player to set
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
        float totalPollution = TotalLocalPollution();
        if (totalPollution <= 0f)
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

        GameCondition_ToxicRain condition = (GameCondition_ToxicRain)GameConditionMaker.MakeCondition(
            PoluxKeeperDefOf.ToxicRain);
        condition.rainDays = LocalRainDays(totalPollution);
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
            GameCondition_ToxicRain.LetterLabelForMap(map),
            condition.LetterText,
            PoluxKeeperDefOf.ToxicRain.letterDef ?? LetterDefOf.NegativeEvent,
            this);
    }

    private void StartSaturationStorm()
    {
        Map map = Map;
        if (map == null || running)
            return;
        if (!OnSurface)
        {
            Messages.Message("PoluxKeeper_AttractorNotSurface".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (IsLocalRainActive(map))
        {
            Messages.Message("PoluxKeeper_AttractorLocalActive".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!HasLocalPollution())
        {
            Messages.Message("PoluxKeeper_AttractorLocalNoPollution".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (IsMapSaturated(map))
        {
            Messages.Message("PoluxKeeper_AttractorMapSaturated".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (IsSolarFlareActive(map))
        {
            Messages.Message("PoluxKeeper_AttractorSolarFlare".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!HasGridPower)
        {
            Messages.Message(
                "PoluxKeeper_AttractorNeedPower".Translate(InKiloUnits(MaxRunWatts)),
                this,
                MessageTypeDefOf.RejectInput);
            return;
        }
        if (!SaturationCharged)
        {
            Messages.Message("PoluxKeeper_AttractorNeedCharge".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!ToxicRainTransfer.HasOpenGround(map))
        {
            Messages.Message("PoluxKeeper_AttractorNoGround".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }
        if (PoluxKeeperDefOf.SaturationStorm == null)
            return;

        running = true;
        saturationStorm = true;
        warnedPower = false;
        poweringUp = false;
        storedWattDays = 0f;
        chargeTargetWattDays = 0f;
        rechargePending = true;
        if (power != null)
            SetDraw(MaxRunWatts);

        GameCondition_SaturationStorm condition = (GameCondition_SaturationStorm)GameConditionMaker.MakeCondition(
            PoluxKeeperDefOf.SaturationStorm);
        condition.Permanent = true;
        map.gameConditionManager.RegisterCondition(condition);

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_SaturationStormLetterLabel".Translate(),
            condition.LetterText,
            PoluxKeeperDefOf.SaturationStorm.letterDef ?? LetterDefOf.NegativeEvent,
            this);
    }

    public void NotifySaturationStormEnded()
    {
        if (!saturationStorm && !running)
            return;

        StopCycle(recharge: true);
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
        if (!cycle.Start(map, percent / 100f, ToxicRainEvent.TicksForPercent(percent), Radius, deliverToMap: false))
        {
            string message = HasLocalPollution()
                ? "PoluxKeeper_AttractorOnlyBorderPollution".Translate()
                : "PoluxKeeper_AttractorNoPollution".Translate();
            Messages.Message(message, this, MessageTypeDefOf.RejectInput);
            return;
        }

        running = true;
        warnedPower = false;
        poweringUp = false;
        storedWattDays = 0f;
        chargeTargetWattDays = 0f;
        rechargePending = true;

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
        cycle.Step(Map, GenTicks.TickRareInterval, out _, out _, out bool final, deliverToMap: false);
        if (final)
            StopCycle();
    }

    private void StopCycle() => StopCycle(recharge: true);

    private void StopCycle(bool recharge)
    {
        bool wasRunning = running;
        bool wasSaturationStorm = saturationStorm;
        running = false;
        saturationStorm = false;
        poweringUp = false;
        storedWattDays = 0f;
        chargeTargetWattDays = 0f;
        lastDrawWatts = 0f;
        if (power != null)
            power.PowerOutput = 0f;

        if (wasSaturationStorm && Map != null && PoluxKeeperDefOf.SaturationStorm != null)
        {
            GameCondition_SaturationStorm storm =
                Map.gameConditionManager.GetActiveCondition(PoluxKeeperDefOf.SaturationStorm)
                    as GameCondition_SaturationStorm;
            storm?.StopFromAttractor();
        }

        if (!wasRunning && !wasSaturationStorm && !cycle.Active)
            return;

        cycle.Clear();

        if (recharge && wasRunning)
            BeginDefaultRecharge();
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
