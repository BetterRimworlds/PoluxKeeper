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
        compClass = typeof(CompImperialPassengerTransporter);
        massCapacity = float.PositiveInfinity;
    }
}

public sealed class CompImperialPassengerTransporter : CompTransporter
{
    public override void PostExposeData()
    {
        base.PostExposeData();
        // Saves predating passenger service have no transporter data recorded,
        // which leaves innerContainer null and groupID at 0 after Scribe_Deep/Scribe_Values.
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            innerContainer ??= new ThingOwner<Thing>(this);
            ReconcileLeftToLoadWithContents();
            if (groupID == 0 && leftToLoad == null && innerContainer.Count == 0)
                groupID = -1;
        }
    }

    // Older saves can still list cargo as waiting to load after it has already
    // been moved into the container, which blocks the shuttle from launching.
    private void ReconcileLeftToLoadWithContents()
    {
        if (leftToLoad == null || innerContainer == null)
            return;

        for (int i = leftToLoad.Count - 1; i >= 0; i--)
        {
            TransferableOneWay transferable = leftToLoad[i];
            if (transferable?.things == null)
            {
                leftToLoad.RemoveAt(i);
                continue;
            }

            int alreadyLoaded = transferable.things
                .Where(thing => thing != null && innerContainer.Contains(thing))
                .Sum(thing => thing.stackCount);
            if (alreadyLoaded <= 0)
                continue;

            int remaining = transferable.CountToTransfer - alreadyLoaded;
            if (remaining <= 0)
                leftToLoad.RemoveAt(i);
            else
                transferable.AdjustTo(remaining);
        }
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra() =>
        parent.TryGetComp<CompImperialPassengerShuttle>()?.ShowsBoarding == true
            ? base.CompGetGizmosExtra()
            : Enumerable.Empty<Gizmo>();

    public override string CompInspectStringExtra() =>
        parent.TryGetComp<CompImperialPassengerShuttle>()?.ShowsBoarding == true
            ? base.CompInspectStringExtra()
            : null;
}

// Reuse vanilla's shuttle manifest and boarding jobs, not its quest or launch logic.
public sealed class CompImperialPassengerShuttle : CompShuttle
{
    private const int MaxPoluxSeedStacks = 6;
    private const int MaxPoluxSeeds = 450;
    private const string PoluxSeedDefName = "PoluxSeed";
    private const string FertilizerPackDefName = "CBC_FertilizerPack";

    internal static ThingDef ShuttleDef =>
        DefDatabase<ThingDef>.GetNamed("PoluxKeeper_ImperialLandedShuttle");

    private static ThingDef ShuttleIncomingDef =>
        DefDatabase<ThingDef>.GetNamedSilentFail("PoluxKeeper_ImperialShuttleIncoming");

    private static ThingDef ShuttleLeavingDef =>
        DefDatabase<ThingDef>.GetNamedSilentFail("PoluxKeeper_ImperialShuttleLeaving");

    private static JobDef BoardAnimalJob =>
        DefDatabase<JobDef>.GetNamed("PoluxKeeper_BoardImperialShuttle");

    private bool IsVessel => parent.def == ShuttleDef;

    // Keep the old facility comps so existing manifests and boarded passengers
    // can finish their trip, but send new manifests to the landed vessel.
    internal bool ShowsBoarding
    {
        get
        {
            if (IsVessel)
                return true;
            CompTransporter transporter = Transporter;
            return transporter != null &&
                (transporter.AnythingLeftToLoad || (transporter.innerContainer?.Count ?? 0) > 0);
        }
    }

    internal static bool IsPassenger(Thing thing) =>
        thing is Pawn pawn && !pawn.Dead && pawn.Faction == Faction.OfPlayer &&
        (pawn.IsFreeColonist && !pawn.IsQuestLodger() ||
         pawn.RaceProps.Animal && pawn.playerSettings?.SupportsAllowedAreas == true);

