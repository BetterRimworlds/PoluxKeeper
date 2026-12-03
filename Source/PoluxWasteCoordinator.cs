using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

public readonly struct PoluxWasteStop
{
    public readonly Plant Tree;
    public readonly IntVec3 Cell;

    public PoluxWasteStop(Plant tree, IntVec3 cell)
    {
        Tree = tree;
        Cell = cell;
    }
}

public sealed class PoluxWasteClaim
{
    public Plant Tree;
    public Pawn Pawn;
    public Job Job;
    public int JobLoadId;
    public Thing Pack;
    public IntVec3 Cell;
    public bool Delivered;
    public float PumpRadius;
}

// Map-level owner for in-flight deliveries. The per-building opt-in flag lives
// on Building_PoluxRootEnricher; this class only keeps transient claims and a
// short-lived readiness cache. Claims are rebuilt from live jobs after a load.
public sealed class PoluxWasteCoordinator
{
    // Keep at most two packs of pollution queued per tree. The tree is never
    // idle waiting for a hauler, but its footprint does not become a dumping
    // ground.
    private const int DeliveryBufferPacks = 2;

    // Maximum distance from the initial pickup (or current pawn position) to
    // gather additional partial/single wastepack stacks into a full carry batch.
    public const float GatherSourceRadius = 30f;

    private struct Readiness
    {
        public int tick;
        public int pollution;
        public float radius;
        public int pollutedInRadius;
        public bool operational;
    }

    private readonly PoluxTreeMapComponent owner;
    private readonly Map map;
    private readonly Dictionary<int, PoluxWasteClaim> claims =
        new Dictionary<int, PoluxWasteClaim>();
    private readonly Dictionary<int, Readiness> readiness =
        new Dictionary<int, Readiness>();
    private sealed class DropCellComparer : IComparer<IntVec3>
    {
        public IntVec3 Approach;
        public IntVec3 Origin;
        public bool PreferFarFromApproach;

        public int Compare(IntVec3 a, IntVec3 b)
        {
            int compare = PreferFarFromApproach
                ? b.DistanceToSquared(Approach).CompareTo(a.DistanceToSquared(Approach))
                : a.DistanceToSquared(Approach).CompareTo(b.DistanceToSquared(Approach));
            if (compare != 0)
                return compare;
            compare = a.DistanceToSquared(Origin).CompareTo(b.DistanceToSquared(Origin));
            if (compare != 0)
                return compare;
            compare = a.z.CompareTo(b.z);
            return compare != 0 ? compare : a.x.CompareTo(b.x);
        }
    }

    private readonly List<IntVec3> dropCells = new List<IntVec3>();
    private readonly DropCellComparer dropCellComparer = new DropCellComparer();
    private readonly List<Thing> sourceCandidates = new List<Thing>();
    private bool claimsRebuilt;
    private int anyWastepackTick = -1;
    private bool anyWastepack;
    private bool? hasEnabledTreeCache;
    private Pawn sourceCachePawn;
    private int sourceCacheTick = -1;
    private int sourceCacheBatch = -1;
    private Thing sourceCacheThing;
    private bool sourceCacheFound;
    private Pawn batchCachePawn;
    private int batchCacheTick = -1;
    private bool batchCacheReady;

    public PoluxWasteCoordinator(PoluxTreeMapComponent owner)
    {
        this.owner = owner;
        map = owner.map;
    }

    private int Now => Find.TickManager.TicksGame;

    public void ResetForLoad()
    {
        // Drivers may already have rebuilt their own claims while the save was
        // loading. Keep those objects; EnsureRebuilt only fills in jobs whose
        // drivers have not claimed yet.
        readiness.Clear();
        claimsRebuilt = false;
        anyWastepackTick = -1;
        anyWastepack = false;
        hasEnabledTreeCache = null;
        sourceCachePawn = null;
        sourceCacheTick = -1;
        sourceCacheBatch = -1;
        sourceCacheThing = null;
        sourceCacheFound = false;
        batchCachePawn = null;
        batchCacheTick = -1;
        batchCacheReady = false;
    }

    public void NotifyTreeAdded(Plant tree)
    {
        hasEnabledTreeCache = null;
        batchCacheTick = -1;
        if (tree != null)
            readiness.Remove(tree.thingIDNumber);
    }

    public void NotifyTreeRemoved(Plant tree)
    {
        if (tree == null)
            return;
        hasEnabledTreeCache = null;
        batchCacheTick = -1;
        readiness.Remove(tree.thingIDNumber);
        if (claims.TryGetValue(tree.thingIDNumber, out PoluxWasteClaim claim))
            RemoveClaim(claim);
    }

    public void NotifyAutomationChanged(Plant tree)
    {
        hasEnabledTreeCache = null;
        batchCacheTick = -1;
        if (tree == null)
            return;
        readiness.Remove(tree.thingIDNumber);
        if (!claims.TryGetValue(tree.thingIDNumber, out PoluxWasteClaim claim))
            return;

        Building_PoluxRootEnricher terraformer =
            PoluxTerraformerUtility.FindTerraformerAt(map, tree.Position);
        if ((terraformer == null || !terraformer.WasteAutomationEnabled) &&
            !IsLiveJob(claim))
            RemoveClaim(claim);
    }

    public void Tick()
    {
        EnsureRebuilt();
        ReconcileClaims();
    }

    public bool HasEnabledTree()
    {
        if (hasEnabledTreeCache.HasValue)
            return hasEnabledTreeCache.Value;

        foreach (Plant tree in owner.LiveTrees())
        {
            Building_PoluxRootEnricher terraformer =
                PoluxTerraformerUtility.FindTerraformerAt(map, tree.Position);
            if (terraformer != null && terraformer.WasteAutomationEnabled)
            {
                hasEnabledTreeCache = true;
                return true;
            }
        }
        hasEnabledTreeCache = false;
        return false;
    }

