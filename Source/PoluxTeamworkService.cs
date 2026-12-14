using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

/// Adapts vanilla pump timers. Owns no targets, pollution index, or tick schedule.
public sealed class PoluxTeamworkService
{
    private readonly Map map;
    private bool initialized;
    private readonly Dictionary<int, PumpState> states = new Dictionary<int, PumpState>();
    private readonly List<PumpState> stateList = new List<PumpState>();
    private List<PumpState> savedStates;
    private List<LegacyRingState> legacyStates;
    internal static readonly AccessTools.FieldRef<CompPollutionPump, int> TimerRef = CreateTimerRef();

    public PoluxTeamworkService(Map map) { this.map = map; }

    private static AccessTools.FieldRef<CompPollutionPump, int> CreateTimerRef()
    {
        FieldInfo field = typeof(CompPollutionPump).GetField("ticksUntilPump", BindingFlags.Instance | BindingFlags.NonPublic);
        return field == null ? null : AccessTools.FieldRefAccess<CompPollutionPump, int>(field);
    }

    private sealed class PumpState : IExposable
    {
        public int ringId = -1;
        public int remaining = -1;
        public int interval = 25000;
        public Plant tree;
        public CompPollutionPump pump;
        public int lastObservedTimer = -1;
        public void ExposeData()
        {
            Scribe_Values.Look(ref ringId, "ringId", -1);
            Scribe_Values.Look(ref remaining, "remaining", -1);
            Scribe_Values.Look(ref interval, "interval", 25000);
        }
    }

    private void SetState(int ringId, PumpState state)
    {
        if (states.TryGetValue(ringId, out PumpState existing))
        {
            if (!ReferenceEquals(existing, state))
            {
                int idx = stateList.IndexOf(existing);
                if (idx >= 0)
                    stateList[idx] = state;
                else
                    stateList.Add(state);
                states[ringId] = state;
            }
            return;
        }

        states[ringId] = state;
        stateList.Add(state);
    }

    private void RemoveState(int ringId)
    {
        if (!states.TryGetValue(ringId, out PumpState existing))
            return;
        states.Remove(ringId);
        int idx = stateList.IndexOf(existing);
        if (idx >= 0)
        {
            int last = stateList.Count - 1;
            stateList[idx] = stateList[last];
            stateList.RemoveAt(last);
        }
    }

    // Read-only migration of old scheduler saves; never written again.
    private sealed class LegacyRingState : IExposable
    {
        public int ringId = -1;
        public int nextAllowedCleanTick;
        public int dueTick = -1;
        public bool primingPath = true;
        public void ExposeData()
        {
            Scribe_Values.Look(ref ringId, "ringId", -1);
            Scribe_Values.Look(ref nextAllowedCleanTick, "nextAllowedCleanTick", 0);
            Scribe_Values.Look(ref dueTick, "dueTick", -1);
            Scribe_Values.Look(ref primingPath, "primingPath", true);
        }
    }

