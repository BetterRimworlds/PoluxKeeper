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

using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace BetterRimworlds.PoluxKeeper;

public sealed class PlaceWorker_ImperialConstructionMarker : PlaceWorker
{
    private static ImperialFacilityRole RoleFor(BuildableDef def)
    {
        return def != null && def.defName == ImperialLogisticsUtility.ReceivingMarkerDefName
            ? ImperialFacilityRole.Receiving
            : ImperialFacilityRole.Dispatch;
    }

    public override bool IsBuildDesignatorVisible(BuildableDef def)
    {
        return ImperialLogisticsUtility.FeatureAvailable;
    }

    public override AcceptanceReport AllowsPlacing(
        BuildableDef checkingDef,
        IntVec3 loc,
        Rot4 rot,
        Map map,
        Thing thingToIgnore = null,
        Thing thing = null)
    {
        ImperialFacilityRole role = RoleFor(checkingDef);
        EligibilityRejectionReason reason =
            ImperialLogisticsUtility.CheckMapRequestEligibility(map, role, thingToIgnore);
        if (reason != EligibilityRejectionReason.None)
            return ImperialLogisticsUtility.RejectionReasonText(reason, map);

        // Ensure the footprint itself is unroofed and outdoors/clear for Imperial drop & construction.
        CellRect rect = GenAdj.OccupiedRect(loc, rot, checkingDef.Size);
        foreach (IntVec3 cell in rect)
        {
            if (!cell.InBounds(map) || cell.Fogged(map) || cell.Roofed(map))
                return "PoluxKeeper_ImperialReject_Location".Translate();
        }

        // For a Receiving Beacon, verify at least some unroofed standable cells around it.
        if (role == ImperialFacilityRole.Receiving)
        {
            int validUnloadCells = 0;
            CellRect zone = CellRect.CenteredOn(loc, ImperialLogisticsConstants.ReceivingZoneRadius);
            foreach (IntVec3 cell in zone)
            {
                if (ImperialLogisticsUtility.IsCellValidForUnloading(map, cell, loc))
                    validUnloadCells++;
            }
            if (validUnloadCells < 50)
                return "PoluxKeeper_ImperialReject_LandingZone".Translate();
        }

        return true;
    }

    public override void DrawGhost(
        ThingDef def,
        IntVec3 center,
        Rot4 rot,
        Color ghostCol,
        Thing thing = null)
    {
        base.DrawGhost(def, center, rot, ghostCol, thing);
        if (RoleFor(def) == ImperialFacilityRole.Receiving && Find.CurrentMap != null)
        {
            var cells = new List<IntVec3>();
            CellRect zone = CellRect.CenteredOn(center, ImperialLogisticsConstants.ReceivingZoneRadius);
            foreach (IntVec3 c in zone)
            {
                if (c.InBounds(Find.CurrentMap) && c != center)
                    cells.Add(c);
            }
            GenDraw.DrawFieldEdges(cells, new Color(0.35f, 0.9f, 0.55f, 0.75f));
        }
    }

    // Converts the 0-cost architect blueprint directly into a spawned Imperial
    // Construction Marker so the player never spends materials or colonist labor
    // to place the charter site.
    public override void PostPlace(Map map, BuildableDef def, IntVec3 loc, Rot4 rot)
    {
        base.PostPlace(map, def, loc, rot);
        if (map == null || !(def is ThingDef markerDef))
            return;

        ImperialFacilityRole role = RoleFor(def);

        // Remove the newly placed blueprint before checking eligibility & spawning.
        Blueprint bp = null;
        if (markerDef.blueprintDef != null)
        {
            List<Thing> atCell = map.thingGrid.ThingsListAt(loc);
            for (int i = 0; i < atCell.Count; i++)
            {
                if (atCell[i] is Blueprint candidate && candidate.def == markerDef.blueprintDef)
                {
                    bp = candidate;
                    break;
                }
            }
        }
        bp?.Destroy(DestroyMode.Vanish);

        EligibilityRejectionReason reason =
            ImperialLogisticsUtility.CheckMapRequestEligibility(map, role);
        if (reason != EligibilityRejectionReason.None)
        {
            Messages.Message(
                ImperialLogisticsUtility.RejectionReasonText(reason, map),
                new TargetInfo(loc, map),
                MessageTypeDefOf.RejectInput,
                historical: false);
            return;
        }

        var marker = (Building_ImperialConstructionMarker)ThingMaker.MakeThing(markerDef);
        marker.SetFaction(Faction.OfPlayer);
        GenSpawn.Spawn(marker, loc, map, rot, WipeMode.Vanish);
        marker.InitializeCharter(role);
    }
}