    public bool CanDispatchFor(Pawn pawn)
    {
        if (pawn == null || !pawn.Spawned || pawn.Map != map)
            return false;
        if (!HasEnabledTree())
            return false;
        int maxCarry = MaxCarryFor(pawn);
        if (maxCarry <= 0)
            return false;
        if (!HasAnyWastepack())
            return false;
        EnsureRebuilt();
        return ShouldDispatchFor(pawn, maxCarry);
    }

    public PoluxWasteStatus GetStatus(Plant tree)
    {
        if (tree == null || tree.Destroyed || !tree.Spawned || tree.Map != map)
            return PoluxWasteStatus.Unavailable;
        if (!PoluxWasteUtility.FeatureAvailable(map))
            return PoluxWasteStatus.Unavailable;

        EnsureRebuilt();

        Building_PoluxRootEnricher terraformer =
            PoluxTerraformerUtility.FindTerraformerAt(map, tree.Position);
        if (terraformer == null || !terraformer.WasteAutomationEnabled)
            return PoluxWasteStatus.Off;
        if (terraformer.WasteRuptureFailed)
            return PoluxWasteStatus.Failed;
        if (claims.ContainsKey(tree.thingIDNumber))
            return PoluxWasteStatus.Delivering;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return PoluxWasteStatus.NoPump;
        if (!TryGetReadiness(tree, props, false, out int polluted, out bool operational) ||
            !operational)
            return PoluxWasteStatus.Blocked;
        if (!HasDeliveryCapacity(props, polluted))
            return PoluxWasteStatus.WaitingForCleanup;
        if (HasOverlappingDelivery(tree))
            return PoluxWasteStatus.WaitingForOverlap;
        if (!HasClearDropCell(tree, props))
            return PoluxWasteStatus.WaitingForCell;
        if (!HasAnyWastepack())
            return PoluxWasteStatus.WaitingForPack;
        return PoluxWasteStatus.Ready;
    }

    public bool IsTreeOperational(Plant tree, bool refresh)
    {
        if (tree == null || tree.Destroyed || !tree.Spawned || tree.Map != map)
            return false;
        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return false;
        return TryGetReadiness(tree, props, refresh, out _, out bool operational) &&
            operational;
    }

    public bool IsTreeReady(Plant tree, bool refresh)
    {
        return RemainingPackCapacity(tree, refresh, out _) > 0;
    }

    public int RemainingPackCapacity(Plant tree, bool refresh, out int pollutedInRadius)
    {
        pollutedInRadius = 0;
        if (tree == null || tree.Destroyed || !tree.Spawned || tree.Map != map)
            return 0;
        if (!PoluxWasteUtility.FeatureAvailable(map))
            return 0;

        Building_PoluxRootEnricher terraformer =
            PoluxTerraformerUtility.FindTerraformerAt(map, tree.Position);
        if (terraformer == null || !terraformer.WasteAutomationEnabled ||
            terraformer.WasteRuptureFailed)
            return 0;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return 0;
        if (!TryGetReadiness(tree, props, refresh, out pollutedInRadius, out bool operational) ||
            !operational)
            return 0;
        return RemainingPackCapacity(props, pollutedInRadius);
    }

    public bool IsTreeUrgent(Plant tree, bool refresh)
    {
        return RemainingPackCapacity(tree, refresh, out int polluted) > 0 &&
            polluted <= PoluxWasteBatchRules.UrgentPollutedCellThreshold;
    }

    // Only an in-flight delivery by another job blocks an overlapping tree.
    // Every pump cleans its own footprint regardless of what neighbouring trees
    // are doing, so a dirty neighbour must not pause the grove. A single pawn
    // carrying a batch of up to 5 packs may visit neighbouring trees one after
    // another sequentially, revalidating each stop on arrival.
    public bool HasOverlappingDelivery(Plant tree, Job ignoreJob = null)
    {
        EnsureRebuilt();
        if (tree == null)
            return false;
        return HasOverlappingClaim(tree, ignoreJob);
    }

    public static int MaxCarryFor(Pawn pawn)
    {
        ThingDef def = PoluxWasteUtility.WastepackDef;
        if (pawn?.carryTracker == null || def == null)
            return 0;
        int space = pawn.carryTracker.MaxStackSpaceEver(def);
        return Math.Min(PoluxWasteBatchRules.MaxBatchSize, Math.Min(space, def.stackLimit));
    }

    public bool TryFindDelivery(Pawn pawn, Plant tree, out Thing pack, out IntVec3 cell)
    {
        pack = null;
        cell = IntVec3.Invalid;
        if (tree == null || pawn == null || !pawn.Spawned || pawn.Map != map)
            return false;

        EnsureRebuilt();

        if (claims.ContainsKey(tree.thingIDNumber))
            return false;
        if (!IsTreeReady(tree, false))
            return false;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return false;

        if (HasOverlappingDelivery(tree))
            return false;

        int maxCarry = MaxCarryFor(pawn);
        if (maxCarry <= 0)
            return false;

        // Cheap short-circuit for the common "no usable wastepacks" state.
        if (!HasAnyWastepack())
            return false;

        // Wait until a full carry batch is ready and available, or until at
        // least one ready tree is getting low on pollution to clean.
        if (!ShouldDispatchFor(pawn, maxCarry))
            return false;

        // Find the pack first so the drop cell can be chosen on the side the
        // hauler approaches from. It also avoids up to 25 reachability checks
        // when the map has no usable wastepack.
        if (!TryFindSource(pawn, out pack, maxCarry))
            return false;

        IntVec3 approach = pack.PositionHeld;
        if (!approach.IsValid)
            approach = pawn.Position;
        if (!TryFindDropCell(pawn, tree, props, approach, out cell))
            return false;

        if (!pawn.CanReserve(tree, 1, -1, null, false))
            return false;
        if (!pawn.CanReserve(pack, 1, -1, null, false))
            return false;
        if (!pawn.CanReserve(cell, 1, -1, null, false))
            return false;
        return true;
    }