    public void ExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            foreach (Thing thing in Rings())
                if (thing is Building_PoluxRootEnricher ring)
                    Capture(ring, PoluxTerraformerUtility.FindPoluxTreeAt(map, ring.Position));
            savedStates = new List<PumpState>(states.Values);
        }
        Scribe_Collections.Look(ref savedStates, "poluxTeamworkPumps", LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Scribe_Collections.Look(ref legacyStates, "poluxCoordinatedRings", LookMode.Deep);
    }

    private List<Thing> Rings() => PoluxTerraformerUtility.BuildingDef == null
        ? new List<Thing>() : map.listerThings.ThingsOfDef(PoluxTerraformerUtility.BuildingDef);

    public void InitializeOnMapReady()
    {
        if (TimerRef == null) return;
        if (savedStates != null)
            foreach (PumpState state in savedStates)
                if (state != null && state.ringId >= 0) SetState(state.ringId, state);
        var legacyById = new Dictionary<int, LegacyRingState>();
        if (legacyStates != null)
            foreach (LegacyRingState state in legacyStates)
                if (state != null) legacyById[state.ringId] = state;
        initialized = true;
        foreach (Thing thing in Rings())
        {
            if (thing is not Building_PoluxRootEnricher ring) continue;
            Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(map, ring.Position);
            if (!states.ContainsKey(ring.thingIDNumber) && legacyById.TryGetValue(ring.thingIDNumber, out LegacyRingState old))
            {
                int interval = tree == null ? PoluxTeamworkRules.IntervalTicks(1) : TeamworkInterval(tree);
                SetState(ring.thingIDNumber, new PumpState
                {
                    ringId = ring.thingIDNumber,
                    interval = interval,
                    remaining = PoluxTeamworkRules.MigrateRemaining(old.dueTick, old.nextAllowedCleanTick,
                        old.primingPath, Find.TickManager.TicksGame, interval)
                });
            }
            Enroll(ring, tree);
        }
        savedStates = null;
        legacyStates = null;
    }

    public void NotifyTreeSpawned(Plant tree)
    {
        if (!initialized || !IsPolux(tree)) return;
        Enroll(PoluxTerraformerUtility.FindTerraformerAt(map, tree.Position), tree);
    }

    public void NotifyTreeRemoved(Plant tree)
    {
        if (!initialized || !IsPolux(tree)) return;
        Building_PoluxRootEnricher ring = PoluxTerraformerUtility.FindTerraformerAt(map, tree.Position);
        Capture(ring, tree);
        if (ring != null && states.TryGetValue(ring.thingIDNumber, out PumpState state))
        {
            state.tree = null;
            state.pump = null;
            state.lastObservedTimer = -1;
        }
    }

    public void NotifyTerraformerSpawned(Building_PoluxRootEnricher ring)
    {
        if (initialized) Enroll(ring, PoluxTerraformerUtility.FindPoluxTreeAt(map, ring.Position));
    }

    public void NotifyTerraformerRemoved(Building_PoluxRootEnricher ring)
    {
        if (ring != null) RemoveState(ring.thingIDNumber);
    }

    private void Enroll(Building_PoluxRootEnricher ring, Plant tree)
    {
        if (ring == null || !IsPolux(tree) || TimerRef == null) return;
        CompPollutionPump pump = tree.GetComp<CompPollutionPump>();
        if (pump == null) return;
        if (states.TryGetValue(ring.thingIDNumber, out PumpState state))
        {
            state.tree = tree;
            state.pump = pump;
            state.lastObservedTimer = -1;
            if (state.remaining >= 0) TimerRef(pump) = state.remaining;
            return;
        }
        int interval = TeamworkInterval(tree);
        int remaining = PoluxTeamworkRules.PreserveElapsedProgress(TimerRef(pump), pump.Props.intervalTicks, interval);
        TimerRef(pump) = remaining;
        SetState(ring.thingIDNumber, new PumpState
        {
            ringId = ring.thingIDNumber,
            interval = interval,
            remaining = remaining,
            tree = tree,
            pump = pump,
            lastObservedTimer = -1
        });
    }

    private void Capture(Building_PoluxRootEnricher ring, Plant tree)
    {
        if (ring == null || tree == null || TimerRef == null) return;
        CompPollutionPump pump = tree.GetComp<CompPollutionPump>();
        if (pump != null && states.TryGetValue(ring.thingIDNumber, out PumpState state))
            state.remaining = TimerRef(pump);
    }

    // Called once every 60 ticks from PoluxTreeMapComponent. Because vanilla
    // CompPollutionPump.CompTick checks IsHashIntervalTick(60) once per 60-tick
    // window, an unchanged timer between observations means vanilla Active was
    // false (no polluted target in range), so we advance priming here without
    // patching CompPollutionPump.CompTick on every tick.
    internal void Tick()
    {
        if (!initialized || TimerRef == null || stateList.Count == 0)
            return;

        for (int i = 0; i < stateList.Count; i++)
        {
            PumpState state = stateList[i];
            Plant tree = state.tree;
            CompPollutionPump pump = state.pump;
            if (tree == null || pump == null || !tree.Spawned || tree.Destroyed || tree.Map != map)
                continue;

            int current = TimerRef(pump);
            int previous = state.lastObservedTimer;
            if (previous < 0)
            {
                state.lastObservedTimer = current;
                continue;
            }

            if (current == previous)
            {
                int next = PoluxTeamworkRules.AdvancePrimedTimer(current);
                if (next != current && PoluxWasteUtility.IsOperational(map, tree, pump.Props))
                {
                    TimerRef(pump) = next;
                    current = next;
                }
            }

            state.lastObservedTimer = current;
        }
    }

    internal void AfterSuccessfulClean(Plant tree, Building_PoluxRootEnricher ring)
    {
        if (!initialized || TimerRef == null) return;
        int interval = TeamworkInterval(tree);
        CompPollutionPump pump = tree.GetComp<CompPollutionPump>();
        if (pump != null)
            TimerRef(pump) = interval;
        if (states.TryGetValue(ring.thingIDNumber, out PumpState state))
        {
            state.interval = interval;
            state.remaining = interval;
            state.tree = tree;
            state.pump = pump;
            state.lastObservedTimer = -1;
        }
        else
        {
            SetState(ring.thingIDNumber, new PumpState
            {
                ringId = ring.thingIDNumber,
                interval = interval,
                remaining = interval,
                tree = tree,
                pump = pump,
                lastObservedTimer = -1
            });
        }
    }

    public int CurrentInterval(Building_PoluxRootEnricher ring, int fallbackInterval)
    {
        return ring != null && states.TryGetValue(ring.thingIDNumber, out PumpState state)
            ? state.interval : fallbackInterval;
    }

    public int CurrentInterval(Plant tree)
    {
        Building_PoluxRootEnricher ring = tree == null ? null : PoluxTerraformerUtility.FindTerraformerAt(map, tree.Position);
        return ring != null && states.TryGetValue(ring.thingIDNumber, out PumpState state)
            ? state.interval : tree?.GetComp<CompPollutionPump>()?.Props.intervalTicks ?? PoluxTeamworkRules.IntervalTicks(1);
    }

    // A primed pump has recently been prevented from cleaning because no
    // target was available. Read the live vanilla timer when choosing a job;
    // this deliberately does not alter the timer or use cached state.
    public static bool IsPrimedForDelivery(Plant tree)
    {
        if (tree == null || tree.Destroyed || !tree.Spawned || TimerRef == null ||
            !IsPolux(tree) || PoluxTerraformerUtility.FindTerraformerAt(tree.Map, tree.Position) == null)
            return false;
        CompPollutionPump pump = tree.GetComp<CompPollutionPump>();
        if (pump == null)
            return false;
        int remaining = TimerRef(pump);
        if (remaining < 0 || remaining > PoluxTeamworkRules.PrimedTicks)
            return false;
        return PoluxWasteUtility.IsOperational(tree.Map, tree, pump.Props);
    }

    public int TeamworkInterval(Plant tree)
    {
        if (!IsPolux(tree)) return PoluxTeamworkRules.IntervalTicks(1);
        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null) return PoluxTeamworkRules.IntervalTicks(1);
        int count = 1; // Includes this tree, even if temporarily blocked.
        foreach (Thing thing in Rings())
        {
            if (thing is not Building_PoluxRootEnricher ring || ring.Position == tree.Position) continue;
            // Filter geometry before expensive eligibility and thing-grid queries.
            float maxDistance = props.radius * 2f;
            if (ring.Position.DistanceToSquared(tree.Position) > maxDistance * maxDistance) continue;
            Plant candidate = PoluxTerraformerUtility.FindPoluxTreeAt(map, ring.Position);
            if (candidate == null || !PoluxWasteUtility.IsOperational(map, candidate, PoluxWasteUtility.PumpProps(candidate))) continue;
            if (++count >= PoluxTeamworkRules.MaxTrees) break;
        }
        return PoluxTeamworkRules.IntervalTicks(count);
    }

    internal static bool IsPolux(Plant tree) => tree != null && tree.def == PoluxWasteUtility.TreeDef;
}

