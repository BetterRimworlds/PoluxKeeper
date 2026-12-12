/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 * Licensed under the MIT License.
 */

using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace BetterRimworlds.PoluxKeeper;

// Shared rules for carrying passengers who cannot reliably board on their own.
// Passenger eligibility stays in CompImperialPassengerShuttle.IsPassenger; this
// class only decides whether an already-eligible passenger needs help.
internal static class ImperialPassengerAssistedUtility
{
    private static JobDef carryJobDef;

    internal static JobDef CarryJobDef =>
        carryJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(
            "PoluxKeeper_CarryPassengerToShuttle");

    internal static bool RequiresSubduing(Pawn pawn) =>
        pawn != null && !pawn.Dead && !pawn.Downed && pawn.Spawned &&
        pawn.InAggroMentalState;

    internal static bool NeedsAssistance(
        Pawn pawn, CompImperialPassengerShuttle shuttle)
    {
        if (pawn == null || pawn.Dead || shuttle == null)
            return false;
        if (!CompImperialPassengerShuttle.IsPassenger(pawn))
            return false;

        if (pawn.Downed || pawn.health.InPainShock ||
            !pawn.health.capacities.CanBeAwake)
            return true;
        if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving))
            return true;
        if (pawn.InMentalState)
            return true;
        if (pawn.DevelopmentalStage.Baby())
            return true;
        if (pawn.health.hediffSet.HasHediff(HediffDefOf.Dementia))
            return true;
        return false;
    }

    internal static void PruneLostPassengers(CompTransporter transporter)
    {
        if (transporter?.leftToLoad == null)
            return;

        for (int i = transporter.leftToLoad.Count - 1; i >= 0; i--)
        {
            TransferableOneWay entry = transporter.leftToLoad[i];
            if (entry?.things == null)
            {
                transporter.leftToLoad.RemoveAt(i);
                continue;
            }

            for (int j = entry.things.Count - 1; j >= 0; j--)
            {
                if (!(entry.things[j] is Pawn pawn))
                    continue;
                if (!pawn.Dead && !pawn.Destroyed &&
                    CompImperialPassengerShuttle.IsPassenger(pawn) &&
                    (pawn.Spawned || pawn.ParentHolder is Pawn_CarryTracker ||
                     pawn.ParentHolder == transporter))
                    continue;

                entry.things.RemoveAt(j);
                if (entry.CountToTransfer > entry.things.Count)
                    entry.AdjustTo(entry.things.Count);
            }

            if (entry.things.Count == 0)
                transporter.leftToLoad.RemoveAt(i);
        }
    }

    internal static bool IsSelectedInLeftToLoad(
        CompTransporter transporter, Pawn pawn)
    {
        if (transporter?.leftToLoad == null || pawn == null)
            return false;

        for (int i = 0; i < transporter.leftToLoad.Count; i++)
        {
            TransferableOneWay entry = transporter.leftToLoad[i];
            if (entry?.things == null)
                continue;
            int count = Math.Min(Math.Max(0, entry.CountToTransfer),
                entry.things.Count);
            for (int j = 0; j < count; j++)
            {
                if (entry.things[j] == pawn)
                    return true;
            }
        }
        return false;
    }

    internal static int AssistedPassengerCount(CompTransporter transporter)
    {
        if (transporter?.leftToLoad == null)
            return 0;

        CompImperialPassengerShuttle shuttle =
            transporter.parent?.TryGetComp<CompImperialPassengerShuttle>();
        if (shuttle == null)
            return 0;

        int assisted = 0;
        for (int i = 0; i < transporter.leftToLoad.Count; i++)
        {
            TransferableOneWay entry = transporter.leftToLoad[i];
            List<Thing> things = entry?.things;
            if (things == null)
                continue;
            int count = Math.Min(Math.Max(0, entry.CountToTransfer),
                things.Count);
            for (int j = 0; j < count; j++)
            {
                if (things[j] is Pawn pawn && NeedsAssistance(pawn, shuttle))
                    assisted++;
            }
        }
        return assisted;
    }

    internal static bool HasAssistedLeftToLoad(CompTransporter transporter) =>
        AssistedPassengerCount(transporter) > 0;

    // One shuttle reservation slot per assisted passenger, so carriers can
    // collect in parallel. StackCount_All skips the building's stack of 1.
    internal static int ShuttleReserveSlots(CompTransporter transporter) =>
        Math.Max(1, AssistedPassengerCount(transporter));

    internal static bool CanBeCarrier(Pawn pawn, Map map, bool forCombat = false)
    {
        if (pawn == null || map == null || pawn.Dead || pawn.Downed ||
            !pawn.Spawned || pawn.Map != map)
            return false;
        if (pawn.InMentalState)
            return false;
        if (pawn.DevelopmentalStage.Baby())
            return false;
        if (!pawn.IsFreeColonist)
            return false;
        if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) ||
            !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Moving))
            return false;
        if (forCombat && pawn.WorkTagIsDisabled(WorkTags.Violent))
            return false;
        return true;
    }

    internal static bool TryFindCarryJob(
        Pawn carrier, CompTransporter transporter, out Job job,
        Pawn onlyPassenger = null)
    {
        job = null;
        if (transporter?.Map == null || transporter.parent == null)
            return false;
        if (!CanBeCarrier(carrier, transporter.Map))
            return false;

        CompImperialPassengerShuttle shuttle =
            transporter.parent.TryGetComp<CompImperialPassengerShuttle>();
        if (shuttle == null || !shuttle.ShowsBoarding ||
            !shuttle.BoardingOperational)
            return false;
        if (NeedsAssistance(carrier, shuttle))
            return false;
        if (!transporter.AnythingLeftToLoad)
            return false;
        if (carrier.carryTracker?.CarriedThing != null)
            return false;
        if (!carrier.CanReserve(
                transporter.parent, ShuttleReserveSlots(transporter),
                ReservationManager.StackCount_All))
            return false;

        Pawn best = null;
        int bestDistance = int.MaxValue;
        for (int i = 0; i < transporter.leftToLoad.Count; i++)
        {
            TransferableOneWay entry = transporter.leftToLoad[i];
            List<Thing> things = entry?.things;
            if (things == null)
                continue;
            int count = Math.Min(Math.Max(0, entry.CountToTransfer),
                things.Count);
            for (int j = 0; j < count; j++)
            {
                if (!(things[j] is Pawn passenger) || passenger == carrier)
                    continue;
                if (onlyPassenger != null && passenger != onlyPassenger)
                    continue;
                if (!NeedsAssistance(passenger, shuttle))
                    continue;
                if (RequiresSubduing(passenger))
                    continue;
                if (!passenger.Spawned || passenger.Map != transporter.Map)
                    continue;
                if (!carrier.CanReserveAndReach(
                        passenger, PathEndMode.ClosestTouch, Danger.Deadly))
                    continue;
                if (!carrier.CanReach(
                        transporter.parent, PathEndMode.Touch, Danger.Deadly))
                    continue;

                int distance = passenger.Position.DistanceToSquared(carrier.Position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = passenger;
                }
            }
        }

        if (best == null || CarryJobDef == null)
            return false;

        job = JobMaker.MakeJob(CarryJobDef, best, transporter.parent);
        job.count = 1;
        return true;
    }

    internal static bool TryFindCarryJob(
        Pawn carrier, List<CompTransporter> transporters, out Job job,
        Pawn onlyPassenger = null)
    {
        job = null;
        if (transporters == null)
            return false;
        for (int i = 0; i < transporters.Count; i++)
        {
            if (TryFindCarryJob(carrier, transporters[i], out job, onlyPassenger))
                return true;
        }
        return false;
    }

    internal static bool HasPendingCarryJob(Pawn pawn, Job candidate)
    {
        if (pawn?.jobs == null || candidate == null)
            return false;
        if (IsSameCarryJob(pawn.CurJob, candidate))
            return true;
        foreach (QueuedJob queued in pawn.jobs.jobQueue)
        {
            if (IsSameCarryJob(queued?.job, candidate))
                return true;
        }
        return false;
    }

    private static bool IsSameCarryJob(Job a, Job b) =>
        a != null && b != null && a.def == b.def &&
        a.targetA.Thing == b.targetA.Thing &&
        a.targetB.Thing == b.targetB.Thing;

    internal static bool IsAssistedPassengerOnGroup(Pawn pawn, int groupID)
    {
        if (pawn?.Map == null || groupID < 0)
            return false;

        var transporters = new List<CompTransporter>();
        TransporterUtility.GetTransportersInGroup(groupID, pawn.Map, transporters);
        bool found = false;
        for (int i = 0; i < transporters.Count; i++)
        {
            CompTransporter transporter = transporters[i];
            CompImperialPassengerShuttle shuttle =
                transporter?.parent?.TryGetComp<CompImperialPassengerShuttle>();
            if (shuttle == null)
                continue;
            if (IsSelectedInLeftToLoad(transporter, pawn) &&
                NeedsAssistance(pawn, shuttle))
            {
                found = true;
                break;
            }
        }
        transporters.Clear();
        return found;
    }

    // Keeps one capable colonist outside per assisted passenger and names the
    // passenger that colonist should carry. Everyone else may board.
    internal static bool TryGetReservedPassenger(
        Pawn pawn, Map map, int groupID, out Pawn passenger)
    {
        passenger = null;
        if (pawn == null || map == null || groupID < 0 || !CanBeCarrier(pawn, map))
            return false;

        var transporters = new List<CompTransporter>();
        TransporterUtility.GetTransportersInGroup(groupID, map, transporters);

        var assisted = new List<Pawn>();
        var passengerShuttles = new Dictionary<Pawn, Thing>();
        CompImperialPassengerShuttle shuttle = null;
        for (int i = 0; i < transporters.Count; i++)
        {
            CompTransporter transporter = transporters[i];
            CompImperialPassengerShuttle found =
                transporter?.parent?.TryGetComp<CompImperialPassengerShuttle>();
            if (found == null)
                continue;
            shuttle ??= found;
            AppendAssisted(transporter, found, assisted, passengerShuttles);
        }

        if (shuttle == null || assisted.Count == 0 || NeedsAssistance(pawn, shuttle))
        {
            transporters.Clear();
            return false;
        }

        Pawn committed = CommittedPassenger(pawn, assisted);
        if (committed != null)
        {
            passenger = committed;
            transporters.Clear();
            return true;
        }

        var claimedPassengers = new HashSet<Pawn>();
        var claimedCarriers = new HashSet<Pawn>();
        IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < spawned.Count; i++)
        {
            Pawn other = spawned[i];
            Pawn taken = CommittedPassenger(other, assisted);
            if (taken == null)
                continue;
            claimedPassengers.Add(taken);
            claimedCarriers.Add(other);
        }

        var open = new List<Pawn>();
        for (int i = 0; i < assisted.Count; i++)
        {
            Pawn candidate = assisted[i];
            if (!candidate.Spawned || candidate.Map != map)
                continue;
            if (claimedPassengers.Contains(candidate))
                continue;
            open.Add(candidate);
        }
        if (open.Count == 0)
        {
            transporters.Clear();
            return false;
        }

        var candidates = new List<Pawn>();
        for (int i = 0; i < spawned.Count; i++)
        {
            Pawn candidate = spawned[i];
            if (claimedCarriers.Contains(candidate))
                continue;
            // A colonist already holding something else cannot start a carry, so
            // reserving them would leave the passenger waiting.
            if (candidate.carryTracker?.CarriedThing != null)
                continue;
            if (!IsReserveCandidate(candidate, map, groupID, transporters, shuttle))
                continue;
            candidates.Add(candidate);
        }
        if (!candidates.Contains(pawn))
        {
            transporters.Clear();
            return false;
        }

        var usedCarriers = new HashSet<Pawn>();
        var usedPassengers = new HashSet<Pawn>();
        Pawn assigned = null;
        while (usedPassengers.Count < open.Count &&
               usedCarriers.Count < candidates.Count)
        {
            Pawn bestPassenger = null;
            Pawn bestCarrier = null;
            int bestDistance = int.MaxValue;
            int bestPassengerId = int.MaxValue;
            int bestCarrierId = int.MaxValue;
            for (int i = 0; i < open.Count; i++)
            {
                Pawn target = open[i];
                if (usedPassengers.Contains(target))
                    continue;
                passengerShuttles.TryGetValue(target, out Thing targetShuttle);
                for (int j = 0; j < candidates.Count; j++)
                {
                    Pawn candidate = candidates[j];
                    if (usedCarriers.Contains(candidate))
                        continue;
                    if (!candidate.CanReach(
                            target, PathEndMode.ClosestTouch, Danger.Deadly))
                        continue;
                    if (targetShuttle != null &&
                        !candidate.CanReach(
                            targetShuttle, PathEndMode.Touch, Danger.Deadly))
                        continue;
                    int distance = target.Position.DistanceToSquared(candidate.Position);
                    int passengerId = target.thingIDNumber;
                    int carrierId = candidate.thingIDNumber;
                    if (distance < bestDistance ||
                        (distance == bestDistance && passengerId < bestPassengerId) ||
                        (distance == bestDistance && passengerId == bestPassengerId &&
                         carrierId < bestCarrierId))
                    {
                        bestPassenger = target;
                        bestCarrier = candidate;
                        bestDistance = distance;
                        bestPassengerId = passengerId;
                        bestCarrierId = carrierId;
                    }
                }
            }
            if (bestCarrier == null)
                break;

            usedCarriers.Add(bestCarrier);
            usedPassengers.Add(bestPassenger);
            if (bestCarrier == pawn)
                assigned = bestPassenger;
        }

        transporters.Clear();
        if (assigned == null)
            return false;
        passenger = assigned;
        return true;
    }

    private static void AppendAssisted(
        CompTransporter transporter, CompImperialPassengerShuttle shuttle,
        List<Pawn> assisted, Dictionary<Pawn, Thing> passengerShuttles)
    {
        if (transporter?.leftToLoad == null)
            return;

        for (int i = 0; i < transporter.leftToLoad.Count; i++)
        {
            TransferableOneWay entry = transporter.leftToLoad[i];
            List<Thing> things = entry?.things;
            if (things == null)
                continue;
            int count = Math.Min(Math.Max(0, entry.CountToTransfer),
                things.Count);
            for (int j = 0; j < count; j++)
            {
                if (things[j] is Pawn pawn &&
                    NeedsAssistance(pawn, shuttle) &&
                    !assisted.Contains(pawn))
                {
                    assisted.Add(pawn);
                    if (transporter.parent != null)
                        passengerShuttles[pawn] = transporter.parent;
                }
            }
        }
    }

    private static bool IsReserveCandidate(
        Pawn pawn, Map map, int groupID, List<CompTransporter> transporters,
        CompImperialPassengerShuttle shuttle)
    {
        if (!CanBeCarrier(pawn, map) || NeedsAssistance(pawn, shuttle))
            return false;
        if (pawn.mindState?.duty?.transportersGroup == groupID)
            return true;

        for (int i = 0; i < transporters.Count; i++)
        {
            if (IsSelectedInLeftToLoad(transporters[i], pawn))
                return true;
        }
        return false;
    }

    private static Pawn CommittedPassenger(Pawn carrier, List<Pawn> assisted)
    {
        if (carrier?.carryTracker?.CarriedThing is Pawn carried &&
            assisted.Contains(carried))
            return carried;

        Pawn current = TargetedPassenger(carrier?.CurJob, assisted);
        if (current != null)
            return current;

        if (carrier?.jobs?.jobQueue == null)
            return null;
        foreach (QueuedJob queued in carrier.jobs.jobQueue)
        {
            Pawn waiting = TargetedPassenger(queued?.job, assisted);
            if (waiting != null)
                return waiting;
        }
        return null;
    }

    private static Pawn TargetedPassenger(Job job, List<Pawn> assisted)
    {
        if (job == null || CarryJobDef == null || job.def != CarryJobDef)
            return null;
        return job.targetA.Thing is Pawn pawn && assisted.Contains(pawn)
            ? pawn
            : null;
    }

    internal static void TrySubdueHostilePassengers(
        CompImperialPassengerShuttle shuttle)
    {
        if (!TryFindSubdueTarget(shuttle, out Pawn target))
            return;

        Map map = shuttle.parent.Map;
        if (map == null)
            return;

        var candidates = new List<Pawn>();
        IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
        int existingResponders = 0;
        for (int i = 0; i < spawned.Count; i++)
        {
            Pawn candidate = spawned[i];
            if (candidate == target || candidate.Dead ||
                !candidate.IsFreeColonist)
                continue;

            bool alreadyAttacking =
                candidate.CurJobDef == JobDefOf.AttackMelee &&
                candidate.CurJob?.targetA.Thing == target;
            if (alreadyAttacking)
            {
                if (CanBeCarrier(candidate, map, forCombat: true))
                    existingResponders++;
                continue;
            }
            if (!CanBeCarrier(candidate, map, forCombat: true))
                continue;
            if (NeedsAssistance(candidate, shuttle))
                continue;
            if (candidate.carryTracker?.CarriedThing != null)
                continue;
            if (candidate.CurJobDef == CarryJobDef)
                continue;
            if (!candidate.CanReach(target, PathEndMode.Touch, Danger.Deadly))
                continue;
            candidates.Add(candidate);
        }

        int remaining = Math.Max(0, 5 - existingResponders);
        if (remaining == 0)
        {
            candidates.Clear();
            return;
        }

        candidates.Sort((a, b) =>
        {
            int skillA = MeleeLevel(a);
            int skillB = MeleeLevel(b);
            if (skillA != skillB)
                return skillB.CompareTo(skillA);

            int distanceA = a.Position.DistanceToSquared(target.Position);
            int distanceB = b.Position.DistanceToSquared(target.Position);
            if (distanceA != distanceB)
                return distanceA.CompareTo(distanceB);

            return a.thingIDNumber.CompareTo(b.thingIDNumber);
        });

        int responders = Math.Min(remaining, candidates.Count);
        for (int i = 0; i < responders; i++)
        {
            Pawn responder = candidates[i];
            if (responder.jobs == null)
                continue;
            if (responder.CurJobDef == JobDefOf.AttackMelee &&
                responder.CurJob?.targetA.Thing == target)
                continue;

            Job job = JobMaker.MakeJob(JobDefOf.AttackMelee, target);
            responder.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        }
        candidates.Clear();
    }

    private static bool TryFindSubdueTarget(
        CompImperialPassengerShuttle shuttle, out Pawn target)
    {
        target = null;
        CompTransporter transporter = shuttle?.Transporter;
        if (transporter?.leftToLoad == null || shuttle.parent?.Map == null)
            return false;

        for (int i = 0; i < transporter.leftToLoad.Count; i++)
        {
            TransferableOneWay entry = transporter.leftToLoad[i];
            List<Thing> things = entry?.things;
            if (things == null)
                continue;
            int count = Math.Min(Math.Max(0, entry.CountToTransfer),
                things.Count);
            for (int j = 0; j < count; j++)
            {
                if (!(things[j] is Pawn pawn))
                    continue;
                if (pawn.Map != shuttle.parent.Map || !RequiresSubduing(pawn))
                    continue;
                if (!NeedsAssistance(pawn, shuttle))
                    continue;
                target = pawn;
                return true;
            }
        }
        return false;
    }

    internal static void TryBoardRecoveredPassengers(
        CompImperialPassengerShuttle shuttle)
    {
        CompTransporter transporter = shuttle?.Transporter;
        if (transporter?.leftToLoad == null || shuttle.parent?.Map == null)
            return;

        Map map = shuttle.parent.Map;
        for (int i = 0; i < transporter.leftToLoad.Count; i++)
        {
            TransferableOneWay entry = transporter.leftToLoad[i];
            List<Thing> things = entry?.things;
            if (things == null)
                continue;
            int count = Math.Min(Math.Max(0, entry.CountToTransfer),
                things.Count);
            for (int j = 0; j < count; j++)
            {
                if (!(things[j] is Pawn pawn) || pawn.Dead || !pawn.Spawned ||
                    pawn.Map != map || pawn.RaceProps.Animal)
                    continue;
                if (!CompImperialPassengerShuttle.IsPassenger(pawn))
                    continue;
                if (NeedsAssistance(pawn, shuttle) || RequiresSubduing(pawn))
                    continue;
                if (pawn.GetLord() != null)
                    continue;
                if (pawn.CurJobDef == JobDefOf.EnterTransporter ||
                    pawn.CurJobDef == CarryJobDef)
                    continue;

                // One recovered carrier stays per remaining dependent. Surplus
                // recovered pawns board instead of waiting with nothing to carry.
                if (CanBeCarrier(pawn, map) &&
                    transporter.groupID >= 0 &&
                    TryGetReservedPassenger(
                        pawn, map, transporter.groupID, out Pawn assigned))
                {
                    if (TryFindCarryJob(pawn, transporter, out Job carryJob, assigned))
                        pawn.jobs.TryTakeOrderedJob(carryJob, JobTag.Misc);
                    continue;
                }

                if (!pawn.CanReach(
                        shuttle.parent, PathEndMode.Touch, Danger.Deadly))
                    continue;

                pawn.jobs.TryTakeOrderedJob(
                    JobMaker.MakeJob(JobDefOf.EnterTransporter, shuttle.parent),
                    JobTag.Misc);
            }
        }
    }

    internal static bool HasAnyCapableCarrier(CompImperialPassengerShuttle shuttle)
    {
        Map map = shuttle?.parent?.Map;
        if (map == null)
            return false;

        IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < spawned.Count; i++)
        {
            Pawn pawn = spawned[i];
            if (!CanBeCarrier(pawn, map))
                continue;
            if (NeedsAssistance(pawn, shuttle))
                continue;
            return true;

        }
        return false;
    }

    private static int MeleeLevel(Pawn pawn)
    {
        SkillRecord record = pawn?.skills?.GetSkill(SkillDefOf.Melee);
        return record?.Level ?? 0;
    }
}