public sealed class Building_ImperialConstructionMarker : Building, IThingHolder
{
    private ImperialFacilityRole role = ImperialFacilityRole.Dispatch;
    private ImperialConstructionState state = ImperialConstructionState.Requested;
    private float workProgress;
    private int nextActionTick;
    private int resupplyAttempts;
    private int crewDispatches;
    private string statusDetail = string.Empty;

    private ThingOwner<Thing> materialContainer;
    private List<Thing> trackedImperialSupplies = new List<Thing>();
    private List<Pawn> assignedEngineers = new List<Pawn>();

    public ImperialFacilityRole Role => role;
    public ImperialConstructionState State => state;
    public float WorkProgress => workProgress;
    public float WorkTotal => role == ImperialFacilityRole.Dispatch
        ? ImperialLogisticsConstants.DispatchWorkTotal
        : ImperialLogisticsConstants.ReceivingWorkTotal;

    public int RequiredSteel => role == ImperialFacilityRole.Dispatch
        ? ImperialLogisticsConstants.DispatchSteelRequired
        : ImperialLogisticsConstants.ReceivingSteelRequired;

    public int RequiredComponents => role == ImperialFacilityRole.Dispatch
        ? ImperialLogisticsConstants.DispatchComponentsRequired
        : ImperialLogisticsConstants.ReceivingComponentsRequired;

    public int DeliveredSteel => materialContainer?.TotalStackCountOfDef(ThingDefOf.Steel) ?? 0;
    public int DeliveredComponents => materialContainer?.TotalStackCountOfDef(ThingDefOf.ComponentIndustrial) ?? 0;

    public int MissingSteel => Mathf.Max(0, RequiredSteel - DeliveredSteel);
    public int MissingComponents => Mathf.Max(0, RequiredComponents - DeliveredComponents);
    public bool AllMaterialsDelivered => MissingSteel == 0 && MissingComponents == 0;

    public Building_ImperialConstructionMarker()
    {
        materialContainer = new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
    }

    public ThingOwner GetDirectlyHeldThings() => materialContainer;

    public void GetChildHolders(List<IThingHolder> outChildren)
    {
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
    }

