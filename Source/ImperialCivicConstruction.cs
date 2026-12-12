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
using Verse.Sound;

namespace BetterRimworlds.PoluxKeeper;

public sealed class Thing_ImperialCivicCharter : ThingWithComps
{
    public override string GetInspectString()
    {
        var sb = new StringBuilder();
        string baseStr = base.GetInspectString();
        if (!string.IsNullOrEmpty(baseStr))
            sb.AppendLine(baseStr);

        if (Map != null)
        {
            int colonists = Map.mapPawns?.FreeColonistsCount ?? 0;
            int seats = ImperialCivicRules.ComputeTargetDiningSeats(colonists);
            sb.AppendLine("PoluxKeeper_ImperialCivic_CharterInspect".Translate(seats));
        }

        return sb.ToString().TrimEnd();
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo g in base.GetGizmos())
            yield return g;

        if (!Spawned || Destroyed || Map == null)
            yield break;

        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialCivic_PlaceGizmo".Translate(),
            defaultDesc = "PoluxKeeper_ImperialCivic_PlaceGizmoDesc".Translate(),
            icon = TexCommand.Install,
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
                Find.DesignatorManager.Select(new Designator_PlaceImperialCivicCompound(this));
            }
        };
    }
}

public sealed class Designator_PlaceImperialCivicCompound : Designator
{
    private static readonly Color CanPlaceColor = new Color(0.45f, 1f, 0.55f, 0.45f);
    private static readonly Color CannotPlaceColor = new Color(1f, 0.15f, 0.15f, 0.45f);
    private static readonly Color OutlineValidColor = new Color(0.45f, 1f, 0.55f, 0.85f);
    private static readonly Color OutlineInvalidColor = new Color(1f, 0.25f, 0.25f, 0.85f);

    private readonly Thing_ImperialCivicCharter charter;
    private Rot4 placingRot = Rot4.North;
    private float middleMouseDownTime;

    private CivicCompoundPlan cachedPlan;
    private int cachedColonistCount = -1;
    private int cachedRotInt = -1;
    private readonly List<IntVec3> tmpFootprintCells = new List<IntVec3>();
    private readonly HashSet<(int, int)> tmpHeavySet = new HashSet<(int, int)>();

    public Designator_PlaceImperialCivicCompound(Thing_ImperialCivicCharter charterItem)
    {
        charter = charterItem;
        defaultLabel = "PoluxKeeper_ImperialCivic_PlaceGizmo".Translate();
        defaultDesc = "PoluxKeeper_ImperialCivic_PlaceGizmoDesc".Translate();
        icon = TexCommand.Install;
        soundSucceeded = SoundDefOf.Designate_PlaceBuilding;
    }

    private CivicCompoundPlan GetPreviewPlan()
    {
        int colonists = Map?.mapPawns?.FreeColonistsCount ?? 0;
        int rotInt = placingRot.AsInt;
        if (cachedPlan == null || cachedColonistCount != colonists || cachedRotInt != rotInt)
        {
            cachedColonistCount = colonists;
            cachedRotInt = rotInt;
            cachedPlan = ImperialCivicLayoutPlanner.BuildPlan(colonists, rotInt);
            tmpHeavySet.Clear();
            for (int i = 0; i < cachedPlan.HeavyAffordanceCells.Count; i++)
                tmpHeavySet.Add(cachedPlan.HeavyAffordanceCells[i]);
        }
        return cachedPlan;
    }

    public override void DoExtraGuiControls(float leftX, float bottomY)
    {
        DesignatorUtility.GUIDoRotationControls(leftX, bottomY, placingRot, rot =>
        {
            placingRot = rot;
        });
    }

    public override void SelectedProcessInput(Event ev)
    {
        HandleRotationShortcuts();
        base.SelectedProcessInput(ev);
    }

    private void HandleRotationShortcuts()
    {
        RotationDirection dir = RotationDirection.None;
        if (Event.current.button == 2)
        {
            if (Event.current.type == EventType.MouseDown)
            {
                Event.current.Use();
                middleMouseDownTime = Time.realtimeSinceStartup;
            }
            if (Event.current.type == EventType.MouseUp && Time.realtimeSinceStartup - middleMouseDownTime < 0.15f)
            {
                dir = RotationDirection.Clockwise;
            }
        }
        if (KeyBindingDefOf.Designator_RotateRight.KeyDownEvent)
            dir = RotationDirection.Clockwise;
        if (KeyBindingDefOf.Designator_RotateLeft.KeyDownEvent)
            dir = RotationDirection.Counterclockwise;
        if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.R)
        {
            dir = RotationDirection.Clockwise;
            Event.current.Use();
        }

