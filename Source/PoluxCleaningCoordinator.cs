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
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

/// <summary>
/// Coordinates pollution cleanup for Polux trees fitted with Terraformer Rings
/// on a single map. Replaces per-tree 60-tick radial polling with a spatial
/// cell-to-ring index, event-driven pollution change queuing, and a 9-phase
/// hourly staggered schedule with a 300-tick wake-up prime.
/// </summary>
public sealed class PoluxCleaningCoordinator
{
    public const int PrimeTicks = 300;
    public const int PhaseCount = 9;
    public const int CooldownTicks = PhaseCount * GenDate.TicksPerHour; // 22,500 ticks (9h)
    private const int VanillaMaxClampTicks = CooldownTicks;
    private const int BlockedRetryInterval = 60;
    private const int GridNeighborSearchRadius = 20;

    internal static bool HooksReady { get; set; }

    internal static readonly AccessTools.FieldRef<CompPollutionPump, int> TicksUntilPumpRef =
        CreateTicksUntilPumpRef();

    private static AccessTools.FieldRef<CompPollutionPump, int> CreateTicksUntilPumpRef()
    {
        FieldInfo field = typeof(CompPollutionPump).GetField(
            "ticksUntilPump",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null
            ? AccessTools.FieldRefAccess<CompPollutionPump, int>(field)
            : null;
    }

    // Fast single-map / multi-map lookup for Harmony patches.
    private static readonly Dictionary<int, PoluxCleaningCoordinator> CoordinatorsByMapId =
        new Dictionary<int, PoluxCleaningCoordinator>();
    private static Map lastLookupMap;
    private static PoluxCleaningCoordinator lastLookupCoordinator;

    internal static PoluxCleaningCoordinator TryGetForMap(Map map)
    {
        if (map == null)
            return null;
        if (ReferenceEquals(map, lastLookupMap))
            return lastLookupCoordinator;

        CoordinatorsByMapId.TryGetValue(map.uniqueID, out PoluxCleaningCoordinator coordinator);
        lastLookupMap = map;
        lastLookupCoordinator = coordinator;
        return coordinator;
    }

    internal static bool ShouldBypassVanillaPump(CompPollutionPump pump)
    {
        if (!HooksReady || pump?.parent is not Plant plant)
            return false;
        if (plant.def != PoluxWasteUtility.TreeDef)
            return false;

        Map map = plant.Map;
        if (map == null)
            return false;

        PoluxCleaningCoordinator coordinator = TryGetForMap(map);
        return coordinator != null && coordinator.initialized && coordinator.IsEnrolled(plant);
    }

    internal static bool TryGetInspectLineForPump(CompPollutionPump pump, out string line)
    {
        line = null;
        if (!HooksReady || pump?.parent is not Plant plant)
            return false;
        if (plant.def != PoluxWasteUtility.TreeDef)
            return false;

        Map map = plant.Map;
        if (map == null)
            return false;

        PoluxCleaningCoordinator coordinator = TryGetForMap(map);
        if (coordinator == null || !coordinator.initialized)
            return false;

        line = coordinator.GetInspectLine(plant);
        return !string.IsNullOrEmpty(line);
    }

    internal sealed class RingEntry
    {
        public int RingId;
        public Building_PoluxRootEnricher Terraformer;
        public Plant Tree;
        public CompPollutionPump Pump;
        public CompProperties_PollutionPump PumpProps;
        public IntVec3 Position;
        public float Radius;
        public int RadialCount;

        public int Phase; // 0..8
        public int SubOffset; // 0..2499
        public int NextAllowedCleanTick;

        public int ClaimedCellIndex = -1;
        public int AssignedTick = -1;
        public int DueTick = -1;
        public int ScheduleGeneration;

        public int PollutedCount;
        public bool Blocked;
        public bool Indexed;
        public bool PrimingPath = true;

        public bool HasRing => Terraformer != null && !Terraformer.Destroyed && Terraformer.Spawned;
        public bool HasTree => Tree != null && !Tree.Destroyed && Tree.Spawned;
        public bool IsPairActive => HasRing && HasTree && Indexed;
        public bool HasClaim => ClaimedCellIndex >= 0;

        public int PrimeReadyTick => NextAllowedCleanTick > PrimeTicks
            ? NextAllowedCleanTick - PrimeTicks
            : 0;

        public bool IsPrimedAt(int tick) => PrimingPath && tick >= PrimeReadyTick;
    }

    private sealed class SavedRingState : IExposable
    {
        public int ringId = -1;
        public int nextAllowedCleanTick;
        public int claimedCellIndex = -1;
        public int assignedTick = -1;
        public int dueTick = -1;
        public bool blocked;
        public bool primingPath = true;

        public void ExposeData()
        {
            Scribe_Values.Look(ref ringId, "ringId", -1);
            Scribe_Values.Look(ref nextAllowedCleanTick, "nextAllowedCleanTick", 0);
            Scribe_Values.Look(ref claimedCellIndex, "claimedCellIndex", -1);
            Scribe_Values.Look(ref assignedTick, "assignedTick", -1);
            Scribe_Values.Look(ref dueTick, "dueTick", -1);
            Scribe_Values.Look(ref blocked, "blocked", false);
            Scribe_Values.Look(ref primingPath, "primingPath", true);
        }
    }

    private struct DueEntry
    {
        public int DueTick;
        public int RingId;
        public int Generation;
        public RingEntry Ring;
    }

    private sealed class DueMinHeap
    {
        private readonly List<DueEntry> items = new List<DueEntry>(64);

        public int Count => items.Count;

        public void Clear() => items.Clear();

        public DueEntry Peek() => items[0];

        public void Push(DueEntry entry)
        {
            items.Add(entry);
            int i = items.Count - 1;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (Compare(items[i], items[parent]) >= 0)
                    break;
                Swap(i, parent);
                i = parent;
            }
        }

        public DueEntry Pop()
        {
            DueEntry root = items[0];
            int last = items.Count - 1;
            if (last > 0)
            {
                items[0] = items[last];
                items.RemoveAt(last);
                HeapifyDown(0);
            }
            else
            {
                items.RemoveAt(0);
            }
            return root;
        }

        private void HeapifyDown(int i)
        {
            int count = items.Count;
            while (true)
            {
                int left = (i << 1) + 1;
                if (left >= count)
                    break;
                int smallest = left;
                int right = left + 1;
                if (right < count && Compare(items[right], items[left]) < 0)
                    smallest = right;
                if (Compare(items[i], items[smallest]) <= 0)
                    break;
                Swap(i, smallest);
                i = smallest;
            }
        }

        private void Swap(int a, int b)
        {
            DueEntry tmp = items[a];
            items[a] = items[b];
            items[b] = tmp;
        }

        private static int Compare(DueEntry a, DueEntry b)
        {
            int cmp = a.DueTick.CompareTo(b.DueTick);
            return cmp != 0 ? cmp : a.RingId.CompareTo(b.RingId);
        }
    }