    public void InitializeCharter(ImperialFacilityRole facilityRole)
    {
        role = facilityRole;
        state = ImperialConstructionState.AwaitingSupplies;
        workProgress = 0f;
        resupplyAttempts = 0;
        crewDispatches = 0;
        statusDetail = string.Empty;
        nextActionTick = Find.TickManager.TicksGame + ImperialLogisticsConstants.InitialDispatchDelayTicks;

        Messages.Message(
            "PoluxKeeper_ImperialMsg_CharterAccepted".Translate(LabelCap),
            this,
            MessageTypeDefOf.NeutralEvent,
            historical: false);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref role, "role", ImperialFacilityRole.Dispatch);
        Scribe_Values.Look(ref state, "state", ImperialConstructionState.Requested);
        Scribe_Values.Look(ref workProgress, "workProgress", 0f);
        Scribe_Values.Look(ref nextActionTick, "nextActionTick", 0);
        Scribe_Values.Look(ref resupplyAttempts, "resupplyAttempts", 0);
        Scribe_Values.Look(ref crewDispatches, "crewDispatches", 0);
        Scribe_Values.Look(ref statusDetail, "statusDetail", string.Empty);
        Scribe_Deep.Look(ref materialContainer, "materialContainer", this);
        Scribe_Collections.Look(ref trackedImperialSupplies, "trackedImperialSupplies", LookMode.Reference);
        Scribe_Collections.Look(ref assignedEngineers, "assignedEngineers", LookMode.Reference);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            materialContainer ??= new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
            trackedImperialSupplies ??= new List<Thing>();
            assignedEngineers ??= new List<Pawn>();
            trackedImperialSupplies.RemoveAll(t => t == null || t.Destroyed);
            assignedEngineers.RemoveAll(p => p == null || p.Destroyed);
        }
    }

    public override void TickRare()
    {
        base.TickRare();
        if (!Spawned || Destroyed || Map == null)
            return;

        if (state == ImperialConstructionState.Commissioned ||
            state == ImperialConstructionState.Cancelled ||
            state == ImperialConstructionState.FailedRecoverable)
        {
            return;
        }

        // Check Empire operational status.
        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
        {
            state = ImperialConstructionState.Blocked;
            statusDetail = ImperialLogisticsUtility.RejectionReasonText(serviceStatus, Map);
            return;
        }

        if (state == ImperialConstructionState.Blocked)
        {
            // Empire is non-hostile again; resume construction.
            state = ImperialConstructionState.UnderConstruction;
            statusDetail = string.Empty;
        }

        int now = Find.TickManager.TicksGame;
        PruneTrackedReferences();

        if (state == ImperialConstructionState.Requested)
        {
            InitializeCharter(role);
            return;
        }

        if (state == ImperialConstructionState.AwaitingSupplies)
        {
            if (now >= nextActionTick)
            {
                DispatchImperialSuppliesAndCrew(now);
            }
            return;
        }

        if (state == ImperialConstructionState.UnderConstruction)
        {
            // Check whether materials are still available on map or in container.
            if (!AllMaterialsDelivered && now >= nextActionTick)
            {
                int availableSteel = CountTrackedSupply(ThingDefOf.Steel);
                int availableComp = CountTrackedSupply(ThingDefOf.ComponentIndustrial);
                int needSteel = Mathf.Max(0, MissingSteel - availableSteel);
                int needComp = Mathf.Max(0, MissingComponents - availableComp);

                if (needSteel > 0 || needComp > 0)
                {
                    if (resupplyAttempts < ImperialLogisticsConstants.MaxResupplyAttempts)
                    {
                        if (TryDropImperialMaterials(needSteel, needComp))
                        {
                            resupplyAttempts++;
                            nextActionTick = now + ImperialLogisticsConstants.RetryCooldownTicks;
                        }
                    }
                    else
                    {
                        state = ImperialConstructionState.FailedRecoverable;
                        statusDetail = "PoluxKeeper_ImperialConst_ResupplyExhausted".Translate();
                        return;
                    }
                }
            }

            // Ensure at least one healthy Imperial engineer is present.
            if (!HasActiveEngineer() && now >= nextActionTick)
            {
                if (crewDispatches < ImperialLogisticsConstants.MaxCrewDispatches)
                {
                    if (TryDispatchImperialEngineers())
                    {
                        crewDispatches++;
                        nextActionTick = now + ImperialLogisticsConstants.RetryCooldownTicks;
                    }
                }
                else
                {
                    state = ImperialConstructionState.FailedRecoverable;
                    statusDetail = "PoluxKeeper_ImperialConst_CrewExhausted".Translate();
                }
            }
        }
    }

    private void DispatchImperialSuppliesAndCrew(int now)
    {
        bool suppliesOk = AllMaterialsDelivered || TryDropImperialMaterials(MissingSteel, MissingComponents);
        bool crewOk = HasActiveEngineer() || TryDispatchImperialEngineers();

        if (suppliesOk)
            resupplyAttempts++;
        if (crewOk)
            crewDispatches++;

        if (suppliesOk || crewOk)
        {
            state = ImperialConstructionState.UnderConstruction;
            nextActionTick = now + ImperialLogisticsConstants.RetryCooldownTicks;
        }
        else
        {
            nextActionTick = now + ImperialLogisticsConstants.RetryCooldownTicks;
            statusDetail = "PoluxKeeper_ImperialReject_Location".Translate();
        }
    }

    private bool TryDropImperialMaterials(int steelCount, int componentCount)
    {
        if (Map == null || (steelCount <= 0 && componentCount <= 0))
            return true;

        Faction empire = ImperialLogisticsUtility.GetEmpireFaction();
        if (empire == null)
            return false;

        if (!DropCellFinder.TryFindDropSpotNear(
                Position, Map, out IntVec3 dropSpot,
                allowFogged: false, canRoofPunch: false, allowIndoors: false))
        {
            dropSpot = DropCellFinder.TradeDropSpot(Map);
        }

        if (!dropSpot.IsValid || !dropSpot.InBounds(Map))
            return false;

        var things = new List<Thing>();
        AddStacks(things, ThingDefOf.Steel, steelCount);
        AddStacks(things, ThingDefOf.ComponentIndustrial, componentCount);

        for (int i = 0; i < things.Count; i++)
            trackedImperialSupplies.Add(things[i]);

        // Forbid to player colonists so Imperial project materials stay dedicated
        // to the Imperial engineers and are not silently hauled into player stockpiles.
        DropPodUtility.DropThingsNear(
            dropSpot, Map, things,
            openDelay: 60,
            canInstaDropDuringInit: false,
            leaveSlag: false,
            canRoofPunch: false,
            forbid: true,
            allowFogged: false,
            faction: empire);

        return true;
    }

    private static void AddStacks(List<Thing> list, ThingDef def, int total)
    {
        int remaining = total;
        while (remaining > 0)
        {
            int count = Mathf.Min(remaining, def.stackLimit);
            Thing t = ThingMaker.MakeThing(def);
            t.stackCount = count;
            list.Add(t);
            remaining -= count;
        }
    }

    private bool TryDispatchImperialEngineers()
    {
        if (Map == null)
            return false;

        Faction empire = ImperialLogisticsUtility.GetEmpireFaction();
        PawnKindDef kind = ImperialLogisticsUtility.ImperialLaborerKindDef;
        if (empire == null || kind == null)
            return false;

        if (!DropCellFinder.TryFindDropSpotNear(
                Position, Map, out IntVec3 dropSpot,
                allowFogged: false, canRoofPunch: false, allowIndoors: false))
        {
            dropSpot = DropCellFinder.TradeDropSpot(Map);
        }

        if (!dropSpot.IsValid || !dropSpot.InBounds(Map))
            return false;

        var crew = new List<Pawn>();
        for (int i = 0; i < 2; i++)
        {
            var req = new PawnGenerationRequest(
                kind, empire, PawnGenerationContext.NonPlayer,
                tile: Map.Tile,
                forceGenerateNewPawn: true,
                allowDead: false,
                allowDowned: false,
                canGeneratePawnRelations: false,
                mustBeCapableOfViolence: false,
                allowFood: true,
                allowAddictions: false);
            Pawn p = PawnGenerator.GeneratePawn(req);
            if (p != null)
            {
                if (p.skills != null)
                {
                    SkillRecord construction = p.skills.GetSkill(SkillDefOf.Construction);
                    if (construction != null && construction.Level < 8)
                        construction.Level = 8;
                }
                crew.Add(p);
                assignedEngineers.Add(p);
            }
        }

        if (crew.Count == 0)
            return false;

        DropPodUtility.DropThingsNear(
            dropSpot, Map, crew,
            openDelay: 60,
            canInstaDropDuringInit: false,
            leaveSlag: false,
            canRoofPunch: false,
            forbid: false,
            allowFogged: false,
            faction: empire);

        LordMaker.MakeNewLord(
            empire,
            new LordJob_ImperialConstruction(this),
            Map,
            crew);

        Messages.Message(
            "PoluxKeeper_ImperialMsg_CrewArrived".Translate(LabelCap),
            this,
            MessageTypeDefOf.NeutralEvent,
            historical: false);

        return true;
    }

    public Thing FindTrackedMaterialToHaul(Pawn engineer)
    {
        if (AllMaterialsDelivered || Map == null || engineer == null)
            return null;

        PruneTrackedReferences();
        for (int i = 0; i < trackedImperialSupplies.Count; i++)
        {
            Thing t = trackedImperialSupplies[i];
            if (t == null || t.Destroyed || !t.Spawned || t.Map != Map)
                continue;
            int needed = NeededCountFor(t.def);
            if (needed <= 0)
                continue;
            if (!engineer.CanReserveAndReach(t, PathEndMode.ClosestTouch, Danger.Some))
                continue;
            return t;
        }
        return null;
    }

    public int NeededCountFor(ThingDef def)
    {
        if (def == ThingDefOf.Steel)
            return MissingSteel;
        if (def == ThingDefOf.ComponentIndustrial)
            return MissingComponents;
        return 0;
    }

    public bool TryDepositImperialMaterial(Thing carried)
    {
        if (carried == null || carried.Destroyed)
            return false;
        int needed = NeededCountFor(carried.def);
        if (needed <= 0)
            return false;

        int take = Mathf.Min(needed, carried.stackCount);
        int added = materialContainer.TryAddOrTransfer(carried, take, canMergeWithExistingStacks: true);
        return added > 0;
    }

    public void DoConstructionWork(Pawn worker, float workAmount)
    {
        if (state != ImperialConstructionState.UnderConstruction || !AllMaterialsDelivered)
            return;

        workProgress += Mathf.Max(0.1f, workAmount);
        if (workProgress >= WorkTotal)
            CompleteCommissioning();
    }

    private void CompleteCommissioning()
    {
        if (Map == null || Destroyed)
            return;

        Map map = Map;
        IntVec3 pos = Position;
        Rot4 rot = Rotation;

        ThingDef targetDef = role == ImperialFacilityRole.Dispatch
            ? ImperialLogisticsUtility.DispatchTerminalDef
            : ImperialLogisticsUtility.ReceivingBeaconDef;
        if (targetDef == null)
            return;

        state = ImperialConstructionState.Commissioned;
        materialContainer.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();

        Destroy(DestroyMode.Vanish);

        Building commissioned = (Building)ThingMaker.MakeThing(targetDef);
        // Imperial-provided infrastructure is assigned to Faction.OfPlayer with
        // an explicit imperialCommissioned provenance flag so colonists can haul
        // to it and the player can configure gizmos without triggering Empire
        // theft/hostility mechanics. Zero salvage on dismantle prevents exploits.
        commissioned.SetFaction(Faction.OfPlayer);
        GenSpawn.Spawn(commissioned, pos, map, rot, WipeMode.Vanish);

        Messages.Message(
            "PoluxKeeper_ImperialMsg_Commissioned".Translate(commissioned.LabelCap),
            commissioned,
            MessageTypeDefOf.PositiveEvent,
            historical: true);
    }

    public void CancelCharter()
    {
        state = ImperialConstructionState.Cancelled;
        materialContainer.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();
        if (!Destroyed)
            Destroy(DestroyMode.Vanish);
    }

    public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
    {
        if (state != ImperialConstructionState.Commissioned)
        {
            state = ImperialConstructionState.Cancelled;
            materialContainer?.ClearAndDestroyContents(DestroyMode.Vanish);
            CleanupUnusedImperialSupplies();
        }
        base.Destroy(mode);
    }

    private void CleanupUnusedImperialSupplies()
    {
        if (trackedImperialSupplies == null)
            return;
        for (int i = 0; i < trackedImperialSupplies.Count; i++)
        {
            Thing t = trackedImperialSupplies[i];
            if (t != null && !t.Destroyed && t.Spawned)
                t.Destroy(DestroyMode.Vanish);
        }
        trackedImperialSupplies.Clear();
    }

    private void PruneTrackedReferences()
    {
        trackedImperialSupplies.RemoveAll(t => t == null || t.Destroyed);
        assignedEngineers.RemoveAll(p => p == null || p.Destroyed);
    }

    private int CountTrackedSupply(ThingDef def)
    {
        int total = 0;
        for (int i = 0; i < trackedImperialSupplies.Count; i++)
        {
            Thing t = trackedImperialSupplies[i];
            if (t != null && !t.Destroyed && t.Spawned && t.Map == Map && t.def == def)
                total += t.stackCount;
        }
        return total;
    }

    private bool HasActiveEngineer()
    {
        for (int i = 0; i < assignedEngineers.Count; i++)
        {
            Pawn p = assignedEngineers[i];
            if (p != null && !p.Destroyed && p.Spawned && p.Map == Map && !p.Dead && !p.Downed)
                return true;
        }
        return false;
    }

    public override void DrawExtraSelectionOverlays()
    {
        base.DrawExtraSelectionOverlays();
        if (role == ImperialFacilityRole.Receiving && Map != null)
        {
            var cells = new List<IntVec3>();
            CellRect zone = CellRect.CenteredOn(Position, ImperialLogisticsConstants.ReceivingZoneRadius);
            foreach (IntVec3 c in zone)
            {
                if (c.InBounds(Map) && c != Position)
                    cells.Add(c);
            }
            GenDraw.DrawFieldEdges(cells, new Color(0.35f, 0.9f, 0.55f, 0.75f));
        }
    }

    public override string GetInspectString()
    {
        var sb = new StringBuilder();
        string baseStr = base.GetInspectString();
        if (!string.IsNullOrEmpty(baseStr))
            sb.AppendLine(baseStr);

        sb.AppendLine("PoluxKeeper_ImperialConst_State".Translate(state.ToString()));
        sb.AppendLine("PoluxKeeper_ImperialConst_Materials".Translate(
            DeliveredSteel, RequiredSteel, DeliveredComponents, RequiredComponents));
        int pct = Mathf.Clamp(Mathf.RoundToInt(100f * workProgress / Mathf.Max(1f, WorkTotal)), 0, 100);
        sb.AppendLine("PoluxKeeper_ImperialConst_Progress".Translate(pct));
        if (!string.IsNullOrEmpty(statusDetail))
            sb.AppendLine(statusDetail);

        return sb.ToString().TrimEnd();
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo g in base.GetGizmos())
            yield return g;

        if (state == ImperialConstructionState.FailedRecoverable ||
            state == ImperialConstructionState.Blocked)
        {
            yield return new Command_Action
            {
                defaultLabel = "PoluxKeeper_ImperialGizmo_RetryCharter".Translate(),
                defaultDesc = "PoluxKeeper_ImperialGizmo_RetryCharterDesc".Translate(),
                icon = TexCommand.DesirePower,
                action = () =>
                {
                    EligibilityRejectionReason status = ImperialLogisticsUtility.CheckOperationalServiceStatus();
                    if (status != EligibilityRejectionReason.None)
                    {
                        Messages.Message(
                            ImperialLogisticsUtility.RejectionReasonText(status, Map),
                            this,
                            MessageTypeDefOf.RejectInput,
                            historical: false);
                        return;
                    }
                    resupplyAttempts = 0;
                    crewDispatches = 0;
                    statusDetail = string.Empty;
                    state = ImperialConstructionState.AwaitingSupplies;
                    nextActionTick = Find.TickManager.TicksGame + 60;
                }
            };
        }

        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_CancelCharter".Translate(),
            defaultDesc = "PoluxKeeper_ImperialGizmo_CancelCharterDesc".Translate(),
            icon = TexCommand.ClearPrioritizedWork,
            action = CancelCharter
        };
    }
}