        if (dir != RotationDirection.None)
        {
            SoundDefOf.DragSlider.PlayOneShotOnCamera();
            placingRot.Rotate(dir);
        }
    }

    public override void SelectedUpdate()
    {
        if (Map == null || charter == null || charter.Destroyed || !charter.Spawned || charter.Map != Map)
        {
            Find.DesignatorManager.Deselect();
            return;
        }

        if (!Map.IsPocketMap)
            GenDraw.DrawNoBuildEdgeLines();

        IntVec3 loc = UI.MouseCell();
        if (ArchitectCategoryTab.InfoRect.Contains(UI.MousePositionOnUIInverted) || !loc.InBounds(Map))
            return;

        CivicCompoundPlan plan = GetPreviewPlan();
        bool valid = CanDesignateCell(loc).Accepted;
        Color ghostCol = valid ? CanPlaceColor : CannotPlaceColor;
        Color edgeCol = valid ? OutlineValidColor : OutlineInvalidColor;

        tmpFootprintCells.Clear();
        for (int i = 0; i < plan.AllFootprintCells.Count; i++)
        {
            var (dx, dz) = plan.AllFootprintCells[i];
            IntVec3 c = loc + new IntVec3(dx, 0, dz);
            if (c.InBounds(Map))
                tmpFootprintCells.Add(c);
        }
        GenDraw.DrawFieldEdges(tmpFootprintCells, edgeCol);

        for (int i = 0; i < plan.Steps.Count; i++)
        {
            CivicBlueprintStep step = plan.Steps[i];
            if (step.Phase == CivicBuildPhase.Floor ||
                step.Phase == CivicBuildPhase.Roof ||
                step.Phase == CivicBuildPhase.Conduit)
            {
                continue;
            }

            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(step.DefName);
            if (def == null)
                continue;

            ThingDef stuff = string.IsNullOrEmpty(step.StuffDefName)
                ? null
                : DefDatabase<ThingDef>.GetNamedSilentFail(step.StuffDefName);

            IntVec3 cell = loc + new IntVec3(step.Dx, 0, step.Dz);
            if (!cell.InBounds(Map))
                continue;

            AltitudeLayer layer = step.Phase == CivicBuildPhase.Structure
                ? AltitudeLayer.Blueprint
                : AltitudeLayer.Blueprint;
            GhostDrawer.DrawGhostThing(
                cell,
                new Rot4(step.RotationByte),
                def,
                null,
                ghostCol,
                layer,
                thing: null,
                drawPlaceWorkers: false,
                stuff: stuff);
        }
    }

    public override AcceptanceReport CanDesignateCell(IntVec3 loc)
    {
        if (Map == null || charter == null || charter.Destroyed || !charter.Spawned || charter.Map != Map)
            return "PoluxKeeper_ImperialCivic_RejectInvalidCharter".Translate();

        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
            return ImperialLogisticsUtility.RejectionReasonText(serviceStatus, Map);

        CivicCompoundPlan plan = GetPreviewPlan();
        for (int i = 0; i < plan.AllFootprintCells.Count; i++)
        {
            var (dx, dz) = plan.AllFootprintCells[i];
            IntVec3 c = loc + new IntVec3(dx, 0, dz);
            if (!c.InBounds(Map) || c.InNoBuildEdgeArea(Map))
                return "PoluxKeeper_ImperialCivic_RejectBounds".Translate();
            if (c.Fogged(Map))
                return "PoluxKeeper_ImperialCivic_RejectFogged".Translate();
            if (c.Roofed(Map))
                return "PoluxKeeper_ImperialCivic_RejectRoofed".Translate();

            TerrainDef terrain = c.GetTerrain(Map);
            if (terrain == null)
                return "PoluxKeeper_ImperialCivic_RejectTerrain".Translate();

            bool needsHeavy = tmpHeavySet.Contains((dx, dz));
            TerrainAffordanceDef requiredAffordance = needsHeavy
                ? TerrainAffordanceDefOf.Heavy
                : TerrainAffordanceDefOf.Light;
            if (!terrain.affordances.Contains(requiredAffordance))
                return "PoluxKeeper_ImperialCivic_RejectTerrain".Translate();

            if (c.GetFirstBuilding(Map) != null ||
                c.GetFirstThing<Blueprint>(Map) != null ||
                c.GetFirstThing<Frame>(Map) != null)
            {
                return "PoluxKeeper_ImperialCivic_RejectBlocked".Translate();
            }
        }

        return AcceptanceReport.WasAccepted;
    }

    public override void DesignateSingleCell(IntVec3 loc)
    {
        AcceptanceReport check = CanDesignateCell(loc);
        if (!check.Accepted)
        {
            if (!string.IsNullOrEmpty(check.Reason))
            {
                Messages.Message(check.Reason, new TargetInfo(loc, Map), MessageTypeDefOf.RejectInput, historical: false);
            }
            return;
        }

        ThingDef siteDef = ImperialLogisticsUtility.CivicSiteDef;
        if (siteDef == null || Map == null)
            return;

        Map targetMap = Map;
        int colonists = targetMap.mapPawns?.FreeColonistsCount ?? 0;

        charter.Destroy(DestroyMode.Vanish);

        var site = (Building_ImperialCivicSite)ThingMaker.MakeThing(siteDef);
        site.SetFaction(Faction.OfPlayer);
        GenSpawn.Spawn(site, loc, targetMap, placingRot, WipeMode.Vanish);
        site.InitializeSite(colonists, placingRot);

        Find.DesignatorManager.Deselect();
        Find.Selector.ClearSelection();
        Find.Selector.Select(site, playSound: false);
    }
}

public sealed class CivicBuildStepState : IExposable
{
    public int dx;
    public int dz;
    public CivicBuildPhase phase;
    public string defName = string.Empty;
    public string stuffDefName = string.Empty;
    public byte rotationByte;
    public int sizeX = 1;
    public int sizeZ = 1;
    public int steelCost;
    public int clothCost;
    public int woodCost;
    public int componentCost;
    public float workTotal = 100f;
    public float workDone;
    public bool isRoofedCell;
    public bool completed;

    // Runtime-only worker claim (not serialized; engineers re-claim cleanly on reload).
    public Pawn claimedBy;
    public int claimExpireTick;

    public CivicBuildStepState() { }

    public CivicBuildStepState(CivicBlueprintStep step, float resolvedWorkTotal)
    {
        dx = step.Dx;
        dz = step.Dz;
        phase = step.Phase;
        defName = step.DefName;
        stuffDefName = step.StuffDefName ?? string.Empty;
        rotationByte = step.RotationByte;
        sizeX = step.SizeX;
        sizeZ = step.SizeZ;
        steelCost = step.SteelCost;
        clothCost = step.ClothCost;
        woodCost = step.WoodCost;
        componentCost = step.ComponentCost;
        workTotal = Mathf.Max(1f, resolvedWorkTotal);
        workDone = 0f;
        isRoofedCell = step.IsRoofedCell;
        completed = false;
    }

    public CivicBlueprintStep ToBlueprintStep()
    {
        return new CivicBlueprintStep(
            dx, dz, phase, defName, stuffDefName, rotationByte,
            sizeX, sizeZ, steelCost, clothCost, woodCost, componentCost,
            workTotal, isRoofedCell);
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref dx, "dx", 0);
        Scribe_Values.Look(ref dz, "dz", 0);
        Scribe_Values.Look(ref phase, "phase", CivicBuildPhase.Floor);
        Scribe_Values.Look(ref defName, "defName", string.Empty);
        Scribe_Values.Look(ref stuffDefName, "stuffDefName", string.Empty);
        Scribe_Values.Look(ref rotationByte, "rotationByte", (byte)0);
        Scribe_Values.Look(ref sizeX, "sizeX", 1);
        Scribe_Values.Look(ref sizeZ, "sizeZ", 1);
        Scribe_Values.Look(ref steelCost, "steelCost", 0);
        Scribe_Values.Look(ref clothCost, "clothCost", 0);
        Scribe_Values.Look(ref woodCost, "woodCost", 0);
        Scribe_Values.Look(ref componentCost, "componentCost", 0);
        Scribe_Values.Look(ref workTotal, "workTotal", 100f);
        Scribe_Values.Look(ref workDone, "workDone", 0f);
        Scribe_Values.Look(ref isRoofedCell, "isRoofedCell", true);
        Scribe_Values.Look(ref completed, "completed", false);
    }
}