    public override bool IsAllowed(Thing thing)
    {
        if (!ShowsBoarding || !CanOperateHere || !ServiceAvailable)
            return false;
        if (IsPassenger(thing))
            return true;
        if (thing?.def?.defName != PoluxSeedDefName && !IsMeal(thing) &&
            thing?.def?.defName != FertilizerPackDefName)
        {
            return false;
        }

        if (IsMeal(thing))
            return true;

        CompTransporter transporter = Transporter;
        if (transporter?.innerContainer == null)
            return false;

        IEnumerable<Thing> otherCargo = transporter.innerContainer
            .Concat(transporter.leftToLoad?.SelectMany(entry => entry.things) ?? Enumerable.Empty<Thing>())
            .Where(item => item != thing && item.def.defName == PoluxSeedDefName);
        return otherCargo.Count() < MaxPoluxSeedStacks &&
            otherCargo.Sum(item => item.stackCount) + thing.stackCount <= MaxPoluxSeeds;
    }

    private static bool IsMeal(Thing thing) =>
        thing?.def?.ingestible != null &&
        thing.def.ingestible.foodType.HasFlag(FoodTypeFlags.Meal);

    private static bool ServiceAvailable =>
        ImperialLogisticsUtility.CheckOperationalServiceStatus() == EligibilityRejectionReason.None;

    private bool CanOperateHere =>
        parent.Spawned && (IsVessel ? parent.Faction == Faction.OfPlayer : IsCommissioned(parent)) &&
        IsOwnedMap(parent.Map.Parent);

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
        if (IsCommissioned(terminal) && TryFindShuttlePad(map, terminal.Position, out cell))
            return true;
        Building beacon = ImperialLogisticsUtility.FindReceivingBeaconOnMap(map);
        return IsCommissioned(beacon) && TryFindShuttlePad(map, beacon.Position, out cell);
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

    private static bool TryFindShuttlePad(Map map, IntVec3 near, out IntVec3 cell)
    {
        ThingDef def = ShuttleDef;
        foreach (IntVec3 candidate in GenRadial.RadialCellsAround(near, 12, useCenter: true))
        {
            if (GenAdj.OccupiedRect(candidate, Rot4.North, def.size).All(c =>
                IsLandingCell(c, map) && c.GetAffordances(map).Contains(def.terrainAffordanceNeeded) &&
                c.GetThingList(map).All(t => t.def.category != ThingCategory.Building &&
                    t.def.category != ThingCategory.Pawn && t.def.category != ThingCategory.Item &&
                    !t.def.IsBlueprint && !t.def.IsFrame && t is not Skyfaller)))
            {
                cell = candidate;
                return true;
            }
        }
        cell = IntVec3.Invalid;
        return false;
    }

    private static Thing MakeVessel()
    {
        var shuttle = ThingMaker.MakeThing(ShuttleDef);
        shuttle.SetFaction(Faction.OfPlayer);
        return shuttle;
    }

    internal static Thing SpawnVesselImmediately(Map map, IntVec3 cell) =>
        GenSpawn.Spawn(MakeVessel(), cell, map, Rot4.North);

    // Stage the vessel (and any passengers) in a landing skyfaller so the
    // shuttle descends from the sky instead of appearing fully formed.
    internal static Skyfaller SpawnVesselArrival(Map map, IntVec3 cell, ThingOwner passengers,
        string arrivalMessageKey, string arrivalMessageArg)
    {
        ThingDef incomingDef = ShuttleIncomingDef;
        if (incomingDef == null)
            return null;

        var skyfaller = (Skyfaller_ImperialShuttleIncoming)SkyfallerMaker.MakeSkyfaller(incomingDef);
        skyfaller.ConfigureArrival(arrivalMessageKey, arrivalMessageArg);
        if (!skyfaller.innerContainer.TryAdd(MakeVessel()))
        {
            skyfaller.Destroy();
            return null;
        }
        passengers?.TryTransferAllToContainer(skyfaller.GetDirectlyHeldThings(), false);
        GenSpawn.Spawn(skyfaller, cell, map, Rot4.North);
        return skyfaller;
    }

    internal static Thing SpawnVessel(Map map, IntVec3 cell) =>
        SpawnVesselArrival(map, cell, null, "PoluxKeeper_Shuttle_Ready", null) ??
        SpawnVesselImmediately(map, cell);

