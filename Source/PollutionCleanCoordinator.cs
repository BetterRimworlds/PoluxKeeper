using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Coordinates active ClearPollution jobs on a map so cleaners claim their
// predicted up-to-6-cell suction batches, avoid clobbering slower coworkers
// during completion, and keep a 3x3-tile halo around each cleaner's tile from
// overlapping within a polluted cluster that still has unclaimed cells outside
// the halos. Compact clusters fall back to allowing additional cleaners so a
// large blob is split into several 6-cell batches. All state is transient and
// rebuilt from live jobs on load so nothing extra is written to save files.
public sealed class PollutionCleanCoordinator
{
    private const int SyncIntervalTicks = 60;
    private const int SnapshotIntervalTicks = 30;

    private static Map lastForMap;
    private static PollutionCleanCoordinator lastForCoordinator;

    private sealed class CleanerClaim
    {
        public int JobLoadId;
        public Pawn Pawn;
        public Job Job;
        public IntVec3 Root;
        public readonly int[] Cells = new int[PollutionCleanSpacingRules.MaxCellsPerJob];
        public int Count;
    }

    private static (int dx, int dz)[] suctionRadialOffsets;

    private readonly PoluxTreeMapComponent component;
    private readonly Dictionary<int, CleanerClaim> claimsByJobId = new Dictionary<int, CleanerClaim>();
    private readonly List<int> staleJobIds = new List<int>();
    private readonly List<Pawn> pendingSyncPawns = new List<Pawn>();
    private readonly List<int> cleanableCellIndices = new List<int>();
    private readonly List<int> labeledCellIndices = new List<int>();
    private readonly List<int> componentCellCounts = new List<int>();
    private readonly List<bool> componentHasUnclaimedOutsideHalo = new List<bool>();
    private readonly List<int> componentFloodStack = new List<int>();

    private int[] cellOwnerJobId;
    private bool[] spacingHaloGrid;
    private int[] cellComponentId;

    private int snapshotTick = -1;
    private int unclaimedCleanableCount;
    private bool cleanableCellsPopulated;
    private bool spacingHaloBuilt;
    private bool spacingClustersBuilt;

    private int lastSyncTick = -1;
    private bool needsInitialSync = true;

    private Map Map => component.map;

    public PollutionCleanCoordinator(PoluxTreeMapComponent component)
    {
        this.component = component;
    }

    public static bool IsEnabled()
    {
        return ModsConfig.BiotechActive
            && PoluxKeeper.Settings != null
            && PoluxKeeper.Settings.smartPollutionCleanup;
    }

    public static PollutionCleanCoordinator For(Map map)
    {
        if (map == null)
            return null;
        if (ReferenceEquals(map, lastForMap) && lastForCoordinator != null && ReferenceEquals(lastForCoordinator.Map, map))
            return lastForCoordinator;

        PollutionCleanCoordinator coordinator = map.GetComponent<PoluxTreeMapComponent>()?.CleanSpacing;
        lastForMap = map;
        lastForCoordinator = coordinator;
        return coordinator;
    }

    public void ResetForLoad()
    {
        ClearAllClaims();
        lastSyncTick = -1;
        needsInitialSync = true;
    }

    public void Tick()
    {
        if (!IsEnabled())
        {
            if (claimsByJobId.Count > 0)
                ClearAllClaims();
            return;
        }

        EnsureSynchronized(force: true);
    }

    public void NotifyJobStarted(Pawn pawn, Job job)
    {
        if (!IsEnabled() || pawn == null || job == null || job.def != JobDefOf.ClearPollution)
            return;

        Map map = Map;
        if (map == null)
            return;

        IntVec3 root = job.targetA.Cell;
        if (!root.IsValid || !root.InBounds(map))
            return;

        EnsureGrids();
        RegisterClaimInternal(pawn, job, root);
        // EnsureSnapshot stores 1 when no claim is active, meaning a cleanable
        // cell exists, not how many remain. A suction batch can also include
        // cells outside PollutionClear that were never part of that count.
        // Drop the snapshot so the next scan counts the cells still unclaimed.
        InvalidateSnapshot();
    }