// Carries one assisted passenger to the shuttle with a dedicated toil chain.
// Do not reuse JobDriver_HaulToContainer: its minifiable/uninstall and physical
// interaction toils are built for items and fail immediately on pawns.
public sealed class JobDriver_CarryPassengerToShuttle : JobDriver
{
    private Pawn Passenger => job.targetA.Thing as Pawn;
    private Thing Shuttle => job.targetB.Thing;
    private CompImperialPassengerShuttle ShuttleComp =>
        Shuttle?.TryGetComp<CompImperialPassengerShuttle>();
    private CompTransporter Transporter => Shuttle?.TryGetComp<CompTransporter>();

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        Pawn passenger = Passenger;
        CompImperialPassengerShuttle shuttle = ShuttleComp;
        if (passenger == null || shuttle == null ||
            !shuttle.BoardingOperational)
            return false;
        if (!ImperialPassengerAssistedUtility.NeedsAssistance(passenger, shuttle))
            return false;
        if (ImperialPassengerAssistedUtility.RequiresSubduing(passenger))
            return false;

        job.count = 1;
        if (!pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed))
            return false;
        if (!pawn.Reserve(
                job.targetB, job,
                ImperialPassengerAssistedUtility.ShuttleReserveSlots(Transporter),
                ReservationManager.StackCount_All, null, errorOnFailed))
            return false;
        return true;
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        // Do not add a global FailOnDespawnedOrNull(TargetIndex.A): picking up
        // the passenger despawns them into pawn.carryTracker, which would fail
        // the carry toil immediately and loop the job in a single tick.
        this.FailOnDespawnedOrNull(TargetIndex.B);
        this.FailOn(() => !IsCarryStillValid());

        AddFinishAction(condition =>
        {
            if (condition == JobCondition.Succeeded)
                return;
            Pawn passenger = Passenger;
            if (passenger != null &&
                pawn.carryTracker?.CarriedThing == passenger)
            {
                pawn.carryTracker.TryDropCarriedThing(
                    pawn.Position, ThingPlaceMode.Near, out _);
            }
        });

        Toil gotoPassenger = Toils_Goto.GotoThing(
                TargetIndex.A, PathEndMode.ClosestTouch,
                canGotoSpawnedParent: true)
            .FailOnDespawnedOrNull(TargetIndex.A);
        yield return gotoPassenger;

        Toil pickUp = Toils_Haul.StartCarryThing(
            TargetIndex.A,
            putRemainderInQueue: false,
            subtractNumTakenFromJobCount: false,
            failIfStackCountLessThanJobCount: false,
            reserve: true,
            canTakeFromInventory: true);
        yield return pickUp;

        yield return Toils_Haul.CarryHauledThingToContainer()
            .FailOnDespawnedOrNull(TargetIndex.B)
            .FailOn(() => pawn.carryTracker?.CarriedThing != Passenger);

        yield return Toils_Haul.DepositHauledThingInContainer(
                TargetIndex.B, TargetIndex.None)
            .FailOn(() => pawn.carryTracker?.CarriedThing != Passenger);
    }

    private bool IsCarryStillValid()
    {
        Pawn passenger = Passenger;
        CompImperialPassengerShuttle shuttle = ShuttleComp;
        CompTransporter transporter = Transporter;
        if (passenger == null || shuttle == null || transporter == null)
            return false;
        if (passenger.Dead || passenger.Destroyed)
            return false;

        // Once the passenger is in hand, finish the carry unless the shuttle or
        // the job itself is gone. A recovered or waking passenger must not be
        // dropped halfway to the pad.
        if (pawn.carryTracker?.CarriedThing == passenger)
            return true;

        if (!passenger.Spawned)
            return false;
        if (!ImperialPassengerAssistedUtility.IsSelectedInLeftToLoad(
                transporter, passenger))
            return false;
        if (!ImperialPassengerAssistedUtility.NeedsAssistance(passenger, shuttle))
            return false;
        if (ImperialPassengerAssistedUtility.RequiresSubduing(passenger))
            return false;
        return true;
    }
}