    // Plans a delivery batch of up to 5 wastepacks starting with seedTree,
    // spreading across nearby ready trees first and then topping up trees with
    // additional buffer capacity so haulers carry full batches instead of
    // running back and forth one pack at a time.
    public bool TryFindBatchDelivery(
        Pawn pawn,
        Plant seedTree,
        out Thing pack,
        List<PoluxWasteStop> stops)
    {
        pack = null;
        stops.Clear();

        Plant chosenSeed;
        if (!TryFindPrimedSeedDelivery(pawn, seedTree, out pack, out IntVec3 seedCell, out chosenSeed))
            return false;
        seedTree = chosenSeed;

        int maxCarry = MaxCarryFor(pawn);
        int availablePacks = CountAvailablePacksNear(pawn, pack, maxCarry);
        int maxStops = PoluxWasteBatchRules.ComputeBatchCapacity(maxCarry, availablePacks);
        if (maxStops <= 0)
            return false;

        List<PoluxWasteStop> selected = new List<PoluxWasteStop>(maxStops)
        {
            new PoluxWasteStop(seedTree, seedCell)
        };

        if (maxStops > 1)
        {
            HashSet<int> usedTreeIds = new HashSet<int> { seedTree.thingIDNumber };
            HashSet<IntVec3> usedCells = new HashSet<IntVec3> { seedCell };
            Dictionary<int, int> remainingCapacity = new Dictionary<int, int>();
            int seedCap = RemainingPackCapacity(seedTree, false, out _);
            if (seedCap > 1)
                remainingCapacity[seedTree.thingIDNumber] = seedCap - 1;

            List<Plant> candidates = new List<Plant>();

            foreach (Plant other in owner.LiveTrees())
            {
                if (other == null || usedTreeIds.Contains(other.thingIDNumber))
                    continue;
                if (claims.ContainsKey(other.thingIDNumber))
                    continue;
                int otherCap = RemainingPackCapacity(other, false, out _);
                if (otherCap <= 0)
                    continue;
                if (HasOverlappingDelivery(other))
                    continue;
                if (!pawn.CanReserve(other, 1, -1, null, false))
                    continue;
                candidates.Add(other);
                if (otherCap > 1)
                    remainingCapacity[other.thingIDNumber] = otherCap;
            }

            // Pass 1: spread across distinct ready trees, preferring urgent
            // (clean / nearly clean) trees first and nearest neighbors next.
            IntVec3 anchor = seedTree.Position;
            while (selected.Count < maxStops && candidates.Count > 0)
            {
                int bestIndex = -1;
                bool bestPrimed = false;
                bool bestUrgent = false;
                int bestDistSq = int.MaxValue;
                for (int i = 0; i < candidates.Count; i++)
                {
                    bool primed = PoluxTeamworkService.IsPrimedForDelivery(candidates[i]);
                    bool urgent = IsTreeUrgent(candidates[i], false);
                    int distSq = candidates[i].Position.DistanceToSquared(anchor);
                    if (bestIndex < 0 ||
                        (primed && !bestPrimed) ||
                        (primed == bestPrimed &&
                         (urgent && !bestUrgent ||
                          urgent == bestUrgent && (distSq < bestDistSq ||
                           distSq == bestDistSq && candidates[i].thingIDNumber <
                            candidates[bestIndex].thingIDNumber))))
                    {
                        bestPrimed = primed;
                        bestUrgent = urgent;
                        bestDistSq = distSq;
                        bestIndex = i;
                    }
                }

                if (bestIndex < 0)
                    break;

                Plant nextTree = candidates[bestIndex];
                candidates.RemoveAt(bestIndex);

                CompProperties_PollutionPump nextProps = PoluxWasteUtility.PumpProps(nextTree);
                if (nextProps == null)
                    continue;

                if (!TryFindDropCell(pawn, nextTree, nextProps, anchor, out IntVec3 nextCell, usedCells))
                    continue;

                selected.Add(new PoluxWasteStop(nextTree, nextCell));
                usedTreeIds.Add(nextTree.thingIDNumber);
                usedCells.Add(nextCell);
                if (remainingCapacity.TryGetValue(nextTree.thingIDNumber, out int cap))
                    remainingCapacity[nextTree.thingIDNumber] = cap - 1;
                anchor = nextTree.Position;
            }

            // Pass 2: if the hauler still has room in their batch, top up
            // already-selected trees that have remaining buffer capacity (e.g.
            // a clean tree can take 2 packs in one trip).
            if (selected.Count < maxStops && remainingCapacity.Count > 0)
            {
                int initialCount = selected.Count;
                for (int i = 0; i < initialCount && selected.Count < maxStops; i++)
                {
                    Plant tree = selected[i].Tree;
                    if (!remainingCapacity.TryGetValue(tree.thingIDNumber, out int extra) ||
                        extra <= 0)
                        continue;

                    CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
                    if (props == null)
                        continue;

                    IntVec3 firstCell = selected[i].Cell;
                    while (extra > 0 && selected.Count < maxStops)
                    {
                        if (!TryFindDropCell(
                                pawn,
                                tree,
                                props,
                                firstCell,
                                out IntVec3 extraCell,
                                usedCells,
                                preferFarFromApproach: true))
                            break;

                        selected.Add(new PoluxWasteStop(tree, extraCell));
                        usedCells.Add(extraCell);
                        extra--;
                    }
                    remainingCapacity[tree.thingIDNumber] = extra;
                }
            }
        }

        if (selected.Count <= 1)
        {
            stops.AddRange(selected);
            return true;
        }

        IntVec3 start = pack.PositionHeld;
        if (!start.IsValid)
            start = pawn.Position;

        List<PoluxRoutePoint> routePoints = new List<PoluxRoutePoint>(selected.Count);
        for (int i = 0; i < selected.Count; i++)
            routePoints.Add(new PoluxRoutePoint(
                i, selected[i].Cell.x, selected[i].Cell.z,
                PoluxTeamworkService.IsPrimedForDelivery(selected[i].Tree)));

        List<int> order = PoluxWasteBatchRules.OrderRoute(start.x, start.z, routePoints);
        for (int i = 0; i < order.Count; i++)
            stops.Add(selected[order[i]]);
        return stops.Count > 0;
    }

