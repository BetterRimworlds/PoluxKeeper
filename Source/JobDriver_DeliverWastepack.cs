using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Hauls exactly one wastepack from a normal source to the reserved cell, drops
// it, and invokes the vanilla dissolution effect for that single pack. The
// pack is never destroyed while it is still carried by a pawn.
public class JobDriver_DeliverWastepack : JobDriver
{
    private const TargetIndex PackInd = TargetIndex.A;
    private const TargetIndex CellInd = TargetIndex.B;
    private const TargetIndex TreeInd = TargetIndex.C;

    private PoluxWasteClaim claim;
    private bool ruptured;
    private bool pollutionIncreased;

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
        return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        globalFailConditions.Clear();
        globalFinishActions.Clear();

        globalFinishActions.Add(condition =>
        {
            Coordinator?.EndClaim(claim, condition == JobCondition.Succeeded && ruptured,
                pollutionIncreased);
        });

        if (CurToilIndex >= 0)
        {
            // Resuming after a load. The map and its things may not be spawned
            // during SetupToils, so rebuild the claim on the first driver tick.
            AddEndCondition(EnsureClaimOnLoad);
        }

        AddEndCondition(CommonFailCondition);

        this.FailOnDestroyedOrNull(TreeInd);
        this.FailOn(() => Tree == null || !Tree.Spawned);
        this.FailOnDestroyedOrNull(PackInd);
        this.FailOnForbidden(PackInd);

        Toil claimToil = ToilMaker.MakeToil("PoluxWasteClaim");
        claimToil.initAction = () =>
        {
            if (claim == null)
                claim = Coordinator?.TryClaim(Tree, pawn, job, Pack, Cell);
            if (claim == null)
                EndJobWith(JobCondition.Incompletable);
        };
        claimToil.defaultCompleteMode = ToilCompleteMode.Instant;
        yield return claimToil;

        Toil gotoSource = Toils_Goto.GotoThing(
                PackInd, PathEndMode.ClosestTouch, canGotoSpawnedParent: true)
            .FailOnSomeonePhysicallyInteracting(PackInd);
        yield return gotoSource;

        yield return Toils_Haul.StartCarryThing(
            PackInd,
            putRemainderInQueue: false,
            subtractNumTakenFromJobCount: true,
            failIfStackCountLessThanJobCount: false,
            reserve: true,
            canTakeFromInventory: true);