public sealed class Building_ImperialCivicSite : Building, IThingHolder
{
    private const int ClaimDurationTicks = 2500;

    private ImperialConstructionState state = ImperialConstructionState.Requested;
    private int colonistCount;
    private Rot4 originRotation = Rot4.North;
    private int nextActionTick;
    private int resupplyAttempts;
    private int crewDispatches;
    private string statusDetail = string.Empty;

    private int requiredSteel;
    private int requiredCloth;
    private int requiredWood;
    private int requiredComponents;

    private List<CivicBuildStepState> steps = new List<CivicBuildStepState>();
    private ThingOwner<Thing> materialContainer;
    private List<Thing> trackedImperialSupplies = new List<Thing>();
    private List<Pawn> assignedEngineers = new List<Pawn>();

    private List<IntVec3> cachedOutlineCells;
    private HashSet<IntVec3> cachedFootprintSet;

    public ImperialConstructionState State => state;
    public int RequiredSteel => requiredSteel;
    public int RequiredCloth => requiredCloth;
    public int RequiredWood => requiredWood;
    public int RequiredComponents => requiredComponents;

    public int DeliveredSteel => materialContainer?.TotalStackCountOfDef(ThingDefOf.Steel) ?? 0;
    public int DeliveredCloth => materialContainer?.TotalStackCountOfDef(ThingDefOf.Cloth) ?? 0;
    public int DeliveredWood => materialContainer?.TotalStackCountOfDef(ThingDefOf.WoodLog) ?? 0;
    public int DeliveredComponents => materialContainer?.TotalStackCountOfDef(ThingDefOf.ComponentIndustrial) ?? 0;

    public int MissingSteel => Mathf.Max(0, requiredSteel - DeliveredSteel);
    public int MissingCloth => Mathf.Max(0, requiredCloth - DeliveredCloth);
    public int MissingWood => Mathf.Max(0, requiredWood - DeliveredWood);
    public int MissingComponents => Mathf.Max(0, requiredComponents - DeliveredComponents);

    public bool AllMaterialsDelivered =>
        MissingSteel == 0 &&
        MissingCloth == 0 &&
        MissingWood == 0 &&
        MissingComponents == 0;

    public Building_ImperialCivicSite()
    {
        materialContainer = new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
    }

    public ThingOwner GetDirectlyHeldThings() => materialContainer;

    public void GetChildHolders(List<IThingHolder> outChildren)
    {
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
    }

    public void InitializeSite(int mapColonistCount, Rot4 rot)
    {
        colonistCount = mapColonistCount;
        originRotation = rot;
        CivicCompoundPlan plan = ImperialCivicLayoutPlanner.BuildPlan(colonistCount, rot.AsInt);

        steps.Clear();
        for (int i = 0; i < plan.Steps.Count; i++)
        {
            CivicBlueprintStep bp = plan.Steps[i];
            float work = ResolveVanillaWorkToBuild(bp);
            steps.Add(new CivicBuildStepState(bp, work));
        }

        requiredSteel = plan.TotalSteel;
        requiredCloth = plan.TotalCloth;
        requiredWood = plan.TotalWood;
        requiredComponents = plan.TotalComponents;

        state = ImperialConstructionState.AwaitingSupplies;
        resupplyAttempts = 0;
        crewDispatches = 0;
        statusDetail = string.Empty;
        nextActionTick = Find.TickManager.TicksGame + ImperialCivicConstants.InitialDispatchDelayTicks;
        cachedOutlineCells = null;
        cachedFootprintSet = null;

        Messages.Message(
            "PoluxKeeper_ImperialCivic_SitePlaced".Translate(),
            this,
            MessageTypeDefOf.NeutralEvent,
            historical: false);
    }

    private static float ResolveVanillaWorkToBuild(CivicBlueprintStep step)
    {
        if (step.Phase == CivicBuildPhase.Roof)
            return step.WorkAmount;

        if (step.Phase == CivicBuildPhase.Floor)
        {
            TerrainDef tDef = DefDatabase<TerrainDef>.GetNamedSilentFail(step.DefName);
            if (tDef != null)
            {
                float w = tDef.GetStatValueAbstract(StatDefOf.WorkToBuild);
                if (w > 0f)
                    return w;
            }
            return step.WorkAmount;
        }

        ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(step.DefName);
        if (def != null)
        {
            ThingDef stuff = string.IsNullOrEmpty(step.StuffDefName)
                ? null
                : DefDatabase<ThingDef>.GetNamedSilentFail(step.StuffDefName);
            float w = def.GetStatValueAbstract(StatDefOf.WorkToBuild, stuff);
            if (w > 0f)
                return w;
        }
        return step.WorkAmount;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref state, "state", ImperialConstructionState.Requested);
        Scribe_Values.Look(ref colonistCount, "colonistCount", 0);
        Scribe_Values.Look(ref originRotation, "originRotation", Rot4.North);
        Scribe_Values.Look(ref nextActionTick, "nextActionTick", 0);
        Scribe_Values.Look(ref resupplyAttempts, "resupplyAttempts", 0);
        Scribe_Values.Look(ref crewDispatches, "crewDispatches", 0);
        Scribe_Values.Look(ref statusDetail, "statusDetail", string.Empty);
        Scribe_Values.Look(ref requiredSteel, "requiredSteel", 0);
        Scribe_Values.Look(ref requiredCloth, "requiredCloth", 0);
        Scribe_Values.Look(ref requiredWood, "requiredWood", 0);
        Scribe_Values.Look(ref requiredComponents, "requiredComponents", 0);
        Scribe_Collections.Look(ref steps, "steps", LookMode.Deep);
        Scribe_Deep.Look(ref materialContainer, "materialContainer", this);
        Scribe_Collections.Look(ref trackedImperialSupplies, "trackedImperialSupplies", LookMode.Reference);
        Scribe_Collections.Look(ref assignedEngineers, "assignedEngineers", LookMode.Reference);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            steps ??= new List<CivicBuildStepState>();
            materialContainer ??= new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
            trackedImperialSupplies ??= new List<Thing>();
            assignedEngineers ??= new List<Pawn>();
            trackedImperialSupplies.RemoveAll(t => t == null || t.Destroyed);
            assignedEngineers.RemoveAll(p => p == null || p.Destroyed);
            cachedOutlineCells = null;
            cachedFootprintSet = null;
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

        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
        {
            state = ImperialConstructionState.Blocked;
            statusDetail = ImperialLogisticsUtility.RejectionReasonText(serviceStatus, Map);
            return;
        }