    private bool TryFindPrimedSeedDelivery(
        Pawn pawn, Plant originalSeed, out Thing pack, out IntVec3 cell, out Plant chosen)
    {
        pack = null;
        cell = IntVec3.Invalid;
        chosen = originalSeed;
        if (pawn == null || !pawn.Spawned || pawn.Map != map)
            return false;
        List<Plant> primed = new List<Plant>();
        foreach (Plant tree in owner.LiveTrees())
        {
            if (tree != null && PoluxTeamworkService.IsPrimedForDelivery(tree))
                primed.Add(tree);
        }
        IntVec3 origin = pawn.Position;
        primed.Sort((a, b) =>
        {
            int compare = a.Position.DistanceToSquared(origin).CompareTo(
                b.Position.DistanceToSquared(origin));
            return compare != 0 ? compare : a.thingIDNumber.CompareTo(b.thingIDNumber);
        });
        for (int i = 0; i < primed.Count; i++)
        {
            Plant candidate = primed[i];
            if (TryFindDelivery(pawn, candidate, out pack, out cell))
            {
                chosen = candidate;
                return true;
            }
        }
        return TryFindDelivery(pawn, originalSeed, out pack, out cell);
    }

    public PoluxWasteClaim TryClaim(
        Plant tree,
        Pawn pawn,
        Job job,
        Thing pack,
        IntVec3 cell,
        bool allowSameJob = false)
    {
        if (tree == null || pawn == null || job == null)
            return null;

        EnsureRebuilt();

        int id = tree.thingIDNumber;
        if (claims.TryGetValue(id, out PoluxWasteClaim existing))
        {
            if (existing.Job != job || existing.JobLoadId != job.loadID)
                return null;
            CompProperties_PollutionPump existingProps = PoluxWasteUtility.PumpProps(tree);
            if (existingProps == null ||
                !PoluxWasteUtility.IsCellClearForDrop(map, cell) ||
                !PoluxWasteUtility.HasCleanDissolutionPocket(map, tree, existingProps, cell) ||
                !pawn.CanReserve(cell, 1, -1, null, false))
                return null;
            return existing;
        }

        if (!IsTreeReady(tree, true))
            return null;
        if (HasOverlappingDelivery(tree, allowSameJob ? job : null))
            return null;
        if (IsCellClaimed(cell) || IsPackClaimed(pack, allowSameJob ? job : null))
            return null;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return null;
        if (!PoluxWasteUtility.IsCellClearForDrop(map, cell))
            return null;
        if (!PoluxWasteUtility.HasCleanDissolutionPocket(map, tree, props, cell))
            return null;
        if (pack == null || pack.Destroyed || !pack.SpawnedOrAnyParentSpawned ||
            pack.stackCount <= 0)
            return null;
        if (pack.Spawned && pack.Position == cell)
            return null;

        if (!pawn.CanReserve(tree, 1, -1, null, false))
            return null;
        if (!pawn.CanReserve(pack, 1, -1, null, false))
            return null;
        if (!pawn.CanReserve(cell, 1, -1, null, false))
            return null;

        PoluxWasteClaim claim = new PoluxWasteClaim
        {
            Tree = tree,
            Pawn = pawn,
            Job = job,
            JobLoadId = job.loadID,
            Pack = pack,
            Cell = cell,
            Delivered = false,
            PumpRadius = props.radius
        };
        claims[id] = claim;
        sourceCacheTick = -1;
        batchCacheTick = -1;
        return claim;
    }

    public bool TryClaimBatch(
        Pawn pawn,
        Job job,
        Thing pack,
        IReadOnlyList<PoluxWasteStop> requested,
        List<PoluxWasteStop> claimed)
    {
        claimed.Clear();
        if (pawn == null || job == null || pack == null || requested == null)
            return false;

        for (int i = 0; i < requested.Count; i++)
        {
            PoluxWasteStop stop = requested[i];
            if (TryClaim(stop.Tree, pawn, job, pack, stop.Cell, allowSameJob: true) != null)
                claimed.Add(stop);
        }

        return claimed.Count > 0;
    }

    public PoluxWasteClaim GetClaimForTree(Plant tree, Pawn pawn, Job job)
    {
        if (tree == null || pawn == null || job == null)
            return null;
        if (!claims.TryGetValue(tree.thingIDNumber, out PoluxWasteClaim claim))
            return null;
        return IsClaimActive(claim, pawn, job) ? claim : null;
    }

    // Used when a pre-selected drop cell for a queued stop became blocked or
    // polluted while the pawn was servicing an earlier tree in the same batch.
    public bool TryFindReplacementDropCell(
        Pawn pawn,
        Plant tree,
        Job job,
        IntVec3 approach,
        out IntVec3 cell)
    {
        cell = IntVec3.Invalid;
        if (pawn == null || tree == null || job == null)
            return false;
        if (!IsTreeReady(tree, true))
            return false;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return false;

        return TryFindDropCell(pawn, tree, props, approach, out cell);
    }