        yield return VerifySinglePackToil();
        yield return Toils_Goto.GotoCell(CellInd, PathEndMode.OnCell);
        yield return DropPackToil();
        yield return RuptureToil();
    }

    private Toil VerifySinglePackToil()
    {
        Toil toil = ToilMaker.MakeToil("PoluxVerifySinglePack");
        toil.initAction = () =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried == null ||
                carried.def != PoluxWasteUtility.WastepackDef ||
                carried.stackCount != 1)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            if (claim != null)
            {
                claim.Pack = carried;
                claim.Delivered = false;
            }
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
        return toil;
    }

    private Toil DropPackToil()
    {
        Toil toil = ToilMaker.MakeToil("PoluxDropPack");
        toil.initAction = () =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried == null ||
                carried.def != PoluxWasteUtility.WastepackDef ||
                carried.stackCount != 1)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            if (!CanRuptureAt(Cell))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            // Check and drop in the same toil: another stack cannot merge in
            // between, and Direct placement refuses a blocked cell instead of
            // silently falling back to a nearby one.
            if (!PoluxWasteUtility.IsCellClearForDrop(pawn.Map, Cell) ||
                !PoluxWasteUtility.HasCleanDissolutionPocket(
                    pawn.Map, Tree, PoluxWasteUtility.PumpProps(Tree), Cell))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            if (!pawn.carryTracker.TryDropCarriedThing(
                    Cell, ThingPlaceMode.Direct, out Thing dropped) ||
                dropped != carried ||
                !dropped.Spawned ||
                dropped.Position != Cell ||
                dropped.stackCount != 1)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            // TryStartCarry already reserved the carried thing; keep it
            // reserved while it sits on the ground. The reservation is released
            // by the job tracker on success, failure, death, or downing.
            if (!pawn.Reserve(dropped, job, 1, 1, null, false))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            if (claim != null)
            {
                claim.Pack = dropped;
                claim.Cell = Cell;
                claim.Delivered = true;
            }
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
        return toil;
    }

    private Toil RuptureToil()
    {
        Toil toil = ToilMaker.MakeToil("PoluxRupturePack");
        toil.initAction = () =>
        {
            Thing pack = claim?.Pack;
            if (pack == null || pack.Destroyed || !pack.Spawned ||
                pack.def != PoluxWasteUtility.WastepackDef ||
                pack.Position != Cell || pack.stackCount != 1 ||
                pack.IsForbidden(pawn))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            if (!CanRuptureAt(Cell))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            CompDissolution dissolution = pack.TryGetComp<CompDissolution>();
            if (dissolution == null)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            int before = pawn.Map.pollutionGrid.TotalPollution;
            try
            {
                // The same public method the vanilla dissolution tick uses:
                // it releases pollution for exactly one pack and destroys it.
                dissolution.TriggerDissolutionEvent(1);
            }
            catch (Exception exception)
            {
                Log.Error("PoluxKeeper: failed to rupture a delivered wastepack: " +
                    exception);
                EndJobWith(JobCondition.Errored);
                return;
            }

            int after = pawn.Map.pollutionGrid.TotalPollution;
            pollutionIncreased = after > before;
            ruptured = true;
            if (!pollutionIncreased)
            {
                Log.Warning("PoluxKeeper: a delivered wastepack released no " +
                    "pollution; pausing automation for this tree.");
            }
            EndJobWith(JobCondition.Succeeded);
        };
        toil.defaultCompleteMode = ToilCompleteMode.Instant;
        return toil;
    }

    private JobCondition EnsureClaimOnLoad()
    {
        if (claim != null)
            return JobCondition.Ongoing;
        if (pawn?.Map == null)
            return JobCondition.Ongoing;

        // Re-assert the reservations in case an older or interrupted save did
        // not retain them. Reserve is idempotent for this pawn and job.
        if (!pawn.Reserve(job.targetB, job, 1, -1, null, false) ||
            !pawn.Reserve(job.targetC, job, 1, -1, null, false))
            return JobCondition.Incompletable;

        Thing pack = job.targetA.Thing;
        if (pack != null && !pawn.Reserve(pack, job, 1, -1, null, false))
            return JobCondition.Incompletable;

        claim = Coordinator?.GetOrRebuildClaim(pawn, job);
        return claim != null ? JobCondition.Ongoing : JobCondition.Incompletable;
    }

    private JobCondition CommonFailCondition()
    {
        if (ruptured)
            return JobCondition.Ongoing;
        if (pawn?.Map == null || !PoluxWasteUtility.FeatureAvailable(pawn.Map))
            return JobCondition.Incompletable;

        Plant tree = Tree;
        Building_PoluxRootEnricher terraformer = Terraformer;
        if (tree == null || tree.Destroyed || !tree.Spawned ||
            terraformer == null || !terraformer.WasteAutomationEnabled ||
            terraformer.WasteRuptureFailed)
            return JobCondition.Incompletable;

        if (!Cell.InAllowedArea(pawn))
            return JobCondition.Incompletable;

        if (claim == null)
            return CurToilIndex <= 0 ? JobCondition.Ongoing : JobCondition.Incompletable;

        PoluxWasteCoordinator coordinator = Coordinator;
        if (coordinator == null ||
            !coordinator.IsClaimActive(claim, pawn, job))
            return JobCondition.Incompletable;

        if (CurToilIndex > 0 && !coordinator.IsTreeOperational(tree, false))
            return JobCondition.Incompletable;

        if (claim.Delivered)
        {
            Thing pack = claim.Pack;
            if (pack == null || pack.Destroyed || !pack.Spawned ||
                pack.Position != claim.Cell || pack.IsForbidden(pawn))
                return JobCondition.Incompletable;
        }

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
        if (coordinator == null || claim == null ||
            !coordinator.IsClaimActive(claim, pawn, job))
            return false;
        if (!coordinator.IsTreeOperational(tree, true))
            return false;

        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(tree);
        return props != null &&
            PoluxWasteUtility.HasCleanDissolutionPocket(
                pawn.Map, tree, props, cell);
    }
}
