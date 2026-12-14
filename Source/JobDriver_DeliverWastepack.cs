using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Hauls up to 5 wastepacks and distributes one to each reserved Polux tree in
// turn, dropping a single pack at a time and invoking the vanilla dissolution
// effect. A pack is never destroyed while carried by a pawn.
public class JobDriver_DeliverWastepack : JobDriver
{
    private const TargetIndex PackInd = TargetIndex.A;
    private const TargetIndex CellInd = TargetIndex.B;
    private const TargetIndex TreeInd = TargetIndex.C;

    private PoluxWasteClaim activeClaim;
    private bool claimsInitialized;
    private bool finished;

    private Plant Tree => job.targetC.Thing as Plant;
    private Thing Pack => job.targetA.Thing;
    private IntVec3 Cell => job.targetB.Cell;
    private Building_PoluxRootEnricher Terraformer =>
        Tree != null && Tree.Spawned && Tree.Map != null
            ? PoluxTerraformerUtility.FindTerraformerAt(Tree.Map, Tree.Position)
            : null;
    private PoluxWasteCoordinator Coordinator =>
        PoluxWasteUtility.CoordinatorFor(pawn?.Map);

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (pawn == null || job == null)
            return false;
        if (!job.targetA.IsValid || !job.targetB.IsValid || !job.targetC.IsValid)
            return false;