        if (state == ImperialConstructionState.Blocked)
        {
            state = ImperialConstructionState.UnderConstruction;
            statusDetail = string.Empty;
        }

        int now = Find.TickManager.TicksGame;
        PruneTrackedReferences();

        if (state == ImperialConstructionState.Requested)
        {
            InitializeSite(colonistCount, originRotation);
            return;
        }

        if (state == ImperialConstructionState.AwaitingSupplies)
        {
            if (now >= nextActionTick)
                DispatchSuppliesAndCrew(now);
            return;
        }

        if (state == ImperialConstructionState.UnderConstruction)
        {
            if (AreAllStepsCompleted())
            {
                CompleteCompound();
                return;
            }

            if (!AllMaterialsDelivered && now >= nextActionTick)
            {
                int needSteel = Mathf.Max(0, MissingSteel - CountTrackedSupply(ThingDefOf.Steel));
                int needCloth = Mathf.Max(0, MissingCloth - CountTrackedSupply(ThingDefOf.Cloth));
                int needWood = Mathf.Max(0, MissingWood - CountTrackedSupply(ThingDefOf.WoodLog));
                int needComp = Mathf.Max(0, MissingComponents - CountTrackedSupply(ThingDefOf.ComponentIndustrial));

                if (needSteel > 0 || needCloth > 0 || needWood > 0 || needComp > 0)
                {
                    if (resupplyAttempts < ImperialCivicConstants.MaxResupplyAttempts)
                    {
                        if (TryDropImperialMaterials(needSteel, needCloth, needWood, needComp))
                        {
                            resupplyAttempts++;
                            nextActionTick = now + ImperialCivicConstants.RetryCooldownTicks;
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

            if (!HasActiveEngineer() && now >= nextActionTick)
            {
                if (crewDispatches < ImperialCivicConstants.MaxCrewDispatches)
                {
                    if (TryDispatchImperialEngineers())
                    {
                        crewDispatches++;
                        nextActionTick = now + ImperialCivicConstants.RetryCooldownTicks;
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

    private void DispatchSuppliesAndCrew(int now)
    {
        bool suppliesOk = AllMaterialsDelivered ||
            TryDropImperialMaterials(MissingSteel, MissingCloth, MissingWood, MissingComponents);
        bool crewOk = HasActiveEngineer() || TryDispatchImperialEngineers();

        if (suppliesOk)
            resupplyAttempts++;
        if (crewOk)
            crewDispatches++;

        if (suppliesOk || crewOk)
        {
            state = ImperialConstructionState.UnderConstruction;
            nextActionTick = now + ImperialCivicConstants.RetryCooldownTicks;
        }
        else
        {
            nextActionTick = now + ImperialCivicConstants.RetryCooldownTicks;
            statusDetail = "PoluxKeeper_ImperialReject_Location".Translate();
        }
    }

    private bool TryDropImperialMaterials(int steelCount, int clothCount, int woodCount, int componentCount)
    {
        if (Map == null || (steelCount <= 0 && clothCount <= 0 && woodCount <= 0 && componentCount <= 0))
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
        AddStacks(things, ThingDefOf.Cloth, clothCount);
        AddStacks(things, ThingDefOf.WoodLog, woodCount);
        AddStacks(things, ThingDefOf.ComponentIndustrial, componentCount);

        for (int i = 0; i < things.Count; i++)
            trackedImperialSupplies.Add(things[i]);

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
        if (def == null || total <= 0)
            return;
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

        var crew = new List<Pawn>(ImperialCivicConstants.EngineerCount);
        for (int i = 0; i < ImperialCivicConstants.EngineerCount; i++)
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
                    if (construction != null && construction.Level < ImperialCivicConstants.MinEngineerConstructionLevel)
                        construction.Level = ImperialCivicConstants.MinEngineerConstructionLevel;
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
            new LordJob_ImperialCivicConstruction(this),
            Map,
            crew);

        Messages.Message(
            "PoluxKeeper_ImperialCivic_CrewArrived".Translate(crew.Count),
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
        Thing best = null;
        int bestDistSq = int.MaxValue;
        for (int i = 0; i < trackedImperialSupplies.Count; i++)
        {
            Thing t = trackedImperialSupplies[i];
            if (t == null || t.Destroyed || !t.Spawned || t.Map != Map)
                continue;
            if (NeededCountFor(t.def) <= 0)
                continue;
            if (!engineer.CanReserveAndReach(t, PathEndMode.ClosestTouch, Danger.Some))
                continue;
            int distSq = (t.Position - engineer.Position).LengthHorizontalSquared;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                best = t;
            }
        }
        return best;
    }

    public int NeededCountFor(ThingDef def)
    {
        if (def == ThingDefOf.Steel) return MissingSteel;
        if (def == ThingDefOf.Cloth) return MissingCloth;
        if (def == ThingDefOf.WoodLog) return MissingWood;
        if (def == ThingDefOf.ComponentIndustrial) return MissingComponents;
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

    public CivicBuildPhase? GetActivePhase()
    {
        CivicBuildPhase? lowest = null;
        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s != null && !s.completed)
            {
                if (!lowest.HasValue || s.phase < lowest.Value)
                    lowest = s.phase;
            }
        }
        return lowest;
    }

    public CivicBuildStepState GetStep(int index)
    {
        if (index < 0 || index >= steps.Count)
            return null;
        return steps[index];
    }

    public IntVec3 StepCell(CivicBuildStepState step)
    {
        return Position + new IntVec3(step.dx, 0, step.dz);
    }

    public bool TryClaimNextStep(Pawn engineer, out int stepIndex)
    {
        stepIndex = -1;
        if (engineer == null || Map == null || !AllMaterialsDelivered ||
            state != ImperialConstructionState.UnderConstruction)
        {
            return false;
        }

        CivicBuildPhase? activePhaseOpt = GetActivePhase();
        if (!activePhaseOpt.HasValue)
            return false;

        CivicBuildPhase activePhase = activePhaseOpt.Value;
        int now = Find.TickManager.TicksGame;

        // Release stale claims first.
        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s == null || s.completed || s.claimedBy == null)
                continue;
            Pawn c = s.claimedBy;
            if (c.Destroyed || !c.Spawned || c.Dead || c.Downed || c.Map != Map || now > s.claimExpireTick)
            {
                s.claimedBy = null;
                s.claimExpireTick = 0;
            }
        }

        int bestIdx = -1;
        int bestDistSq = int.MaxValue;

        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s == null || s.completed || s.phase != activePhase)
                continue;
            if (s.claimedBy != null && s.claimedBy != engineer)
                continue;

            IntVec3 cell = StepCell(s);
            if (!cell.InBounds(Map))
                continue;
            if (!engineer.CanReach(cell, PathEndMode.Touch, Danger.Some))
                continue;

            int distSq = (cell - engineer.Position).LengthHorizontalSquared;
            if (s.claimedBy == engineer)
            {
                bestIdx = i;
                break;
            }
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestIdx = i;
            }
        }

        if (bestIdx < 0)
            return false;

        steps[bestIdx].claimedBy = engineer;
        steps[bestIdx].claimExpireTick = now + ClaimDurationTicks;
        stepIndex = bestIdx;
        return true;
    }

    public void ReleaseStepClaim(int stepIndex, Pawn engineer)
    {
        CivicBuildStepState step = GetStep(stepIndex);
        if (step != null && step.claimedBy == engineer)
        {
            step.claimedBy = null;
            step.claimExpireTick = 0;
        }
    }

    public void RenewStepClaim(int stepIndex, Pawn engineer)
    {
        CivicBuildStepState step = GetStep(stepIndex);
        if (step != null && !step.completed && (step.claimedBy == null || step.claimedBy == engineer))
        {
            step.claimedBy = engineer;
            step.claimExpireTick = Find.TickManager.TicksGame + ClaimDurationTicks;
        }
    }

    public bool DoStepWork(int stepIndex, Pawn worker, float workAmount)
    {
        if (state != ImperialConstructionState.UnderConstruction || !AllMaterialsDelivered || Map == null)
            return true;

        CivicBuildStepState step = GetStep(stepIndex);
        if (step == null || step.completed)
            return true;

        step.workDone += Mathf.Max(0.1f, workAmount);
        if (step.workDone >= step.workTotal)
        {
            CompleteStep(step, worker);
            return true;
        }
        return false;
    }

    public void ClearBlockingDebrisForStep(int stepIndex)
    {
        CivicBuildStepState step = GetStep(stepIndex);
        if (step == null || Map == null)
            return;
        ClearStepOccupiedCells(step);
    }

    private void EnsureFootprintCache()
    {
        if (cachedOutlineCells != null && cachedFootprintSet != null)
            return;

        cachedOutlineCells = new List<IntVec3>();
        cachedFootprintSet = new HashSet<IntVec3>();
        if (Map == null)
            return;

        CivicCompoundPlan plan = ImperialCivicLayoutPlanner.BuildPlan(colonistCount, originRotation.AsInt);
        for (int i = 0; i < plan.AllFootprintCells.Count; i++)
        {
            var (dx, dz) = plan.AllFootprintCells[i];
            IntVec3 c = Position + new IntVec3(dx, 0, dz);
            if (c.InBounds(Map))
            {
                cachedOutlineCells.Add(c);
                cachedFootprintSet.Add(c);
            }
        }
    }

    public bool IsInsideCompoundFootprint(IntVec3 cell)
    {
        EnsureFootprintCache();
        return cachedFootprintSet != null && cachedFootprintSet.Contains(cell);
    }

    public bool IsTrackedImperialSupply(Thing thing)
    {
        if (thing == null || trackedImperialSupplies == null)
            return false;
        for (int i = 0; i < trackedImperialSupplies.Count; i++)
        {
            if (trackedImperialSupplies[i] == thing)
                return true;
        }
        return false;
    }

    public bool HasConstructionStarted
    {
        get
        {
            if (DeliveredSteel > 0 || DeliveredCloth > 0 || DeliveredWood > 0 || DeliveredComponents > 0)
                return true;
            if (steps != null)
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    CivicBuildStepState s = steps[i];
                    if (s != null && (s.completed || s.workDone > 0f))
                        return true;
                }
            }
            return false;
        }
    }

    public IEnumerable<Thing> GetItemsBlockingFootprint()
    {
        if (!Spawned || Destroyed || Map == null ||
            state == ImperialConstructionState.Commissioned ||
            state == ImperialConstructionState.Cancelled)
        {
            yield break;
        }

        EnsureFootprintCache();
        if (cachedOutlineCells == null)
            yield break;

        for (int i = 0; i < cachedOutlineCells.Count; i++)
        {
            IntVec3 c = cachedOutlineCells[i];
            if (!c.InBounds(Map))
                continue;
            List<Thing> things = c.GetThingList(Map);
            for (int j = 0; j < things.Count; j++)
            {
                Thing t = things[j];
                if (t == null || t.Destroyed || !t.Spawned)
                    continue;
                if (t.def.category == ThingCategory.Item && t.def.EverHaulable && !IsTrackedImperialSupply(t))
                    yield return t;
            }
        }
    }

    public bool TryFindRelocationCellOutsideFootprint(IntVec3 near, out IntVec3 dest, Pawn worker = null)
    {
        dest = IntVec3.Invalid;
        if (Map == null)
            return false;

        EnsureFootprintCache();
        int maxCells = GenRadial.NumCellsInRadius(22f);
        for (int i = 1; i < maxCells; i++)
        {
            IntVec3 c = near + GenRadial.RadialPattern[i];
            if (!c.InBounds(Map) || c.Fogged(Map))
                continue;
            if (cachedFootprintSet != null && cachedFootprintSet.Contains(c))
                continue;
            if (!c.Standable(Map))
                continue;
            if (c.GetFirstBuilding(Map) != null ||
                c.GetFirstThing<Blueprint>(Map) != null ||
                c.GetFirstThing<Frame>(Map) != null ||
                c.GetFirstItem(Map) != null)
            {
                continue;
            }
            if (worker != null && !worker.CanReserveAndReach(c, PathEndMode.ClosestTouch, Danger.Some))
                continue;

            dest = c;
            return true;
        }
        return false;
    }

    private void ClearStepOccupiedCells(CivicBuildStepState step)
    {
        if (Map == null || step == null)
            return;

        EnsureFootprintCache();
        List<(int Dx, int Dz)> relCells = ImperialCivicLayoutPlanner.GetOccupiedCells(step.ToBlueprintStep());
        for (int i = 0; i < relCells.Count; i++)
        {
            IntVec3 c = Position + new IntVec3(relCells[i].Dx, 0, relCells[i].Dz);
            if (!c.InBounds(Map))
                continue;

            List<Thing> things = c.GetThingList(Map);
            for (int j = things.Count - 1; j >= 0; j--)
            {
                Thing t = things[j];
                if (t == null || t == this || t.Destroyed)
                    continue;

                if (t is Plant)
                {
                    t.Destroy(DestroyMode.Vanish);
                }
                else if (step.phase != CivicBuildPhase.Floor &&
                         step.phase != CivicBuildPhase.Roof &&
                         t.def.category == ThingCategory.Item &&
                         !IsTrackedImperialSupply(t))
                {
                    // Relocate any remaining loose items or chunks to the edge outside the compound
                    // rather than destroying player belongings.
                    t.DeSpawn(DestroyMode.Vanish);
                    bool placed = TryFindRelocationCellOutsideFootprint(c, out IntVec3 edgeCell) &&
                        GenPlace.TryPlaceThing(t, edgeCell, Map, ThingPlaceMode.Direct);
                    if (!placed)
                    {
                        GenPlace.TryPlaceThing(
                            t, c, Map, ThingPlaceMode.Near,
                            extraValidator: cell => !IsInsideCompoundFootprint(cell));
                    }
                    if (!t.Spawned && !t.Destroyed)
                    {
                        GenPlace.TryPlaceThing(t, c, Map, ThingPlaceMode.Near);
                    }
                }
            }
        }
    }

    private void CompleteStep(CivicBuildStepState step, Pawn worker)
    {
        step.completed = true;
        step.workDone = step.workTotal;
        step.claimedBy = null;
        step.claimExpireTick = 0;

        if (Map == null)
            return;

        IntVec3 cell = StepCell(step);
        if (!cell.InBounds(Map))
            return;

        ClearStepOccupiedCells(step);

        switch (step.phase)
        {
            case CivicBuildPhase.Floor:
            {
                TerrainDef terrain = DefDatabase<TerrainDef>.GetNamedSilentFail(step.defName);
                if (terrain != null)
                {
                    Map.terrainGrid.SetTerrain(cell, terrain);
                    Map.snowGrid?.SetDepth(cell, 0f);
                }
                break;
            }
            case CivicBuildPhase.Roof:
            {
                if (!cell.Roofed(Map))
                {
                    Map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
                    MoteMaker.PlaceTempRoof(cell, Map);
                }
                break;
            }
            default:
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(step.defName);
                if (def != null)
                {
                    ThingDef stuff = string.IsNullOrEmpty(step.stuffDefName)
                        ? null
                        : DefDatabase<ThingDef>.GetNamedSilentFail(step.stuffDefName);

                    Thing built = ThingMaker.MakeThing(def, stuff);
                    built.SetFaction(Faction.OfPlayer);

                    CompQuality quality = built.TryGetComp<CompQuality>();
                    if (quality != null)
                    {
                        int skillLevel = worker?.skills?.GetSkill(SkillDefOf.Construction)?.Level
                            ?? ImperialCivicConstants.MinEngineerConstructionLevel;
                        QualityCategory q = QualityUtility.GenerateQualityCreatedByPawn(skillLevel, inspired: false);
                        quality.SetQuality(q, ArtGenerationContext.Colony);
                    }

                    GenSpawn.Spawn(built, cell, Map, new Rot4(step.rotationByte), WipeMode.Vanish);
                }
                break;
            }
        }

        if (AreAllStepsCompleted())
            CompleteCompound();
    }

    private bool AreAllStepsCompleted()
    {
        if (steps == null || steps.Count == 0)
            return false;
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i] != null && !steps[i].completed)
                return false;
        }
        return true;
    }

    private void CompleteCompound()
    {
        if (Map == null || Destroyed)
            return;

        Map map = Map;
        IntVec3 pos = Position;

        state = ImperialConstructionState.Commissioned;
        materialContainer.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_ImperialCivic_LetterCompleteTitle".Translate(),
            "PoluxKeeper_ImperialCivic_LetterCompleteBody".Translate(),
            LetterDefOf.PositiveEvent,
            new LookTargets(pos, map));

        Destroy(DestroyMode.Vanish);
    }

    public void CancelAndRefundCharter()
    {
        if (Destroyed)
            return;

        Map map = Map;
        IntVec3 pos = Position;

        state = ImperialConstructionState.Cancelled;
        materialContainer.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();

        if (map != null)
        {
            ThingDef charterDef = ImperialLogisticsUtility.CivicCharterDef;
            if (charterDef != null)
            {
                Thing refunded = ThingMaker.MakeThing(charterDef);
                refunded.SetFaction(Faction.OfPlayer);
                GenPlace.TryPlaceThing(refunded, pos, map, ThingPlaceMode.Near);
            }

            Messages.Message(
                "PoluxKeeper_ImperialCivic_SiteCancelled".Translate(),
                new TargetInfo(pos, map),
                MessageTypeDefOf.NeutralEvent,
                historical: false);
        }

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
        if (def == null)
            return 0;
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
        if (Map == null)
            return;

        EnsureFootprintCache();
        if (cachedOutlineCells != null && cachedOutlineCells.Count > 0)
            GenDraw.DrawFieldEdges(cachedOutlineCells, new Color(0.95f, 0.85f, 0.4f, 0.8f));
    }

    public override string GetInspectString()
    {
        var sb = new StringBuilder();
        string baseStr = base.GetInspectString();
        if (!string.IsNullOrEmpty(baseStr))
            sb.AppendLine(baseStr);

        sb.AppendLine("PoluxKeeper_ImperialConst_State".Translate(state.ToString()));

        CivicBuildPhase? phase = GetActivePhase();
        if (phase.HasValue)
        {
            string phaseText = AllMaterialsDelivered
                ? phase.Value.ToString()
                : "PoluxKeeper_ImperialCivic_PhaseHauling".Translate().ToString();
            sb.AppendLine("PoluxKeeper_ImperialCivic_ActivePhase".Translate(phaseText));
        }

        sb.AppendLine("PoluxKeeper_ImperialCivic_Materials".Translate(
            DeliveredSteel, requiredSteel,
            DeliveredCloth, requiredCloth,
            DeliveredWood, requiredWood,
            DeliveredComponents, requiredComponents));

        float totalWork = 0f;
        float doneWork = 0f;
        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s == null)
                continue;
            totalWork += s.workTotal;
            doneWork += s.completed ? s.workTotal : s.workDone;
        }
        int pct = totalWork > 0f
            ? Mathf.Clamp(Mathf.RoundToInt(100f * doneWork / totalWork), 0, 100)
            : 0;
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
            defaultLabel = "PoluxKeeper_ImperialCivic_CancelGizmo".Translate(),
            defaultDesc = "PoluxKeeper_ImperialCivic_CancelGizmoDesc".Translate(),
            icon = TexCommand.ClearPrioritizedWork,
            action = () =>
            {
                if (HasConstructionStarted)
                {
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                        "PoluxKeeper_ImperialCivic_CancelConfirm".Translate(),
                        CancelAndRefundCharter,
                        destructive: true));
                }
                else
                {
                    CancelAndRefundCharter();
                }
            }
        };
    }
}

