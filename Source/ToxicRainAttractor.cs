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
// the work. Charging draws a flat 2,000 kW. The selected intensity then draws
// up to 10,000 kW for every day it runs.
public class Building_ToxicRainAttractor : Building
{
    public const int Radius = 25;
    public const float ChargeKw = 2000f;
    public const float MaxRunKw = 10000f;

    private const float TicksPerDay = 60000f;

    private static Texture2D chargeIcon;
    private static Texture2D intensityIcon;
    private static Texture2D stopIcon;

    private CompPowerTrader power;
    private int percent = ToxicRainEvent.MinPercent;
    private float storedKwDays;
    private float requiredKwDays = MaxRunKw / ToxicRainEvent.MaxPercent;
    private float lastDrawKw;
    private bool poweringUp;
    private bool running;
    private bool weatherHeld;
    private bool warnedPower;
    private int elapsedTicks;
    private int durationTicks;
    private int packsThisCycle;
    private List<AttractorSource> sources = new List<AttractorSource>();
    private List<IntVec3> landingCells = new List<IntVec3>();
    private List<PollutionPull> pullBuffer = new List<PollutionPull>();

    static Building_ToxicRainAttractor()
    {
        chargeIcon = ContentFinder<Texture2D>.Get("UI/Commands/DesirePower", false);
        intensityIcon = ContentFinder<Texture2D>.Get("UI/Commands/SetTargetFuelLevel", false);
        stopIcon = ContentFinder<Texture2D>.Get("UI/Designators/Cancel", false);
    }

    private float ChargeStep => ChargeKw * GenTicks.TickRareInterval / TicksPerDay;

    private float RunKw => MaxRunKw * percent / (float)ToxicRainEvent.MaxPercent;

    private bool Charged => storedKwDays >= requiredKwDays - 0.01f;

    private bool OnSurface => Map?.Tile.Valid == true && Map.Tile.Layer.IsRootSurface;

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
        Scribe_Values.Look(ref storedKwDays, "storedKwDays", 0f);
        Scribe_Values.Look(ref requiredKwDays, "requiredKwDays", MaxRunKw / ToxicRainEvent.MaxPercent);
        Scribe_Values.Look(ref poweringUp, "poweringUp", false);
        Scribe_Values.Look(ref running, "running", false);
        Scribe_Values.Look(ref weatherHeld, "weatherHeld", false);
        Scribe_Values.Look(ref elapsedTicks, "elapsedTicks", 0);
        Scribe_Values.Look(ref durationTicks, "durationTicks", 0);
        Scribe_Values.Look(ref packsThisCycle, "packsThisCycle", 0);
        Scribe_Collections.Look(ref sources, "sources", LookMode.Deep);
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

        float desiredKw = 0f;
        if (running)
            desiredKw = RunKw;
        else if (poweringUp && !Charged)
            desiredKw = ChargeKw;

        float previousDraw = lastDrawKw;
        bool drawHeld = Mathf.Abs(previousDraw - desiredKw) < 1f;
        bool supplied = desiredKw > 0f && drawHeld && power.PowerNet != null && power.PowerOn;
        lastDrawKw = desiredKw;
        power.PowerOutput = -desiredKw * 1000f;

        if (running)
        {
            // The grid answers the new draw on the next rare tick. Do not
            // treat that first tick as a shortfall.
            if (!drawHeld)
                return;

            if (!supplied)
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

        if (!poweringUp || Charged)
            return;

        if (supplied)
            storedKwDays = Mathf.Min(requiredKwDays, storedKwDays + ChargeStep);
        else if (!power.PowerOn && drawHeld && desiredKw > 0f)
            storedKwDays = Mathf.Max(0f, storedKwDays - ChargeStep);

        if (Charged)
        {
            storedKwDays = requiredKwDays;
            poweringUp = false;
            lastDrawKw = 0f;
            power.PowerOutput = 0f;
        }
    }

    public override string GetInspectString()
    {
        string text = base.GetInspectString();
        if (!text.NullOrEmpty())
            text += "\n";

        text += "PoluxKeeper_AttractorChargeReadout".Translate(
            storedKwDays.ToString("N0"),
            requiredKwDays.ToString("N0"));

        if (running)
        {
            float days = durationTicks / TicksPerDay;
            float done = durationTicks <= 0 ? 0f : 100f * elapsedTicks / durationTicks;
            text += "\n" + "PoluxKeeper_AttractorRunning".Translate(
                percent,
                days.ToString("0.0"),
                done.ToString("0"),
                RunKw.ToString("N0"),
                packsThisCycle);
            if (weatherHeld)
                text += "\n" + "PoluxKeeper_AttractorWaiting".Translate(RunKw.ToString("N0"));
        }
        else if (poweringUp)
        {
            text += "\n" + "PoluxKeeper_AttractorCharging".Translate();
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

        Command_Action intensity = new Command_Action();
        intensity.defaultLabel = "PoluxKeeper_AttractorIntensity".Translate(percent);
        intensity.defaultDesc = "PoluxKeeper_AttractorIntensityDesc".Translate(
            percent,
            ToxicRainEvent.DaysForPercent(percent).ToString("0.0"),
            RunKw.ToString("N0"));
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
                requiredKwDays.ToString("N0"));
            charge.icon = chargeIcon;
            charge.Disabled = Charged;
            charge.disabledReason = "PoluxKeeper_AttractorAlreadyCharged".Translate();
            charge.action = () => poweringUp = true;
        }
        yield return charge;