    public void NotifyJobEnded(int jobLoadId)
    {
        if (ReleaseClaimInternal(jobLoadId))
            InvalidateSpacingState(rescanIfEmpty: true);
    }

    public bool ShouldSkipAutomaticScan()
    {
        EnsureSnapshot();
        return unclaimedCleanableCount == 0;
    }

    public bool CanAssignCellForWorkGiver(Pawn pawn, IntVec3 c, bool forced)
    {
        Map map = Map;
        if (map == null || !c.InBounds(map))
            return true;

        if (forced)
        {
            EnsureSynchronized(force: false);
            if (TryGetOtherActiveClaim(pawn, null, c, out CleanerClaim claim)
                && c != claim.Root
                && map.pollutionGrid != null
                && map.pollutionGrid.IsPolluted(c))
            {
                JobFailReason.Is("PoluxKeeper_PollutionAlreadyClaimed".Translate(claim.Pawn.LabelShort));
                return false;
            }

            return true;
        }

        EnsureSnapshot();
        if (claimsByJobId.Count == 0)
            return true;

        bool claimedByOther = TryGetOtherActiveClaim(pawn, null, c, out _);
        if (claimedByOther)
            return false;

        if (!spacingHaloBuilt)
            RebuildSpacingHalo();

        int cellIndex = map.cellIndices.CellToIndex(c);
        bool inHalo = spacingHaloGrid[cellIndex];

        // Everything outside a halo and outside another cleaner's batch is always
        // assignable, so only build and look up clusters for halo cells.
        if (!inHalo)
            return true;

        EnsureSpacingClusters();

        int componentId = cellComponentId != null && cellIndex < cellComponentId.Length
            ? cellComponentId[cellIndex]
            : PollutionCleanSpacingRules.ComponentNotCleanable;
        int componentCellCount = componentId >= 0 && componentId < componentCellCounts.Count
            ? componentCellCounts[componentId]
            : 0;
        bool componentHasCellsOutsideHalo = componentId >= 0
            && componentId < componentHasUnclaimedOutsideHalo.Count
            && componentHasUnclaimedOutsideHalo[componentId];

        return PollutionCleanSpacingRules.CanAssignCell(
            isClaimedByOther: false,
            inHalo,
            componentCellCount,
            componentHasCellsOutsideHalo);
    }

    public bool IsCellClaimedByOther(Pawn pawn, Job job, IntVec3 c)
    {
        EnsureSynchronized(force: false);
        return TryGetOtherActiveClaim(pawn, job, c, out _);
    }

    private void EnsureSynchronized(bool force)
    {
        int tick = Find.TickManager.TicksGame;
        if (!force && !needsInitialSync && lastSyncTick >= 0 && tick >= lastSyncTick && tick - lastSyncTick < SyncIntervalTicks)
            return;

        lastSyncTick = tick;
        needsInitialSync = false;
        ReconcileLiveJobs();
    }

    private void ReconcileLiveJobs()
    {
        Map map = Map;
        if (map == null)
            return;

        EnsureGrids();
        bool changed = false;

        staleJobIds.Clear();
        foreach (KeyValuePair<int, CleanerClaim> entry in claimsByJobId)
        {
            if (!IsClaimStillActive(entry.Value))
                staleJobIds.Add(entry.Key);
        }

        for (int i = 0; i < staleJobIds.Count; i++)
        {
            if (ReleaseClaimInternal(staleJobIds[i]))
                changed = true;
        }

        pendingSyncPawns.Clear();
        IReadOnlyList<Pawn> allPawns = map.mapPawns?.AllPawnsSpawned;
        if (allPawns != null)
        {
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                Job curJob = pawn?.CurJob;
                if (curJob == null || curJob.def != JobDefOf.ClearPollution)
                    continue;
                if (claimsByJobId.ContainsKey(curJob.loadID))
                    continue;
                if (!curJob.targetA.Cell.IsValid || !curJob.targetA.Cell.InBounds(map))
                    continue;

                pendingSyncPawns.Add(pawn);
            }
        }