public sealed class LordJob_ImperialCivicConstruction : LordJob
{
    private Building_ImperialCivicSite site;

    public LordJob_ImperialCivicConstruction() { }

    public LordJob_ImperialCivicConstruction(Building_ImperialCivicSite targetSite)
    {
        site = targetSite;
    }

    public override bool AddFleeToil => true;

    public override StateGraph CreateGraph()
    {
        var graph = new StateGraph();
        var constructToil = new LordToil_ImperialCivicConstruct(site);
        graph.AddToil(constructToil);

        var exitToil = new LordToil_ExitMap(
            LocomotionUrgency.Jog, canDig: false, interruptCurrentJob: true);
        graph.AddToil(exitToil);

        var doneTransition = new Transition(constructToil, exitToil);
        doneTransition.AddTrigger(new Trigger_Custom(_ =>
            site == null ||
            site.Destroyed ||
            !site.Spawned ||
            site.State == ImperialConstructionState.Commissioned ||
            site.State == ImperialConstructionState.Cancelled ||
            site.State == ImperialConstructionState.Blocked ||
            ImperialLogisticsUtility.CheckOperationalServiceStatus() != EligibilityRejectionReason.None));
        graph.AddTransition(doneTransition);

        return graph;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref site, "site");
    }
}

public sealed class LordToil_ImperialCivicConstruct : LordToil
{
    private readonly Building_ImperialCivicSite site;