    // Used when a save is loaded in the middle of a delivery. The job's targets
    // already point at the current stop and any remaining queued stops;
    // re-claim them without making the loaded pawn redo the pickup.
    public bool RebuildClaimsForJob(Pawn pawn, Job job)
    {
        if (pawn == null || job == null)
            return false;

        EnsureRebuilt();

        Thing pack = job.targetA.Thing;
        if (pack == null || pack.Destroyed)
            return false;

        bool any = false;
        Plant currentTree = job.targetC.Thing as Plant;
        IntVec3 currentCell = job.targetB.Cell;
        if (TryRebuildSingleStop(pawn, job, pack, currentTree, currentCell))
            any = true;

        List<LocalTargetInfo> queueTrees = job.targetQueueA;
        List<LocalTargetInfo> queueCells = job.targetQueueB;
        if (queueTrees != null && queueCells != null)
        {
            int count = Math.Min(queueTrees.Count, queueCells.Count);
            for (int i = 0; i < count; i++)
            {
                Plant queuedTree = queueTrees[i].Thing as Plant;
                IntVec3 queuedCell = queueCells[i].Cell;
                if (TryRebuildSingleStop(pawn, job, pack, queuedTree, queuedCell))
                    any = true;
            }
        }

        return any;
    }

    private bool TryRebuildSingleStop(
        Pawn pawn,
        Job job,
        Thing pack,
        Plant tree,
        IntVec3 cell)
    {
        if (tree == null || !cell.IsValid)
            return false;

        int id = tree.thingIDNumber;
        if (claims.TryGetValue(id, out PoluxWasteClaim existing))
            return existing.Job == job && existing.JobLoadId == job.loadID;

        if (IsCellClaimed(cell) || IsPackClaimed(pack, job))
            return false;
        if (HasOverlappingClaim(tree, job))
            return false;

        claims[id] = new PoluxWasteClaim
        {
            Tree = tree,
            Pawn = pawn,
            Job = job,
            JobLoadId = job.loadID,
            Pack = pack,
            Cell = cell,
            Delivered = pack.Spawned && pack.Position == cell &&
                pawn.carryTracker.CarriedThing != pack,
            PumpRadius = PoluxWasteUtility.PumpProps(tree)?.radius ?? 0f
        };
        sourceCacheTick = -1;
        return true;
    }

    public bool IsClaimActive(PoluxWasteClaim claim, Pawn pawn, Job job)
    {
        if (claim == null || pawn == null || job == null)
            return false;
        if (claim.Pawn != pawn || claim.Job != job || claim.JobLoadId != job.loadID)
            return false;
        if (claim.Tree == null ||
            !claims.TryGetValue(claim.Tree.thingIDNumber, out PoluxWasteClaim current) ||
            current != claim)
            return false;
        return IsLiveJob(claim);
    }

    public void EndClaim(PoluxWasteClaim claim, bool success, bool pollutionIncreased)
    {
        if (claim == null)
            return;

        RemoveClaim(claim);
        batchCacheTick = -1;

        if (!success || claim.Tree == null || claim.Tree.Destroyed)
            return;

        Building_PoluxRootEnricher terraformer =
            PoluxTerraformerUtility.FindTerraformerAt(map, claim.Tree.Position);
        terraformer?.NotifyRupture(pollutionIncreased);
        readiness.Remove(claim.Tree.thingIDNumber);
        sourceCacheTick = -1;
    }

    // Records a completed rupture when the same job has another queued stop on
    // the same tree, keeping the claim active for the follow-up delivery.
    public void NotifyRuptureKeepClaim(
        PoluxWasteClaim claim,
        bool pollutionIncreased,
        Thing carried)
    {
        if (claim == null || claim.Tree == null || claim.Tree.Destroyed)
            return;

        Building_PoluxRootEnricher terraformer =
            PoluxTerraformerUtility.FindTerraformerAt(map, claim.Tree.Position);
        terraformer?.NotifyRupture(pollutionIncreased);
        readiness.Remove(claim.Tree.thingIDNumber);
        claim.Pack = carried;
        claim.Delivered = false;
        sourceCacheTick = -1;
        batchCacheTick = -1;
    }

    public void EndAllClaimsForJob(Job job)
    {
        if (job == null || claims.Count == 0)
            return;

        List<PoluxWasteClaim> owned = null;
        foreach (PoluxWasteClaim claim in claims.Values)
        {
            if (claim.Job == job && claim.JobLoadId == job.loadID)
            {
                owned ??= new List<PoluxWasteClaim>();
                owned.Add(claim);
            }
        }

        if (owned == null)
            return;
        for (int i = 0; i < owned.Count; i++)
            RemoveClaim(owned[i]);
        sourceCacheTick = -1;
        batchCacheTick = -1;
    }

    // Returns how many wastepacks are available from seedPack plus other valid
    // source stacks within GatherSourceRadius, capped at maxNeeded.
    public int CountAvailablePacksNear(Pawn pawn, Thing seedPack, int maxNeeded)
    {
        if (seedPack == null || seedPack.Destroyed || seedPack.stackCount <= 0 || maxNeeded <= 0)
            return 0;

        int total = seedPack.stackCount;
        if (total >= maxNeeded)
            return maxNeeded;

        ThingDef def = PoluxWasteUtility.WastepackDef;
        if (def == null || pawn == null)
            return total;

        IntVec3 origin = seedPack.PositionHeld;
        if (!origin.IsValid)
            origin = pawn.Position;
        float maxDistSq = GatherSourceRadius * GatherSourceRadius;

        List<Thing> packs = map.listerThings.ThingsOfDef(def);
        for (int i = 0; i < packs.Count; i++)
        {
            Thing candidate = packs[i];
            if (candidate == seedPack || !IsCheapValidSource(pawn, candidate))
                continue;
            IntVec3 pos = candidate.PositionHeld;
            if (!pos.IsValid || pos.DistanceToSquared(origin) > maxDistSq)
                continue;
            if (!IsValidSource(pawn, candidate))
                continue;
            total += candidate.stackCount;
            if (total >= maxNeeded)
                return maxNeeded;
        }

        return total;
    }