// Normal Hauling work, so unselected colonists can help load dependents while
// selected colonists are handled by the shuttle's own loading lord.
public sealed class WorkGiver_LoadImperialPassengers : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override ThingRequest PotentialWorkThingRequest =>
        ThingRequest.ForGroup(ThingRequestGroup.Transporter);

    public override bool ShouldSkip(Pawn pawn, bool forced = false)
    {
        if (pawn?.Map == null)
            return true;

        List<Thing> transporters =
            pawn.Map.listerThings.ThingsInGroup(ThingRequestGroup.Transporter);
        for (int i = 0; i < transporters.Count; i++)
        {
            if (transporters[i].TryGetComp<CompImperialPassengerShuttle>() != null)
                return false;
        }
        return true;
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (!(t is ThingWithComps thing))
            return false;

        CompTransporter transporter = thing.TryGetComp<CompTransporter>();
        CompImperialPassengerShuttle shuttle =
            thing.TryGetComp<CompImperialPassengerShuttle>();
        if (transporter == null || shuttle == null || !shuttle.ShowsBoarding ||
            !shuttle.BoardingOperational)
            return false;
        if (!transporter.AnythingLeftToLoad)
            return false;
        if (!ImperialPassengerAssistedUtility.CanBeCarrier(pawn, pawn?.Map))
            return false;
        if (!pawn.CanReserve(t))
            return false;

        return ImperialPassengerAssistedUtility.TryFindCarryJob(
            pawn, transporter, out _);
    }

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (!(t is ThingWithComps thing))
            return null;

        CompTransporter transporter = thing.TryGetComp<CompTransporter>();
        if (transporter == null)
            return null;

        return ImperialPassengerAssistedUtility.TryFindCarryJob(
            pawn, transporter, out Job job) ? job : null;
    }
}