        Command_Action start = new Command_Action();
        start.defaultLabel = "PoluxKeeper_AttractorStart".Translate();
        start.defaultDesc = "PoluxKeeper_AttractorStartDesc".Translate(
            percent,
            ToxicRainEvent.DaysForPercent(percent).ToString("0.0"),
            RunKw.ToString("N0"),
            Radius);
        start.icon = chargeIcon;
        start.Disabled = !Charged || !OnSurface;
        start.disabledReason = !OnSurface
            ? "PoluxKeeper_AttractorNotSurface".Translate()
            : "PoluxKeeper_AttractorNeedCharge".Translate();
        start.action = StartCycle;
        yield return start;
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
        requiredKwDays = MaxRunKw * percent / (float)ToxicRainEvent.MaxPercent;
        if (storedKwDays > requiredKwDays)
            storedKwDays = requiredKwDays;
        if (Charged)
            poweringUp = false;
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
        if (!ToxicRainTransfer.HasOpenGround(map))
        {
            Messages.Message("PoluxKeeper_AttractorNoGround".Translate(), this, MessageTypeDefOf.RejectInput);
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
                if (worldTile == null || worldTile.pollution <= 0f)
                    return;

                float budget = Mathf.Min(worldTile.pollution, removal);
                if (budget <= 0f)
                    return;

                sources.Add(new AttractorSource
                {
                    tileId = tile.tileId,
                    layerId = tile.Layer.LayerID,
                    budget = budget
                });
            },
            Find.WorldGrid.TilesNumWithinTraversalDistance(Radius));

        if (sources.Count == 0)
        {
            Messages.Message("PoluxKeeper_AttractorNoPollution".Translate(), this, MessageTypeDefOf.RejectInput);
            return;
        }

        ToxicRainMapComponent record = map.GetComponent<ToxicRainMapComponent>();
        if (record == null)
            return;

        durationTicks = ToxicRainEvent.TicksForPercent(percent);
        elapsedTicks = 0;
        packsThisCycle = 0;
        running = true;
        weatherHeld = false;
        warnedPower = false;
        poweringUp = false;
        storedKwDays = 0f;

        record.BeginAttractorVisit(percent, durationTicks);
        EnsureWeather();

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_AttractorLetterLabel".Translate(),
            "PoluxKeeper_AttractorLetter".Translate(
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
        float fraction = final || durationTicks <= 0
            ? 1f
            : elapsedTicks / (float)durationTicks;

        pullBuffer.Clear();
        for (int i = 0; i < sources.Count; i++)
        {
            AttractorSource source = sources[i];
            float due = source.budget * fraction - source.delivered;
            if (due <= 0.0000001f)
                continue;

            pullBuffer.Add(new PollutionPull
            {
                Tile = new PlanetTile(source.tileId, source.layerId),
                Requested = due,
                FinalSlice = final
            });
        }

        if (pullBuffer.Count > 0)
        {
            ToxicRainTransfer.MovePollution(Map, pullBuffer, landingCells);
            for (int i = 0; i < pullBuffer.Count; i++)
            {
                PollutionPull pull = pullBuffer[i];
                if (pull.Removed <= 0f)
                    continue;

                packsThisCycle += pull.Packs;
                for (int j = 0; j < sources.Count; j++)
                {
                    if (sources[j].tileId != pull.Tile.tileId)
                        continue;

                    sources[j].delivered = Mathf.Min(
                        sources[j].budget,
                        sources[j].delivered + pull.Removed);
                    break;
                }
            }

            Map.GetComponent<ToxicRainMapComponent>()?.RecordDump(packsThisCycle);
        }

        if (final)
        {
            StopCycle();
            return;
        }

        EnsureWeather();
    }

    private void EnsureWeather()
    {
        Map map = Map;
        if (map == null)
            return;

        GameConditionDef attractor = AttractorDef.Condition;
        if (attractor == null)
            return;

        int remaining = Mathf.Max(GenTicks.TickRareInterval, durationTicks - elapsedTicks);
        GameCondition condition = map.gameConditionManager.GetActiveCondition(attractor);
        if (condition != null)
        {
            condition.Duration = condition.TicksPassed + remaining + GenTicks.TickRareInterval;
            weatherHeld = false;
            return;
        }

        map.GetComponent<ToxicRainMapComponent>()?.SetAttractorRemaining(remaining);
        GameCondition created = GameConditionMaker.MakeCondition(attractor, remaining);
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
                    "PoluxKeeper_AttractorPowerLost".Translate(RunKw.ToString("N0")),
                    this,
                    MessageTypeDefOf.NegativeEvent);
            }
        }
    }

    private void ResumeWeather()
    {
        EnsureWeather();
    }

    private void StopCycle()
    {
        bool wasRunning = running;
        running = false;
        weatherHeld = false;
        poweringUp = false;
        storedKwDays = 0f;
        lastDrawKw = 0f;
        if (power != null)
            power.PowerOutput = 0f;

        if (!wasRunning && sources.Count == 0)
            return;

        sources.Clear();
        landingCells.Clear();
        elapsedTicks = 0;
        Map?.GetComponent<ToxicRainMapComponent>()?.EndVisit();
        ReleaseWeather(announce: wasRunning);
    }

    private void ReleaseWeather(bool announce)
    {
        Map map = Map;
        GameConditionDef attractor = AttractorDef.Condition;
        if (map == null || attractor == null)
            return;

        GameCondition condition = map.gameConditionManager.GetActiveCondition(attractor);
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
            thing.description = Text("PoluxKeeper_AttractorBuildingDesc", thing.description);
            ClearLabel(thing);
        }

        GameConditionDef condition = DefDatabase<GameConditionDef>.GetNamedSilentFail("ToxicRainAttractor");
        if (condition != null)
        {
            condition.label = Text("PoluxKeeper_AttractorConditionLabel", condition.label);
            condition.description = Text("PoluxKeeper_AttractorConditionDesc", condition.description);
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