[HarmonyPatch(typeof(CompPollutionPump), "Pump")]
internal static class CompPollutionPumpSuccessPatch
{
    private struct CleanState
    {
        public Building_PoluxRootEnricher Ring;
        public Map Map;
        public IntVec3 Cell;
    }

    private static void Prefix(CompPollutionPump __instance, out CleanState __state)
    {
        __state = default;
        if (__instance.parent is not Plant tree || !PoluxTeamworkService.IsPolux(tree) || !tree.Spawned) return;
        Building_PoluxRootEnricher ring = PoluxTerraformerUtility.FindTerraformerAt(tree.Map, tree.Position);
        int count = GenRadial.NumCellsInRadius(__instance.Props.radius);
        for (int i = 0; i < count; i++)
        {
            IntVec3 cell = tree.Position + GenRadial.RadialPattern[i];
            if (!cell.InBounds(tree.Map) || !cell.CanUnpollute(tree.Map)) continue;
            if (tree.Map.pollutionGrid.IsPolluted(cell))
                __state = new CleanState { Ring = ring, Map = tree.Map, Cell = cell };
            break;
        }
    }

    private static void Postfix(CompPollutionPump __instance, CleanState __state)
    {
        if (__state.Map == null || __state.Map.pollutionGrid.IsPolluted(__state.Cell)) return;
        if (__instance.parent is not Plant tree || tree.Map != __state.Map) return;

        tree.Map.GetComponent<EcoQuestMapComponent>()?.NotePoluxCellCleaned();

        if (__state.Ring != null && !__state.Ring.Destroyed && __state.Ring.Spawned)
        {
            tree.Map.GetComponent<PoluxTreeMapComponent>()?.Teamwork.AfterSuccessfulClean(tree, __state.Ring);
            __state.Ring.HandleSuccessfulClean();
        }
    }
}