// Adds mental-state passengers to the Pawns tab. Vanilla filters them out before
// the dialog ever builds its transferable list.
[HarmonyPatch(typeof(Dialog_LoadTransporters), "AddPawnsToTransferables")]
internal static class ImperialShuttleIncludeAssistedPatch
{
    private static readonly AccessTools.FieldRef<Dialog_LoadTransporters,
        List<CompTransporter>> TransportersRef =
        CreateFieldRef<List<CompTransporter>>("transporters");

    private static readonly AccessTools.FieldRef<Dialog_LoadTransporters,
        List<TransferableOneWay>> TransferablesRef =
        CreateFieldRef<List<TransferableOneWay>>("transferables");

    private static AccessTools.FieldRef<Dialog_LoadTransporters, T>
        CreateFieldRef<T>(string fieldName)
    {
        return AccessTools.Field(typeof(Dialog_LoadTransporters), fieldName) == null
            ? null
            : AccessTools.FieldRefAccess<Dialog_LoadTransporters, T>(fieldName);
    }

    private static void Postfix(Dialog_LoadTransporters __instance)
    {
        if (__instance == null || TransportersRef == null ||
            TransferablesRef == null)
            return;

        List<CompTransporter> transporters = TransportersRef(__instance);
        List<TransferableOneWay> transferables = TransferablesRef(__instance);
        if (transporters == null || transporters.Count == 0 ||
            transferables == null)
            return;

        CompImperialPassengerShuttle shuttle = null;
        for (int i = 0; i < transporters.Count; i++)
        {
            shuttle = transporters[i]?.parent?
                .TryGetComp<CompImperialPassengerShuttle>();
            if (shuttle != null)
                break;
        }
        if (shuttle == null || !shuttle.ShowsBoarding ||
            !shuttle.BoardingOperational)
            return;

        Map map = transporters[0].Map;
        if (map == null)
            return;

        var present = new HashSet<Pawn>();
        for (int i = 0; i < transferables.Count; i++)
        {
            if (transferables[i]?.AnyThing is Pawn pawn)
                present.Add(pawn);
        }

        IReadOnlyList<Pawn> spawned = map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < spawned.Count; i++)
        {
            Pawn pawn = spawned[i];
            if (present.Contains(pawn))
                continue;
            if (!ImperialPassengerAssistedUtility.NeedsAssistance(pawn, shuttle))
                continue;

            var transferable = new TransferableOneWay();
            transferable.things.Add(pawn);
            transferables.Add(transferable);
        }
    }
}