    // Finds the nearest additional valid wastepack stack within GatherSourceRadius
    // so a hauler picking up partial or single stacks can fill their hands up to
    // the planned batch size before walking to the Polux grove.
    public bool TryFindAdditionalSource(
        Pawn pawn,
        Thing excludeCarried,
        IntVec3 origin,
        out Thing nextPack)
    {
        nextPack = null;
        ThingDef def = PoluxWasteUtility.WastepackDef;
        if (pawn == null || def == null || !origin.IsValid)
            return false;

        List<Thing> packs = map.listerThings.ThingsOfDef(def);
        sourceCandidates.Clear();
        float maxDistSq = GatherSourceRadius * GatherSourceRadius;

        for (int i = 0; i < packs.Count; i++)
        {
            Thing candidate = packs[i];
            if (candidate == excludeCarried || !IsCheapValidSource(pawn, candidate))
                continue;
            IntVec3 pos = candidate.PositionHeld;
            if (!pos.IsValid || pos.DistanceToSquared(origin) > maxDistSq)
                continue;
            sourceCandidates.Add(candidate);
        }

        if (sourceCandidates.Count == 0)
            return false;

        nextPack = GenClosest.ClosestThingReachable(
            origin,
            map,
            ThingRequest.ForDef(def),
            PathEndMode.ClosestTouch,
            TraverseParms.For(pawn, pawn.NormalMaxDanger()),
            GatherSourceRadius,
            validator: t => t != excludeCarried && IsValidSource(pawn, t),
            customGlobalSearchSet: sourceCandidates,
            forceAllowGlobalSearch: true,
            lookInHaulSources: true);
        return nextPack != null;
    }

    private bool ShouldDispatchFor(Pawn pawn, int maxCarry)
    {
        int now = Now;
        if (batchCacheTick == now && batchCachePawn == pawn)
            return batchCacheReady;

        int totalDemand = 0;
        bool hasUrgentTree = false;

        foreach (Plant tree in owner.LiveTrees())
        {
            if (tree == null || claims.ContainsKey(tree.thingIDNumber))
                continue;
            if (HasOverlappingDelivery(tree))
                continue;
            int cap = RemainingPackCapacity(tree, false, out int polluted);
            if (cap <= 0)
                continue;
            totalDemand += cap;
            if (polluted <= PoluxWasteBatchRules.UrgentPollutedCellThreshold)
                hasUrgentTree = true;
            if (hasUrgentTree && totalDemand >= maxCarry)
                break;
        }

        int availablePacks = 0;
        if (totalDemand > 0)
        {
            ThingDef def = PoluxWasteUtility.WastepackDef;
            if (def != null)
            {
                List<Thing> packs = map.listerThings.ThingsOfDef(def);
                for (int i = 0; i < packs.Count; i++)
                {
                    Thing candidate = packs[i];
                    if (!IsCheapValidSource(pawn, candidate))
                        continue;
                    availablePacks += candidate.stackCount;
                    if (availablePacks >= maxCarry)
                        break;
                }
            }
        }

        int effectiveBatch = Math.Min(totalDemand, availablePacks);
        bool ready = PoluxWasteBatchRules.ShouldDispatchBatch(
            effectiveBatch, maxCarry, hasUrgentTree);

        batchCachePawn = pawn;
        batchCacheTick = now;
        batchCacheReady = ready;
        return ready;
    }

    private bool TryGetReadiness(
        Plant tree,
        CompProperties_PollutionPump props,
        bool refresh,
        out int pollutedInRadius,
        out bool operational)
    {
        pollutedInRadius = 0;
        operational = false;
        if (map.pollutionGrid == null)
            return false;

        int id = tree.thingIDNumber;
        int pollution = map.pollutionGrid.TotalPollution;
        int now = Now;

        if (!refresh &&
            readiness.TryGetValue(id, out Readiness cached) &&
            cached.pollution == pollution &&
            cached.radius == props.radius &&
            now - cached.tick < 60)
        {
            pollutedInRadius = cached.pollutedInRadius;
            operational = cached.operational;
            return true;
        }

        pollutedInRadius = PoluxWasteUtility.PollutedCellsInRadius(map, tree, props);
        operational = PoluxWasteUtility.IsOperational(map, tree, props);
        readiness[id] = new Readiness
        {
            tick = now,
            pollution = pollution,
            radius = props.radius,
            pollutedInRadius = pollutedInRadius,
            operational = operational
        };
        return true;
    }

    private static int RemainingPackCapacity(
        CompProperties_PollutionPump props, int pollutedCells)
    {
        int cells = PoluxWasteUtility.CellsPerDissolution;
        if (props == null || cells <= 0 || props.radius <= 0f)
            return 0;

        int footprint = GenRadial.NumCellsInRadius(props.radius);
        return PoluxWasteBatchRules.RemainingPackCapacity(
            pollutedCells, cells, DeliveryBufferPacks, footprint);
    }

    private static bool HasDeliveryCapacity(
        CompProperties_PollutionPump props, int pollutedCells)
    {
        return RemainingPackCapacity(props, pollutedCells) > 0;
    }