    public LordToil_ImperialCivicConstruct(Building_ImperialCivicSite targetSite)
    {
        site = targetSite;
    }

    public override void UpdateAllDuties()
    {
        DutyDef dutyDef = ImperialLogisticsUtility.CivicConstructDutyDef;
        if (dutyDef == null)
            return;

        for (int i = 0; i < lord.ownedPawns.Count; i++)
        {
            Pawn p = lord.ownedPawns[i];
            if (p?.mindState == null)
                continue;
            p.mindState.duty = new PawnDuty(dutyDef, site, 24f);
        }
    }
}

public sealed class JobGiver_ImperialCivicConstruct : ThinkNode_JobGiver
{
    protected override Job TryGiveJob(Pawn pawn)
    {
        if (pawn?.mindState?.duty == null || pawn.Map == null)
            return null;

        var site = pawn.mindState.duty.focus.Thing as Building_ImperialCivicSite;
        if (site == null || site.Destroyed || !site.Spawned ||
            site.State != ImperialConstructionState.UnderConstruction)
        {
            return null;
        }

        if (!site.AllMaterialsDelivered)
        {
            Thing supply = site.FindTrackedMaterialToHaul(pawn);
            JobDef haulDef = ImperialLogisticsUtility.CivicHaulJobDef;
            if (supply != null && haulDef != null)
            {
                int needed = site.NeededCountFor(supply.def);
                Job haulJob = JobMaker.MakeJob(haulDef, supply, site);
                haulJob.count = Mathf.Min(needed, supply.stackCount);
                return haulJob;
            }
            return null;
        }

        JobDef buildStepDef = ImperialLogisticsUtility.CivicBuildStepJobDef;
        if (buildStepDef == null)
            return null;

        if (!site.TryClaimNextStep(pawn, out int stepIndex))
            return null;

        CivicBuildStepState step = site.GetStep(stepIndex);
        if (step == null)
            return null;

        IntVec3 cell = site.StepCell(step);
        Job buildJob = JobMaker.MakeJob(buildStepDef, site, cell);
        buildJob.count = stepIndex;
        return buildJob;
    }
}