    private readonly Map map;
    private bool initialized;
    private bool hasCoordinatedSaveData;
    private List<SavedRingState> loadedStates;

    private readonly Dictionary<int, RingEntry> ringsById = new Dictionary<int, RingEntry>();
    private readonly Dictionary<int, RingEntry> ringsByTreeId = new Dictionary<int, RingEntry>();
    private readonly Dictionary<IntVec3, RingEntry> ringsByPos = new Dictionary<IntVec3, RingEntry>();
    private int gridStepX;
    private int gridStepZ;

    private List<RingEntry>[] cellToRings;
    private int activeIndexedPairs;
    private readonly HashSet<int> dirtyIndexedCells = new HashSet<int>();
    private readonly Dictionary<int, RingEntry> claimedCells = new Dictionary<int, RingEntry>();
    private readonly DueMinHeap dueQueue = new DueMinHeap();

    private readonly HashSet<int> queuedCellChanges = new HashSet<int>();
    private readonly HashSet<int> pendingAssignmentCells = new HashSet<int>();
    private readonly List<RingEntry> ringsNeedingTarget = new List<RingEntry>();
    private readonly HashSet<int> ringsNeedingTargetIds = new HashSet<int>();
    private readonly List<RingEntry> blockedRings = new List<RingEntry>();
    private readonly HashSet<int> blockedRingIds = new HashSet<int>();

    // Reusable scratch buffers to avoid per-tick GC allocations.
    private readonly List<int> scratchCells = new List<int>(64);
    private readonly List<(int cellIdx, int eligibleCount)> scratchBatch = new List<(int, int)>(64);
    private readonly List<RingEntry> scratchRings = new List<RingEntry>(16);

    public bool IsInitialized => initialized;
    public bool HasCoverage => initialized && activeIndexedPairs > 0;

    public PoluxCleaningCoordinator(PoluxTreeMapComponent owner)
    {
        map = owner.map;
        CoordinatorsByMapId[map.uniqueID] = this;
        if (ReferenceEquals(lastLookupMap, map))
            lastLookupCoordinator = this;
    }

    public void OnMapRemoved()
    {
        CoordinatorsByMapId.Remove(map.uniqueID);
        if (ReferenceEquals(lastLookupMap, map))
        {
            lastLookupMap = null;
            lastLookupCoordinator = null;
        }
        ClearRuntimeState();
    }

    public bool IsCellCovered(int cellIndex)
    {
        return cellToRings != null &&
               (uint)cellIndex < (uint)cellToRings.Length &&
               cellToRings[cellIndex] != null;
    }

    public bool IsEnrolled(Plant tree)
    {
        return initialized && tree != null && ringsByTreeId.ContainsKey(tree.thingIDNumber);
    }

    public bool IsEnrolled(Building_PoluxRootEnricher terraformer)
    {
        return initialized &&
               terraformer != null &&
               ringsById.TryGetValue(terraformer.thingIDNumber, out RingEntry entry) &&
               entry.IsPairActive;
    }

    public bool IsTreeDormant(Plant tree)
    {
        if (!initialized || tree == null)
            return false;
        if (!ringsByTreeId.TryGetValue(tree.thingIDNumber, out RingEntry entry))
            return false;
        return !entry.HasClaim;
    }

    public bool TryGetIndexedPollutedCount(
        Plant tree, CompProperties_PollutionPump props, out int count)
    {
        count = 0;
        if (!initialized || tree == null || props == null)
            return false;
        if (!ringsByTreeId.TryGetValue(tree.thingIDNumber, out RingEntry entry) || !entry.Indexed)
            return false;
        if (!Mathf.Approximately(entry.Radius, props.radius))
            return false;

        count = entry.PollutedCount;
        return true;
    }