    private bool TryFindDropCell(
        Pawn pawn,
        Plant tree,
        CompProperties_PollutionPump props,
        IntVec3 approach,
        out IntVec3 cell,
        HashSet<IntVec3> excludedCells = null,
        bool preferFarFromApproach = false)
    {
        cell = IntVec3.Invalid;
        float maxDistance = PoluxWasteUtility.MaxDropDistance(props);
        if (maxDistance <= 0f)
            return false;

        IntVec3 origin = tree.Position;
        int count = GenRadial.NumCellsInRadius(maxDistance);
        dropCells.Clear();

        for (int i = 0; i < count; i++)
        {
            IntVec3 candidate = origin + GenRadial.RadialPattern[i];
            if (candidate == origin || !candidate.InBounds(map))
                continue;
            if (excludedCells != null && excludedCells.Contains(candidate))
                continue;
            if (!PoluxWasteUtility.IsCellClearForDrop(map, candidate))
                continue;
            if (!candidate.InAllowedArea(pawn) || candidate.IsForbidden(pawn))
                continue;
            if (!PoluxWasteUtility.HasCleanDissolutionPocket(map, tree, props, candidate))
                continue;
            if (IsCellClaimed(candidate))
                continue;
            dropCells.Add(candidate);
        }

        if (dropCells.Count == 0)
            return false;

        // Try the cells nearest the approach point first so the hauler does not
        // walk around the tree. When picking an additional drop cell for the
        // same tree, prefer cells on the opposite side so dissolution pockets
        // do not interfere with each other.
        dropCellComparer.Approach = approach;
        dropCellComparer.Origin = origin;
        dropCellComparer.PreferFarFromApproach = preferFarFromApproach;
        dropCells.Sort(dropCellComparer);

        for (int i = 0; i < dropCells.Count; i++)
        {
            IntVec3 candidate = dropCells[i];
            if (!pawn.CanReach(candidate, PathEndMode.OnCell, pawn.NormalMaxDanger()))
                continue;
            if (!pawn.CanReserve(candidate, 1, -1, null, false))
                continue;
            cell = candidate;
            return true;
        }
        return false;
    }

    private bool TryFindSource(Pawn pawn, out Thing pack, int desiredBatch)
    {
        pack = null;
        int now = Now;
        if (sourceCacheTick == now && sourceCachePawn == pawn && sourceCacheBatch == desiredBatch)
        {
            pack = sourceCacheThing;
            return sourceCacheFound;
        }

        ThingDef def = PoluxWasteUtility.WastepackDef;
        if (def == null)
        {
            StoreSourceCache(pawn, now, desiredBatch, null);
            return false;
        }

        List<Thing> packs = map.listerThings.ThingsOfDef(def);
        sourceCandidates.Clear();

        for (int i = 0; i < packs.Count; i++)
        {
            Thing candidate = packs[i];
            if (IsCheapValidSource(pawn, candidate))
                sourceCandidates.Add(candidate);
        }

        if (sourceCandidates.Count > 0)
            pack = FindBestFromCandidates(pawn, def, sourceCandidates, desiredBatch);

        StoreSourceCache(pawn, now, desiredBatch, pack);
        return pack != null;
    }

