/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 * Licensed under the MIT License.
 */

using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

public sealed class CompProperties_ImperialPassengerShuttle : CompProperties_Shuttle
{
    public CompProperties_ImperialPassengerShuttle()
    {
        compClass = typeof(CompImperialPassengerShuttle);
    }
}

// Reuse vanilla's shuttle manifest and boarding jobs, not its quest or launch logic.
public sealed class CompImperialPassengerShuttle : CompShuttle
{
    private static JobDef BoardAnimalJob =>
        DefDatabase<JobDef>.GetNamed("PoluxKeeper_BoardImperialShuttle");

    internal static bool IsPassenger(Thing thing) =>
        thing is Pawn pawn && !pawn.Dead && pawn.Faction == Faction.OfPlayer &&
        (pawn.IsFreeColonist && !pawn.IsQuestLodger() ||
         pawn.RaceProps.Animal && pawn.playerSettings?.SupportsAllowedAreas == true);

    public override bool IsAllowed(Thing thing) =>
        parent.Spawned && IsCommissioned(parent) && ServiceAvailable && IsPassenger(thing);

    internal static bool ServiceAvailable =>
        ImperialLogisticsUtility.CheckOperationalServiceStatus() == EligibilityRejectionReason.None;

    internal static Building FindFacility(Settlement settlement, bool dispatch)
    {
        if (settlement == null || !settlement.HasMap ||
            !ImperialLogisticsUtility.IsPlayerSettlementMap(settlement.Map))
            return null;

        Building facility = dispatch
            ? ImperialLogisticsUtility.FindDispatchTerminalOnMap(settlement.Map)
            : ImperialLogisticsUtility.FindReceivingBeaconOnMap(settlement.Map);
        return IsCommissioned(facility) ? facility : null;
    }

    private static bool IsCommissioned(Thing facility) =>
        facility?.Faction == Faction.OfPlayer && (facility switch
        {
            Building_ImperialDispatchTerminal terminal => terminal.ImperialCommissioned,
            Building_ImperialReceivingBeacon beacon => beacon.ImperialCommissioned,
            _ => false
        });

    internal static bool IsLandingCell(IntVec3 cell, Map map) =>
        cell.InBounds(map) && cell.Standable(map) && !cell.Roofed(map) && !cell.Fogged(map);

    internal static bool TryFindLandingCell(Map map, IntVec3 near, out IntVec3 cell)
    {
        foreach (IntVec3 candidate in GenRadial.RadialCellsAround(near, 12, useCenter: true))
        {
            if (IsLandingCell(candidate, map))
            {
                cell = candidate;
                return true;
            }
        }
        cell = IntVec3.Invalid;
        return false;
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        // Saves predating passenger service have no transporter group recorded.
        if (respawningAfterLoad && Transporter.groupID == 0 && Transporter.leftToLoad == null &&
            Transporter.innerContainer.Count == 0)
            Transporter.groupID = -1;
    }

    private bool DestinationIsValid(Settlement settlement)
    {
        if (!parent.Spawned || settlement == null || settlement == parent.Map.Parent ||
            settlement.Tile.Layer != parent.Map.Tile.Layer)
            return false;

        Building facility = FindFacility(settlement, dispatch: parent is Building_ImperialReceivingBeacon);
        return facility != null && TryFindLandingCell(settlement.Map, facility.Position, out _);
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!parent.Spawned || !IsCommissioned(parent) ||
            !ImperialLogisticsUtility.IsPlayerSettlementMap(parent.Map))
            yield break;

