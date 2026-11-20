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

public sealed class CompProperties_ImperialPassengerTransporter : CompProperties_Transporter
{
    public CompProperties_ImperialPassengerTransporter()
    {
        massCapacity = float.PositiveInfinity;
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
        CanDepartFromFacility && ServiceAvailable && IsPassenger(thing);

    private static bool ServiceAvailable =>
        ImperialLogisticsUtility.CheckOperationalServiceStatus() == EligibilityRejectionReason.None;

    private bool CanDepartFromFacility =>
        parent.Spawned && IsCommissioned(parent) && IsOwnedMap(parent.Map.Parent);

    internal static bool IsOwnedMap(MapParent mapParent) =>
        mapParent != null && mapParent.Spawned && mapParent.HasMap &&
        mapParent.Faction == Faction.OfPlayer;

    internal static bool TryFindFacilityLandingCell(MapParent mapParent, out IntVec3 cell)
    {
        cell = IntVec3.Invalid;
        if (!IsOwnedMap(mapParent))
            return false;

        Map map = mapParent.Map;
        Building terminal = ImperialLogisticsUtility.FindDispatchTerminalOnMap(map);
        if (IsCommissioned(terminal) && TryFindLandingCell(map, terminal.Position, out cell))
            return true;
        Building beacon = ImperialLogisticsUtility.FindReceivingBeaconOnMap(map);
        return IsCommissioned(beacon) && TryFindLandingCell(map, beacon.Position, out cell);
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

    private bool DestinationIsValid(MapParent destination) =>
        parent.Spawned && destination != parent.Map.Parent &&
        TryFindFacilityLandingCell(destination, out _);

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!CanDepartFromFacility)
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
        if (!CanDepartFromFacility)
            return "PoluxKeeper_ImperialBlock_Unavailable".Translate();
        if (!ServiceAvailable)
            return ImperialLogisticsUtility.RejectionReasonText(
                ImperialLogisticsUtility.CheckOperationalServiceStatus(), parent.Map);
        if (Transporter.AnythingLeftToLoad || Transporter.innerContainer.Count == 0 ||
            Transporter.innerContainer.Any(thing => !IsPassenger(thing)))
            return "PoluxKeeper_Shuttle_WaitForPassengers".Translate();
        if (!TryFindLandingCell(parent.Map, parent.Position, out _))
            return "PoluxKeeper_Shuttle_NoDepartureCell".Translate();
        return null;
    }

    private void ChooseDestination()
    {
        var options = Find.WorldObjects.MapParents.Where(DestinationIsValid)
            .Select(s => new FloatMenuOption(s.LabelCap, () => Launch(s))).ToList();
        if (options.Count == 0)
            options.Add(new FloatMenuOption("PoluxKeeper_Shuttle_NoDestination".Translate(), null));
        Find.WindowStack.Add(new FloatMenu(options));
    }

    private void Launch(MapParent destination)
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
        flight.Initialize(map.Tile, destination);
        flight.SetFaction(Faction.OfPlayer);
        Transporter.innerContainer.TryTransferAllToContainer(flight.GetDirectlyHeldThings(), false);
        Transporter.CancelLoad(map);
        Find.WorldObjects.Add(flight);
    }

    // Mobile animals can walk aboard even when every colonist is on the manifest.
    // Downed animals still use the vanilla hauling job.
    public override void CompTickRare()
    {
        if (!CanDepartFromFacility || !ServiceAvailable || !Transporter.AnythingLeftToLoad)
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

    public override Vector3 DrawPos
    {
        get
        {
            if (!InFlight)
                return base.DrawPos;

            float progress = Mathf.Clamp01(
                (float)(Find.TickManager.TicksGame - departureTick) / (arrivalTick - departureTick));
            Vector3 start = Find.WorldGrid.GetTileCenter(origin);
            return origin.Layer == Tile.Layer
                ? Tile.Layer.Origin + Vector3.Slerp(start, Find.WorldGrid.GetTileCenter(Tile), progress)
                : Vector3.Lerp(origin.Layer.Origin + start, base.DrawPos, progress);
        }
    }

    public void Initialize(PlanetTile from, MapParent destination)
    {
        origin = from;
        Tile = destination.Tile;
        destinationId = destination.ID;
        departureTick = Find.TickManager.TicksGame;
        // Tile IDs are local to their layer. For cross-layer flights, measure the
        // angle between the two world positions instead of mixing tile IDs.
        float distance = from.Layer == Tile.Layer
            ? Find.WorldGrid.ApproxDistanceInTiles(from, Tile)
            : Find.WorldGrid.ApproxDistanceInTiles(GenMath.SphericalDistance(
                Find.WorldGrid.GetTileCenter(from).normalized, Find.WorldGrid.GetTileCenter(Tile).normalized));
        arrivalTick = departureTick + ImperialShipmentRules.EstimateFlightTicks(distance);
        nextAttemptTick = arrivalTick;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref passengers, "passengers", this);
        Scribe_Values.Look(ref origin, "origin", PlanetTile.Invalid);
        Scribe_Values.Look(ref destinationId, "destinationId", -1);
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
        MapParent destination = Find.WorldObjects.MapParents.Find(mapParent => mapParent.ID == destinationId);
        if (emergencyLanding)
        {
            if (CompImperialPassengerShuttle.IsOwnedMap(destination) &&
                TryFindEmergencyCell(destination.Map, out IntVec3 emergencyCell))
                DisembarkAt(destination.Map, emergencyCell);
            return;
        }

        if (CompImperialPassengerShuttle.TryFindFacilityLandingCell(destination, out IntVec3 cell))
            DisembarkAt(destination.Map, cell);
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
        var options = Find.WorldObjects.MapParents.Where(CompImperialPassengerShuttle.IsOwnedMap)
            .Select(s => new FloatMenuOption(s.LabelCap, () =>
            {
                if (!CompImperialPassengerShuttle.IsOwnedMap(s))
                    return;
                emergencyLanding = true;
                if (Tile == s.Tile)
                {
                    destinationId = s.ID;
                    TryLand();
                }
                else
                {
                    Initialize(Tile, s);
                }
            })).ToList();
        if (options.Count == 0)
            options.Add(new FloatMenuOption("PoluxKeeper_Shuttle_NoDestination".Translate(), null));
        Find.WindowStack.Add(new FloatMenu(options));
    }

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
