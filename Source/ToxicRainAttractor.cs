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

// A weather controller the colony operates. Charging follows the Stargate:
// a capacitor has to fill before the machine will run, the grid draw is
// written onto CompPowerTrader, and a grid that cannot cover the draw stops
// the work without draining startup charge. Charging takes every spare watt of
// grid generation, like the Stargate's charge-speed scaling, so a larger grid
// fills the capacitor faster. The selected intensity then draws up to 10,000 W
// while it runs.
public class Building_ToxicRainAttractor : Building
{
    public const int Radius = 25;
    public const float MaxRunWatts = 10000f;

    private const float TicksPerDay = 60000f;
    private const float ChargeIntervalDays = GenTicks.TickRareInterval / TicksPerDay;

    private static Texture2D chargeIcon;
    private static Texture2D intensityIcon;
    private static Texture2D stopIcon;

    private CompPowerTrader power;
    private int percent = ToxicRainEvent.MinPercent;
    private float storedWattDays;
    private float lastDrawWatts;
    private bool poweringUp;
    private bool running;
    private bool weatherHeld;
    private bool warnedPower;
    private int elapsedTicks;
    private int durationTicks;
    private int packsThisCycle;
    private int transferredTicks;
    private bool receivingPollution;
    private List<AttractorSource> sources = new List<AttractorSource>();
    private List<IntVec3> landingCells = new List<IntVec3>();

    private float RunWatts => MaxRunWatts * percent / ToxicRainEvent.MaxPercent;

    private float RequiredWattDays => RunWatts; // One day's worth of running power.

    private bool Charged => storedWattDays >= RequiredWattDays - 0.01f;

    private bool HasGridPower => Spawned && power?.PowerNet != null && power.PowerOn
        && !Map.gameConditionManager.ElectricityDisabled(Map);

    private bool OnSurface => Map?.Tile.Valid == true && Map.Tile.Layer.IsRootSurface;