    public void ExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            bool hasData = initialized && ringsById.Count > 0;
            Scribe_Values.Look(ref hasData, "poluxCoordinatedCleaningInitialized", false);
            List<SavedRingState> states = new List<SavedRingState>(ringsById.Count);
            foreach (RingEntry entry in ringsById.Values)
            {
                if (!entry.HasRing)
                    continue;
                states.Add(new SavedRingState
                {
                    ringId = entry.RingId,
                    nextAllowedCleanTick = entry.NextAllowedCleanTick,
                    claimedCellIndex = entry.ClaimedCellIndex,
                    assignedTick = entry.AssignedTick,
                    dueTick = entry.DueTick,
                    blocked = entry.Blocked,
                    primingPath = entry.PrimingPath
                });
            }
            Scribe_Collections.Look(ref states, "poluxCoordinatedRings", LookMode.Deep);
        }
        else if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            Scribe_Values.Look(ref hasCoordinatedSaveData, "poluxCoordinatedCleaningInitialized", false);
            Scribe_Collections.Look(ref loadedStates, "poluxCoordinatedRings", LookMode.Deep);
        }
    }

    public void InitializeOnMapReady()
    {
        ClearRuntimeState();
        CoordinatorsByMapId[map.uniqueID] = this;
        if (ReferenceEquals(lastLookupMap, map))
            lastLookupCoordinator = this;

        if (!HooksReady || TicksUntilPumpRef == null || map.pollutionGrid == null || !ModsConfig.BiotechActive)
        {
            loadedStates = null;
            return;
        }

        ThingDef ringDef = PoluxTerraformerUtility.BuildingDef;
        if (ringDef == null)
        {
            loadedStates = null;
            return;
        }

        Dictionary<int, SavedRingState> savedById = null;
        if (hasCoordinatedSaveData && loadedStates != null)
        {
            savedById = new Dictionary<int, SavedRingState>(loadedStates.Count);
            for (int i = 0; i < loadedStates.Count; i++)
            {
                SavedRingState s = loadedStates[i];
                if (s != null && s.ringId >= 0)
                    savedById[s.ringId] = s;
            }
        }
        loadedStates = null;

        List<Thing> rings = map.listerThings.ThingsOfDef(ringDef);
        for (int i = 0; i < rings.Count; i++)
        {
            if (rings[i] is Building_PoluxRootEnricher terraformer &&
                !terraformer.Destroyed &&
                terraformer.Spawned)
            {
                CreateOrGetRingEntry(terraformer);
            }
        }

        RecomputeAllPhases();

        int now = Find.TickManager?.TicksGame ?? 0;

        foreach (RingEntry entry in ringsById.Values)
        {
            Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(map, entry.Position);
            if (tree != null)
                AttachTreeToRing(entry, tree);

            if (savedById != null && savedById.TryGetValue(entry.RingId, out SavedRingState saved))
            {
                entry.NextAllowedCleanTick = saved.nextAllowedCleanTick;
                entry.Blocked = saved.blocked;
                entry.PrimingPath = saved.primingPath;
                if (entry.IsPairActive)
                    IndexFootprint(entry);
                if (entry.PollutedCount == 0)
                    entry.Blocked = false;
            }
            else if (!hasCoordinatedSaveData && entry.IsPairActive)
            {
                // Existing save with no coordinated state: seed from vanilla pump remaining time.
                int vanillaRemaining = TicksUntilPumpRef(entry.Pump);
                int clamped = Mathf.Clamp(vanillaRemaining, PrimeTicks, VanillaMaxClampTicks);
                entry.NextAllowedCleanTick = now + clamped;
                IndexFootprint(entry);
                entry.PrimingPath = entry.PollutedCount == 0;
            }
            else if (entry.IsPairActive)
            {
                IndexFootprint(entry);
            }
        }

        // Restore saved claims or assign initial targets for dirty footprints.
        foreach (RingEntry entry in ringsById.Values)
        {
            if (!entry.IsPairActive)
                continue;

            if (savedById != null &&
                savedById.TryGetValue(entry.RingId, out SavedRingState saved) &&
                saved.claimedCellIndex >= 0 &&
                IsCellInRingFootprint(entry, saved.claimedCellIndex))
            {
                IntVec3 cell = map.cellIndices.IndexToCell(saved.claimedCellIndex);
                if (cell.InBounds(map) &&
                    map.pollutionGrid.IsPolluted(cell) &&
                    !claimedCells.ContainsKey(saved.claimedCellIndex) &&
                    PoluxWasteUtility.IsOperational(map, entry.Tree, entry.PumpProps))
                {
                    entry.ClaimedCellIndex = saved.claimedCellIndex;
                    entry.AssignedTick = saved.assignedTick >= 0 ? saved.assignedTick : now;
                    entry.DueTick = Math.Max(saved.dueTick, entry.NextAllowedCleanTick);
                    claimedCells[saved.claimedCellIndex] = entry;
                    EnqueueDueTurn(entry);
                    continue;
                }
            }

            if (entry.PollutedCount > 0)
            {
                if (PoluxWasteUtility.IsOperational(map, entry.Tree, entry.PumpProps))
                {
                    MarkNeedsTarget(entry);
                }
                else
                {
                    entry.Blocked = true;
                    AddBlockedRing(entry);
                }
            }
        }

        initialized = true;

        // Assign any unclaimed dirty cells from initialization.
        ProcessRingsNeedingTarget(now);
        ProcessPendingAssignments(now);
    }

    public void NotifyTerraformerSpawned(Building_PoluxRootEnricher terraformer)
    {
        if (!initialized || terraformer == null || terraformer.Destroyed || !terraformer.Spawned)
            return;

        bool newlyCreated = !ringsById.ContainsKey(terraformer.thingIDNumber);
        RingEntry entry = CreateOrGetRingEntry(terraformer);
        RecomputePhasesForGridChange(entry);

        Plant tree = PoluxTerraformerUtility.FindPoluxTreeAt(map, entry.Position);
        if (tree != null)
        {
            AttachTreeToRing(entry, tree);
            if (entry.Tree != null && entry.Pump != null)
            {
                // A ring reinstalled on a tree keeps that tree's vanilla pump
                // cooldown instead of restarting with an immediate clean.
                if (newlyCreated && TicksUntilPumpRef != null)
                {
                    int now = Find.TickManager?.TicksGame ?? 0;
                    int vanillaRemaining = TicksUntilPumpRef(entry.Pump);
                    int clamped = Mathf.Clamp(vanillaRemaining, PrimeTicks, VanillaMaxClampTicks);
                    entry.NextAllowedCleanTick = now + clamped;
                }

                IndexFootprint(entry);

                if (newlyCreated)
                    entry.PrimingPath = entry.PollutedCount == 0;

                if (entry.PollutedCount > 0)
                {
                    if (PoluxWasteUtility.IsOperational(map, entry.Tree, entry.PumpProps))
                        MarkNeedsTarget(entry);
                    else
                    {
                        entry.Blocked = true;
                        AddBlockedRing(entry);
                    }
                }
            }
        }
    }

    public void NotifyTerraformerRemoved(Building_PoluxRootEnricher terraformer)
    {
        if (!initialized || terraformer == null)
            return;

        if (!ringsById.TryGetValue(terraformer.thingIDNumber, out RingEntry entry))
            return;

        int now = Find.TickManager?.TicksGame ?? 0;

        // Restore valid vanilla remaining time on a living tree before unregistering.
        if (entry.HasTree && entry.Pump != null && TicksUntilPumpRef != null && entry.PumpProps != null)
        {
            int remaining = GetRemainingTicksForHandoff(entry, now);
            TicksUntilPumpRef(entry.Pump) = Mathf.Clamp(remaining, 1, entry.PumpProps.intervalTicks);
        }

        ReleaseClaimAndReconsider(entry);
        UnindexFootprint(entry);
        DetachTreeFromRing(entry);
        RemoveBlockedRing(entry);

        ringsById.Remove(entry.RingId);
        if (ringsByPos.TryGetValue(entry.Position, out RingEntry atPos) && ReferenceEquals(atPos, entry))
            ringsByPos.Remove(entry.Position);

        RecomputePhasesForGridChange();
    }

    public void NotifyTreeSpawned(Plant plant)
    {
        if (!initialized || plant == null || plant.Destroyed || !plant.Spawned ||
            plant.def != PoluxWasteUtility.TreeDef)
            return;

        if (!ringsByPos.TryGetValue(plant.Position, out RingEntry entry) || !entry.HasRing)
            return;

        AttachTreeToRing(entry, plant);
        if (entry.IsPairActive)
        {
            IndexFootprint(entry);
            if (entry.PollutedCount > 0)
            {
                if (PoluxWasteUtility.IsOperational(map, entry.Tree, entry.PumpProps))
                    MarkNeedsTarget(entry);
                else
                {
                    entry.Blocked = true;
                    AddBlockedRing(entry);
                }
            }
        }
    }

    public void NotifyTreeRemoved(Plant plant)
    {
        if (!initialized || plant == null)
            return;

        if (!ringsByTreeId.TryGetValue(plant.thingIDNumber, out RingEntry entry))
            return;

        // Keep the ring's RingEntry and cooldown state so replants inherit it.
        ReleaseClaimAndReconsider(entry);
        UnindexFootprint(entry);
        DetachTreeFromRing(entry);
        RemoveBlockedRing(entry);
    }

    public void EnqueuePollutionChange(int cellIndex)
    {
        if (initialized)
            queuedCellChanges.Add(cellIndex);
    }

    public void Tick()
    {
        if (!initialized)
            return;

        int now = Find.TickManager.TicksGame;

        if (queuedCellChanges.Count > 0)
            ProcessQueuedPollutionChanges();

        if (blockedRings.Count > 0 && now % BlockedRetryInterval == 0)
            RetryBlockedRings();

        if (ringsNeedingTarget.Count > 0)
            ProcessRingsNeedingTarget(now);

        if (pendingAssignmentCells.Count > 0)
            ProcessPendingAssignments(now);

        while (dueQueue.Count > 0 && dueQueue.Peek().DueTick <= now)
        {
            DueEntry due = dueQueue.Pop();
            RingEntry ring = due.Ring;
            if (ring == null ||
                due.Generation != ring.ScheduleGeneration ||
                !ring.IsPairActive ||
                !ring.HasClaim ||
                ring.DueTick != due.DueTick)
            {
                continue;
            }

            ExecuteDueClean(ring, now);
        }

        // Process any immediate target pickups or reassignments triggered by due cleans.
        if (ringsNeedingTarget.Count > 0)
            ProcessRingsNeedingTarget(now);
        if (pendingAssignmentCells.Count > 0)
            ProcessPendingAssignments(now);
    }

    public bool TryGetTendrilState(
        Building_PoluxRootEnricher terraformer,
        out Plant tree,
        out CompProperties_PollutionPump props,
        out IntVec3 claimedTarget,
        out float progress,
        out int ticksLeft)
    {
        tree = null;
        props = null;
        claimedTarget = IntVec3.Invalid;
        progress = 0f;
        ticksLeft = int.MaxValue;

        if (!initialized || terraformer == null)
            return false;

        if (!ringsById.TryGetValue(terraformer.thingIDNumber, out RingEntry entry) || !entry.IsPairActive)
            return false;

        tree = entry.Tree;
        props = entry.PumpProps;
        if (!entry.HasClaim)
            return true;

        int now = Find.TickManager?.TicksGame ?? 0;
        claimedTarget = map.cellIndices.IndexToCell(entry.ClaimedCellIndex);
        ticksLeft = Math.Max(0, entry.DueTick - now);
        int totalSpan = Math.Max(1, entry.DueTick - entry.AssignedTick);
        progress = Mathf.Clamp01(1f - (float)ticksLeft / totalSpan);
        return true;
    }

    public string GetInspectLine(Building_PoluxRootEnricher terraformer)
    {
        if (!initialized || terraformer == null)
            return null;
        if (!ringsById.TryGetValue(terraformer.thingIDNumber, out RingEntry entry) || !entry.IsPairActive)
            return null;

        int now = Find.TickManager?.TicksGame ?? 0;
        return FormatInspectLine(entry, now);
    }

    public string GetInspectLine(Plant tree)
    {
        if (!initialized || tree == null)
            return null;
        if (!ringsByTreeId.TryGetValue(tree.thingIDNumber, out RingEntry entry) || !entry.IsPairActive)
            return null;

        int now = Find.TickManager?.TicksGame ?? 0;
        return FormatInspectLine(entry, now);
    }

    private string FormatInspectLine(RingEntry entry, int now)
    {
        if (entry.HasClaim)
        {
            int remaining = Math.Max(0, entry.DueTick - now);
            return "PoluxKeeper_CoordinatedScheduled".Translate(remaining.ToStringTicksToPeriod());
        }

        if (entry.Blocked)
        {
            if (PoluxWasteUtility.IsOperational(map, entry.Tree, entry.PumpProps))
            {
                entry.Blocked = false;
                RemoveBlockedRing(entry);
                if (entry.PollutedCount > 0)
                    MarkNeedsTarget(entry);
            }
            else
            {
                return "PoluxKeeper_CoordinatedBlocked".Translate();
            }
        }

        if (entry.PollutedCount > 0)
            return "PoluxKeeper_CoordinatedWaitingOverlap".Translate();

        if (entry.IsPrimedAt(now))
            return "PoluxKeeper_CoordinatedPrimed".Translate(PrimeTicks.ToStringTicksToPeriod());

        int untilPrimed = Math.Max(0, entry.PrimeReadyTick - now);
        return "PoluxKeeper_CoordinatedPriming".Translate(untilPrimed.ToStringTicksToPeriod());
    }

    private void ClearRuntimeState()
    {
        initialized = false;
        ringsById.Clear();
        ringsByTreeId.Clear();
        ringsByPos.Clear();
        gridStepX = 0;
        gridStepZ = 0;
        cellToRings = null;
        activeIndexedPairs = 0;
        dirtyIndexedCells.Clear();
        claimedCells.Clear();
        dueQueue.Clear();
        queuedCellChanges.Clear();
        pendingAssignmentCells.Clear();
        ringsNeedingTarget.Clear();
        ringsNeedingTargetIds.Clear();
        blockedRings.Clear();
        blockedRingIds.Clear();
    }

    private RingEntry CreateOrGetRingEntry(Building_PoluxRootEnricher terraformer)
    {
        if (ringsById.TryGetValue(terraformer.thingIDNumber, out RingEntry existing))
            return existing;

        RingEntry entry = new RingEntry
        {
            RingId = terraformer.thingIDNumber,
            Terraformer = terraformer,
            Position = terraformer.Position,
            SubOffset = ComputeSubOffset(terraformer.Position)
        };
        ringsById[entry.RingId] = entry;
        ringsByPos[entry.Position] = entry;
        return entry;
    }

    private void AttachTreeToRing(RingEntry entry, Plant tree)
    {
        if (entry.Tree != null && entry.Tree != tree)
            ringsByTreeId.Remove(entry.Tree.thingIDNumber);

        CompPollutionPump pump = tree.GetComp<CompPollutionPump>();
        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (pump == null || props == null || props.radius <= 0f || props.intervalTicks <= 0)
            return;

        entry.Tree = tree;
        entry.Pump = pump;
        entry.PumpProps = props;
        entry.Radius = props.radius;
        entry.RadialCount = GenRadial.NumCellsInRadius(props.radius);
        ringsByTreeId[tree.thingIDNumber] = entry;
    }

    private void DetachTreeFromRing(RingEntry entry)
    {
        if (entry.Tree != null)
            ringsByTreeId.Remove(entry.Tree.thingIDNumber);
        entry.Tree = null;
        entry.Pump = null;
        entry.PumpProps = null;
        entry.Radius = 0f;
        entry.RadialCount = 0;
    }

    private void IndexFootprint(RingEntry entry)
    {
        if (entry.Indexed || entry.RadialCount <= 0)
            return;

        cellToRings ??= new List<RingEntry>[map.cellIndices.NumGridCells];
        entry.PollutedCount = 0;

        IntVec3 origin = entry.Position;
        PollutionGrid grid = map.pollutionGrid;
        CellIndices indices = map.cellIndices;

        for (int i = 0; i < entry.RadialCount; i++)
        {
            IntVec3 cell = origin + GenRadial.RadialPattern[i];
            if (!cell.InBounds(map))
                continue;

            int cellIdx = indices.CellToIndex(cell);
            List<RingEntry> list = cellToRings[cellIdx];
            if (list == null)
            {
                list = new List<RingEntry>(2);
                cellToRings[cellIdx] = list;
            }
            list.Add(entry);

            if (grid.IsPolluted(cell))
            {
                entry.PollutedCount++;
                dirtyIndexedCells.Add(cellIdx);
            }
        }

        entry.Indexed = true;
        activeIndexedPairs++;
    }

    private void UnindexFootprint(RingEntry entry)
    {
        if (!entry.Indexed)
            return;

        entry.Indexed = false;
        entry.PollutedCount = 0;
        activeIndexedPairs = Math.Max(0, activeIndexedPairs - 1);

        if (cellToRings == null)
            return;

        IntVec3 origin = entry.Position;
        CellIndices indices = map.cellIndices;

        for (int i = 0; i < entry.RadialCount; i++)
        {
            IntVec3 cell = origin + GenRadial.RadialPattern[i];
            if (!cell.InBounds(map))
                continue;

            int cellIdx = indices.CellToIndex(cell);
            List<RingEntry> list = cellToRings[cellIdx];
            if (list == null)
                continue;

            list.Remove(entry);
            if (list.Count == 0)
            {
                cellToRings[cellIdx] = null;
                dirtyIndexedCells.Remove(cellIdx);
                pendingAssignmentCells.Remove(cellIdx);
            }
        }
    }

    private bool IsCellInRingFootprint(RingEntry entry, int cellIndex)
    {
        if (cellToRings == null || (uint)cellIndex >= (uint)cellToRings.Length)
            return false;
        List<RingEntry> list = cellToRings[cellIndex];
        return list != null && list.Contains(entry);
    }

    private void ProcessQueuedPollutionChanges()
    {
        scratchCells.Clear();
        foreach (int cellIdx in queuedCellChanges)
            scratchCells.Add(cellIdx);
        queuedCellChanges.Clear();

        PollutionGrid grid = map.pollutionGrid;
        CellIndices indices = map.cellIndices;

        for (int i = 0; i < scratchCells.Count; i++)
        {
            int cellIdx = scratchCells[i];
            if (cellToRings == null || (uint)cellIdx >= (uint)cellToRings.Length)
                continue;
            List<RingEntry> rings = cellToRings[cellIdx];
            if (rings == null || rings.Count == 0)
                continue;

            IntVec3 cell = indices.IndexToCell(cellIdx);
            bool nowPolluted = grid.IsPolluted(cell);
            bool wasKnownDirty = dirtyIndexedCells.Contains(cellIdx);

            if (nowPolluted == wasKnownDirty)
            {
                if (nowPolluted && !claimedCells.ContainsKey(cellIdx))
                    pendingAssignmentCells.Add(cellIdx);
                continue;
            }

            if (nowPolluted)
            {
                dirtyIndexedCells.Add(cellIdx);
                for (int r = 0; r < rings.Count; r++)
                    rings[r].PollutedCount++;
                if (!claimedCells.ContainsKey(cellIdx))
                    pendingAssignmentCells.Add(cellIdx);
            }
            else
            {
                dirtyIndexedCells.Remove(cellIdx);
                pendingAssignmentCells.Remove(cellIdx);
                for (int r = 0; r < rings.Count; r++)
                {
                    rings[r].PollutedCount = Math.Max(0, rings[r].PollutedCount - 1);
                    if (rings[r].PollutedCount == 0)
                        rings[r].PrimingPath = true;
                }

                // If a pawn, bare tree, or other system cleaned a claimed tile,
                // release the claim without restarting the ring's cooldown.
                if (claimedCells.TryGetValue(cellIdx, out RingEntry claimant))
                {
                    claimedCells.Remove(cellIdx);
                    ClearClaimFields(claimant);
                    claimant.Terraformer?.Map?.GetComponent<PoluxTreeMapComponent>()
                        ?.Tendrils.NotifyPollutionConsumed(claimant.Terraformer);
                    if (claimant.IsPairActive && claimant.PollutedCount > 0)
                        MarkNeedsTarget(claimant);
                }
            }
        }
    }

    private void RetryBlockedRings()
    {
        for (int i = blockedRings.Count - 1; i >= 0; i--)
        {
            RingEntry ring = blockedRings[i];
            if (!ring.IsPairActive || ring.PollutedCount <= 0)
            {
                blockedRings.RemoveAt(i);
                blockedRingIds.Remove(ring.RingId);
                ring.Blocked = false;
                continue;
            }

            if (PoluxWasteUtility.IsOperational(map, ring.Tree, ring.PumpProps))
            {
                ring.Blocked = false;
                blockedRings.RemoveAt(i);
                blockedRingIds.Remove(ring.RingId);
                MarkNeedsTarget(ring);
            }
        }
    }

    private void ProcessRingsNeedingTarget(int now)
    {
        for (int i = 0; i < ringsNeedingTarget.Count; i++)
        {
            RingEntry ring = ringsNeedingTarget[i];
            if (!ring.IsPairActive || ring.HasClaim || ring.PollutedCount <= 0)
                continue;

            if (!PoluxWasteUtility.IsOperational(map, ring.Tree, ring.PumpProps))
            {
                ring.Blocked = true;
                AddBlockedRing(ring);
                continue;
            }

            ring.Blocked = false;
            RemoveBlockedRing(ring);

            int bestCellIdx = FindNearestUnclaimedPollutedCell(ring);
            if (bestCellIdx >= 0)
                AssignClaim(ring, bestCellIdx, now);
        }

        ringsNeedingTarget.Clear();
        ringsNeedingTargetIds.Clear();
    }

    private void ProcessPendingAssignments(int now)
    {
        if (pendingAssignmentCells.Count == 0 || cellToRings == null)
            return;

        scratchBatch.Clear();
        PollutionGrid grid = map.pollutionGrid;
        CellIndices indices = map.cellIndices;

        foreach (int cellIdx in pendingAssignmentCells)
        {
            if ((uint)cellIdx >= (uint)cellToRings.Length || claimedCells.ContainsKey(cellIdx))
                continue;
            List<RingEntry> rings = cellToRings[cellIdx];
            if (rings == null || rings.Count == 0)
                continue;

            IntVec3 cell = indices.IndexToCell(cellIdx);
            if (!grid.IsPolluted(cell))
                continue;

            int eligibleCount = 0;
            for (int r = 0; r < rings.Count; r++)
            {
                RingEntry ring = rings[r];
                if (IsRingAvailableForClaim(ring))
                    eligibleCount++;
            }

            if (eligibleCount > 0)
                scratchBatch.Add((cellIdx, eligibleCount));
        }

        pendingAssignmentCells.Clear();
        if (scratchBatch.Count == 0)
            return;

        // Prefer scarce eligible coverage first, then stable cell index order.
        scratchBatch.Sort((a, b) =>
        {
            int cmp = a.eligibleCount.CompareTo(b.eligibleCount);
            return cmp != 0 ? cmp : a.cellIdx.CompareTo(b.cellIdx);
        });

        for (int i = 0; i < scratchBatch.Count; i++)
        {
            int cellIdx = scratchBatch[i].cellIdx;
            if (claimedCells.ContainsKey(cellIdx))
                continue;

            List<RingEntry> rings = cellToRings[cellIdx];
            if (rings == null)
                continue;

            IntVec3 cell = indices.IndexToCell(cellIdx);
            RingEntry bestRing = null;
            int bestDistSq = int.MaxValue;

            for (int r = 0; r < rings.Count; r++)
            {
                RingEntry candidate = rings[r];
                if (!IsRingAvailableForClaim(candidate))
                    continue;

                int dx = candidate.Position.x - cell.x;
                int dz = candidate.Position.z - cell.z;
                int distSq = dx * dx + dz * dz;
                if (bestRing == null ||
                    distSq < bestDistSq ||
                    (distSq == bestDistSq && candidate.RingId < bestRing.RingId))
                {
                    bestRing = candidate;
                    bestDistSq = distSq;
                }
            }

            if (bestRing != null)
                AssignClaim(bestRing, cellIdx, now);
        }
    }

    private bool IsRingAvailableForClaim(RingEntry ring)
    {
        if (!ring.IsPairActive || ring.HasClaim)
            return false;
        if (!PoluxWasteUtility.IsOperational(map, ring.Tree, ring.PumpProps))
        {
            if (ring.PollutedCount > 0)
            {
                ring.Blocked = true;
                AddBlockedRing(ring);
            }
            return false;
        }
        ring.Blocked = false;
        RemoveBlockedRing(ring);
        return true;
    }

    private int FindNearestUnclaimedPollutedCell(RingEntry ring)
    {
        IntVec3 origin = ring.Position;
        PollutionGrid grid = map.pollutionGrid;
        CellIndices indices = map.cellIndices;

        for (int i = 0; i < ring.RadialCount; i++)
        {
            IntVec3 cell = origin + GenRadial.RadialPattern[i];
            if (!cell.InBounds(map) || !grid.IsPolluted(cell))
                continue;

            int cellIdx = indices.CellToIndex(cell);
            if (!claimedCells.ContainsKey(cellIdx))
                return cellIdx;
        }

        return -1;
    }

    private void AssignClaim(RingEntry ring, int cellIdx, int now)
    {
        bool wasPrimed = ring.IsPrimedAt(now);
        int dueTick;
        int minAllowed = Math.Max(now + PrimeTicks, ring.NextAllowedCleanTick);
        if (wasPrimed)
            dueTick = minAllowed;
        else
            dueTick = NextRegularTurnAtOrAfter(ring, minAllowed);

        if (!wasPrimed)
            ring.PrimingPath = false;

        ring.ClaimedCellIndex = cellIdx;
        ring.AssignedTick = now;
        ring.DueTick = dueTick;
        claimedCells[cellIdx] = ring;
        EnqueueDueTurn(ring);
    }

    private void EnqueueDueTurn(RingEntry ring)
    {
        ring.ScheduleGeneration++;
        dueQueue.Push(new DueEntry
        {
            DueTick = ring.DueTick,
            RingId = ring.RingId,
            Generation = ring.ScheduleGeneration,
            Ring = ring
        });
    }

    private void ExecuteDueClean(RingEntry ring, int now)
    {
        int cellIdx = ring.ClaimedCellIndex;
        IntVec3 cell = map.cellIndices.IndexToCell(cellIdx);

        if (!cell.InBounds(map) ||
            !IsCellInRingFootprint(ring, cellIdx) ||
            !map.pollutionGrid.IsPolluted(cell))
        {
            ReleaseClaimOnly(ring);
            if (ring.PollutedCount > 0)
                MarkNeedsTarget(ring);
            return;
        }

        if (!PoluxWasteUtility.IsOperational(map, ring.Tree, ring.PumpProps))
        {
            ReleaseClaimAndReconsider(ring);
            ring.Blocked = true;
            AddBlockedRing(ring);
            return;
        }

        // Clear through the game's normal pollution setter and confirm true -> false.
        map.pollutionGrid.SetPolluted(cell, isPolluted: false);
        if (map.pollutionGrid.IsPolluted(cell))
        {
            ReleaseClaimOnly(ring);
            if (ring.PollutedCount > 0)
                MarkNeedsTarget(ring);
            return;
        }

        // Immediately sync our indexed dirty state so PollutedCount reflects the clean.
        if (dirtyIndexedCells.Remove(cellIdx) && cellToRings != null)
        {
            List<RingEntry> covering = cellToRings[cellIdx];
            if (covering != null)
            {
                for (int i = 0; i < covering.Count; i++)
                {
                    covering[i].PollutedCount = Math.Max(0, covering[i].PollutedCount - 1);
                    if (covering[i].PollutedCount == 0)
                        covering[i].PrimingPath = true;
                }
            }
        }

        ReleaseClaimOnly(ring);
        ring.NextAllowedCleanTick = now + CooldownTicks;
        ring.PrimingPath = ring.PollutedCount == 0;

        // Preserve Polux pump visuals and invoke the unified successful-clean handler.
        ring.PumpProps.pumpEffecterDef?.SpawnMaintained(ring.Tree.Position, map);
        ring.Terraformer.HandleSuccessfulClean();

        if (ring.PollutedCount > 0)
            MarkNeedsTarget(ring);
    }

    private void ReleaseClaimOnly(RingEntry ring)
    {
        if (ring.ClaimedCellIndex >= 0)
        {
            if (claimedCells.TryGetValue(ring.ClaimedCellIndex, out RingEntry current) &&
                ReferenceEquals(current, ring))
            {
                claimedCells.Remove(ring.ClaimedCellIndex);
            }
        }
        ClearClaimFields(ring);
    }

    private void ReleaseClaimAndReconsider(RingEntry ring)
    {
        int releasedCell = ring.ClaimedCellIndex;
        ReleaseClaimOnly(ring);
        if (releasedCell >= 0 && dirtyIndexedCells.Contains(releasedCell))
            pendingAssignmentCells.Add(releasedCell);
    }

    private static void ClearClaimFields(RingEntry ring)
    {
        ring.ClaimedCellIndex = -1;
        ring.AssignedTick = -1;
        ring.DueTick = -1;
        ring.ScheduleGeneration++;
    }

    private void MarkNeedsTarget(RingEntry ring)
    {
        if (ringsNeedingTargetIds.Add(ring.RingId))
            ringsNeedingTarget.Add(ring);
    }

    private void AddBlockedRing(RingEntry ring)
    {
        if (blockedRingIds.Add(ring.RingId))
            blockedRings.Add(ring);
    }

    private void RemoveBlockedRing(RingEntry ring)
    {
        if (blockedRingIds.Remove(ring.RingId))
            blockedRings.Remove(ring);
    }

    private static int GetRemainingTicksForHandoff(RingEntry entry, int now)
    {
        if (entry.HasClaim)
            return Math.Max(1, entry.DueTick - now);
        if (entry.IsPrimedAt(now))
            return PrimeTicks;
        return Math.Max(PrimeTicks, entry.NextAllowedCleanTick - now);
    }

    // --- 9-Phase Stagger & Deterministic Sub-Offset ---

    // Matches PLAN-CoordinatedCleaning.md:
    //   Row 0: T1 (+9h)=0,  T7 (+15h)=6, T3 (+10h)=1
    //   Row 1: T6 (+13h)=4, T5 (+11h)=2, T8 (+16h)=7
    //   Row 2: T4 (+12h)=3, T9 (+17h)=8, T2 (+14h)=5
    // Regular order: T1 -> T3 -> T5 -> T4 -> T6 -> T2 -> T7 -> T8 -> T9
    private static readonly int[,] StaggeredPhase3x3 =
    {
        { 0, 6, 1 },
        { 4, 2, 7 },
        { 3, 8, 5 }
    };

    private static int ComputeSubOffset(IntVec3 pos)
    {
        uint hash = (uint)Gen.HashCombineInt(pos.x * 73856093, pos.z * 19349663);
        return (int)(hash % GenDate.TicksPerHour);
    }

    private static int NextRegularTurnAtOrAfter(RingEntry ring, int earliestTick)
    {
        int slot = ring.Phase * GenDate.TicksPerHour + ring.SubOffset;
        int rem = earliestTick % CooldownTicks;
        if (rem < 0)
            rem += CooldownTicks;
        int delta = slot - rem;
        if (delta < 0)
            delta += CooldownTicks;
        return earliestTick + delta;
    }

    private void RecomputeAllPhases()
    {
        (gridStepX, gridStepZ) = DetectDominantGridSpacing();
        foreach (RingEntry entry in ringsById.Values)
            entry.Phase = ComputePhaseForPosition(entry.Position);
    }

    private void RecomputePhasesForGridChange(RingEntry newlySpawned = null)
    {
        (int newStepX, int newStepZ) = DetectDominantGridSpacing();
        if (newStepX != gridStepX || newStepZ != gridStepZ)
        {
            gridStepX = newStepX;
            gridStepZ = newStepZ;
            foreach (RingEntry entry in ringsById.Values)
                entry.Phase = ComputePhaseForPosition(entry.Position);
        }
        else if (newlySpawned != null)
        {
            newlySpawned.Phase = ComputePhaseForPosition(newlySpawned.Position);
        }
    }

    private int ComputePhaseForPosition(IntVec3 pos)
    {
        if (gridStepX > 0 && gridStepZ > 0)
        {
            int col = PositiveMod(FloorDiv(pos.x, gridStepX), 3);
            int row = PositiveMod(FloorDiv(pos.z, gridStepZ), 3);
            return StaggeredPhase3x3[row, col];
        }

        // Deterministic position-based fallback for irregular groves.
        int hash = Gen.HashCombineInt(pos.x, pos.z);
        return PositiveMod(hash, PhaseCount);
    }

    private (int stepX, int stepZ) DetectDominantGridSpacing()
    {
        int count = ringsById.Count;
        if (count < 2)
            return (0, 0);

        List<IntVec3> positions = new List<IntVec3>(count);
        foreach (RingEntry entry in ringsById.Values)
            positions.Add(entry.Position);

        int[] deltaCounts = new int[GridNeighborSearchRadius + 1];

        // X spacing: group by z, sort by x, count adjacent dx in 1..GridNeighborSearchRadius.
        positions.Sort((a, b) =>
        {
            int cmp = a.z.CompareTo(b.z);
            return cmp != 0 ? cmp : a.x.CompareTo(b.x);
        });
        for (int i = 1; i < positions.Count; i++)
        {
            if (positions[i].z != positions[i - 1].z)
                continue;
            int dx = positions[i].x - positions[i - 1].x;
            if (dx >= 1 && dx <= GridNeighborSearchRadius)
                deltaCounts[dx]++;
        }
        int stepX = PickDominantDelta(deltaCounts);

        // Z spacing: group by x, sort by z, count adjacent dz in 1..GridNeighborSearchRadius.
        Array.Clear(deltaCounts, 0, deltaCounts.Length);
        positions.Sort((a, b) =>
        {
            int cmp = a.x.CompareTo(b.x);
            return cmp != 0 ? cmp : a.z.CompareTo(b.z);
        });
        for (int i = 1; i < positions.Count; i++)
        {
            if (positions[i].x != positions[i - 1].x)
                continue;
            int dz = positions[i].z - positions[i - 1].z;
            if (dz >= 1 && dz <= GridNeighborSearchRadius)
                deltaCounts[dz]++;
        }
        int stepZ = PickDominantDelta(deltaCounts);

        return (stepX, stepZ);
    }

    private static int PickDominantDelta(int[] deltaCounts)
    {
        int bestStep = 0;
        int bestCount = 0;
        for (int d = 1; d < deltaCounts.Length; d++)
        {
            if (deltaCounts[d] > bestCount)
            {
                bestCount = deltaCounts[d];
                bestStep = d;
            }
        }
        return bestStep;
    }

    private static int FloorDiv(int a, int b)
    {
        int q = a / b;
        int r = a % b;
        if (r != 0 && ((a < 0) ^ (b < 0)))
            q--;
        return q;
    }

    private static int PositiveMod(int value, int modulus)
    {
        int m = value % modulus;
        return m < 0 ? m + modulus : m;
    }
}