public sealed class LordJob_ImperialConstruction : LordJob
{
    private Building_ImperialConstructionMarker marker;

    public LordJob_ImperialConstruction() { }

    public LordJob_ImperialConstruction(Building_ImperialConstructionMarker targetMarker)
    {
        marker = targetMarker;
    }

    public override bool AddFleeToil => true;

    public override StateGraph CreateGraph()
    {
        var graph = new StateGraph();
        var constructToil = new LordToil_ImperialConstruct(marker);
        graph.AddToil(constructToil);

        var exitToil = new LordToil_ExitMap(
            LocomotionUrgency.Jog, canDig: false, interruptCurrentJob: true);
        graph.AddToil(exitToil);

        var doneTransition = new Transition(constructToil, exitToil);
        doneTransition.AddTrigger(new Trigger_Custom(_ =>
            marker == null ||
            marker.Destroyed ||
            !marker.Spawned ||
            marker.State == ImperialConstructionState.Commissioned ||
            marker.State == ImperialConstructionState.Cancelled ||
            marker.State == ImperialConstructionState.Blocked ||
            ImperialLogisticsUtility.CheckOperationalServiceStatus() != EligibilityRejectionReason.None));
        graph.AddTransition(doneTransition);

        return graph;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref marker, "marker");
    }
}