        if (pendingSyncPawns.Count > 1)
            pendingSyncPawns.Sort((a, b) => a.CurJob.loadID.CompareTo(b.CurJob.loadID));

        for (int i = 0; i < pendingSyncPawns.Count; i++)
        {
            Pawn pawn = pendingSyncPawns[i];
            Job curJob = pawn.CurJob;
            RegisterClaimInternal(pawn, curJob, curJob.targetA.Cell);
            changed = true;
        }

        if (changed)
            InvalidateSnapshot();
    }

    private void EnsureSnapshot()
    {
        EnsureSynchronized(force: false);

        int tick = Find.TickManager.TicksGame;
        if (snapshotTick >= 0 && tick >= snapshotTick && tick - snapshotTick < SnapshotIntervalTicks)
            return;

        snapshotTick = tick;
        unclaimedCleanableCount = 0;

        Map map = Map;
        Area_PollutionClear area = map?.areaManager?.PollutionClear;
        PollutionGrid pollutionGrid = map?.pollutionGrid;
        if (area == null || pollutionGrid == null || area.TrueCount == 0)
            return;

        EnsureGrids();

        FogGrid fogGrid = map.fogGrid;
        if (claimsByJobId.Count == 0)
        {
            cleanableCellsPopulated = false;
            foreach (IntVec3 cell in area.ActiveCells)
            {
                if (pollutionGrid.IsPolluted(cell) && (fogGrid == null || !fogGrid.IsFogged(cell)))
                {
                    unclaimedCleanableCount = 1;
                    break;
                }
            }

            return;
        }

        PopulateCleanableCells(map, area, pollutionGrid, fogGrid);
    }

    private void PopulateCleanableCells(Map map, Area_PollutionClear area, PollutionGrid pollutionGrid, FogGrid fogGrid)
    {
        CellIndices indices = map.cellIndices;
        cleanableCellIndices.Clear();
        unclaimedCleanableCount = 0;
        foreach (IntVec3 cell in area.ActiveCells)
        {
            if (!pollutionGrid.IsPolluted(cell) || (fogGrid != null && fogGrid.IsFogged(cell)))
                continue;

            int idx = indices.CellToIndex(cell);
            cleanableCellIndices.Add(idx);
            if (cellOwnerJobId[idx] == -1)
                unclaimedCleanableCount++;
        }

        cleanableCellsPopulated = true;
        // Pollution or area eligibility may have changed the cell list. The
        // previous flood fill's component ids and counts must not be reused.
        spacingClustersBuilt = false;
    }

    private void EnsureSpacingClusters()
    {
        if (spacingClustersBuilt)
            return;

        // snapshotTick < 0 means a claim release dropped the snapshot. The
        // populated list can still name cells that the job just cleaned.
        if (!cleanableCellsPopulated || snapshotTick < 0)
        {
            Map map = Map;
            Area_PollutionClear area = map?.areaManager?.PollutionClear;
            PollutionGrid pollutionGrid = map?.pollutionGrid;
            if (area != null && pollutionGrid != null && area.TrueCount > 0)
                PopulateCleanableCells(map, area, pollutionGrid, map.fogGrid);
            else
                cleanableCellIndices.Clear();
        }

        RebuildSpacingClusters();
        spacingClustersBuilt = true;
    }

    private void RebuildSpacingClusters()
    {
        Map map = Map;
        if (map == null || cellComponentId == null)
            return;

        PollutionCleanSpacingRules.LabelSpacingClusters(
            map.Size.x,
            map.Size.z,
            cleanableCellIndices,
            cellOwnerJobId,
            spacingHaloGrid,
            cellComponentId,
            labeledCellIndices,
            componentCellCounts,
            componentHasUnclaimedOutsideHalo,
            componentFloodStack);
    }

    private void RebuildSpacingHalo()
    {
        Array.Clear(spacingHaloGrid, 0, spacingHaloGrid.Length);

        Map map = Map;
        CellIndices indices = map.cellIndices;
        int halfWidth = PollutionCleanSpacingRules.SpacingHaloHalfWidth;

        foreach (CleanerClaim claim in claimsByJobId.Values)
        {
            IntVec3 root = claim.Root;
            for (int dz = -halfWidth; dz <= halfWidth; dz++)
            {
                for (int dx = -halfWidth; dx <= halfWidth; dx++)
                {
                    IntVec3 cell = new IntVec3(root.x + dx, 0, root.z + dz);
                    if (cell.InBounds(map))
                        spacingHaloGrid[indices.CellToIndex(cell)] = true;
                }
            }
        }

        spacingHaloBuilt = true;
    }

    private int RegisterClaimInternal(Pawn pawn, Job job, IntVec3 root)
    {
        Map map = Map;
        EnsureRadialCache();

        if (claimsByJobId.ContainsKey(job.loadID))
            ReleaseClaimInternal(job.loadID);

        // Release any leftover claim held by the same pawn under an earlier job ID.
        staleJobIds.Clear();
        foreach (KeyValuePair<int, CleanerClaim> entry in claimsByJobId)
        {
            if (entry.Value.Pawn == pawn)
                staleJobIds.Add(entry.Key);
        }

        for (int i = 0; i < staleJobIds.Count; i++)
            ReleaseClaimInternal(staleJobIds[i]);

        // If another job previously owned this root (e.g. forced takeover or stale
        // entry), release its ownership of the root cell before claiming.
        int rootIndex = map.cellIndices.CellToIndex(root);
        int existingOwner = cellOwnerJobId[rootIndex];
        if (existingOwner != -1 && existingOwner != job.loadID)
        {
            if (!claimsByJobId.TryGetValue(existingOwner, out CleanerClaim otherClaim)
                || !IsClaimStillActive(otherClaim)
                || otherClaim.Root == root)
            {
                ReleaseClaimInternal(existingOwner);
            }
            else
            {
                cellOwnerJobId[rootIndex] = -1;
            }
        }

        CleanerClaim claim = new CleanerClaim
        {
            JobLoadId = job.loadID,
            Pawn = pawn,
            Job = job,
            Root = root
        };

        Area_PollutionClear area = map.areaManager?.PollutionClear;
        PollutionGrid pollutionGrid = map.pollutionGrid;
        FogGrid fogGrid = map.fogGrid;
        CellIndices indices = map.cellIndices;
        Room rootRoom = root.GetRoom(map);
        int jobLoadId = job.loadID;

        claim.Count = PollutionCleanSpacingRules.PredictSuctionBatch(
            root.x,
            root.z,
            map.Size.x,
            map.Size.z,
            suctionRadialOffsets,
            area != null ? idx => area[idx] : null,
            pollutionGrid != null
                ? idx =>
                {
                    IntVec3 cell = indices.IndexToCell(idx);
                    return pollutionGrid.IsPolluted(cell) && (fogGrid == null || !fogGrid.IsFogged(cell));
                }
                : null,
            idx => indices.IndexToCell(idx).GetRoom(map) == rootRoom,
            idx => cellOwnerJobId[idx] != -1 && cellOwnerJobId[idx] != jobLoadId,
            claim.Cells);

        claimsByJobId[jobLoadId] = claim;
        for (int i = 0; i < claim.Count; i++)
            cellOwnerJobId[claim.Cells[i]] = jobLoadId;
        return claim.Count;
    }

    private bool ReleaseClaimInternal(int jobLoadId)
    {
        if (!claimsByJobId.TryGetValue(jobLoadId, out CleanerClaim claim))
            return false;

        claimsByJobId.Remove(jobLoadId);
        if (cellOwnerJobId != null)
        {
            for (int i = 0; i < claim.Count; i++)
            {
                int idx = claim.Cells[i];
                if (idx >= 0 && idx < cellOwnerJobId.Length && cellOwnerJobId[idx] == jobLoadId)
                    cellOwnerJobId[idx] = -1;
            }
        }

        return true;
    }

    private void ClearAllClaims()
    {
        claimsByJobId.Clear();
        if (cellOwnerJobId != null)
        {
            for (int i = 0; i < cellOwnerJobId.Length; i++)
                cellOwnerJobId[i] = -1;
        }

        if (spacingHaloGrid != null)
            Array.Clear(spacingHaloGrid, 0, spacingHaloGrid.Length);

        InvalidateSnapshot();
    }

    private bool TryGetOtherActiveClaim(Pawn pawn, Job job, IntVec3 c, out CleanerClaim claim)
    {
        claim = null;
        Map map = Map;
        if (map == null || !c.InBounds(map) || claimsByJobId.Count == 0 || cellOwnerJobId == null)
            return false;

        int idx = map.cellIndices.CellToIndex(c);
        int ownerJobId = cellOwnerJobId[idx];
        if (ownerJobId == -1)
            return false;
        if (job != null && ownerJobId == job.loadID)
            return false;

        if (!claimsByJobId.TryGetValue(ownerJobId, out CleanerClaim ownerClaim) || !IsClaimStillActive(ownerClaim))
        {
            if (ReleaseClaimInternal(ownerJobId))
                InvalidateSnapshot();
            else
                cellOwnerJobId[idx] = -1;
            return false;
        }

        if (pawn != null && ownerClaim.Pawn == pawn)
            return false;

        claim = ownerClaim;
        return true;
    }

    private bool IsClaimStillActive(CleanerClaim claim)
    {
        if (claim == null || claim.Pawn == null || claim.Job == null)
            return false;
        if (!claim.Pawn.Spawned || claim.Pawn.Dead || claim.Pawn.Map != Map)
            return false;

        Job curJob = claim.Pawn.CurJob;
        if (curJob == null || curJob.loadID != claim.JobLoadId || curJob.def != JobDefOf.ClearPollution)
            return false;

        return curJob.targetA.Cell == claim.Root;
    }

    private void EnsureGrids()
    {
        int numCells = Map.cellIndices.NumGridCells;
        if (cellOwnerJobId != null && cellOwnerJobId.Length == numCells)
            return;

        cellOwnerJobId = new int[numCells];
        for (int i = 0; i < numCells; i++)
            cellOwnerJobId[i] = -1;

        spacingHaloGrid = new bool[numCells];
        spacingHaloBuilt = false;
        spacingClustersBuilt = false;

        cellComponentId = new int[numCells];
        for (int i = 0; i < numCells; i++)
            cellComponentId[i] = PollutionCleanSpacingRules.ComponentNotCleanable;

        cleanableCellIndices.Clear();
        labeledCellIndices.Clear();
        componentCellCounts.Clear();
        componentHasUnclaimedOutsideHalo.Clear();
        componentFloodStack.Clear();
    }

    private void InvalidateSpacingState(bool rescanIfEmpty)
    {
        // The finished job's cells are still in the cached cleanable list.
        // Drop the snapshot after the claim is released even when other
        // unclaimed cells remain, so EnsureSpacingClusters repopulates
        // from the cells that are cleanable now.
        if (rescanIfEmpty)
        {
            snapshotTick = -1;
            cleanableCellsPopulated = false;
        }
        spacingHaloBuilt = false;
        spacingClustersBuilt = false;
    }

    private void InvalidateSnapshot()
    {
        snapshotTick = -1;
        cleanableCellsPopulated = false;
        spacingHaloBuilt = false;
        spacingClustersBuilt = false;
    }

    private static void EnsureRadialCache()
    {
        if (suctionRadialOffsets != null)
            return;

        int suctionCount = Math.Min(
            GenRadial.NumCellsInRadius(PollutionCleanSpacingRules.SuctionRadius),
            GenRadial.RadialPattern.Length);
        (int dx, int dz)[] offsets = new (int dx, int dz)[suctionCount];
        for (int i = 0; i < suctionCount; i++)
        {
            IntVec3 p = GenRadial.RadialPattern[i];
            offsets[i] = (p.x, p.z);
        }

        suctionRadialOffsets = offsets;
    }
}