        var command = new Command_Action
        {
            defaultLabel = "PoluxKeeper_Shuttle_Launch".Translate(),
            defaultDesc = "PoluxKeeper_Shuttle_LaunchDesc".Translate(),
            icon = CompLaunchable.LaunchCommandTex,
            alsoClickIfOtherInGroupClicked = false,
            action = ChooseDestination
        };
        string reason = DepartureBlock();
        if (reason != null)
            command.Disable(reason);
        yield return command;
    }

    public override string CompInspectStringExtra() => null;

    private string DepartureBlock()
    {
        if (!parent.Spawned || !IsCommissioned(parent))
            return "PoluxKeeper_ImperialBlock_Unavailable".Translate();
        if (!ServiceAvailable)
            return ImperialLogisticsUtility.RejectionReasonText(
                ImperialLogisticsUtility.CheckOperationalServiceStatus(), parent.Map);
        if (Transporter.AnythingLeftToLoad || Transporter.innerContainer.Count == 0 ||
            Transporter.innerContainer.Any(thing => !IsPassenger(thing)))
            return "PoluxKeeper_Shuttle_WaitForPassengers".Translate();
        if (Transporter.OverMassCapacity)
            return "CommandLaunchGroupFailOverMassCapacity".Translate();
        if (!TryFindLandingCell(parent.Map, parent.Position, out _))
            return "PoluxKeeper_Shuttle_NoDepartureCell".Translate();
        return null;
    }

    private void ChooseDestination()
    {
        var options = Find.WorldObjects.Settlements.Where(DestinationIsValid)
            .Select(s => new FloatMenuOption(s.LabelCap, () => Launch(s))).ToList();
        if (options.Count == 0)
            options.Add(new FloatMenuOption("PoluxKeeper_Shuttle_NoDestination".Translate(), null));
        Find.WindowStack.Add(new FloatMenu(options));
    }

    private void Launch(Settlement destination)
    {
        string reason = DepartureBlock();
        if (reason != null || !DestinationIsValid(destination))
        {
            Messages.Message(reason ?? "PoluxKeeper_Shuttle_NoDestination".Translate(),
                parent, MessageTypeDefOf.RejectInput, historical: false);
            return;
        }

        var flight = (WorldObject_ImperialPassengerShuttle)WorldObjectMaker.MakeWorldObject(
            DefDatabase<WorldObjectDef>.GetNamed("PoluxKeeper_ImperialPassengerShuttle"));
        Map map = parent.Map;
        flight.Initialize(map.Tile, destination, parent is Building_ImperialReceivingBeacon);
        flight.SetFaction(Faction.OfPlayer);
        Transporter.innerContainer.TryTransferAllToContainer(flight.GetDirectlyHeldThings(), false);
        Transporter.CancelLoad(map);
        Find.WorldObjects.Add(flight);
    }

    // Mobile animals can walk aboard even when every colonist is on the manifest.
    // Downed animals still use the vanilla hauling job.
    public override void CompTickRare()
    {
        if (!parent.Spawned || !IsCommissioned(parent) || !ServiceAvailable || !Transporter.AnythingLeftToLoad)
            return;

        List<Pawn> animals = Transporter.leftToLoad.SelectMany(entry => entry.things)
            .OfType<Pawn>().Where(p => p.RaceProps.Animal && p.Map == parent.Map &&
                !p.Downed && !p.InMentalState && p.CurJobDef != BoardAnimalJob && IsPassenger(p))
            .Distinct()
            .ToList();
        foreach (Pawn animal in animals)
        {
            if (animal.CanReach(parent, PathEndMode.Touch, Danger.Deadly))
                animal.jobs.TryTakeOrderedJob(JobMaker.MakeJob(BoardAnimalJob, parent), JobTag.Misc);
        }
    }
}

public sealed class JobDriver_BoardImperialShuttle : JobDriver
{
    public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedOrNull(TargetIndex.A);
        this.FailOn(() => pawn.Downed || pawn.InMentalState ||
            TargetA.Thing.TryGetComp<CompImperialPassengerShuttle>() is not { } shuttle ||
            !shuttle.IsAllowed(pawn) || !shuttle.Transporter.LeftToLoadContains(pawn));
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() =>
        {
            CompTransporter transporter = TargetA.Thing.TryGetComp<CompTransporter>();
            pawn.DeSpawn();
            if (!transporter.innerContainer.TryAdd(pawn))
                GenSpawn.Spawn(pawn, transporter.parent.Position, transporter.Map);
        });
    }
}

public sealed class WorldObject_ImperialPassengerShuttle : WorldObject, IThingHolder
{
    private ThingOwner<Thing> passengers;
    private PlanetTile origin = PlanetTile.Invalid;
    private int destinationId = -1;
    private bool destinationIsDispatch;
    private bool emergencyLanding;
    private int departureTick;
    private int arrivalTick;
    private int nextAttemptTick;

    public WorldObject_ImperialPassengerShuttle()
    {
        passengers = new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
    }

    public ThingOwner GetDirectlyHeldThings() => passengers;