public sealed class LordToil_ImperialConstruct : LordToil
{
    private readonly Building_ImperialConstructionMarker marker;

    public LordToil_ImperialConstruct(Building_ImperialConstructionMarker targetMarker)
    {
        marker = targetMarker;
    }

    public override void UpdateAllDuties()
    {
        DutyDef dutyDef = ImperialLogisticsUtility.ConstructDutyDef;
        if (dutyDef == null)
            return;

        for (int i = 0; i < lord.ownedPawns.Count; i++)
        {
            Pawn p = lord.ownedPawns[i];
            if (p?.mindState == null)
                continue;
            p.mindState.duty = new PawnDuty(dutyDef, marker, 12f);
        }
    }
}

public sealed class JobGiver_ImperialConstruct : ThinkNode_JobGiver
{
    protected override Job TryGiveJob(Pawn pawn)
    {
        if (pawn?.mindState?.duty == null || pawn.Map == null)
            return null;

        var marker = pawn.mindState.duty.focus.Thing as Building_ImperialConstructionMarker;
        if (marker == null || marker.Destroyed || !marker.Spawned ||
            marker.State != ImperialConstructionState.UnderConstruction)
        {
            return null;
        }

        if (!marker.AllMaterialsDelivered)
        {
            Thing supply = marker.FindTrackedMaterialToHaul(pawn);
            JobDef haulDef = ImperialLogisticsUtility.HaulMaterialJobDef;
            if (supply != null && haulDef != null)
            {
                int needed = marker.NeededCountFor(supply.def);
                Job haulJob = JobMaker.MakeJob(haulDef, supply, marker);
                haulJob.count = Mathf.Min(needed, supply.stackCount);
                return haulJob;
            }
            return null;
        }

        JobDef buildDef = ImperialLogisticsUtility.BuildSiteJobDef;
        if (buildDef == null)
            return null;
        if (!pawn.CanReach(marker, PathEndMode.Touch, Danger.Some))
            return null;

        return JobMaker.MakeJob(buildDef, marker);
    }
}