// The lord's load giver is the earliest point where a selected colonist looks
// for boarding work. Reserved carriers receive assisted-carry jobs before
// vanilla can send them to the ramp. One carrier stays per assisted passenger.
[HarmonyPatch(typeof(JobGiver_LoadTransporters), "TryGiveJob")]
internal static class ImperialShuttleCarryJobGiverPatch
{
    private static bool Prefix(Pawn pawn, ref Job __result)
    {
        int groupID = pawn?.mindState?.duty?.transportersGroup ?? -1;
        if (groupID < 0 || pawn.Map == null)
            return true;

        var transporters = new List<CompTransporter>();
        TransporterUtility.GetTransportersInGroup(groupID, pawn.Map, transporters);

        bool ourShuttle = false;
        bool assistedLeft = false;
        for (int i = 0; i < transporters.Count; i++)
        {
            CompImperialPassengerShuttle shuttle =
                transporters[i]?.parent?
                    .TryGetComp<CompImperialPassengerShuttle>();
            if (shuttle == null || !shuttle.BoardingOperational)
                continue;

            ourShuttle = true;
            if (ImperialPassengerAssistedUtility.NeedsAssistance(pawn, shuttle))
            {
                __result = null;
                transporters.Clear();
                return false;
            }
            if (ImperialPassengerAssistedUtility.HasAssistedLeftToLoad(
                    transporters[i]))
            {
                assistedLeft = true;
                break;
            }
        }

        if (!ourShuttle || !assistedLeft)
        {
            transporters.Clear();
            return true;
        }

        if (!ImperialPassengerAssistedUtility.CanBeCarrier(pawn, pawn.Map))
        {
            transporters.Clear();
            return true;
        }

        if (!ImperialPassengerAssistedUtility.TryGetReservedPassenger(
                pawn, pawn.Map, groupID, out Pawn assigned))
        {
            transporters.Clear();
            return true;
        }

        if (ImperialPassengerAssistedUtility.TryFindCarryJob(
                pawn, transporters, out Job job, assigned))
        {
            if (ImperialPassengerAssistedUtility.HasPendingCarryJob(pawn, job))
            {
                __result = null;
                transporters.Clear();
                return false;
            }
            __result = job;
            transporters.Clear();
            return false;
        }

        __result = null;
        transporters.Clear();
        return false;
    }
}