    internal static void SpawnDepartureEffect(Map map, IntVec3 cell)
    {
        ThingDef leavingDef = ShuttleLeavingDef;
        if (leavingDef != null && cell.InBounds(map))
            SkyfallerMaker.SpawnSkyfaller(leavingDef, cell, map);
    }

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

    public override void PostExposeData()
    {
        base.PostExposeData();
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            requiredItems ??= new List<ThingDefCount>();
            requiredPawns ??= new List<Pawn>();
            pawnsToIgnoreIfDownedOfNotOnTheMap ??= new List<Pawn>();
        }
    }

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        // Saves predating passenger service have no transporter data recorded.
        CompTransporter transporter = Transporter;
        if (respawningAfterLoad && transporter != null)
        {
            transporter.innerContainer ??= new ThingOwner<Thing>(transporter);
            if (transporter.groupID == 0 && transporter.leftToLoad == null &&
                transporter.innerContainer.Count == 0)
                transporter.groupID = -1;
        }
    }

    private bool DestinationIsValid(MapParent destination) =>
        parent.Spawned && destination != parent.Map.Parent &&
        TryFindFacilityLandingCell(destination, out _);

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (!CanOperateHere)
            yield break;

        if (!IsVessel)
        {
            var call = new Command_Action
            {
                defaultLabel = "PoluxKeeper_Shuttle_Call".Translate(),
                defaultDesc = "PoluxKeeper_Shuttle_CallDesc".Translate(),
                icon = CompLaunchable.LaunchCommandTex,
                alsoClickIfOtherInGroupClicked = false,
                action = CallVessel
            };
            if (!ServiceAvailable)
                call.Disable(ImperialLogisticsUtility.RejectionReasonText(
                    ImperialLogisticsUtility.CheckOperationalServiceStatus(), parent.Map));
            yield return call;
        }

        if (!ShowsBoarding)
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

        if (IsVessel && Transporter != null && !Transporter.AnythingLeftToLoad &&
            (Transporter.innerContainer?.Count ?? 0) == 0)
        {
            yield return new Command_Action
            {
                defaultLabel = "PoluxKeeper_Shuttle_Dismiss".Translate(),
                defaultDesc = "PoluxKeeper_Shuttle_DismissDesc".Translate(),
                icon = TexCommand.ForbidOff,
                alsoClickIfOtherInGroupClicked = false,
                action = () =>
                {
                    if (parent.Spawned && Transporter != null && !Transporter.AnythingLeftToLoad &&
                        (Transporter.innerContainer?.Count ?? 0) == 0)
                    {
                        Map map = parent.Map;
                        IntVec3 cell = parent.Position;
                        parent.Destroy(DestroyMode.Vanish);
                        SpawnDepartureEffect(map, cell);
                    }
                }
            };
        }
    }

    private void CallVessel()
    {
        if (!CanOperateHere || !ServiceAvailable)
            return;

        Map map = parent.Map;
        Thing vessel = map.listerThings.ThingsOfDef(ShuttleDef)
                .FirstOrDefault(t => t.Faction == Faction.OfPlayer) ??
            map.listerThings.AllThings.OfType<Skyfaller_ImperialShuttleIncoming>().FirstOrDefault();
        if (vessel == null)
        {
            if (!TryFindShuttlePad(map, parent.Position, out IntVec3 cell))
            {
                Messages.Message("PoluxKeeper_Shuttle_NoPad".Translate(), parent,
                    MessageTypeDefOf.RejectInput, historical: false);
                return;
            }
            vessel = SpawnVessel(map, cell);
        }

        CameraJumper.TryJumpAndSelect(vessel);
    }

    public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn pawn) =>
        ShowsBoarding ? base.CompFloatMenuOptions(pawn) : Enumerable.Empty<FloatMenuOption>();

    public override IEnumerable<FloatMenuOption> CompMultiSelectFloatMenuOptions(IEnumerable<Pawn> pawns) =>
        ShowsBoarding ? base.CompMultiSelectFloatMenuOptions(pawns) : Enumerable.Empty<FloatMenuOption>();

    public override string CompInspectStringExtra() => null;

    private string DepartureBlock()
    {
        if (!CanOperateHere)
            return "PoluxKeeper_ImperialBlock_Unavailable".Translate();
        if (!ServiceAvailable)
            return ImperialLogisticsUtility.RejectionReasonText(
                ImperialLogisticsUtility.CheckOperationalServiceStatus(), parent.Map);
        if (Transporter?.innerContainer == null || Transporter.AnythingLeftToLoad ||
            Transporter.innerContainer.Count == 0 ||
            Transporter.innerContainer.Any(thing => !IsPassenger(thing) &&
                thing.def.defName != PoluxSeedDefName &&
                thing.def.defName != FertilizerPackDefName && !IsMeal(thing)))
            return "PoluxKeeper_Shuttle_WaitForPassengers".Translate();
        if (IsVessel
            ? GenAdj.OccupiedRect(parent.Position, parent.Rotation, parent.def.size).Any(c => c.Roofed(parent.Map))
            : !TryFindLandingCell(parent.Map, parent.Position, out _))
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
        if (IsVessel)
        {
            IntVec3 cell = parent.Position;
            parent.Destroy(DestroyMode.Vanish);
            SpawnDepartureEffect(map, cell);
        }
    }

    // Mobile animals can walk aboard even when every colonist is on the manifest.
    // Downed animals still use the vanilla hauling job.
    public override void CompTickRare()
    {
        if (!CanOperateHere || !ServiceAvailable || Transporter == null || !Transporter.AnythingLeftToLoad)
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

// Carries the landed vessel and its passengers down from the sky, then puts
// the vessel in the reserved pad and lets the base skyfaller place the rest.
public sealed class Skyfaller_ImperialShuttleIncoming : Skyfaller
{
    private string arrivalMessageKey;
    private string arrivalMessageArg;

    internal void ConfigureArrival(string messageKey, string messageArg)
    {
        arrivalMessageKey = messageKey;
        arrivalMessageArg = messageArg;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref arrivalMessageKey, "arrivalMessageKey");
        Scribe_Values.Look(ref arrivalMessageArg, "arrivalMessageArg");
    }

    protected override void SpawnThings()
    {
        ThingDef shuttleDef = CompImperialPassengerShuttle.ShuttleDef;
        Thing vessel = innerContainer.FirstOrDefault(thing => thing.def == shuttleDef);
        if (vessel != null)
        {
            innerContainer.Remove(vessel);
            GenSpawn.Spawn(vessel, Position, Map, Rot4.North);
        }
        base.SpawnThings();
    }

    protected override void Impact()
    {
        Map map = Map;
        IntVec3 position = Position;
        base.Impact();
        if (arrivalMessageKey.NullOrEmpty() || map == null)
            return;

        TaggedString text = arrivalMessageArg.NullOrEmpty()
            ? arrivalMessageKey.Translate()
            : arrivalMessageKey.Translate(arrivalMessageArg);
        Messages.Message(text, new TargetInfo(position, map), MessageTypeDefOf.TaskCompletion);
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
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            passengers ??= new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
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
            DisembarkAt(destination.Map, cell, landVessel: true);
    }

    private void DisembarkAt(Map map, IntVec3 cell, bool landVessel = false)
    {
        if (landVessel)
        {
            Skyfaller skyfaller = CompImperialPassengerShuttle.SpawnVesselArrival(
                map, cell, passengers, "PoluxKeeper_Shuttle_Arrived", map.Parent.LabelCap);
            if (skyfaller == null)
            {
                passengers.TryDropAll(cell, map, ThingPlaceMode.Near,
                    nearPlaceValidator: c => CompImperialPassengerShuttle.IsLandingCell(c, map));
                CompImperialPassengerShuttle.SpawnVesselImmediately(map, cell);
            }
            else if (passengers.Count > 0)
            {
                CellRect footprint = GenAdj.OccupiedRect(cell, Rot4.North,
                    CompImperialPassengerShuttle.ShuttleDef.size);
                passengers.TryDropAll(cell, map, ThingPlaceMode.Near,
                    nearPlaceValidator: c => CompImperialPassengerShuttle.IsLandingCell(c, map) &&
                        !footprint.Contains(c));
            }
            Destroy();
            return;
        }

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