public sealed class JobDriver_ImperialHaulMaterial : JobDriver
{
    private const TargetIndex SupplyInd = TargetIndex.A;
    private const TargetIndex MarkerInd = TargetIndex.B;

    private Building_ImperialConstructionMarker Marker =>
        job.targetB.Thing as Building_ImperialConstructionMarker;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDestroyedOrNull(SupplyInd);
        this.FailOnDestroyedOrNull(MarkerInd);
        this.FailOn(() => Marker == null || Marker.State != ImperialConstructionState.UnderConstruction);

        yield return Toils_Goto.GotoThing(SupplyInd, PathEndMode.ClosestTouch);
        yield return Toils_Haul.StartCarryThing(SupplyInd, putRemainderInQueue: false, subtractNumTakenFromJobCount: true);
        yield return Toils_Goto.GotoThing(MarkerInd, PathEndMode.Touch);

        Toil deposit = ToilMaker.MakeToil("DepositImperialMaterial");
        deposit.initAction = () =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried != null && Marker != null)
                Marker.TryDepositImperialMaterial(carried);
        };
        deposit.defaultCompleteMode = ToilCompleteMode.Instant;
        yield return deposit;
    }
}

public sealed class JobDriver_ImperialBuildSite : JobDriver
{
    private const TargetIndex MarkerInd = TargetIndex.A;