[HarmonyPatch(typeof(WorkGiver_ClearPollution), nameof(WorkGiver_ClearPollution.ShouldSkip))]
public static class WorkGiverClearPollutionShouldSkipPatch
{
    [HarmonyPostfix]
    public static void Postfix(Pawn pawn, bool forced, ref bool __result)
    {
        if (__result || forced || pawn?.Map == null || !PollutionCleanCoordinator.IsEnabled())
            return;

        PollutionCleanCoordinator coordinator = PollutionCleanCoordinator.For(pawn.Map);
        if (coordinator != null && coordinator.ShouldSkipAutomaticScan())
            __result = true;
    }
}

[HarmonyPatch(typeof(WorkGiver_ClearPollution), nameof(WorkGiver_ClearPollution.HasJobOnCell))]
public static class WorkGiverClearPollutionHasJobPatch
{
    [HarmonyPrefix]
    public static bool Prefix(Pawn pawn, IntVec3 c, bool forced, ref bool __result)
    {
        if (pawn?.Map == null || !PollutionCleanCoordinator.IsEnabled())
            return true;

        PollutionCleanCoordinator coordinator = PollutionCleanCoordinator.For(pawn.Map);
        if (coordinator == null)
            return true;

        if (!coordinator.CanAssignCellForWorkGiver(pawn, c, forced))
        {
            __result = false;
            return false;
        }

        return true;
    }
}