public sealed class JobDriver_ImperialCivicHaul : JobDriver
{
    private const TargetIndex SupplyInd = TargetIndex.A;
    private const TargetIndex SiteInd = TargetIndex.B;

    private Building_ImperialCivicSite Site =>
        job.targetB.Thing as Building_ImperialCivicSite;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDestroyedOrNull(SupplyInd);
        this.FailOnDestroyedOrNull(SiteInd);
        this.FailOn(() => Site == null || Site.State != ImperialConstructionState.UnderConstruction);

        yield return Toils_Goto.GotoThing(SupplyInd, PathEndMode.ClosestTouch);
        yield return Toils_Haul.StartCarryThing(SupplyInd, putRemainderInQueue: false, subtractNumTakenFromJobCount: true);
        yield return Toils_Goto.GotoThing(SiteInd, PathEndMode.Touch);

        Toil deposit = ToilMaker.MakeToil("DepositImperialCivicMaterial");
        deposit.initAction = () =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried != null && Site != null)
                Site.TryDepositImperialMaterial(carried);
        };
        deposit.defaultCompleteMode = ToilCompleteMode.Instant;
        yield return deposit;
    }
}

public sealed class JobDriver_ImperialCivicBuildStep : JobDriver
{
    private const TargetIndex SiteInd = TargetIndex.A;
    private const TargetIndex CellInd = TargetIndex.B;

    private Building_ImperialCivicSite Site =>
        job.targetA.Thing as Building_ImperialCivicSite;