// Assisted passengers wait for a carrier instead of walking to the ramp
// themselves. This also lets a recovered mental-state passenger board normally
// once NeedsAssistance becomes false.
[HarmonyPatch(typeof(JobGiver_EnterTransporter), "TryGiveJob")]
internal static class ImperialShuttleEnterJobGiverPatch
{
    private static bool Prefix(Pawn pawn, ref Job __result)
    {
        int groupID = pawn?.mindState?.duty?.transportersGroup ?? -1;
        if (groupID < 0)
            return true;

        if (ImperialPassengerAssistedUtility.IsAssistedPassengerOnGroup(
                pawn, groupID))
        {
            __result = null;
            return false;
        }

        // One capable colonist stays outside per assisted passenger.
        if (pawn.Map != null &&
            ImperialPassengerAssistedUtility.TryGetReservedPassenger(
                pawn, pawn.Map, groupID, out _))
        {
            __result = null;
            return false;
        }
        return true;
    }
}

// Keep vanilla's hauling path away from assisted passengers so each one keeps
// a single carrier.
[HarmonyPatch(typeof(LoadTransportersJobUtility), nameof(LoadTransportersJobUtility.FindThingToLoad))]
internal static class ImperialShuttleVanillaHaulFilterPatch
{
    private static void Postfix(
        CompTransporter transporter, ref ThingCount __result)
    {
        if (!(__result.Thing is Pawn pawn))
            return;

        CompImperialPassengerShuttle shuttle =
            transporter?.parent?.TryGetComp<CompImperialPassengerShuttle>();
        if (shuttle == null)
            return;

        if (ImperialPassengerAssistedUtility.NeedsAssistance(pawn, shuttle))
            __result = default;
    }
}

// CompShuttle's autoload rebuilds leftToLoad from AllSendablePawns, which
// excludes mental-state pawns. Never let that path run on the passenger shuttle.
[HarmonyPatch(typeof(CompShuttle), "CheckAutoload")]
internal static class ImperialShuttleAutoloadPatch
{
    private static bool Prefix(CompShuttle __instance) =>
        !(__instance is CompImperialPassengerShuttle);
}