    // The grid uses watts; translated readouts use kilowatts.
    private static string InKiloUnits(float value) => (value / 1000f).ToString("0.###");

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        power = GetComp<CompPowerTrader>();
        ApplyPercent(percent);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref percent, "percent", ToxicRainEvent.MinPercent);
        // Reuse the old key and numeric scale so existing saves retain their charging progress.
        Scribe_Values.Look(ref storedWattDays, "storedKwDays", 0f);
        Scribe_Values.Look(ref poweringUp, "poweringUp", false);
        Scribe_Values.Look(ref running, "running", false);
        Scribe_Values.Look(ref weatherHeld, "weatherHeld", false);
        Scribe_Values.Look(ref elapsedTicks, "elapsedTicks", 0);
        Scribe_Values.Look(ref durationTicks, "durationTicks", 0);
        Scribe_Values.Look(ref packsThisCycle, "packsThisCycle", 0);
        Scribe_Values.Look(ref transferredTicks, "transferredTicks", 0);
        Scribe_Values.Look(ref receivingPollution, "receivingPollution", false);
        Scribe_Collections.Look(ref sources, "sources", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            bool legacyLocalCycle = false;
            Scribe_Values.Look(ref legacyLocalCycle, "localCycle", false);
            if (legacyLocalCycle)
            {
                running = false;
                weatherHeld = false;
                sources?.Clear();
            }
        }
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            if (sources == null)
                sources = new List<AttractorSource>();
            percent = Mathf.Clamp(percent, ToxicRainEvent.MinPercent, ToxicRainEvent.MaxPercent);
            if (running && (sources.Count == 0 || durationTicks <= 0))
                running = false;
        }
    }

    public override void Destroy(DestroyMode mode)
    {
        if (Spawned)
            StopCycle();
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

        if (poweringUp && !Charged && HasGridPower)
        {
            // Credit the draw already held over the last interval, not the
            // rate we're about to request. PowerOutput is zero when EMP-stunned.
            float activeDraw = Mathf.Max(0f, -power.PowerOutput);
            float previousDraw = Mathf.Min(activeDraw, lastDrawWatts);
            storedWattDays = Mathf.Min(RequiredWattDays, storedWattDays + previousDraw * ChargeIntervalDays);

            if (!Charged)
            {
                // The net already subtracts our draw. Add it back to recover
                // the spare generation, without budgeting any stored battery
                // energy. Drawing the whole surplus makes the charge rate scale
                // with the grid instead of sitting on a fixed 2,000 W cap.
                float surplus = power.PowerNet.CurrentEnergyGainRate() / CompPower.WattsToWattDaysPerTick + activeDraw;
                float remaining = (RequiredWattDays - storedWattDays) / ChargeIntervalDays;
                SetDraw(Mathf.Clamp(surplus, 0f, remaining));
                return;
            }
        }

        if (Charged)
        {
            storedWattDays = RequiredWattDays;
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

        text += "PoluxKeeper_AttractorChargeReadout".Translate(
            InKiloUnits(storedWattDays),
            InKiloUnits(RequiredWattDays));

        if (running)
        {
            float days = durationTicks / TicksPerDay;
            float done = durationTicks <= 0 ? 0f : 100f * elapsedTicks / durationTicks;
            text += "\n" + "PoluxKeeper_AttractorRunning".Translate(
                percent,
                days.ToString("0.0"),
                done.ToString("0"),
                InKiloUnits(RunWatts),
                packsThisCycle);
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

        Command_Action charge = new Command_Action();
        if (poweringUp && !Charged)
        {
            charge.defaultLabel = "PoluxKeeper_AttractorStopCharge".Translate();
            charge.defaultDesc = "PoluxKeeper_AttractorStopChargeDesc".Translate();
            charge.icon = stopIcon;
            charge.action = () => poweringUp = false;
        }
        else
        {
            charge.defaultLabel = "PoluxKeeper_AttractorCharge".Translate();
            charge.defaultDesc = "PoluxKeeper_AttractorChargeDesc".Translate(
                InKiloUnits(RequiredWattDays));
            charge.icon = chargeIcon;
            charge.Disabled = Charged;
            charge.disabledReason = "PoluxKeeper_AttractorAlreadyCharged".Translate();
            charge.action = () => poweringUp = true;
        }
        yield return charge;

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
    private bool HasLocalPollution()
    {
        Map map = Map;
        if (map?.Tile.Valid != true)
            return false;

        var neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        for (int i = 0; i < neighbors.Count; i++)
        {
            Tile worldTile = Find.WorldGrid[neighbors[i]];
            if (worldTile != null && worldTile.pollution > 0f)
                return true;
        }

        return false;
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
        if (storedWattDays > RequiredWattDays)
            storedWattDays = RequiredWattDays;
        if (Charged)
            poweringUp = false;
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
        if (!HasLocalPollution())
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
        condition.rainPercent = percent;
        map.gameConditionManager.RegisterCondition(condition);

        if (condition.packsDropped <= 0)
        {
            condition.suppressEndMessage = true;
            condition.End();
            Messages.Message("PoluxKeeper_AttractorLocalNoPollution".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }

        poweringUp = false;
        storedWattDays = 0f;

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
        sources.Clear();
        landingCells.Clear();
        float removal = ToxicRainEvent.RemovalFor(percent);
        map.Tile.Layer.Filler.FloodFill(
            map.Tile,
            _ => true,
            delegate(PlanetTile tile, int dist)
            {
                if (dist <= 0 || dist > Radius)
                    return;

                Tile worldTile = Find.WorldGrid[tile];
                if (worldTile == null)
                    return;

                sources.Add(new AttractorSource
                {
                    tileId = tile.tileId,
                    layerId = tile.Layer.LayerID,
                    budget = removal
                });
            },
            Find.WorldGrid.TilesNumWithinTraversalDistance(Radius));

        if (!sources.Exists(s => Find.WorldGrid[new PlanetTile(s.tileId, s.layerId)].pollution > 0f))
        {
            Messages.Message("PoluxKeeper_AttractorNoPollution".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        if (record == null)
            return;

        durationTicks = ToxicRainEvent.TicksForPercent(percent);
        elapsedTicks = 0;
        transferredTicks = 0;
        receivingPollution = false;
        packsThisCycle = 0;
        running = true;
        weatherHeld = false;
        warnedPower = false;
        poweringUp = false;
        storedWattDays = 0f;

        record.BeginAttractorVisit(percent, durationTicks);
        AttractorPollution.WarnSettlements(map.Tile, sources);

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_AttractorLetterLabel".Translate(),
            "PoluxKeeper_AttractorFlowLetter".Translate(
                percent,
                ToxicRainEvent.DaysForPercent(percent).ToString("0.0"),
                Radius,
                sources.Count),
            LetterDefOf.NeutralEvent,
            this);
    }

    private void AdvanceCycle()
    {
        elapsedTicks += GenTicks.TickRareInterval;
        bool final = elapsedTicks >= durationTicks;
        int target = Mathf.Min(elapsedTicks, durationTicks);
        if (target - transferredTicks >= TicksPerDay || final)
        {
            int step = target - transferredTicks;
            float allowance = ToxicRainEvent.RemovalFor(percent) * step / durationTicks;
            int packs = Map.GetComponent<ToxicRainMapComponent>() == null ? 0 :
                Find.World.GetComponent<AttractorPollution>().Transfer(Map, sources, allowance, landingCells);
            transferredTicks = target;
            receivingPollution = packs > 0;
            packsThisCycle += packs;
            Map.GetComponent<ToxicRainMapComponent>()?.RecordDump(packsThisCycle);
            if (!receivingPollution)
                ReleaseWeather(announce: false);
        }

        if (final)
        {
            // Let the final delivery produce rain before closing the run.
            bool finalDelivery = receivingPollution;
            if (finalDelivery)
                EnsureWeatherFor(60000);
            StopCycle(finalDelivery);
            return;
        }

        EnsureWeather();
    }

    private void EnsureWeather()
    {
        if (!receivingPollution)
            return;
        EnsureWeatherFor(Mathf.Min(60000, Mathf.Max(GenTicks.TickRareInterval, durationTicks - elapsedTicks)));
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

    private void StopCycle() => StopCycle(false);

    private void StopCycle(bool keepFinalRain)
    {
        bool wasRunning = running;
        running = false;
        weatherHeld = false;
        poweringUp = false;
        storedWattDays = 0f;
        lastDrawWatts = 0f;
        if (power != null)
            power.PowerOutput = 0f;

        if (!wasRunning && sources.Count == 0)
            return;

        sources.Clear();
        landingCells.Clear();
        elapsedTicks = 0;
        Map?.GetComponent<ToxicRainMapComponent>()?.EndVisit();
        if (!keepFinalRain)
            ReleaseWeather(announce: wasRunning);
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