    private Thing FindBestFromCandidates(
        Pawn pawn,
        ThingDef def,
        List<Thing> candidates,
        int desiredBatch)
    {
        int maxStack = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].stackCount > maxStack)
                maxStack = candidates[i].stackCount;
        }

        int preferredMin = PoluxWasteBatchRules.PreferredMinimumStack(maxStack, desiredBatch);
        if (preferredMin > 1)
        {
            Thing fullStack = GenClosest.ClosestThingReachable(
                pawn.Position,
                map,
                ThingRequest.ForDef(def),
                PathEndMode.ClosestTouch,
                TraverseParms.For(pawn, pawn.NormalMaxDanger()),
                9999f,
                validator: t => t.stackCount >= preferredMin && IsValidSource(pawn, t),
                customGlobalSearchSet: candidates,
                forceAllowGlobalSearch: true,
                lookInHaulSources: true);
            if (fullStack != null)
                return fullStack;
        }

        return GenClosest.ClosestThingReachable(
            pawn.Position,
            map,
            ThingRequest.ForDef(def),
            PathEndMode.ClosestTouch,
            TraverseParms.For(pawn, pawn.NormalMaxDanger()),
            9999f,
            validator: t => IsValidSource(pawn, t),
            customGlobalSearchSet: candidates,
            forceAllowGlobalSearch: true,
            lookInHaulSources: true);
    }

    private void StoreSourceCache(Pawn pawn, int tick, int batch, Thing pack)
    {
        sourceCachePawn = pawn;
        sourceCacheTick = tick;
        sourceCacheBatch = batch;
        sourceCacheThing = pack;
        sourceCacheFound = pack != null;
    }

    private bool IsCheapValidSource(Pawn pawn, Thing thing)
    {
        if (thing == null || thing.Destroyed ||
            thing.def != PoluxWasteUtility.WastepackDef)
            return false;
        if (thing.stackCount <= 0 || thing.IsForbidden(pawn))
            return false;
        if (IsPackClaimed(thing))
            return false;

        if (!thing.Spawned)
        {
            CompDissolution dissolution = thing.TryGetComp<CompDissolution>();
            if (dissolution == null || dissolution.InAtomizer)
                return false;
        }

        if (map.physicalInteractionReservationManager.IsReserved(thing) &&
            !map.physicalInteractionReservationManager.IsReservedBy(pawn, thing))
            return false;

        return thing.SpawnedParentOrMe != null;
    }

    private bool IsValidSource(Pawn pawn, Thing thing)
    {
        if (!IsCheapValidSource(pawn, thing))
            return false;

        Thing reachable = thing.SpawnedParentOrMe;
        if (reachable == null || !pawn.CanReach(
                reachable,
                PathEndMode.ClosestTouch,
                pawn.NormalMaxDanger()))
            return false;

        return pawn.CanReserve(thing, 1, -1, null, false);
    }

    private bool IsPackClaimed(Thing pack, Job ignoreJob = null)
    {
        if (claims.Count == 0)
            return false;
        foreach (PoluxWasteClaim claim in claims.Values)
        {
            if (ignoreJob != null && claim.Job == ignoreJob && claim.JobLoadId == ignoreJob.loadID)
                continue;
            if (claim.Pack == pack)
                return true;
        }
        return false;
    }

    private bool IsCellClaimed(IntVec3 cell)
    {
        if (claims.Count == 0)
            return false;
        foreach (PoluxWasteClaim claim in claims.Values)
        {
            if (claim.Cell == cell)
                return true;
        }
        return false;
    }

    private bool HasOverlappingClaim(Plant tree, Job ignoreJob = null)
    {
        if (claims.Count == 0)
            return false;
        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return false;

        IntVec3 treePos = tree.Position;
        float treeRadius = props.radius;
        foreach (PoluxWasteClaim claim in claims.Values)
        {
            if (ignoreJob != null && claim.Job == ignoreJob && claim.JobLoadId == ignoreJob.loadID)
                continue;
            Plant other = claim.Tree;
            if (other == null || other == tree)
                continue;
            float otherRadius = claim.PumpRadius;
            if (otherRadius <= 0f)
                continue;
            float combined = treeRadius + otherRadius;
            if (treePos.DistanceToSquared(other.Position) <= combined * combined)
                return true;
        }
        return false;
    }

    private bool HasClearDropCell(Plant tree, CompProperties_PollutionPump props)
    {
        float maxDistance = PoluxWasteUtility.MaxDropDistance(props);
        if (maxDistance <= 0f)
            return false;

        IntVec3 origin = tree.Position;
        int count = GenRadial.NumCellsInRadius(maxDistance);
        for (int i = 0; i < count; i++)
        {
            IntVec3 candidate = origin + GenRadial.RadialPattern[i];
            if (candidate == origin || !candidate.InBounds(map))
                continue;
            if (PoluxWasteUtility.IsCellClearForDrop(map, candidate) &&
                PoluxWasteUtility.HasCleanDissolutionPocket(map, tree, props, candidate))
                return true;
        }
        return false;
    }

    private const int AnyWastepackCacheTicks = 15;

    private bool HasAnyWastepack()
    {
        int now = Now;
        if (anyWastepackTick >= 0 && now >= anyWastepackTick && now - anyWastepackTick < AnyWastepackCacheTicks)
            return anyWastepack;

        anyWastepackTick = now;
        anyWastepack = false;
        ThingDef def = PoluxWasteUtility.WastepackDef;
        if (def == null)
            return false;

        List<Thing> packs = map.listerThings.ThingsOfDef(def);
        for (int i = 0; i < packs.Count; i++)
        {
            Thing pack = packs[i];
            if (pack == null || pack.Destroyed || pack.stackCount <= 0)
                continue;
            if (!pack.Spawned)
            {
                CompDissolution dissolution = pack.TryGetComp<CompDissolution>();
                if (dissolution == null || dissolution.InAtomizer)
                    continue;
            }

            anyWastepack = true;
            return true;
        }

        return false;
    }

    private bool IsLiveJob(PoluxWasteClaim claim)
    {
        Pawn pawn = claim?.Pawn;
        if (pawn == null || pawn.Destroyed || pawn.Map != map)
            return false;
        Job current = pawn.CurJob;
        return current != null && current == claim.Job &&
            current.loadID == claim.JobLoadId;
    }

    private void RemoveClaim(PoluxWasteClaim claim)
    {
        if (claim?.Tree == null)
            return;
        if (claims.TryGetValue(claim.Tree.thingIDNumber, out PoluxWasteClaim current) &&
            current == claim)
        {
            claims.Remove(claim.Tree.thingIDNumber);
        }
    }

    private void ReconcileClaims()
    {
        if (claims.Count == 0)
            return;

        List<PoluxWasteClaim> stale = null;
        foreach (PoluxWasteClaim claim in claims.Values)
        {
            if (claim.Tree == null || claim.Tree.Destroyed || !claim.Tree.Spawned ||
                !IsLiveJob(claim))
            {
                stale ??= new List<PoluxWasteClaim>();
                stale.Add(claim);
            }
        }

        if (stale == null)
            return;
        for (int i = 0; i < stale.Count; i++)
            RemoveClaim(stale[i]);
    }

    private void EnsureRebuilt()
    {
        if (claimsRebuilt)
            return;
        claimsRebuilt = true;
        // Do not clear existing claims: a driver may have rebuilt its own claims
        // before this component's FinalizeInit ran. Only add missing jobs.

        foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
        {
            Job job = pawn.CurJob;
            if (job == null || job.def != PoluxWasteUtility.DeliveryJobDef)
                continue;

            Thing pack = job.targetA.Thing;
            if (pack == null || pack.Destroyed)
                continue;

            TryRebuildSingleStop(pawn, job, pack, job.targetC.Thing as Plant, job.targetB.Cell);

            List<LocalTargetInfo> queueTrees = job.targetQueueA;
            List<LocalTargetInfo> queueCells = job.targetQueueB;
            if (queueTrees != null && queueCells != null)
            {
                int count = Math.Min(queueTrees.Count, queueCells.Count);
                for (int i = 0; i < count; i++)
                {
                    TryRebuildSingleStop(
                        pawn,
                        job,
                        pack,
                        queueTrees[i].Thing as Plant,
                        queueCells[i].Cell);
                }
            }
        }
    }
}
