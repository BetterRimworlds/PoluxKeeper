using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

public sealed class PoluxWasteClaim
{
    public Plant Tree;
    public Pawn Pawn;
    public Job Job;
    public int JobLoadId;
    public Thing Pack;
    public IntVec3 Cell;
    public bool Delivered;
}

// Map-level owner for in-flight deliveries. The per-tree opt-in flag lives on
// CompPoluxTree; this class only keeps transient claims and a short-lived
// readiness cache. Claims are rebuilt from live jobs after a load.
public sealed class PoluxWasteCoordinator
{
    private struct Readiness
    {
        public int tick;
        public int pollution;
        public float radius;
        public bool clean;
        public bool operational;
    }

    private readonly PoluxTreeMapComponent owner;
    private readonly Map map;
    private readonly Dictionary<int, PoluxWasteClaim> claims =
        new Dictionary<int, PoluxWasteClaim>();
    private readonly Dictionary<int, Readiness> readiness =
        new Dictionary<int, Readiness>();
    private bool claimsRebuilt;
    private int anyWastepackTick = -1;
    private bool anyWastepack;
    private Pawn sourceCachePawn;
    private int sourceCacheTick = -1;
    private Thing sourceCacheThing;
    private bool sourceCacheFound;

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
        sourceCachePawn = null;
        sourceCacheTick = -1;
        sourceCacheThing = null;
        sourceCacheFound = false;
    }

    public void NotifyTreeAdded(Plant tree)
    {
        if (tree != null)
            readiness.Remove(tree.thingIDNumber);
    }

    public void NotifyTreeRemoved(Plant tree)
    {
        if (tree == null)
            return;
        readiness.Remove(tree.thingIDNumber);
        if (claims.TryGetValue(tree.thingIDNumber, out PoluxWasteClaim claim))
            RemoveClaim(claim);
    }

    public void NotifyAutomationChanged(Plant tree)
    {
        if (tree == null)
            return;
        readiness.Remove(tree.thingIDNumber);
        if (!claims.TryGetValue(tree.thingIDNumber, out PoluxWasteClaim claim))
            return;

        CompPoluxTree comp = tree.GetComp<CompPoluxTree>();
        if (comp != null && !comp.WasteAutomationEnabled && !IsLiveJob(claim))
            RemoveClaim(claim);
    }

    public void Tick()
    {
        EnsureRebuilt();
        ReconcileClaims();
    }

    public bool HasEnabledTree()
    {
        foreach (Plant tree in owner.LiveTrees())
        {
            CompPoluxTree comp = tree.GetComp<CompPoluxTree>();
            if (comp != null && comp.WasteAutomationEnabled)
                return true;
        }
        return false;
    }

    public PoluxWasteStatus GetStatus(Plant tree)
    {
        if (tree == null || tree.Destroyed || !tree.Spawned || tree.Map != map)
            return PoluxWasteStatus.Unavailable;
        if (!PoluxWasteUtility.FeatureAvailable(map))
            return PoluxWasteStatus.Unavailable;

        EnsureRebuilt();

        CompPoluxTree comp = tree.GetComp<CompPoluxTree>();
        if (comp == null || !comp.WasteAutomationEnabled)
            return PoluxWasteStatus.Off;
        if (comp.WasteRuptureFailed)
            return PoluxWasteStatus.Failed;
        if (claims.ContainsKey(tree.thingIDNumber))
            return PoluxWasteStatus.Delivering;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return PoluxWasteStatus.NoPump;
        if (!TryGetReadiness(tree, props, false, out bool clean, out bool operational) ||
            !operational)
            return PoluxWasteStatus.Blocked;
        if (!clean)
            return PoluxWasteStatus.WaitingForCleanup;
        if (Now < comp.WasteNextDeliveryTick)
            return PoluxWasteStatus.CoolingDown;
        if (HasOverlappingActiveCycle(tree))
            return PoluxWasteStatus.WaitingForOverlap;
        if (!HasClearAdjacentCell(tree, props))
            return PoluxWasteStatus.WaitingForCell;
        if (!HasAnyWastepack())
            return PoluxWasteStatus.WaitingForPack;
        return PoluxWasteStatus.Ready;
    }

    public bool IsTreeCleanAndOperational(Plant tree, bool refresh)
    {
        if (tree == null || tree.Destroyed || !tree.Spawned || tree.Map != map)
            return false;
        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return false;
        return TryGetReadiness(tree, props, refresh, out bool clean, out bool operational) &&
            clean && operational;
    }

    public bool IsTreeReady(Plant tree, bool refresh)
    {
        if (tree == null || tree.Destroyed || !tree.Spawned || tree.Map != map)
            return false;
        if (!PoluxWasteUtility.FeatureAvailable(map))
            return false;

        CompPoluxTree comp = tree.GetComp<CompPoluxTree>();
        if (comp == null || !comp.WasteAutomationEnabled || comp.WasteRuptureFailed)
            return false;
        if (Now < comp.WasteNextDeliveryTick)
            return false;

        return IsTreeCleanAndOperational(tree, refresh);
    }

    // A tree that is dirty or delivering is inside a cycle. Overlapping trees
    // wait for it to finish cleaning before starting their own cycle. A blocked
    // tree cannot make progress and is not treated as an active cycle.
    public bool HasOverlappingActiveCycle(Plant tree)
    {
        EnsureRebuilt();

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return false;

        foreach (Plant other in owner.LiveTrees())
        {
            if (other == tree)
                continue;
            CompProperties_PollutionPump otherProps = PoluxWasteUtility.PumpProps(other);
            if (otherProps == null)
                continue;
            if (tree.Position.DistanceTo(other.Position) > props.radius + otherProps.radius)
                continue;

            CompPoluxTree comp = other.GetComp<CompPoluxTree>();
            if (comp == null || !comp.WasteAutomationEnabled)
                continue;

            if (!TryGetReadiness(other, otherProps, false, out bool clean, out bool operational) ||
                !operational)
                continue;

            if (claims.ContainsKey(other.thingIDNumber) || !clean)
                return true;
        }
        return false;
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

        // Cheap short-circuit for the common "no wastepacks on the map" state.
        if (!HasAnyWastepack())
            return false;

        if (HasOverlappingActiveCycle(tree))
            return false;

        if (!TryFindDropCell(pawn, tree, props, out cell))
            return false;
        if (!TryFindSource(pawn, out pack))
            return false;

        if (!pawn.CanReserve(tree, 1, -1, null, false))
            return false;
        if (!pawn.CanReserve(pack, 1, -1, null, false))
            return false;
        if (!pawn.CanReserve(cell, 1, -1, null, false))
            return false;
        return true;
    }

    public PoluxWasteClaim TryClaim(Plant tree, Pawn pawn, Job job, Thing pack, IntVec3 cell)
    {
        if (tree == null || pawn == null || job == null)
            return null;

        EnsureRebuilt();

        int id = tree.thingIDNumber;
        if (claims.TryGetValue(id, out PoluxWasteClaim existing))
            return existing.Job == job && existing.JobLoadId == job.loadID ? existing : null;

        if (!IsTreeReady(tree, true))
            return null;
        if (HasOverlappingActiveCycle(tree))
            return null;
        if (IsCellClaimed(cell) || IsPackClaimed(pack))
            return null;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return null;
        if (!PoluxWasteUtility.IsCellClearForDrop(map, cell))
            return null;
        if (!PoluxWasteUtility.PollutionWillStayInFootprint(map, tree, props, cell))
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
            Delivered = false
        };
        claims[id] = claim;
        sourceCacheTick = -1;
        return claim;
    }

    // Used when a save is loaded in the middle of a delivery. The job's targets
    // already point at the tree, cell, and pack; re-claim them without making
    // the loaded pawn redo the pickup. Things are not spawned yet at this point
    // in the load, so readiness is left to the driver's first tick.
    public PoluxWasteClaim GetOrRebuildClaim(Pawn pawn, Job job)
    {
        if (pawn == null || job == null)
            return null;

        EnsureRebuilt();

        Plant tree = job.targetC.Thing as Plant;
        if (tree == null)
            return null;

        int id = tree.thingIDNumber;
        if (claims.TryGetValue(id, out PoluxWasteClaim existing))
            return existing.Job == job && existing.JobLoadId == job.loadID ? existing : null;

        IntVec3 cell = job.targetB.Cell;
        Thing pack = job.targetA.Thing;
        if (!cell.IsValid || pack == null || pack.Destroyed)
            return null;
        if (IsCellClaimed(cell) || IsPackClaimed(pack))
            return null;
        if (HasOverlappingClaim(tree))
            return null;

        PoluxWasteClaim claim = new PoluxWasteClaim
        {
            Tree = tree,
            Pawn = pawn,
            Job = job,
            JobLoadId = job.loadID,
            Pack = pack,
            Cell = cell,
            Delivered = pack.Spawned && pack.Position == cell &&
                pawn.carryTracker.CarriedThing != pack
        };
        claims[id] = claim;
        sourceCacheTick = -1;
        return claim;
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

        if (!success || claim.Tree == null || claim.Tree.Destroyed)
            return;

        CompPoluxTree comp = claim.Tree.GetComp<CompPoluxTree>();
        comp?.NotifyRupture(pollutionIncreased);
        sourceCacheTick = -1;
    }

    private bool TryGetReadiness(
        Plant tree,
        CompProperties_PollutionPump props,
        bool refresh,
        out bool clean,
        out bool operational)
    {
        clean = false;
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
            clean = cached.clean;
            operational = cached.operational;
            return true;
        }

        clean = PoluxWasteUtility.IsFootprintClean(map, tree, props);
        operational = PoluxWasteUtility.IsOperational(map, tree, props);
        readiness[id] = new Readiness
        {
            tick = now,
            pollution = pollution,
            radius = props.radius,
            clean = clean,
            operational = operational
        };
        return true;
    }

    private bool TryFindDropCell(
        Pawn pawn, Plant tree, CompProperties_PollutionPump props, out IntVec3 cell)
    {
        cell = IntVec3.Invalid;
        IntVec3 origin = tree.Position;

        for (int pass = 0; pass < 2; pass++)
        {
            IntVec3[] directions = pass == 0
                ? GenAdj.CardinalDirections
                : GenAdj.DiagonalDirections;

            for (int i = 0; i < directions.Length; i++)
            {
                IntVec3 candidate = origin + directions[i];
                if (!candidate.InBounds(map) ||
                    candidate.DistanceTo(origin) > props.radius)
                    continue;
                if (!PoluxWasteUtility.IsCellClearForDrop(map, candidate))
                    continue;
                if (!candidate.InAllowedArea(pawn) || candidate.IsForbidden(pawn))
                    continue;
                if (!pawn.CanReach(candidate, PathEndMode.OnCell, pawn.NormalMaxDanger()))
                    continue;
                if (!pawn.CanReserve(candidate, 1, -1, null, false))
                    continue;
                if (!PoluxWasteUtility.PollutionWillStayInFootprint(
                        map, tree, props, candidate))
                    continue;
                if (IsCellClaimed(candidate))
                    continue;

                cell = candidate;
                return true;
            }
        }
        return false;
    }

    private bool TryFindSource(Pawn pawn, out Thing pack)
    {
        pack = null;
        int now = Now;
        if (sourceCacheTick == now && sourceCachePawn == pawn)
        {
            pack = sourceCacheThing;
            return sourceCacheFound;
        }

        ThingDef def = PoluxWasteUtility.WastepackDef;
        if (def == null)
        {
            StoreSourceCache(pawn, now, null);
            return false;
        }

        ICollection<Thing> haulables =
            map.listerHaulables.ThingsPotentiallyNeedingHauling();
        if (haulables.Count == 0)
        {
            StoreSourceCache(pawn, now, null);
            return false;
        }

        pack = GenClosest.ClosestThingReachable(
            pawn.Position,
            map,
            ThingRequest.ForDef(def),
            PathEndMode.ClosestTouch,
            TraverseParms.For(pawn, pawn.NormalMaxDanger()),
            9999f,
            validator: t => IsValidSource(pawn, t),
            customGlobalSearchSet: haulables,
            forceAllowGlobalSearch: true,
            lookInHaulSources: true);
        StoreSourceCache(pawn, now, pack);
        return pack != null;
    }

    private void StoreSourceCache(Pawn pawn, int tick, Thing pack)
    {
        sourceCachePawn = pawn;
        sourceCacheTick = tick;
        sourceCacheThing = pack;
        sourceCacheFound = pack != null;
    }

    private bool IsValidSource(Pawn pawn, Thing thing)
    {
        if (thing == null || thing.Destroyed ||
            thing.def != PoluxWasteUtility.WastepackDef)
            return false;
        if (thing.stackCount <= 0 || thing.IsForbidden(pawn))
            return false;
        if (IsPackClaimed(thing))
            return false;

        CompDissolution dissolution = thing.TryGetComp<CompDissolution>();
        if (dissolution == null || dissolution.InAtomizer)
            return false;

        Thing reachable = thing.SpawnedParentOrMe;
        if (reachable == null || !pawn.CanReach(
                reachable,
                PathEndMode.ClosestTouch,
                pawn.NormalMaxDanger()))
            return false;

        return pawn.CanReserve(thing, 1, -1, null, false);
    }

    private bool IsPackClaimed(Thing pack)
    {
        foreach (PoluxWasteClaim claim in claims.Values)
        {
            if (claim.Pack == pack)
                return true;
        }
        return false;
    }

    private bool IsCellClaimed(IntVec3 cell)
    {
        foreach (PoluxWasteClaim claim in claims.Values)
        {
            if (claim.Cell == cell)
                return true;
        }
        return false;
    }

    private bool HasOverlappingClaim(Plant tree)
    {
        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null)
            return false;

        foreach (PoluxWasteClaim claim in claims.Values)
        {
            Plant other = claim.Tree;
            if (other == null || other == tree)
                continue;
            CompProperties_PollutionPump otherProps = PoluxWasteUtility.PumpProps(other);
            if (otherProps == null)
                continue;
            if (tree.Position.DistanceTo(other.Position) <=
                props.radius + otherProps.radius)
                return true;
        }
        return false;
    }

    private bool HasClearAdjacentCell(Plant tree, CompProperties_PollutionPump props)
    {
        IntVec3 origin = tree.Position;
        for (int pass = 0; pass < 2; pass++)
        {
            IntVec3[] directions = pass == 0
                ? GenAdj.CardinalDirections
                : GenAdj.DiagonalDirections;
            for (int i = 0; i < directions.Length; i++)
            {
                IntVec3 candidate = origin + directions[i];
                if (candidate.InBounds(map) &&
                    candidate.DistanceTo(origin) <= props.radius &&
                    PoluxWasteUtility.IsCellClearForDrop(map, candidate) &&
                    PoluxWasteUtility.PollutionWillStayInFootprint(
                        map, tree, props, candidate))
                    return true;
            }
        }
        return false;
    }

    private bool HasAnyWastepack()
    {
        int now = Now;
        if (anyWastepackTick == now)
            return anyWastepack;

        anyWastepackTick = now;
        anyWastepack = false;
        ThingDef def = PoluxWasteUtility.WastepackDef;
        if (def == null)
            return false;

        foreach (Thing thing in map.listerHaulables.ThingsPotentiallyNeedingHauling())
        {
            if (thing.def == def && thing.stackCount > 0)
            {
                anyWastepack = true;
                break;
            }
        }
        return anyWastepack;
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
            claims.Remove(claim.Tree.thingIDNumber);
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
        // Do not clear existing claims: a driver may have rebuilt its own claim
        // before this component's FinalizeInit ran. Only add missing jobs.

        foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
        {
            Job job = pawn.CurJob;
            if (job == null || job.def != PoluxWasteUtility.DeliveryJobDef)
                continue;

            Plant tree = job.targetC.Thing as Plant;
            Thing pack = job.targetA.Thing;
            IntVec3 cell = job.targetB.Cell;
            if (tree == null || pack == null || pack.Destroyed || !cell.IsValid)
                continue;
            if (claims.ContainsKey(tree.thingIDNumber))
                continue;
            if (HasOverlappingClaim(tree))
                continue;

            claims[tree.thingIDNumber] = new PoluxWasteClaim
            {
                Tree = tree,
                Pawn = pawn,
                Job = job,
                JobLoadId = job.loadID,
                Pack = pack,
                Cell = cell,
                Delivered = pack.Spawned && pack.Position == cell &&
                    pawn.carryTracker.CarriedThing != pack
            };
        }
    }
}