    private Building_ImperialConstructionMarker Marker =>
        job.targetA.Thing as Building_ImperialConstructionMarker;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        return true; // Multiple Imperial engineers can build the same marker together.
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDestroyedOrNull(MarkerInd);
        this.FailOn(() => Marker == null ||
            Marker.State != ImperialConstructionState.UnderConstruction ||
            !Marker.AllMaterialsDelivered);

        yield return Toils_Goto.GotoThing(MarkerInd, PathEndMode.Touch);

        Toil build = ToilMaker.MakeToil("ImperialBuildSite");
        build.tickAction = () =>
        {
            Building_ImperialConstructionMarker m = Marker;
            if (m == null || m.Destroyed || m.State != ImperialConstructionState.UnderConstruction)
            {
                EndJobWith(JobCondition.Succeeded);
                return;
            }
            float speed = pawn.GetStatValue(StatDefOf.ConstructionSpeed);
            m.DoConstructionWork(pawn, Mathf.Max(0.5f, speed));
        };
        build.WithEffect(EffecterDefOf.ConstructMetal, MarkerInd);
        build.WithProgressBar(MarkerInd, () =>
            Marker != null ? Mathf.Clamp01(Marker.WorkProgress / Mathf.Max(1f, Marker.WorkTotal)) : 1f);
        build.defaultCompleteMode = ToilCompleteMode.Never;
        yield return build;
    }
}