    private int StepIndex => job.count;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        // Concurrency is coordinated via per-step claims on Building_ImperialCivicSite.
        return true;
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDestroyedOrNull(SiteInd);
        this.FailOn(() =>
        {
            Building_ImperialCivicSite s = Site;
            if (s == null || s.State != ImperialConstructionState.UnderConstruction || !s.AllMaterialsDelivered)
                return true;
            CivicBuildStepState st = s.GetStep(StepIndex);
            return st == null || st.completed;
        });

        AddFinishAction(_ => Site?.ReleaseStepClaim(StepIndex, pawn));

        yield return Toils_Goto.GotoCell(CellInd, PathEndMode.Touch);

        Toil build = ToilMaker.MakeToil("ImperialCivicBuildStep");
        build.initAction = () =>
        {
            Site?.ClearBlockingDebrisForStep(StepIndex);
            Site?.RenewStepClaim(StepIndex, pawn);
        };
        build.tickAction = () =>
        {
            Building_ImperialCivicSite s = Site;
            CivicBuildStepState step = s?.GetStep(StepIndex);
            if (s == null || s.Destroyed || step == null || step.completed)
            {
                EndJobWith(JobCondition.Succeeded);
                return;
            }

            pawn.rotationTracker.FaceCell(job.targetB.Cell);
            if (pawn.skills != null)
                pawn.skills.Learn(SkillDefOf.Construction, 0.25f);

            // Exact vanilla Frame construction work rate: ConstructionSpeed * 1.7 * StuffFactor
            float speed = pawn.GetStatValue(StatDefOf.ConstructionSpeed) * 1.7f;
            if (!string.IsNullOrEmpty(step.stuffDefName))
            {
                ThingDef stuff = DefDatabase<ThingDef>.GetNamedSilentFail(step.stuffDefName);
                if (stuff != null)
                    speed *= stuff.GetStatValueAbstract(StatDefOf.ConstructionSpeedFactor);
            }

            if (s.DoStepWork(StepIndex, pawn, Mathf.Max(0.1f, speed)))
            {
                EndJobWith(JobCondition.Succeeded);
            }
        };
        build.WithEffect(EffecterDefOf.ConstructMetal, CellInd);
        build.WithProgressBar(CellInd, () =>
        {
            CivicBuildStepState st = Site?.GetStep(StepIndex);
            if (st == null)
                return 1f;
            return Mathf.Clamp01(st.workDone / Mathf.Max(1f, st.workTotal));
        });
        build.defaultCompleteMode = ToilCompleteMode.Never;
        build.activeSkill = () => SkillDefOf.Construction;
        build.handlingFacing = true;
        yield return build;
    }
}

// Standard Hauling WorkGiver so colonists proactively clear loose items and chunks
// out of an active Imperial Civic Grant construction footprint (to storage if available,
// or to the nearest clear edge cell outside the footprint, like chunks in grow zones).
public sealed class WorkGiver_ClearImperialCivicSite : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.ClosestTouch;

    public override bool ShouldSkip(Pawn pawn, bool forced = false)
    {
        if (pawn?.Map == null || !ImperialLogisticsUtility.FeatureAvailable)
            return true;
        ThingDef siteDef = ImperialLogisticsUtility.CivicSiteDef;
        if (siteDef == null)
            return true;
        return pawn.Map.listerThings.ThingsOfDef(siteDef).Count == 0;
    }

    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
    {
        Map map = pawn?.Map;
        ThingDef siteDef = ImperialLogisticsUtility.CivicSiteDef;
        if (map == null || siteDef == null)
            yield break;

        List<Thing> sites = map.listerThings.ThingsOfDef(siteDef);
        for (int i = 0; i < sites.Count; i++)
        {
            if (sites[i] is Building_ImperialCivicSite site && !site.Destroyed && site.Spawned)
            {
                foreach (Thing item in site.GetItemsBlockingFootprint())
                    yield return item;
            }
        }
    }

    private static Building_ImperialCivicSite FindOwningSite(Map map, Thing item)
    {
        ThingDef siteDef = ImperialLogisticsUtility.CivicSiteDef;
        if (map == null || item == null || siteDef == null)
            return null;

        List<Thing> sites = map.listerThings.ThingsOfDef(siteDef);
        for (int i = 0; i < sites.Count; i++)
        {
            if (sites[i] is Building_ImperialCivicSite site &&
                !site.Destroyed &&
                site.Spawned &&
                site.IsInsideCompoundFootprint(item.Position) &&
                !site.IsTrackedImperialSupply(item))
            {
                return site;
            }
        }
        return null;
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (pawn?.Map == null || t == null || t.Destroyed || !t.Spawned || !t.def.EverHaulable)
            return false;
        if (t.IsForbidden(pawn) || !pawn.CanReserve(t, 1, -1, null, forced))
            return false;
        if (!HaulAIUtility.PawnCanAutomaticallyHaulFast(pawn, t, forced))
            return false;

        Building_ImperialCivicSite site = FindOwningSite(pawn.Map, t);
        if (site == null)
            return false;

        if (StoreUtility.TryFindBestBetterStoreCellFor(
                t, pawn, pawn.Map, StoragePriority.Unstored, pawn.Faction, out IntVec3 storeCell) &&
            !site.IsInsideCompoundFootprint(storeCell))
        {
            return true;
        }

        return site.TryFindRelocationCellOutsideFootprint(t.Position, out _, pawn);
    }

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (pawn?.Map == null || t == null || t.Destroyed || !t.Spawned)
            return null;

        Building_ImperialCivicSite site = FindOwningSite(pawn.Map, t);
        if (site == null)
            return null;

        if (StoreUtility.TryFindBestBetterStoreCellFor(
                t, pawn, pawn.Map, StoragePriority.Unstored, pawn.Faction, out IntVec3 storeCell) &&
            !site.IsInsideCompoundFootprint(storeCell))
        {
            return HaulAIUtility.HaulToCellStorageJob(pawn, t, storeCell, fitInStoreCell: false);
        }

        if (!site.TryFindRelocationCellOutsideFootprint(t.Position, out IntVec3 edgeCell, pawn))
            return null;

        Job job = JobMaker.MakeJob(JobDefOf.HaulToCell, t, edgeCell);
        job.count = t.stackCount;
        job.haulOpportunisticDuplicates = false;
        job.haulMode = HaulMode.ToCellNonStorage;
        job.ignoreDesignations = true;
        return job;
    }
}