[HarmonyPatch(typeof(JobDriver_ClearPollution), nameof(JobDriver_ClearPollution.TryMakePreToilReservations))]
public static class JobDriverClearPollutionClaimPatch
{
    [HarmonyPostfix]
    public static void Postfix(JobDriver_ClearPollution __instance, bool __result)
    {
        if (!__result || __instance == null || !PollutionCleanCoordinator.IsEnabled())
            return;

        Pawn pawn = __instance.pawn;
        Job job = __instance.job;
        Map map = pawn?.Map;
        if (pawn == null || job == null || map == null)
            return;

        PollutionCleanCoordinator.For(map)?.NotifyJobStarted(pawn, job);
    }
}

[HarmonyPatch(typeof(JobDriver_ClearPollution), "MakeNewToils")]
public static class JobDriverClearPollutionFinishPatch
{
    [HarmonyPostfix]
    public static void Postfix(JobDriver_ClearPollution __instance)
    {
        if (__instance == null)
            return;

        Job job = __instance.job;
        Map map = __instance.pawn?.Map;
        if (job == null || map == null)
            return;

        int jobLoadId = job.loadID;
        __instance.AddFinishAction(_ =>
        {
            PollutionCleanCoordinator.For(map)?.NotifyJobEnded(jobLoadId);
        });
    }
}

[HarmonyPatch(typeof(JobDriver_ClearPollution), "CanUnpollute")]
public static class JobDriverClearPollutionCanUnpollutePatch
{
    [HarmonyPostfix]
    public static void Postfix(
        JobDriver_ClearPollution __instance,
        Map map,
        IntVec3 c,
        ref bool __result)
    {
        if (!__result || __instance == null || map == null || !PollutionCleanCoordinator.IsEnabled())
            return;

        PollutionCleanCoordinator coordinator = PollutionCleanCoordinator.For(map);
        if (coordinator != null && coordinator.IsCellClaimedByOther(__instance.pawn, __instance.job, c))
            __result = false;
    }
}