    public void GetChildHolders(List<IThingHolder> outChildren) =>
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, passengers);

    private bool InFlight => Find.TickManager.TicksGame < arrivalTick;

    public override Vector3 DrawPos => InFlight
        ? Vector3.Slerp(Find.WorldGrid.GetTileCenter(origin), base.DrawPos,
            Mathf.Clamp01((float)(Find.TickManager.TicksGame - departureTick) / (arrivalTick - departureTick)))
        : base.DrawPos;

    public void Initialize(PlanetTile from, Settlement destination, bool dispatch)
    {
        origin = from;
        Tile = destination.Tile;
        destinationId = destination.ID;
        destinationIsDispatch = dispatch;
        departureTick = Find.TickManager.TicksGame;
        arrivalTick = departureTick + ImperialShipmentRules.EstimateFlightTicks(
            Find.WorldGrid.ApproxDistanceInTiles(from, Tile));
        nextAttemptTick = arrivalTick;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref passengers, "passengers", this);
        Scribe_Values.Look(ref origin, "origin", PlanetTile.Invalid);
        Scribe_Values.Look(ref destinationId, "destinationId", -1);
        Scribe_Values.Look(ref destinationIsDispatch, "destinationIsDispatch");
        Scribe_Values.Look(ref emergencyLanding, "emergencyLanding");
        Scribe_Values.Look(ref departureTick, "departureTick");
        Scribe_Values.Look(ref arrivalTick, "arrivalTick");
        Scribe_Values.Look(ref nextAttemptTick, "nextAttemptTick");
    }

    protected override void Tick()
    {
        base.Tick();
        if (Find.TickManager.TicksGame >= nextAttemptTick)
            TryLand();
    }

    private void TryLand()
    {
        nextAttemptTick = Find.TickManager.TicksGame + ImperialLogisticsConstants.HoldingRetryIntervalTicks;
        Settlement destination = ImperialLogisticsUtility.FindSettlementById(destinationId);
        if (emergencyLanding)
        {
            if (CanLandAtSettlement(destination) && TryFindEmergencyCell(destination.Map, out IntVec3 cell))
                DisembarkAt(destination.Map, cell);
            return;
        }

        Building facility = CompImperialPassengerShuttle.FindFacility(destination, destinationIsDispatch);
        if (facility != null)
            Disembark(facility.Map, facility.Position);
    }

    private void Disembark(Map map, IntVec3 near)
    {
        if (CompImperialPassengerShuttle.TryFindLandingCell(map, near, out IntVec3 cell))
            DisembarkAt(map, cell);
    }

    private void DisembarkAt(Map map, IntVec3 cell)
    {
        passengers.TryDropAll(cell, map, ThingPlaceMode.Near,
            nearPlaceValidator: c => CompImperialPassengerShuttle.IsLandingCell(c, map));
        if (passengers.Count == 0)
        {
            Messages.Message("PoluxKeeper_Shuttle_Arrived".Translate(map.Parent.LabelCap),
                new TargetInfo(cell, map), MessageTypeDefOf.TaskCompletion);
            Destroy();
        }
    }

    public override string GetInspectString() =>
        "PoluxKeeper_Shuttle_Manifest".Translate(passengers.Count) + "\n" +
        (InFlight
            ? "PoluxKeeper_ImperialFreight_ETA".Translate((arrivalTick - Find.TickManager.TicksGame).ToStringTicksToPeriod())
            : "PoluxKeeper_Shuttle_Holding".Translate());

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo gizmo in base.GetGizmos())
            yield return gizmo;
        if (InFlight)
            yield break;

        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_Shuttle_EmergencyLanding".Translate(),
            defaultDesc = "PoluxKeeper_Shuttle_EmergencyLandingDesc".Translate(),
            icon = CompLaunchable.LaunchCommandTex,
            action = ChooseAlternateLanding
        };
    }

    private void ChooseAlternateLanding()
    {
        var options = Find.WorldObjects.Settlements.Where(CanLandAtSettlement)
            .Select(s => new FloatMenuOption(s.LabelCap, () =>
            {
                if (!CanLandAtSettlement(s))
                    return;
                emergencyLanding = true;
                if (Tile == s.Tile)
                {
                    destinationId = s.ID;
                    TryLand();
                }
                else
                {
                    Initialize(Tile, s, dispatch: false);
                }
            })).ToList();
        if (options.Count == 0)
            options.Add(new FloatMenuOption("PoluxKeeper_Shuttle_NoDestination".Translate(), null));
        Find.WindowStack.Add(new FloatMenu(options));
    }

    private bool CanLandAtSettlement(Settlement settlement) =>
        settlement != null && settlement.HasMap && settlement.Tile.Layer == Tile.Layer &&
        ImperialLogisticsUtility.IsPlayerSettlementMap(settlement.Map);

    private static bool TryFindEmergencyCell(Map map, out IntVec3 cell)
    {
        if (CompImperialPassengerShuttle.TryFindLandingCell(map, map.Center, out cell))
            return true;
        foreach (IntVec3 candidate in map.AllCells)
        {
            if (CompImperialPassengerShuttle.IsLandingCell(candidate, map))
            {
                cell = candidate;
                return true;
            }
        }
        return false;
    }
}