        if (!pawn.Reserve(job.targetB, job, 1, -1, null, errorOnFailed))
            return false;
        if (!pawn.Reserve(job.targetC, job, 1, -1, null, errorOnFailed))
            return false;
        if (!pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed))
            return false;

        // Reserve any additional queued stops; drop individual secondary stops
        // if another job just took them instead of aborting the whole trip.
        List<LocalTargetInfo> queueTrees = job.targetQueueA;
        List<LocalTargetInfo> queueCells = job.targetQueueB;
        if (queueTrees != null && queueCells != null)
        {
            int validQueued = Math.Min(queueTrees.Count, queueCells.Count);
            while (queueTrees.Count > validQueued)
                queueTrees.RemoveAt(queueTrees.Count - 1);
            while (queueCells.Count > validQueued)
                queueCells.RemoveAt(queueCells.Count - 1);

            for (int i = validQueued - 1; i >= 0; i--)
            {
                if (!queueTrees[i].IsValid || !queueCells[i].IsValid ||
                    !pawn.Reserve(queueTrees[i], job, 1, -1, null, false) ||
                    !pawn.Reserve(queueCells[i], job, 1, -1, null, false))
                {
                    queueTrees.RemoveAt(i);
                    queueCells.RemoveAt(i);
                }
            }
        }

        job.count = 1 + (job.targetQueueA?.Count ?? 0);
        return true;
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        globalFailConditions.Clear();
        globalFinishActions.Clear();

        globalFinishActions.Add(_ =>
        {
            Coordinator?.EndAllClaimsForJob(job);
            activeClaim = null;
        });

        if (CurToilIndex >= 0)
        {
            // Resuming after a load. The map and its things may not be spawned
            // during SetupToils, so rebuild the claims on the first driver tick.
            AddEndCondition(EnsureClaimsOnLoad);
        }

        AddEndCondition(CommonFailCondition);

        Toil claimToil = MakeClaimToil();
        Toil gotoSource = Toils_Goto.GotoThing(
                PackInd, PathEndMode.ClosestTouch, canGotoSpawnedParent: true);
        Toil startCarry = ToilMaker.MakeToil("PoluxPickupPack");
        Toil collectMoreToil = ToilMaker.MakeToil("PoluxCollectMorePacks");
        Toil verifyCarriedToil = MakeVerifyCarriedToil();

        ConfigureGotoSourceToil(gotoSource, verifyCarriedToil);
        ConfigurePickupPackToil(startCarry, verifyCarriedToil);
        ConfigureCollectMoreToil(collectMoreToil, gotoSource);

        Toil prepareStopToil = ToilMaker.MakeToil("PoluxPrepareStop");
        Toil gotoDropCell = Toils_Goto.GotoCell(CellInd, PathEndMode.OnCell);
        Toil dropOnePackToil = ToilMaker.MakeToil("PoluxDropPack");
        Toil ruptureOnePackToil = ToilMaker.MakeToil("PoluxRupturePack");
        Toil afterStopsToil = ToilMaker.MakeToil("PoluxAfterStops");
        Toil gotoReturnStorage = Toils_Goto.GotoCell(CellInd, PathEndMode.ClosestTouch);
        Toil dropLeftoverToil = ToilMaker.MakeToil("PoluxDropLeftover");

        ConfigurePrepareStopToil(prepareStopToil, afterStopsToil);
        ConfigureGotoDropCell(gotoDropCell, prepareStopToil);
        ConfigureDropOnePackToil(dropOnePackToil, prepareStopToil, afterStopsToil);
        ConfigureRuptureOnePackToil(ruptureOnePackToil, prepareStopToil, afterStopsToil);
        ConfigureAfterStopsToil(afterStopsToil);
        ConfigureDropLeftoverToil(dropLeftoverToil);

        yield return claimToil;
        yield return gotoSource;
        yield return startCarry;
        yield return collectMoreToil;
        yield return verifyCarriedToil;
        yield return prepareStopToil;
        yield return gotoDropCell;
        yield return dropOnePackToil;
        yield return ruptureOnePackToil;
        yield return afterStopsToil;
        yield return gotoReturnStorage;
        yield return dropLeftoverToil;
    }

    private void ConfigureGotoSourceToil(Toil gotoSource, Toil verifyCarriedToil)
    {
        gotoSource.AddPreTickAction(() =>
        {
            Thing pack = Pack;
            bool invalid = pack == null || pack.Destroyed ||
                !pack.SpawnedOrAnyParentSpawned || pack.stackCount <= 0 ||
                pack.IsForbidden(pawn) ||
                (pawn.Map.physicalInteractionReservationManager.IsReserved(pack) &&
                 !pawn.Map.physicalInteractionReservationManager.IsReservedBy(pawn, pack));
            if (!invalid)
                return;

            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried != null &&
                carried.def == PoluxWasteUtility.WastepackDef &&
                carried.stackCount > 0)
            {
                job.SetTarget(PackInd, carried);
                JumpToToil(verifyCarriedToil);
                return;
            }

            EndJobWith(JobCondition.Incompletable);
        });
    }

    private void ConfigurePickupPackToil(Toil toil, Toil verifyCarriedToil)
    {
        toil.initAction = () =>
        {
            Thing pack = Pack;
            Thing carried = pawn.carryTracker.CarriedThing;
            bool hasCarried = carried != null &&
                carried.def == PoluxWasteUtility.WastepackDef &&
                carried.stackCount > 0;

            if (pack == null || pack.Destroyed || !pack.SpawnedOrAnyParentSpawned ||
                pack.stackCount <= 0 || pack.IsForbidden(pawn))
            {
                if (hasCarried)
                {
                    job.SetTarget(PackInd, carried);
                    JumpToToil(verifyCarriedToil);
                    return;
                }
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            int space = pawn.carryTracker.AvailableStackSpace(pack.def);
            int desired = job.count > 0 ? job.count : space;
            int toTake = Math.Min(desired, Math.Min(space, pack.stackCount));
            if (toTake <= 0)
            {
                if (hasCarried)
                {
                    job.SetTarget(PackInd, carried);
                    JumpToToil(verifyCarriedToil);
                    return;
                }
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            int originalStack = pack.stackCount;
            int taken = pawn.carryTracker.TryStartCarry(pack, toTake, reserve: true);
            if (taken <= 0)
            {
                if (hasCarried)
                {
                    job.SetTarget(PackInd, carried);
                    JumpToToil(verifyCarriedToil);
                    return;
                }
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            if (taken < originalStack &&
                pawn.Map.reservationManager.ReservedBy(pack, pawn, job))
            {
                pawn.Map.reservationManager.Release(pack, pawn, job);
            }

            if (job.count > 0)
                job.count = Math.Max(0, job.count - taken);

            job.SetTarget(PackInd, pawn.carryTracker.CarriedThing);
            pawn.records.Increment(RecordDefOf.ThingsHauled);
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
    }

    private void ConfigureCollectMoreToil(Toil toil, Toil gotoSource)
    {
        toil.initAction = () =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried == null ||
                carried.def != PoluxWasteUtility.WastepackDef ||
                carried.stackCount <= 0)
                return;

            int plannedStops = 1 + (job.targetQueueA?.Count ?? 0);
            int missing = plannedStops - carried.stackCount;
            if (missing <= 0)
                return;

            int space = pawn.carryTracker.AvailableStackSpace(carried.def);
            int needed = Math.Min(missing, space);
            if (needed <= 0)
                return;

            PoluxWasteCoordinator coordinator = Coordinator;
            if (coordinator == null)
                return;

            if (coordinator.TryFindAdditionalSource(pawn, carried, pawn.Position, out Thing nextPack) &&
                pawn.Reserve(nextPack, job, 1, -1, null, false))
            {
                job.SetTarget(PackInd, nextPack);
                job.count = needed;
                JumpToToil(gotoSource);
            }
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
    }

    private Toil MakeClaimToil()
    {
        Toil claimToil = ToilMaker.MakeToil("PoluxWasteClaim");
        claimToil.initAction = () =>
        {
            PoluxWasteCoordinator coordinator = Coordinator;
            if (coordinator == null || Pack == null || Pack.Destroyed || Pack.stackCount <= 0)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            List<PoluxWasteStop> requested = CollectPlannedStops();
            List<PoluxWasteStop> claimed = new List<PoluxWasteStop>(requested.Count);
            if (!coordinator.TryClaimBatch(pawn, job, Pack, requested, claimed) ||
                claimed.Count == 0)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            int maxCarry = PoluxWasteCoordinator.MaxCarryFor(pawn);
            int availablePacks = coordinator.CountAvailablePacksNear(pawn, Pack, maxCarry);
            int targetCount = PoluxWasteBatchRules.ComputeBatchCapacity(maxCarry, availablePacks);
            if (targetCount <= 0)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            while (claimed.Count > targetCount)
            {
                PoluxWasteStop excess = claimed[claimed.Count - 1];
                claimed.RemoveAt(claimed.Count - 1);
                if (!ListContainsTree(claimed, excess.Tree))
                {
                    PoluxWasteClaim excessClaim = coordinator.GetClaimForTree(excess.Tree, pawn, job);
                    coordinator.EndClaim(excessClaim, false, false);
                }
            }

            WriteStopsToJob(claimed);
            job.count = claimed.Count;
            activeClaim = coordinator.GetClaimForTree(Tree, pawn, job);
            claimsInitialized = true;
            if (activeClaim == null)
                EndJobWith(JobCondition.Incompletable);
        };
        claimToil.defaultCompleteMode = ToilCompleteMode.Instant;
        return claimToil;
    }

    private Toil MakeVerifyCarriedToil()
    {
        Toil toil = ToilMaker.MakeToil("PoluxVerifyCarriedPacks");
        toil.initAction = () =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried == null ||
                carried.def != PoluxWasteUtility.WastepackDef ||
                carried.stackCount <= 0)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            // If fewer packs were picked up than planned stops, release excess
            // trailing stops so other haulers can service those trees.
            job.SetTarget(PackInd, carried);
            TrimExcessStops(carried.stackCount);

            activeClaim = Coordinator?.GetClaimForTree(Tree, pawn, job);
            if (activeClaim != null)
            {
                activeClaim.Pack = carried;
                activeClaim.Delivered = false;
            }
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
        return toil;
    }

    private void ConfigurePrepareStopToil(Toil toil, Toil afterStopsToil)
    {
        toil.initAction = () =>
        {
            PoluxWasteCoordinator coordinator = Coordinator;
            if (coordinator == null)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            for (int guard = 0; guard <= PoluxWasteBatchRules.MaxBatchSize + 2; guard++)
            {
                Thing carried = pawn.carryTracker.CarriedThing;
                if (carried == null ||
                    carried.def != PoluxWasteUtility.WastepackDef ||
                    carried.stackCount <= 0)
                {
                    JumpToToil(afterStopsToil);
                    return;
                }

                Plant tree = Tree;
                activeClaim = coordinator.GetClaimForTree(tree, pawn, job);
                if (IsTreeEligibleForStop(tree) && activeClaim != null)
                {
                    IntVec3 cell = Cell;
                    if (IsCellReadyForStop(tree, cell))
                    {
                        activeClaim.Pack = carried;
                        activeClaim.Cell = cell;
                        activeClaim.Delivered = false;
                        return;
                    }

                    // If the pre-selected cell became dirty or blocked while
                    // servicing an earlier tree, pick another clear cell around
                    // this same tree before giving up on it.
                    if (coordinator.TryFindReplacementDropCell(
                            pawn, tree, job, pawn.Position, out IntVec3 replacement) &&
                        pawn.Reserve(replacement, job, 1, -1, null, false))
                    {
                        job.SetTarget(CellInd, replacement);
                        activeClaim.Pack = carried;
                        activeClaim.Cell = replacement;
                        activeClaim.Delivered = false;
                        return;
                    }
                }

                // Skip this stop cleanly without dropping remaining packs.
                if (!HasQueuedStopForTree(tree))
                    coordinator.EndClaim(activeClaim, false, false);
                activeClaim = null;
                if (!TryAdvanceToNextStop())
                {
                    JumpToToil(afterStopsToil);
                    return;
                }
            }

            JumpToToil(afterStopsToil);
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
    }

    private void ConfigureGotoDropCell(Toil gotoDropCell, Toil prepareStopToil)
    {
        gotoDropCell.tickAction = () =>
        {
            if (!pawn.IsHashIntervalTick(15))
                return;
            if (!IsTreeEligibleForStop(Tree) ||
                Coordinator?.GetClaimForTree(Tree, pawn, job) == null ||
                !Cell.InAllowedArea(pawn))
            {
                JumpToToil(prepareStopToil);
            }
        };
    }

    private void ConfigureDropOnePackToil(
        Toil toil,
        Toil prepareStopToil,
        Toil afterStopsToil)
    {
        toil.initAction = () =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried == null ||
                carried.def != PoluxWasteUtility.WastepackDef ||
                carried.stackCount <= 0)
            {
                JumpToToil(afterStopsToil);
                return;
            }

            if (!CanRuptureAt(Cell) ||
                !PoluxWasteUtility.IsCellClearForDrop(pawn.Map, Cell) ||
                !PoluxWasteUtility.HasCleanDissolutionPocket(
                    pawn.Map, Tree, PoluxWasteUtility.PumpProps(Tree), Cell))
            {
                JumpToToil(prepareStopToil);
                return;
            }

            // Drop exactly 1 pack from the carried stack (which may hold up to 5)
            // using Direct placement so it never falls back to a nearby cell.
            if (!pawn.carryTracker.TryDropCarriedThing(
                    Cell, 1, ThingPlaceMode.Direct, out Thing dropped) ||
                dropped == null ||
                dropped.def != PoluxWasteUtility.WastepackDef ||
                !dropped.Spawned ||
                dropped.Position != Cell ||
                dropped.stackCount != 1 ||
                pawn.carryTracker.CarriedThing == dropped)
            {
                JumpToToil(prepareStopToil);
                return;
            }

            // Keep the dropped pack reserved during the drop-to-rupture window.
            if (!pawn.Reserve(dropped, job, 1, 1, null, false))
            {
                if (!HasQueuedStopForTree(Tree))
                    Coordinator?.EndClaim(activeClaim, false, false);
                activeClaim = null;
                if (TryAdvanceToNextStop())
                    JumpToToil(prepareStopToil);
                else
                    JumpToToil(afterStopsToil);
                return;
            }

            if (activeClaim != null)
            {
                activeClaim.Pack = dropped;
                activeClaim.Cell = Cell;
                activeClaim.Delivered = true;
            }
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
    }

    private void ConfigureRuptureOnePackToil(
        Toil toil,
        Toil prepareStopToil,
        Toil afterStopsToil)
    {
        toil.initAction = () =>
        {
            Thing pack = activeClaim?.Pack;
            if (pack == null || pack.Destroyed || !pack.Spawned ||
                pack.def != PoluxWasteUtility.WastepackDef ||
                pack.Position != Cell || pack.stackCount != 1 ||
                pack.IsForbidden(pawn) || !CanRuptureAt(Cell))
            {
                if (!HasQueuedStopForTree(Tree))
                    Coordinator?.EndClaim(activeClaim, false, false);
                activeClaim = null;
                if (TryAdvanceToNextStop())
                    JumpToToil(prepareStopToil);
                else
                    JumpToToil(afterStopsToil);
                return;
            }

            CompDissolution dissolution = pack.TryGetComp<CompDissolution>();
            if (dissolution == null)
            {
                if (!HasQueuedStopForTree(Tree))
                    Coordinator?.EndClaim(activeClaim, false, false);
                activeClaim = null;
                if (TryAdvanceToNextStop())
                    JumpToToil(prepareStopToil);
                else
                    JumpToToil(afterStopsToil);
                return;
            }

            int before = pawn.Map.pollutionGrid.TotalPollution;
            try
            {
                // The same public method the vanilla dissolution tick uses:
                // it releases pollution for exactly one pack and destroys it.
                dissolution.TriggerDissolutionEvent(1);
                pawn.Map?.GetComponent<EcoQuestMapComponent>()?.NotePackRupturedAtPolux(1);
            }
            catch (Exception exception)
            {
                Log.Error("PoluxKeeper: failed to rupture a delivered wastepack: " +
                    exception);
                EndJobWith(JobCondition.Errored);
                return;
            }

            int after = pawn.Map.pollutionGrid.TotalPollution;
            bool pollutionIncreased = after > before;
            if (!pollutionIncreased)
            {
                Log.Warning("PoluxKeeper: a delivered wastepack released no " +
                    "pollution; pausing automation for this tree.");
            }

            Thing carried = pawn.carryTracker.CarriedThing;
            bool hasMorePacks = carried != null && carried.stackCount > 0;
            if (hasMorePacks && HasQueuedStopForTree(Tree))
                Coordinator?.NotifyRuptureKeepClaim(activeClaim, pollutionIncreased, carried);
            else
                Coordinator?.EndClaim(activeClaim, true, pollutionIncreased);
            activeClaim = null;

            if (hasMorePacks && TryAdvanceToNextStop())
                JumpToToil(prepareStopToil);
            else
                JumpToToil(afterStopsToil);
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
    }

    private void ConfigureAfterStopsToil(Toil toil)
    {
        toil.initAction = () =>
        {
            Coordinator?.EndAllClaimsForJob(job);
            activeClaim = null;
            job.SetTarget(TreeInd, LocalTargetInfo.Invalid);

            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried == null || carried.stackCount <= 0)
            {
                finished = true;
                EndJobWith(JobCondition.Succeeded);
                return;
            }

            // A stop was skipped mid-trip and the pawn still holds leftover
            // wastepacks; return them to central storage if available.
            if (StoreUtility.TryFindBestBetterStoreCellFor(
                    carried, pawn, pawn.Map, StoragePriority.Unstored, pawn.Faction, out IntVec3 storeCell) &&
                storeCell.IsValid &&
                pawn.CanReach(storeCell, PathEndMode.ClosestTouch, pawn.NormalMaxDanger()) &&
                pawn.Reserve(storeCell, job, 1, -1, null, false))
            {
                job.SetTarget(CellInd, storeCell);
                return;
            }

            pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
            finished = true;
            EndJobWith(JobCondition.Succeeded);
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
    }

    private void ConfigureDropLeftoverToil(Toil toil)
    {
        toil.initAction = () =>
        {
            if (pawn.carryTracker.CarriedThing != null)
                pawn.carryTracker.TryDropCarriedThing(Cell, ThingPlaceMode.Near, out _);
            finished = true;
            EndJobWith(JobCondition.Succeeded);
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
    }

    private List<PoluxWasteStop> CollectPlannedStops()
    {
        List<PoluxWasteStop> stops = new List<PoluxWasteStop>();
        if (Tree != null && Cell.IsValid)
            stops.Add(new PoluxWasteStop(Tree, Cell));

        List<LocalTargetInfo> queueTrees = job.targetQueueA;
        List<LocalTargetInfo> queueCells = job.targetQueueB;
        if (queueTrees != null && queueCells != null)
        {
            int count = Math.Min(queueTrees.Count, queueCells.Count);
            for (int i = 0; i < count; i++)
            {
                if (queueTrees[i].Thing is Plant tree && queueCells[i].Cell.IsValid)
                    stops.Add(new PoluxWasteStop(tree, queueCells[i].Cell));
            }
        }
        return stops;
    }

    private void WriteStopsToJob(List<PoluxWasteStop> stops)
    {
        if (stops.Count == 0)
            return;

        job.SetTarget(TreeInd, stops[0].Tree);
        job.SetTarget(CellInd, stops[0].Cell);

        job.targetQueueA?.Clear();
        job.targetQueueB?.Clear();

        if (stops.Count > 1)
        {
            job.targetQueueA ??= new List<LocalTargetInfo>(stops.Count - 1);
            job.targetQueueB ??= new List<LocalTargetInfo>(stops.Count - 1);
            for (int i = 1; i < stops.Count; i++)
            {
                job.targetQueueA.Add(stops[i].Tree);
                job.targetQueueB.Add(stops[i].Cell);
            }
        }
    }

    private void TrimExcessStops(int maxStops)
    {
        if (maxStops < 1)
            return;

        List<LocalTargetInfo> queueTrees = job.targetQueueA;
        List<LocalTargetInfo> queueCells = job.targetQueueB;
        if (queueTrees == null || queueCells == null)
            return;

        PoluxWasteCoordinator coordinator = Coordinator;
        while (1 + queueTrees.Count > maxStops && queueTrees.Count > 0)
        {
            int last = queueTrees.Count - 1;
            Plant excessTree = queueTrees[last].Thing as Plant;
            queueTrees.RemoveAt(last);
            if (last < queueCells.Count)
                queueCells.RemoveAt(last);

            if (excessTree != null && coordinator != null &&
                excessTree != Tree && !HasQueuedStopForTree(excessTree))
            {
                PoluxWasteClaim excessClaim = coordinator.GetClaimForTree(excessTree, pawn, job);
                coordinator.EndClaim(excessClaim, false, false);
            }
        }
    }

    private bool HasQueuedStopForTree(Plant tree)
    {
        if (tree == null || job.targetQueueA == null)
            return false;
        for (int i = 0; i < job.targetQueueA.Count; i++)
        {
            if (job.targetQueueA[i].Thing == tree)
                return true;
        }
        return false;
    }

    private static bool ListContainsTree(List<PoluxWasteStop> stops, Plant tree)
    {
        if (tree == null || stops == null)
            return false;
        for (int i = 0; i < stops.Count; i++)
        {
            if (stops[i].Tree == tree)
                return true;
        }
        return false;
    }

    private bool TryAdvanceToNextStop()
    {
        List<LocalTargetInfo> queueTrees = job.targetQueueA;
        List<LocalTargetInfo> queueCells = job.targetQueueB;
        if (queueTrees == null || queueCells == null ||
            queueTrees.Count == 0 || queueCells.Count == 0)
        {
            job.SetTarget(TreeInd, LocalTargetInfo.Invalid);
            return false;
        }

        int nextIndex = 0;
        int bestDistance = int.MaxValue;
        int bestThingId = int.MaxValue;
        for (int i = 0; i < Math.Min(queueTrees.Count, queueCells.Count); i++)
        {
            Plant candidate = queueTrees[i].Thing as Plant;
            if (candidate != null && PoluxTeamworkService.IsPrimedForDelivery(candidate) &&
                IsTreeEligibleForStop(candidate) && IsCellReadyForStop(candidate, queueCells[i].Cell))
            {
                int distance = candidate.Position.DistanceToSquared(pawn.Position);
                if (distance < bestDistance ||
                    (distance == bestDistance &&
                     (candidate.thingIDNumber < bestThingId ||
                      (candidate.thingIDNumber == bestThingId && i < nextIndex))))
                {
                    nextIndex = i;
                    bestDistance = distance;
                    bestThingId = candidate.thingIDNumber;
                }
            }
        }

        LocalTargetInfo nextTree = queueTrees[nextIndex];
        LocalTargetInfo nextCell = queueCells[nextIndex];
        queueTrees.RemoveAt(nextIndex);
        queueCells.RemoveAt(nextIndex);

        job.SetTarget(TreeInd, nextTree);
        job.SetTarget(CellInd, nextCell);
        return nextTree.Thing is Plant && nextCell.IsValid;
    }

    private bool IsTreeEligibleForStop(Plant tree)
    {
        if (tree == null || tree.Destroyed || !tree.Spawned)
            return false;
        Building_PoluxRootEnricher terraformer =
            PoluxTerraformerUtility.FindTerraformerAt(tree.Map, tree.Position);
        if (terraformer == null || !terraformer.WasteAutomationEnabled ||
            terraformer.WasteRuptureFailed)
            return false;
        PoluxWasteCoordinator coordinator = Coordinator;
        return coordinator != null && coordinator.IsTreeReady(tree, true);
    }

    private bool IsCellReadyForStop(Plant tree, IntVec3 cell)
    {
        if (pawn?.Map == null || !cell.IsValid)
            return false;
        if (!cell.InAllowedArea(pawn) || cell.IsForbidden(pawn))
            return false;
        if (!PoluxWasteUtility.IsCellClearForDrop(pawn.Map, cell))
            return false;
        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        if (props == null ||
            !PoluxWasteUtility.HasCleanDissolutionPocket(pawn.Map, tree, props, cell))
            return false;
        return pawn.CanReach(cell, PathEndMode.OnCell, pawn.NormalMaxDanger());
    }

    private JobCondition EnsureClaimsOnLoad()
    {
        if (claimsInitialized)
            return JobCondition.Ongoing;
        if (pawn?.Map == null)
            return JobCondition.Ongoing;

        // Resuming while returning leftover packs to storage (no tree target).
        if (Tree == null && pawn.carryTracker?.CarriedThing != null)
        {
            claimsInitialized = true;
            if (Cell.IsValid)
                pawn.Reserve(job.targetB, job, 1, -1, null, false);
            return JobCondition.Ongoing;
        }

        if (job.targetB.IsValid)
            pawn.Reserve(job.targetB, job, 1, -1, null, false);
        if (job.targetC.IsValid)
            pawn.Reserve(job.targetC, job, 1, -1, null, false);

        Thing pack = job.targetA.Thing;
        if (pack != null && !pack.Destroyed)
            pawn.Reserve(pack, job, 1, -1, null, false);

        List<LocalTargetInfo> queueTrees = job.targetQueueA;
        List<LocalTargetInfo> queueCells = job.targetQueueB;
        if (queueTrees != null && queueCells != null)
        {
            int count = Math.Min(queueTrees.Count, queueCells.Count);
            for (int i = 0; i < count; i++)
            {
                if (queueTrees[i].IsValid)
                    pawn.Reserve(queueTrees[i], job, 1, -1, null, false);
                if (queueCells[i].IsValid)
                    pawn.Reserve(queueCells[i], job, 1, -1, null, false);
            }
        }

        PoluxWasteCoordinator coordinator = Coordinator;
        if (coordinator == null || !coordinator.RebuildClaimsForJob(pawn, job))
            return JobCondition.Incompletable;

        activeClaim = coordinator.GetClaimForTree(Tree, pawn, job);
        claimsInitialized = true;
        return JobCondition.Ongoing;
    }

    private JobCondition CommonFailCondition()
    {
        if (finished)
            return JobCondition.Ongoing;
        if (pawn?.Map == null || !PoluxWasteUtility.FeatureAvailable(pawn.Map))
            return JobCondition.Incompletable;
        return JobCondition.Ongoing;
    }

    // Final, uncached validation immediately before the drop and rupture.
    private bool CanRuptureAt(IntVec3 cell)
    {
        if (pawn?.Map == null || !PoluxWasteUtility.FeatureAvailable(pawn.Map))
            return false;

        Plant tree = Tree;
        Building_PoluxRootEnricher terraformer = Terraformer;
        if (tree == null || tree.Destroyed || !tree.Spawned ||
            terraformer == null || !terraformer.WasteAutomationEnabled ||
            terraformer.WasteRuptureFailed)
            return false;

        PoluxWasteCoordinator coordinator = Coordinator;
        if (coordinator == null || activeClaim == null ||
            !coordinator.IsClaimActive(activeClaim, pawn, job))
            return false;
        if (!coordinator.IsTreeOperational(tree, true))
            return false;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        return props != null &&
            PoluxWasteUtility.HasCleanDissolutionPocket(
                pawn.Map, tree, props, cell);
    }
}