[HarmonyPatch(typeof(CompPollutionPump), nameof(CompPollutionPump.CompTick))]
internal static class CompPollutionPumpTickPatch
{
    private static bool Prefix(CompPollutionPump __instance)
    {
        return !PoluxCleaningCoordinator.ShouldBypassVanillaPump(__instance);
    }
}

[HarmonyPatch(typeof(CompPollutionPump), nameof(CompPollutionPump.CompInspectStringExtra))]
internal static class CompPollutionPumpInspectPatch
{
    private static bool Prefix(CompPollutionPump __instance, ref string __result)
    {
        if (PoluxCleaningCoordinator.TryGetInspectLineForPump(__instance, out string line))
        {
            __result = line;
            return false;
        }
        return true;
    }
}

[HarmonyPatch(typeof(PollutionGrid), nameof(PollutionGrid.SetPolluted))]
internal static class PollutionGridSetPollutedPatch
{
    private static readonly AccessTools.FieldRef<PollutionGrid, Map> MapRef =
        CreateMapRef();

    internal static bool IsReady => MapRef != null;

    private static AccessTools.FieldRef<PollutionGrid, Map> CreateMapRef()
    {
        FieldInfo field = typeof(PollutionGrid).GetField(
            "map",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null
            ? AccessTools.FieldRefAccess<PollutionGrid, Map>(field)
            : null;
    }

    private struct ChangeState
    {
        public PoluxCleaningCoordinator Coordinator;
        public int CellIndex;
        public bool WasPolluted;
    }

    private static void Prefix(
        PollutionGrid __instance,
        IntVec3 cell,
        bool isPolluted,
        ref ChangeState __state)
    {
        if (MapRef == null)
            return;

        Map map = MapRef(__instance);
        PoluxCleaningCoordinator coordinator = PoluxCleaningCoordinator.TryGetForMap(map);
        if (coordinator == null || !coordinator.HasCoverage)
            return;

        if (!cell.InBounds(map))
            return;

        int cellIdx = map.cellIndices.CellToIndex(cell);
        if (!coordinator.IsCellCovered(cellIdx))
            return;

        bool wasPolluted = __instance.IsPolluted(cell);
        if (wasPolluted == isPolluted)
            return;

        __state = new ChangeState
        {
            Coordinator = coordinator,
            CellIndex = cellIdx,
            WasPolluted = wasPolluted
        };
    }

    private static void Postfix(
        PollutionGrid __instance,
        IntVec3 cell,
        ChangeState __state)
    {
        if (__state.Coordinator == null)
            return;

        bool nowPolluted = __instance.IsPolluted(cell);
        if (nowPolluted != __state.WasPolluted)
            __state.Coordinator.EnqueuePollutionChange(__state.CellIndex);
    }
}
