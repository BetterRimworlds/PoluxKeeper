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

public static class ImperialCivicConstructionUtility
{
    public static string TierLabel(CivicTier tier)
    {
        switch (tier)
        {
            case CivicTier.MessHall:
                return "PoluxKeeper_ImperialCivic_Tier1Name".Translate();
            case CivicTier.PowerAndLighting:
                return "PoluxKeeper_ImperialCivic_Tier2Name".Translate();
            case CivicTier.Library:
                return "PoluxKeeper_ImperialCivic_Tier3Name".Translate();
            case CivicTier.GameRoom:
                return "PoluxKeeper_ImperialCivic_Tier4Name".Translate();
            case CivicTier.MovieRoom:
                return "PoluxKeeper_ImperialCivic_Tier5Name".Translate();
            default:
                return tier.ToString();
        }
    }

    public static bool IsIgnoredPlacementBuilding(Thing thing)
    {
        return thing?.def != null &&
               thing.def.defName == ImperialCivicLayoutPlanner.DefHiddenConduit;
    }

    public static bool HasBlockingStructureAt(Map map, IntVec3 cell)
    {
        List<Thing> things = cell.GetThingList(map);
        for (int i = 0; i < things.Count; i++)
        {
            Thing t = things[i];
            if (t == null || t.Destroyed || !t.Spawned)
                continue;
            if (t is Blueprint || t is Frame)
                return true;
            if (t is Building && !IsIgnoredPlacementBuilding(t))
                return true;
        }
        return false;
    }
}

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
            action = () => StartPlacementDesignator(buildAllTiersAtOnce: false)
        };

        if (DebugSettings.godMode)
        {
            yield return new Command_Action
            {
                defaultLabel = "PoluxKeeper_ImperialCivic_PlaceAllGizmo".Translate(),
                defaultDesc = "PoluxKeeper_ImperialCivic_PlaceAllGizmoDesc".Translate(),
                icon = TexCommand.Install,
                action = () => StartPlacementDesignator(buildAllTiersAtOnce: true)
            };
        }
    }

    private void StartPlacementDesignator(bool buildAllTiersAtOnce)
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
        Find.DesignatorManager.Select(new Designator_PlaceImperialCivicCompound(this, buildAllTiersAtOnce));
    }
}

public sealed class Designator_PlaceImperialCivicCompound : Designator
{
    private static readonly Color CanPlaceColor = new Color(0.45f, 1f, 0.55f, 0.45f);
    private static readonly Color CannotPlaceColor = new Color(1f, 0.15f, 0.15f, 0.45f);
    private static readonly Color OutlineValidColor = new Color(0.45f, 1f, 0.55f, 0.85f);
    private static readonly Color OutlineInvalidColor = new Color(1f, 0.25f, 0.25f, 0.85f);

    private readonly Thing_ImperialCivicCharter charter;
    private readonly bool buildAllTiersAtOnce;
    private Rot4 placingRot = Rot4.North;
    private float middleMouseDownTime;

    private CivicCompoundPlan cachedPlan;
    private int cachedColonistCount = -1;
    private int cachedRotInt = -1;
    private CivicTier cachedTargetTier = CivicTier.None;
    private readonly List<IntVec3> tmpFootprintCells = new List<IntVec3>();
    private readonly HashSet<(int, int)> tmpHeavySet = new HashSet<(int, int)>();

    public Designator_PlaceImperialCivicCompound(
        Thing_ImperialCivicCharter charterItem,
        bool buildAllTiersAtOnce = false)
    {
        charter = charterItem;
        this.buildAllTiersAtOnce = buildAllTiersAtOnce;
        defaultLabel = buildAllTiersAtOnce
            ? "PoluxKeeper_ImperialCivic_PlaceAllGizmo".Translate()
            : "PoluxKeeper_ImperialCivic_PlaceGizmo".Translate();
        defaultDesc = buildAllTiersAtOnce
            ? "PoluxKeeper_ImperialCivic_PlaceAllGizmoDesc".Translate()
            : "PoluxKeeper_ImperialCivic_PlaceGizmoDesc".Translate();
        icon = TexCommand.Install;
        soundSucceeded = SoundDefOf.Designate_PlaceBuilding;
    }

    private CivicTier ResolveTargetTier()
    {
        if (buildAllTiersAtOnce)
            return CivicTier.MovieRoom;

        CivicTier unlocked = ImperialLogisticsUtility.WorldLogistics?.GetCivicUnlockedTierForMap(Map) ?? CivicTier.None;
        return unlocked >= CivicTier.MessHall ? unlocked : CivicTier.MessHall;
    }

    private CivicCompoundPlan GetPreviewPlan()
    {
        int colonists = Map?.mapPawns?.FreeColonistsCount ?? 0;
        int rotInt = placingRot.AsInt;
        CivicTier targetTier = ResolveTargetTier();
        if (cachedPlan == null ||
            cachedColonistCount != colonists ||
            cachedRotInt != rotInt ||
            cachedTargetTier != targetTier)
        {
            cachedColonistCount = colonists;
            cachedRotInt = rotInt;
            cachedTargetTier = targetTier;
            cachedPlan = ImperialCivicLayoutPlanner.BuildPlan(colonists, rotInt, CivicTier.MessHall, targetTier);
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

            if (ImperialCivicConstructionUtility.HasBlockingStructureAt(Map, c))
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
        CivicTier targetTier = ResolveTargetTier();

        charter.Destroy(DestroyMode.Vanish);

        var site = (Building_ImperialCivicSite)ThingMaker.MakeThing(siteDef);
        site.SetFaction(Faction.OfPlayer);
        GenSpawn.Spawn(site, loc, targetMap, placingRot, WipeMode.Vanish);
        site.InitializeSite(colonists, placingRot, targetTier);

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
    public int devilstrandCost;
    public int woodCost;
    public int componentCost;
    public float workTotal = 100f;
    public float workDone;
    public bool isRoofedCell;
    public bool requiresMasterCraftsman;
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
        devilstrandCost = step.DevilstrandCost;
        woodCost = step.WoodCost;
        componentCost = step.ComponentCost;
        workTotal = Mathf.Max(1f, resolvedWorkTotal);
        workDone = 0f;
        isRoofedCell = step.IsRoofedCell;
        requiresMasterCraftsman = step.RequiresMasterCraftsman;
        completed = false;
    }

    public CivicBlueprintStep ToBlueprintStep()
    {
        return new CivicBlueprintStep(
            dx, dz, phase, defName, stuffDefName, rotationByte,
            sizeX, sizeZ, steelCost, clothCost, woodCost, componentCost,
            workTotal, isRoofedCell, devilstrandCost, requiresMasterCraftsman);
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
        Scribe_Values.Look(ref devilstrandCost, "devilstrandCost", 0);
        Scribe_Values.Look(ref woodCost, "woodCost", 0);
        Scribe_Values.Look(ref componentCost, "componentCost", 0);
        Scribe_Values.Look(ref workTotal, "workTotal", 100f);
        Scribe_Values.Look(ref workDone, "workDone", 0f);
        Scribe_Values.Look(ref isRoofedCell, "isRoofedCell", true);
        Scribe_Values.Look(ref requiresMasterCraftsman, "requiresMasterCraftsman", false);
        Scribe_Values.Look(ref completed, "completed", false);
    }
}

public enum CivicSiteClearOrder
{
    None = 0,
    CutPlant,
    Haul,
    BlockedItem,
    Deconstruct,
    Uninstall,
    Mine,
    CancelBlueprint,
    BlockedStructure,
}

public sealed class Building_ImperialCivicSite : Building, IThingHolder
{
    private const int ClaimDurationTicks = 2500;

    private ImperialConstructionState state = ImperialConstructionState.Requested;
    private int colonistCount;
    private Rot4 originRotation = Rot4.North;
    private int builtUpToTier;
    private int activeTargetTier = (int)CivicTier.MessHall;
    private int nextActionTick;
    private int resupplyAttempts;
    private int crewDispatches;
    private string statusDetail = string.Empty;

    private int requiredSteel;
    private int requiredCloth;
    private int requiredDevilstrand;
    private int requiredWood;
    private int requiredComponents;

    private List<CivicBuildStepState> steps = new List<CivicBuildStepState>();
    private ThingOwner<Thing> materialContainer;
    private List<Thing> trackedImperialSupplies = new List<Thing>();
    private List<Pawn> assignedEngineers = new List<Pawn>();
    private Pawn masterCraftsman;
    private List<Building_Bed> deployedBedrolls = new List<Building_Bed>();
    private List<Thing> spawnedCivicStructures = new List<Thing>();
    private bool hasTrackedCivicStructures;

    private List<IntVec3> cachedOutlineCells;
    private HashSet<IntVec3> cachedFootprintSet;

    private static ThingDef DevilstrandDef =>
        DefDatabase<ThingDef>.GetNamedSilentFail(ImperialCivicLayoutPlanner.StuffDevilstrand);

    public ImperialConstructionState State => state;
    public int ColonistCount => colonistCount;
    public Rot4 OriginRotation => originRotation;
    public int BuiltUpToTier => builtUpToTier;
    public int ActiveTargetTier => activeTargetTier;
    public int RequiredSteel => requiredSteel;
    public int RequiredCloth => requiredCloth;
    public int RequiredDevilstrand => requiredDevilstrand;
    public int RequiredWood => requiredWood;
    public int RequiredComponents => requiredComponents;

    public int DeliveredSteel => materialContainer?.TotalStackCountOfDef(ThingDefOf.Steel) ?? 0;
    public int DeliveredCloth => materialContainer?.TotalStackCountOfDef(ThingDefOf.Cloth) ?? 0;
    public int DeliveredDevilstrand => DevilstrandDef != null
        ? (materialContainer?.TotalStackCountOfDef(DevilstrandDef) ?? 0)
        : 0;
    public int DeliveredWood => materialContainer?.TotalStackCountOfDef(ThingDefOf.WoodLog) ?? 0;
    public int DeliveredComponents => materialContainer?.TotalStackCountOfDef(ThingDefOf.ComponentIndustrial) ?? 0;

    public int MissingSteel => Mathf.Max(0, requiredSteel - DeliveredSteel);
    public int MissingCloth => Mathf.Max(0, requiredCloth - DeliveredCloth);
    public int MissingDevilstrand => Mathf.Max(0, requiredDevilstrand - DeliveredDevilstrand);
    public int MissingWood => Mathf.Max(0, requiredWood - DeliveredWood);
    public int MissingComponents => Mathf.Max(0, requiredComponents - DeliveredComponents);

    public bool AllMaterialsDelivered =>
        MissingSteel == 0 &&
        MissingCloth == 0 &&
        MissingDevilstrand == 0 &&
        MissingWood == 0 &&
        MissingComponents == 0;

    public int TotalStepCount => steps?.Count ?? 0;

    public int CompletedStepCount
    {
        get
        {
            if (steps == null || steps.Count == 0)
                return 0;

            int completed = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i]?.completed == true)
                    completed++;
            }
            return completed;
        }
    }

    public float WorkCompletionFraction
    {
        get
        {
            if (steps == null || steps.Count == 0)
                return 0f;

            float totalWork = 0f;
            float doneWork = 0f;
            for (int i = 0; i < steps.Count; i++)
            {
                CivicBuildStepState s = steps[i];
                if (s == null)
                    continue;

                float w = Mathf.Max(1f, s.workTotal);
                totalWork += w;
                doneWork += s.completed ? w : Mathf.Clamp(s.workDone, 0f, w);
            }

            return totalWork > 0f ? Mathf.Clamp01(doneWork / totalWork) : 0f;
        }
    }

    public string CurrentPhaseSummaryLabel
    {
        get
        {
            if (steps == null || steps.Count == 0)
                return state.ToString();

            for (int i = 0; i < steps.Count; i++)
            {
                CivicBuildStepState s = steps[i];
                if (s != null && !s.completed)
                    return s.phase.ToString();
            }

            return "Complete";
        }
    }

    public Building_ImperialCivicSite()
    {
        materialContainer = new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
    }

    public ThingOwner GetDirectlyHeldThings() => materialContainer;

    public void GetChildHolders(List<IThingHolder> outChildren)
    {
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
    }

    public void InitializeSite(int mapColonistCount, Rot4 rot, CivicTier targetTier = CivicTier.MessHall)
    {
        colonistCount = mapColonistCount;
        originRotation = rot;
        builtUpToTier = 0;
        activeTargetTier = Mathf.Clamp((int)targetTier, (int)CivicTier.MessHall, ImperialCivicConstants.MaxTier);
        CivicCompoundPlan plan = ImperialCivicLayoutPlanner.BuildPlan(
            colonistCount, rot.AsInt, CivicTier.MessHall, (CivicTier)activeTargetTier);

        LoadPlanSteps(plan);
        Map?.GetComponent<ImperialCivicReclamationMapComponent>()
            ?.RecordCompound(Position, rot, colonistCount, 0);

        if (IsSiteClear())
        {
            state = ImperialConstructionState.AwaitingSupplies;
            nextActionTick = Find.TickManager.TicksGame + ImperialCivicConstants.InitialDispatchDelayTicks;
            Messages.Message(
                "PoluxKeeper_ImperialCivic_SitePlaced".Translate(),
                this,
                MessageTypeDefOf.NeutralEvent,
                historical: false);
        }
        else
        {
            state = ImperialConstructionState.AwaitingSiteClear;
            nextActionTick = Find.TickManager.TicksGame;
            IssueSiteClearOrders();
            Messages.Message(
                "PoluxKeeper_ImperialCivic_SitePlacedNeedsClear".Translate(),
                this,
                MessageTypeDefOf.NeutralEvent,
                historical: false);
        }
    }

    public void BeginTierExpansion(CivicTier newTargetTier)
    {
        int clampedTarget = Mathf.Clamp((int)newTargetTier, builtUpToTier + 1, ImperialCivicConstants.MaxTier);
        if (clampedTarget <= builtUpToTier)
            return;

        CivicTier startTier = (CivicTier)(builtUpToTier + 1);
        CivicTier endTier = (CivicTier)clampedTarget;
        activeTargetTier = clampedTarget;

        CivicCompoundPlan plan = ImperialCivicLayoutPlanner.BuildPlan(
            colonistCount, originRotation.AsInt, startTier, endTier);

        materialContainer?.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();
        assignedEngineers.Clear();
        masterCraftsman = null;
        LoadPlanSteps(plan);

        int now = Find.TickManager.TicksGame;
        bool siteClear = IsSiteClear();
        if (siteClear)
        {
            state = ImperialConstructionState.AwaitingSupplies;
            nextActionTick = now + ImperialCivicConstants.InitialDispatchDelayTicks;
        }
        else
        {
            state = ImperialConstructionState.AwaitingSiteClear;
            nextActionTick = now;
            IssueSiteClearOrders();
        }

        if (Map != null)
        {
            string bodyKey = siteClear
                ? "PoluxKeeper_ImperialCivic_LetterExpansionBody"
                : "PoluxKeeper_ImperialCivic_LetterExpansionNeedsClear";
            Find.LetterStack.ReceiveLetter(
                "PoluxKeeper_ImperialCivic_LetterExpansionTitle".Translate(
                    clampedTarget, ImperialCivicConstructionUtility.TierLabel(endTier)),
                bodyKey.Translate(
                    clampedTarget, ImperialCivicConstructionUtility.TierLabel(endTier)),
                LetterDefOf.PositiveEvent,
                new LookTargets(Position, Map));
        }
    }

    public void BeginDisassembly(int mapColonistCount, Rot4 rot, CivicTier maxBuiltTier)
    {
        if (Map == null || Destroyed)
            return;

        if (mapColonistCount > 0)
            colonistCount = mapColonistCount;
        originRotation = rot;
        int clampedMaxTier = Mathf.Clamp((int)maxBuiltTier, (int)CivicTier.MessHall, ImperialCivicConstants.MaxTier);
        activeTargetTier = clampedMaxTier;

        materialContainer?.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();

        CivicCompoundPlan plan = ImperialCivicLayoutPlanner.BuildPlan(
            colonistCount, originRotation.AsInt, CivicTier.MessHall, (CivicTier)clampedMaxTier);

        steps.Clear();
        for (int i = 0; i < plan.Steps.Count; i++)
        {
            CivicBlueprintStep bp = plan.Steps[i];
            float buildWork = ResolveVanillaWorkToBuild(bp);
            float disassembleWork = ImperialCivicRules.ComputeDisassemblyWork(bp.Phase, buildWork);
            var stepState = new CivicBuildStepState(bp, disassembleWork);
            if (!HasTargetToDisassemble(stepState))
            {
                stepState.completed = true;
                stepState.workDone = stepState.workTotal;
            }
            steps.Add(stepState);
        }

        requiredSteel = 0;
        requiredCloth = 0;
        requiredDevilstrand = 0;
        requiredWood = 0;
        requiredComponents = 0;
        resupplyAttempts = 0;
        crewDispatches = 0;
        statusDetail = string.Empty;
        cachedOutlineCells = null;
        cachedFootprintSet = null;

        state = ImperialConstructionState.Disassembling;
        ClearBuildRoofAreaOverFootprint();

        if (AreAllStepsCompleted())
        {
            CompleteDisassembly();
            return;
        }

        int now = Find.TickManager.TicksGame;
        if (!HasActiveEngineer())
        {
            if (TryDispatchImperialDisassemblyCrew())
                crewDispatches++;
        }
        nextActionTick = now + ImperialCivicConstants.RetryCooldownTicks;
    }

    private void LoadPlanSteps(CivicCompoundPlan plan)
    {
        steps.Clear();
        for (int i = 0; i < plan.Steps.Count; i++)
        {
            CivicBlueprintStep bp = plan.Steps[i];
            float work = ResolveVanillaWorkToBuild(bp);
            steps.Add(new CivicBuildStepState(bp, work));
        }

        requiredSteel = plan.TotalSteel;
        requiredCloth = plan.TotalCloth;
        requiredDevilstrand = plan.TotalDevilstrand;
        requiredWood = plan.TotalWood;
        requiredComponents = plan.TotalComponents;
        masterCraftsman = null;

        resupplyAttempts = 0;
        crewDispatches = 0;
        statusDetail = string.Empty;
        cachedOutlineCells = null;
        cachedFootprintSet = null;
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
        Scribe_Values.Look(ref builtUpToTier, "builtUpToTier", 0);
        Scribe_Values.Look(ref activeTargetTier, "activeTargetTier", (int)CivicTier.MovieRoom);
        Scribe_Values.Look(ref nextActionTick, "nextActionTick", 0);
        Scribe_Values.Look(ref resupplyAttempts, "resupplyAttempts", 0);
        Scribe_Values.Look(ref crewDispatches, "crewDispatches", 0);
        Scribe_Values.Look(ref statusDetail, "statusDetail", string.Empty);
        Scribe_Values.Look(ref requiredSteel, "requiredSteel", 0);
        Scribe_Values.Look(ref requiredCloth, "requiredCloth", 0);
        Scribe_Values.Look(ref requiredDevilstrand, "requiredDevilstrand", 0);
        Scribe_Values.Look(ref requiredWood, "requiredWood", 0);
        Scribe_Values.Look(ref requiredComponents, "requiredComponents", 0);
        Scribe_Collections.Look(ref steps, "steps", LookMode.Deep);
        Scribe_Deep.Look(ref materialContainer, "materialContainer", this);
        Scribe_Collections.Look(ref trackedImperialSupplies, "trackedImperialSupplies", LookMode.Reference);
        Scribe_Collections.Look(ref assignedEngineers, "assignedEngineers", LookMode.Reference);
        Scribe_References.Look(ref masterCraftsman, "masterCraftsman");
        Scribe_Collections.Look(ref deployedBedrolls, "deployedBedrolls", LookMode.Reference);
        Scribe_Collections.Look(ref spawnedCivicStructures, "spawnedCivicStructures", LookMode.Reference);
        Scribe_Values.Look(ref hasTrackedCivicStructures, "hasTrackedCivicStructures", false);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            steps ??= new List<CivicBuildStepState>();
            materialContainer ??= new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
            trackedImperialSupplies ??= new List<Thing>();
            assignedEngineers ??= new List<Pawn>();
            deployedBedrolls ??= new List<Building_Bed>();
            spawnedCivicStructures ??= new List<Thing>();
            trackedImperialSupplies.RemoveAll(t => t == null || t.Destroyed);
            assignedEngineers.RemoveAll(p => p == null || p.Destroyed);
            if (masterCraftsman != null && masterCraftsman.Destroyed)
                masterCraftsman = null;
            deployedBedrolls.RemoveAll(b => b == null || b.Destroyed);
            spawnedCivicStructures.RemoveAll(t => t == null || t.Destroyed);
            cachedOutlineCells = null;
            cachedFootprintSet = null;
        }
    }

    public override void TickRare()
    {
        base.TickRare();
        if (!Spawned || Destroyed || Map == null)
            return;

        if (state == ImperialConstructionState.Cancelled ||
            state == ImperialConstructionState.FailedRecoverable)
        {
            return;
        }

        if (state == ImperialConstructionState.Commissioned)
        {
            if (builtUpToTier < ImperialCivicConstants.MaxTier &&
                ImperialLogisticsUtility.CheckOperationalServiceStatus() == EligibilityRejectionReason.None)
            {
                CivicTier unlocked = ImperialLogisticsUtility.WorldLogistics?.GetCivicUnlockedTierForMap(Map) ?? CivicTier.None;
                if ((int)unlocked > builtUpToTier)
                {
                    BeginTierExpansion(unlocked);
                }
            }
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
            if (Map.GetComponent<ImperialCivicReclamationMapComponent>()?.ReclamationStatus == CivicReclamationStatus.Disassembling)
            {
                state = ImperialConstructionState.Disassembling;
            }
            else if (!HasConstructionStarted)
            {
                state = IsSiteClear()
                    ? ImperialConstructionState.AwaitingSupplies
                    : ImperialConstructionState.AwaitingSiteClear;
            }
            else
            {
                state = ImperialConstructionState.UnderConstruction;
            }
            statusDetail = string.Empty;
        }

        int now = Find.TickManager.TicksGame;
        PruneTrackedReferences();

        if (state == ImperialConstructionState.Disassembling)
        {
            ClearBuildRoofAreaOverFootprint();

            if (AreAllStepsCompleted())
            {
                CompleteDisassembly();
                return;
            }

            if (!HasActiveEngineer() && now >= nextActionTick)
            {
                if (TryDispatchImperialDisassemblyCrew())
                {
                    crewDispatches++;
                    nextActionTick = now + ImperialCivicConstants.RetryCooldownTicks;
                }
                else
                {
                    nextActionTick = now + ImperialCivicConstants.RetryCooldownTicks;
                }
            }
            return;
        }

        if (state == ImperialConstructionState.Requested)
        {
            InitializeSite(colonistCount, originRotation);
            return;
        }

        if (state == ImperialConstructionState.AwaitingSiteClear)
        {
            if (IsSiteClear())
            {
                state = ImperialConstructionState.AwaitingSupplies;
                nextActionTick = now + ImperialCivicConstants.InitialDispatchDelayTicks;
                Messages.Message(
                    "PoluxKeeper_ImperialCivic_SiteCleared".Translate(),
                    this,
                    MessageTypeDefOf.PositiveEvent,
                    historical: false);
            }
            else
            {
                IssueSiteClearOrders();
            }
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

            RelocateOutdoorBedrollsToInventoryIfIndoorAvailable();

            if (!AllMaterialsDelivered && now >= nextActionTick)
            {
                int needSteel = Mathf.Max(0, MissingSteel - CountTrackedSupply(ThingDefOf.Steel));
                int needCloth = Mathf.Max(0, MissingCloth - CountTrackedSupply(ThingDefOf.Cloth));
                int needDevilstrand = Mathf.Max(0, MissingDevilstrand - CountTrackedSupply(DevilstrandDef));
                int needWood = Mathf.Max(0, MissingWood - CountTrackedSupply(ThingDefOf.WoodLog));
                int needComp = Mathf.Max(0, MissingComponents - CountTrackedSupply(ThingDefOf.ComponentIndustrial));

                if (needSteel > 0 || needCloth > 0 || needDevilstrand > 0 || needWood > 0 || needComp > 0)
                {
                    if (resupplyAttempts < ImperialCivicConstants.MaxResupplyAttempts)
                    {
                        if (TryDropImperialMaterials(needSteel, needCloth, needDevilstrand, needWood, needComp))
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

            bool needCrew = !HasActiveEngineer();
            bool needMasterReplacement = !needCrew &&
                HasPendingMasterCraftsmanSteps() &&
                CountActiveMasterCraftsmen() < ImperialCivicConstants.MasterCraftsmanCount;
            if ((needCrew || needMasterReplacement) && now >= nextActionTick)
            {
                if (crewDispatches < ImperialCivicConstants.MaxCrewDispatches)
                {
                    if (TryDispatchImperialEngineers(masterCraftsmanOnly: needMasterReplacement))
                    {
                        crewDispatches++;
                        nextActionTick = now + ImperialCivicConstants.RetryCooldownTicks;
                    }
                }
                else if (needCrew)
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
            TryDropImperialMaterials(MissingSteel, MissingCloth, MissingDevilstrand, MissingWood, MissingComponents);
        bool crewOk = HasActiveEngineer() || TryDispatchImperialEngineers(masterCraftsmanOnly: false);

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

    private bool TryDropImperialMaterials(
        int steelCount,
        int clothCount,
        int devilstrandCount,
        int woodCount,
        int componentCount)
    {
        if (Map == null ||
            (steelCount <= 0 && clothCount <= 0 && devilstrandCount <= 0 && woodCount <= 0 && componentCount <= 0))
        {
            return true;
        }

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
        AddStacks(things, DevilstrandDef, devilstrandCount);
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

    private bool TryDispatchImperialEngineers(bool masterCraftsmanOnly = false)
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

        int regularCount = masterCraftsmanOnly ? 0 : ImperialCivicConstants.EngineerCount;
        bool needsMasters = HasPendingMasterCraftsmanSteps();
        int masterCount = needsMasters
            ? Mathf.Max(0, ImperialCivicConstants.MasterCraftsmanCount - CountActiveMasterCraftsmen())
            : 0;
        var crew = new List<Pawn>(regularCount + masterCount);

        for (int i = 0; i < regularCount; i++)
        {
            Pawn p = GenerateImperialWorker(kind, empire, isMasterCraftsman: false);
            if (p != null)
            {
                crew.Add(p);
                assignedEngineers.Add(p);
            }
        }

        for (int i = 0; i < masterCount; i++)
        {
            Pawn master = GenerateImperialWorker(kind, empire, isMasterCraftsman: true);
            if (master != null)
            {
                if (masterCraftsman == null || masterCraftsman.Destroyed || masterCraftsman.Dead)
                    masterCraftsman = master;
                crew.Add(master);
                assignedEngineers.Add(master);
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

    private bool TryDispatchImperialDisassemblyCrew()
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

        int crewCount = ImperialCivicConstants.DisassemblyEngineerCount;
        var crew = new List<Pawn>(crewCount);
        for (int i = 0; i < crewCount; i++)
        {
            Pawn p = GenerateImperialWorker(kind, empire, isMasterCraftsman: false);
            if (p != null)
            {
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
            "PoluxKeeper_ImperialCivic_DisassemblyCrewArrived".Translate(crew.Count),
            this,
            MessageTypeDefOf.NeutralEvent,
            historical: false);

        return true;
    }

    private Pawn GenerateImperialWorker(PawnKindDef kind, Faction empire, bool isMasterCraftsman)
    {
        var req = new PawnGenerationRequest(
            kind, empire, PawnGenerationContext.NonPlayer,
            tile: Map.Tile,
            forceGenerateNewPawn: true,
            allowDead: false,
            allowDowned: false,
            canGeneratePawnRelations: false,
            mustBeCapableOfViolence: false,
            allowFood: false,
            allowAddictions: false);
        Pawn p = PawnGenerator.GeneratePawn(req);
        if (p == null)
            return null;

        if (p.skills != null)
        {
            SkillRecord construction = p.skills.GetSkill(SkillDefOf.Construction);
            if (construction != null)
            {
                int targetLevel = isMasterCraftsman
                    ? ImperialCivicConstants.MasterCraftsmanConstructionLevel
                    : ImperialCivicConstants.MinEngineerConstructionLevel;
                if (construction.Level < targetLevel)
                    construction.Level = targetLevel;
                if (isMasterCraftsman)
                    construction.passion = Passion.Major;
            }
        }

        if (isMasterCraftsman && p.story != null)
            p.story.title = "master craftsman";

        GiveLuxuriousImperialBedroll(p, empire, preferDevilstrand: isMasterCraftsman);
        return p;
    }

    private static void GiveLuxuriousImperialBedroll(Pawn engineer, Faction empire, bool preferDevilstrand = false)
    {
        if (engineer?.inventory?.innerContainer == null || ThingDefOf.Bedroll == null)
            return;

        string stuffDefName = preferDevilstrand
            ? ImperialCivicLayoutPlanner.StuffDevilstrand
            : ImperialCivicRules.PickLuxuryBedrollStuffDefName(
                Rand.Range(0, ImperialCivicConstants.LuxuryBedrollStuffDefNames.Length));
        ThingDef stuff = DefDatabase<ThingDef>.GetNamedSilentFail(stuffDefName) ?? ThingDefOf.Cloth;
        if (stuff == null)
            return;

        Thing bedroll = ThingMaker.MakeThing(ThingDefOf.Bedroll, stuff);
        if (bedroll == null)
            return;

        if (empire != null)
            bedroll.SetFaction(empire);

        CompQuality compQuality = bedroll.TryGetComp<CompQuality>();
        if (compQuality != null)
        {
            QualityCategory q = Rand.Bool ? QualityCategory.Masterwork : QualityCategory.Excellent;
            compQuality.SetQuality(q, ArtGenerationContext.Outsider);
        }

        MinifiedThing minified = bedroll.MakeMinified();
        if (minified != null)
        {
            if (!engineer.inventory.innerContainer.TryAdd(minified))
                minified.Destroy(DestroyMode.Vanish);
        }
        else
        {
            bedroll.Destroy(DestroyMode.Vanish);
        }
    }

    public void RegisterDeployedBedroll(Building_Bed bed)
    {
        if (bed == null || bed.Destroyed)
            return;
        deployedBedrolls ??= new List<Building_Bed>();
        if (!deployedBedrolls.Contains(bed))
            deployedBedrolls.Add(bed);
    }

    public bool TryFindBedrollCampSpot(Pawn engineer, out IntVec3 cell, out Rot4 rot)
    {
        cell = IntVec3.Invalid;
        rot = Rot4.South;
        if (Map == null || engineer == null || ThingDefOf.Bedroll == null)
            return false;

        EnsureFootprintCache();
        IntVec2 bedSize = ThingDefOf.Bedroll.size;

        if (state != ImperialConstructionState.Disassembling)
        {
            // Build sets of Civic Center floor cells and cells reserved for walls/doors/furniture
            // so bedrolls sit cleanly on open interior walkways and never collide with construction.
            CollectCivicBedrollCells(out List<IntVec3> floorCells, out HashSet<IntVec3> floorSet, out HashSet<IntVec3> reservedSet);

            // Pass 1: Roofed open interior floor tiles of the Civic Center (warm & dry).
            if (TryFindBedrollSpotOnCivicFloor(engineer, floorCells, floorSet, reservedSet, bedSize, requireRoofed: true, out cell, out rot))
                return true;

            // Pass 2: Open interior floor tiles of the Civic Center (even before roofing completes).
            if (TryFindBedrollSpotOnCivicFloor(engineer, floorCells, floorSet, reservedSet, bedSize, requireRoofed: false, out cell, out rot))
                return true;
        }

        // Pass 3: Fallback outside the compound footprint if no open interior floor cells exist.
        int maxCells = GenRadial.NumCellsInRadius(30f);
        for (int i = 1; i < maxCells; i++)
        {
            IntVec3 c = Position + GenRadial.RadialPattern[i];
            if (!c.InBounds(Map) || c.Fogged(Map))
                continue;
            if (cachedFootprintSet != null && cachedFootprintSet.Contains(c))
                continue;

            Rot4 candidateRot = (i & 1) == 0 ? Rot4.South : Rot4.East;
            if (!IsValidBedrollPlacement(engineer, c, candidateRot, bedSize, allowInsideFootprint: false))
            {
                candidateRot = candidateRot == Rot4.South ? Rot4.East : Rot4.South;
                if (!IsValidBedrollPlacement(engineer, c, candidateRot, bedSize, allowInsideFootprint: false))
                    continue;
            }

            cell = c;
            rot = candidateRot;
            return true;
        }
        return false;
    }

    private void CollectCivicBedrollCells(
        out List<IntVec3> floorCells,
        out HashSet<IntVec3> floorSet,
        out HashSet<IntVec3> reservedSet)
    {
        floorCells = new List<IntVec3>();
        floorSet = new HashSet<IntVec3>();
        reservedSet = new HashSet<IntVec3>();
        if (steps == null || Map == null)
            return;

        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s == null)
                continue;

            if (s.phase == CivicBuildPhase.Floor)
            {
                IntVec3 c = StepCell(s);
                if (c.InBounds(Map) && floorSet.Add(c))
                    floorCells.Add(c);
            }
            else if (s.phase == CivicBuildPhase.Structure || s.phase == CivicBuildPhase.Furniture)
            {
                List<(int Dx, int Dz)> occ = ImperialCivicLayoutPlanner.GetOccupiedCells(s.ToBlueprintStep());
                for (int j = 0; j < occ.Count; j++)
                {
                    IntVec3 c = Position + new IntVec3(occ[j].Dx, 0, occ[j].Dz);
                    if (c.InBounds(Map))
                        reservedSet.Add(c);
                }
            }
        }
    }

    private bool TryFindBedrollSpotOnCivicFloor(
        Pawn engineer,
        List<IntVec3> floorCells,
        HashSet<IntVec3> floorSet,
        HashSet<IntVec3> reservedSet,
        IntVec2 bedSize,
        bool requireRoofed,
        out IntVec3 bestCell,
        out Rot4 bestRot)
    {
        bestCell = IntVec3.Invalid;
        bestRot = Rot4.South;
        if (floorCells.Count == 0)
            return false;

        int bestDistSq = int.MaxValue;
        for (int i = 0; i < floorCells.Count; i++)
        {
            IntVec3 c = floorCells[i];
            if (reservedSet.Contains(c))
                continue;
            if (requireRoofed && !c.Roofed(Map))
                continue;

            int distSq = (c - engineer.Position).LengthHorizontalSquared;
            if (distSq >= bestDistSq)
                continue;

            Rot4 candidateRot = (i & 1) == 0 ? Rot4.South : Rot4.East;
            bool ok = IsValidCivicFloorBedrollPlacement(engineer, c, candidateRot, bedSize, floorSet, reservedSet, requireRoofed);
            if (!ok)
            {
                candidateRot = candidateRot == Rot4.South ? Rot4.East : Rot4.South;
                ok = IsValidCivicFloorBedrollPlacement(engineer, c, candidateRot, bedSize, floorSet, reservedSet, requireRoofed);
            }

            if (ok)
            {
                bestDistSq = distSq;
                bestCell = c;
                bestRot = candidateRot;
            }
        }
        return bestCell.IsValid;
    }

    private bool IsValidCivicFloorBedrollPlacement(
        Pawn engineer,
        IntVec3 origin,
        Rot4 rot,
        IntVec2 bedSize,
        HashSet<IntVec3> floorSet,
        HashSet<IntVec3> reservedSet,
        bool requireRoofed)
    {
        CellRect rect = GenAdj.OccupiedRect(origin, rot, bedSize);
        foreach (IntVec3 c in rect)
        {
            if (!floorSet.Contains(c) || reservedSet.Contains(c))
                return false;
            if (requireRoofed && !c.Roofed(Map))
                return false;
        }
        return IsValidBedrollPlacement(engineer, origin, rot, bedSize, allowInsideFootprint: true);
    }

    private bool IsValidBedrollPlacement(
        Pawn engineer,
        IntVec3 origin,
        Rot4 rot,
        IntVec2 bedSize,
        bool allowInsideFootprint)
    {
        CellRect rect = GenAdj.OccupiedRect(origin, rot, bedSize);
        foreach (IntVec3 c in rect)
        {
            if (!c.InBounds(Map) || c.Fogged(Map) || !c.Standable(Map))
                return false;
            if (!allowInsideFootprint && cachedFootprintSet != null && cachedFootprintSet.Contains(c))
                return false;
            if (c.IsInPrisonCell(Map))
                return false;
            if (!allowInsideFootprint)
            {
                Room room = c.GetRoom(Map);
                if (room != null && !room.PsychologicallyOutdoors && room.Role == RoomRoleDefOf.Bedroom)
                    return false;
            }
            if (c.GetFirstBuilding(Map) != null ||
                c.GetFirstThing<Blueprint>(Map) != null ||
                c.GetFirstThing<Frame>(Map) != null ||
                c.ContainsStaticFire(Map))
            {
                return false;
            }
            if (!engineer.CanReserveAndReach(c, PathEndMode.OnCell, Danger.Some))
                return false;
        }
        return true;
    }

    public void RelocateOutdoorBedrollsToInventoryIfIndoorAvailable()
    {
        if (Map == null || deployedBedrolls == null || deployedBedrolls.Count == 0)
            return;

        EnsureFootprintCache();
        for (int i = deployedBedrolls.Count - 1; i >= 0; i--)
        {
            Building_Bed bed = deployedBedrolls[i];
            if (bed == null || bed.Destroyed || !bed.Spawned)
            {
                deployedBedrolls.RemoveAt(i);
                continue;
            }
            if (bed.AnyOccupants)
                continue;

            bool insideCivic = cachedFootprintSet != null && cachedFootprintSet.Contains(bed.Position);
            if (insideCivic)
                continue;

            Pawn receiver = FindEngineerWithoutInventoryBedroll();
            if (receiver == null)
                break;

            MinifiedThing minified = bed.MakeMinified();
            if (minified != null)
            {
                if (receiver.inventory.innerContainer.TryAdd(minified))
                {
                    deployedBedrolls.RemoveAt(i);
                }
                else
                {
                    minified.Destroy(DestroyMode.Vanish);
                }
            }
        }
    }

    public void PackOrCleanupDeployedBedrolls()
    {
        if (deployedBedrolls == null)
            return;

        for (int i = 0; i < deployedBedrolls.Count; i++)
        {
            Building_Bed bed = deployedBedrolls[i];
            if (bed == null || bed.Destroyed || !bed.Spawned)
                continue;

            Pawn receiver = FindEngineerWithoutInventoryBedroll();
            if (receiver != null)
            {
                MinifiedThing minified = bed.MakeMinified();
                if (minified != null)
                {
                    if (!receiver.inventory.innerContainer.TryAdd(minified))
                        minified.Destroy(DestroyMode.Vanish);
                    continue;
                }
            }

            bed.Destroy(DestroyMode.Vanish);
        }
        deployedBedrolls.Clear();
    }

    private Pawn FindEngineerWithoutInventoryBedroll()
    {
        if (assignedEngineers == null)
            return null;
        for (int i = 0; i < assignedEngineers.Count; i++)
        {
            Pawn p = assignedEngineers[i];
            if (p == null || p.Destroyed || p.Dead || p.Downed || !p.Spawned || p.Map != Map)
                continue;
            if (p.inventory?.innerContainer == null)
                continue;
            if (FindMinifiedBedrollInInventory(p) == null)
                return p;
        }
        return null;
    }

    public static MinifiedThing FindMinifiedBedrollInInventory(Pawn pawn)
    {
        ThingOwner<Thing> container = pawn?.inventory?.innerContainer;
        if (container == null)
            return null;
        for (int i = 0; i < container.Count; i++)
        {
            if (container[i] is MinifiedThing m && m.InnerThing is Building_Bed)
                return m;
        }
        return null;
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
        if (def != null && def == DevilstrandDef) return MissingDevilstrand;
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

    public CivicBuildPhase? GetActiveDisassemblyPhase()
    {
        CivicBuildPhase? highest = null;
        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s != null && !s.completed)
            {
                if (!highest.HasValue || s.phase > highest.Value)
                    highest = s.phase;
            }
        }
        return highest;
    }

    private bool IsSpawnedCivicStructure(Thing thing)
    {
        return thing != null && spawnedCivicStructures != null && spawnedCivicStructures.Contains(thing);
    }

    private Thing FindMatchingDisassemblyThing(CivicBuildStepState step, string targetDefName)
    {
        if (Map == null || step == null || string.IsNullOrEmpty(targetDefName))
            return null;

        IntVec3 center = StepCell(step);
        if (center.InBounds(Map))
        {
            List<Thing> things = center.GetThingList(Map);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t != null && t != this && !t.Destroyed && t.Spawned &&
                    t.def != null && t.def.defName == targetDefName &&
                    (!hasTrackedCivicStructures || IsSpawnedCivicStructure(t)))
                {
                    return t;
                }
            }
        }

        if (step.sizeX > 1 || step.sizeZ > 1)
        {
            List<(int Dx, int Dz)> occ = ImperialCivicLayoutPlanner.GetOccupiedCells(step.ToBlueprintStep());
            for (int i = 0; i < occ.Count; i++)
            {
                IntVec3 c = Position + new IntVec3(occ[i].Dx, 0, occ[i].Dz);
                if (!c.InBounds(Map))
                    continue;
                List<Thing> things = c.GetThingList(Map);
                for (int j = 0; j < things.Count; j++)
                {
                    Thing t = things[j];
                    if (t != null && t != this && !t.Destroyed && t.Spawned &&
                        t.def != null && t.def.defName == targetDefName &&
                        (!hasTrackedCivicStructures || IsSpawnedCivicStructure(t)))
                    {
                        return t;
                    }
                }
            }
        }

        return null;
    }

    private Thing FindDisassemblyTarget(CivicBuildStepState step)
    {
        if (Map == null || step == null || string.IsNullOrEmpty(step.defName))
            return null;

        Thing direct = FindMatchingDisassemblyThing(step, step.defName);
        if (direct != null)
            return direct;

        // If an expansion has not yet replaced a shared civic wall with its planned door,
        // reclaim the original wall so it is not left orphaned.
        if (step.phase == CivicBuildPhase.Structure &&
            step.defName == ImperialCivicLayoutPlanner.DefDoor)
        {
            return FindMatchingDisassemblyThing(step, ImperialCivicLayoutPlanner.DefWall);
        }

        return null;
    }

    private bool HasTargetToDisassemble(CivicBuildStepState step)
    {
        if (Map == null || step == null)
            return false;

        IntVec3 cell = StepCell(step);
        if (!cell.InBounds(Map))
            return false;

        switch (step.phase)
        {
            case CivicBuildPhase.Floor:
                TerrainDef terrain = cell.GetTerrain(Map);
                return terrain != null &&
                    terrain.defName == step.defName &&
                    Map.terrainGrid.CanRemoveTopLayerAt(cell);
            case CivicBuildPhase.Roof:
                return Map.roofGrid.RoofAt(cell) == RoofDefOf.RoofConstructed;
            default:
                return FindDisassemblyTarget(step) != null;
        }
    }

    private void ClearBuildRoofAreaOverFootprint()
    {
        if (Map == null)
            return;

        EnsureFootprintCache();
        if (cachedOutlineCells == null || cachedOutlineCells.Count == 0)
            return;

        Area_BuildRoof buildRoof = Map.areaManager?.BuildRoof;
        if (buildRoof != null)
        {
            for (int i = 0; i < cachedOutlineCells.Count; i++)
            {
                IntVec3 c = cachedOutlineCells[i];
                if (c.InBounds(Map) && buildRoof[c])
                    buildRoof[c] = false;
            }
        }
    }

    private bool ReopenAnyRemainingRoofSteps()
    {
        if (Map == null || steps == null)
            return false;

        ClearBuildRoofAreaOverFootprint();

        bool reopened = false;
        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s == null || s.phase != CivicBuildPhase.Roof)
                continue;
            IntVec3 c = StepCell(s);
            if (c.InBounds(Map) && Map.roofGrid.RoofAt(c) == RoofDefOf.RoofConstructed)
            {
                if (s.completed)
                {
                    s.completed = false;
                    s.workDone = 0f;
                    s.claimedBy = null;
                    s.claimExpireTick = 0;
                    reopened = true;
                }
            }
        }
        return reopened;
    }

    private void ClearAnyStrayConstructedRoofsNearWall(IntVec3 wallCell)
    {
        if (Map == null)
            return;

        EnsureFootprintCache();
        if (cachedOutlineCells == null)
            return;

        const int maxDistSq = 49; // 7-tile roof support radius
        for (int i = 0; i < cachedOutlineCells.Count; i++)
        {
            IntVec3 c = cachedOutlineCells[i];
            if (!c.InBounds(Map))
                continue;
            if ((c - wallCell).LengthHorizontalSquared > maxDistSq)
                continue;
            if (Map.roofGrid.RoofAt(c) == RoofDefOf.RoofConstructed)
            {
                Map.roofGrid.SetRoof(c, null);
            }
        }
    }

    public bool TryClaimNextDisassemblyStep(Pawn engineer, out int stepIndex)
    {
        stepIndex = -1;
        if (engineer == null || Map == null || state != ImperialConstructionState.Disassembling)
            return false;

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

        // Loop across descending phases in case all targets in the current phase were already removed.
        for (int phaseGuard = 0; phaseGuard < 6; phaseGuard++)
        {
            CivicBuildPhase? activePhaseOpt = GetActiveDisassemblyPhase();
            if (!activePhaseOpt.HasValue)
            {
                CompleteDisassembly();
                return false;
            }

            CivicBuildPhase activePhase = activePhaseOpt.Value;
            if (activePhase == CivicBuildPhase.Structure && ReopenAnyRemainingRoofSteps())
            {
                // A roof cell was still present (e.g. rebuilt by a colonist); remove all roofs before any walls.
                continue;
            }
            int bestIdx = -1;
            int bestDistSq = int.MaxValue;
            bool bestIsToxifier = false;
            bool remainingInPhase = false;

            for (int i = 0; i < steps.Count; i++)
            {
                CivicBuildStepState s = steps[i];
                if (s == null || s.completed || s.phase != activePhase)
                    continue;

                if (!HasTargetToDisassemble(s))
                {
                    s.completed = true;
                    s.workDone = s.workTotal;
                    s.claimedBy = null;
                    s.claimExpireTick = 0;
                    continue;
                }

                remainingInPhase = true;
                if (s.claimedBy != null && s.claimedBy != engineer)
                    continue;

                IntVec3 cell = StepCell(s);
                if (!cell.InBounds(Map))
                    continue;

                if (!engineer.CanReach(cell, PathEndMode.Touch, Danger.Some))
                {
                    if ((s.phase != CivicBuildPhase.Roof && s.phase != CivicBuildPhase.Structure) ||
                        !TryFindRoofApproachCell(engineer, cell, out _))
                    {
                        continue;
                    }
                }

                if (s.claimedBy == engineer)
                {
                    bestIdx = i;
                    break;
                }

                bool isToxifier = s.defName == ImperialCivicLayoutPlanner.DefToxifierGenerator;
                int distSq = (cell - engineer.Position).LengthHorizontalSquared;
                if (isToxifier && !bestIsToxifier)
                {
                    bestIsToxifier = true;
                    bestDistSq = distSq;
                    bestIdx = i;
                }
                else if (isToxifier == bestIsToxifier && distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestIdx = i;
                }
            }

            if (bestIdx >= 0)
            {
                steps[bestIdx].claimedBy = engineer;
                steps[bestIdx].claimExpireTick = now + ClaimDurationTicks;
                stepIndex = bestIdx;
                return true;
            }

            if (remainingInPhase)
                return false;
        }

        if (AreAllStepsCompleted())
            CompleteDisassembly();
        return false;
    }

    public bool DoDisassemblyStepWork(int stepIndex, Pawn worker, float workAmount)
    {
        if (state != ImperialConstructionState.Disassembling || Map == null)
            return true;

        CivicBuildStepState step = GetStep(stepIndex);
        if (step == null || step.completed)
            return true;

        if (!HasTargetToDisassemble(step))
        {
            CompleteDisassemblyStep(step);
            return true;
        }

        step.workDone += Mathf.Max(0.1f, workAmount);
        if (step.workDone >= step.workTotal)
        {
            CompleteDisassemblyStep(step);
            return true;
        }
        return false;
    }

    private void CompleteDisassemblyStep(CivicBuildStepState step)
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

        switch (step.phase)
        {
            case CivicBuildPhase.Floor:
            {
                TerrainDef terrain = cell.GetTerrain(Map);
                if (terrain != null &&
                    terrain.defName == step.defName &&
                    Map.terrainGrid.CanRemoveTopLayerAt(cell))
                {
                    Map.terrainGrid.RemoveTopLayer(cell, doLeavings: false);
                }
                break;
            }
            case CivicBuildPhase.Roof:
            {
                Area_BuildRoof buildRoof = Map.areaManager?.BuildRoof;
                if (buildRoof != null && buildRoof[cell])
                    buildRoof[cell] = false;
                if (Map.roofGrid.RoofAt(cell) == RoofDefOf.RoofConstructed)
                {
                    Map.roofGrid.SetRoof(cell, null);
                }
                break;
            }
            default:
            {
                if (step.phase == CivicBuildPhase.Structure)
                {
                    ClearBuildRoofAreaOverFootprint();
                    ClearAnyStrayConstructedRoofsNearWall(cell);
                }

                Thing target = FindDisassemblyTarget(step);
                if (target != null && !target.Destroyed)
                {
                    if (target is Building_Bookcase bookcase)
                    {
                        ReleaseNonCivicBooksFromBookcase(bookcase);
                    }
                    spawnedCivicStructures?.Remove(target);
                    target.Destroy(DestroyMode.Vanish);
                }
                break;
            }
        }

        if (AreAllStepsCompleted())
            CompleteDisassembly();
    }

    private void CompleteDisassembly()
    {
        if (Destroyed)
            return;

        Map map = Map;
        IntVec3 pos = Position;

        state = ImperialConstructionState.Cancelled;
        materialContainer?.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();
        PackOrCleanupDeployedBedrolls();

        if (map != null)
        {
            map.GetComponent<ImperialCivicReclamationMapComponent>()?.MarkDisassemblyComplete();

            Find.LetterStack.ReceiveLetter(
                "PoluxKeeper_ImperialCivic_LetterDisassembledTitle".Translate(),
                "PoluxKeeper_ImperialCivic_LetterDisassembledBody".Translate(),
                LetterDefOf.NeutralEvent,
                new LookTargets(pos, map));
        }

        Destroy(DestroyMode.Vanish);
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

        bool isMaster = IsMasterCraftsman(engineer);
        bool hasActiveMaster = HasActiveMasterCraftsman();

        int bestIdx = -1;
        int bestDistSq = int.MaxValue;
        bool bestIsMasterPriority = false;
        bool bestIsHeavyWork = false;

        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s == null || s.completed || s.phase != activePhase)
                continue;
            if (s.requiresMasterCraftsman && !isMaster && hasActiveMaster)
                continue;
            if (s.claimedBy != null && s.claimedBy != engineer)
                continue;

            IntVec3 cell = StepCell(s);
            if (!cell.InBounds(Map))
                continue;
            if (!engineer.CanReach(cell, PathEndMode.Touch, Danger.Some))
            {
                if (s.phase != CivicBuildPhase.Roof ||
                    !TryFindRoofApproachCell(engineer, cell, out _))
                {
                    continue;
                }
            }

            int distSq = (cell - engineer.Position).LengthHorizontalSquared;
            if (s.claimedBy == engineer)
            {
                bestIdx = i;
                break;
            }

            bool isPriority = isMaster && s.requiresMasterCraftsman;
            bool isHeavyWork = s.workTotal >= 20000f;
            if (isPriority && !bestIsMasterPriority)
            {
                bestIsMasterPriority = true;
                bestIsHeavyWork = isHeavyWork;
                bestDistSq = distSq;
                bestIdx = i;
            }
            else if (isPriority == bestIsMasterPriority)
            {
                if (isHeavyWork && !bestIsHeavyWork)
                {
                    bestIsHeavyWork = true;
                    bestDistSq = distSq;
                    bestIdx = i;
                }
                else if (isHeavyWork == bestIsHeavyWork && distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestIdx = i;
                }
            }
        }

        if (bestIdx < 0)
            return false;

        steps[bestIdx].claimedBy = engineer;
        steps[bestIdx].claimExpireTick = now + ClaimDurationTicks;
        stepIndex = bestIdx;
        return true;
    }

    public bool TryFindRoofApproachCell(Pawn engineer, IntVec3 roofCell, out IntVec3 approachCell)
    {
        approachCell = IntVec3.Invalid;
        if (Map == null || engineer == null)
            return false;

        int bestDistSq = int.MaxValue;
        for (int i = 0; i < GenAdj.AdjacentCells.Length; i++)
        {
            IntVec3 adj = roofCell + GenAdj.AdjacentCells[i];
            if (!adj.InBounds(Map) || !adj.Standable(Map))
                continue;
            if (!engineer.CanReach(adj, PathEndMode.OnCell, Danger.Some))
                continue;
            int distSq = (adj - engineer.Position).LengthHorizontalSquared;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                approachCell = adj;
            }
        }
        return approachCell.IsValid;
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
            if (DeliveredSteel > 0 ||
                DeliveredCloth > 0 ||
                DeliveredDevilstrand > 0 ||
                DeliveredWood > 0 ||
                DeliveredComponents > 0)
            {
                return true;
            }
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

    private List<IntVec3> GetActiveClearCells()
    {
        if (builtUpToTier <= 0 || steps == null || steps.Count == 0)
        {
            EnsureFootprintCache();
            return cachedOutlineCells;
        }

        var cells = new List<IntVec3>();
        var seen = new HashSet<IntVec3>();
        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s == null || s.completed)
                continue;
            List<(int Dx, int Dz)> occ = ImperialCivicLayoutPlanner.GetOccupiedCells(s.ToBlueprintStep());
            for (int j = 0; j < occ.Count; j++)
            {
                IntVec3 c = Position + new IntVec3(occ[j].Dx, 0, occ[j].Dz);
                if (c.InBounds(Map) && seen.Add(c))
                    cells.Add(c);
            }
        }
        return cells;
    }

    private static readonly List<string> NoPendingClearSteps = new List<string>();

    private Dictionary<IntVec3, List<string>> PendingClearStepDefs()
    {
        var pending = new Dictionary<IntVec3, List<string>>();
        if (steps == null)
            return pending;

        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState step = steps[i];
            if (step == null || step.completed || string.IsNullOrEmpty(step.defName))
                continue;

            List<(int Dx, int Dz)> occupied = ImperialCivicLayoutPlanner.GetOccupiedCells(step.ToBlueprintStep());
            for (int j = 0; j < occupied.Count; j++)
            {
                IntVec3 cell = Position + new IntVec3(occupied[j].Dx, 0, occupied[j].Dz);
                if (!pending.TryGetValue(cell, out List<string> defs))
                {
                    defs = new List<string>(2);
                    pending[cell] = defs;
                }
                defs.Add(step.defName);
            }
        }

        return pending;
    }

    private CivicSiteClearOrder ClassifyClearance(Thing thing, IReadOnlyList<string> pendingSteps)
    {
        if (thing is Plant)
            return CivicSiteClearOrder.CutPlant;

        if (thing.def.category == ThingCategory.Item && !IsTrackedImperialSupply(thing))
            return thing.def.EverHaulable ? CivicSiteClearOrder.Haul : CivicSiteClearOrder.BlockedItem;

        if (thing is not Building && thing is not Blueprint && thing is not Frame)
            return CivicSiteClearOrder.None;

        if (thing is Building && ImperialCivicConstructionUtility.IsIgnoredPlacementBuilding(thing))
            return CivicSiteClearOrder.None;

        if (builtUpToTier > 0 &&
            thing is Building_Bed bed &&
            deployedBedrolls != null &&
            deployedBedrolls.Contains(bed))
        {
            return CivicSiteClearOrder.None;
        }

        string existingDef = ClearanceDefName(thing);
        bool mineable = ClearanceIsMineable(thing);
        if (!ImperialCivicRules.BuildingDefBlocksSiteClear(
                existingDef, mineable, builtUpToTier > 0, pendingSteps))
        {
            return CivicSiteClearOrder.None;
        }

        if (mineable && thing is not Blueprint && thing is not Frame)
            return CivicSiteClearOrder.Mine;
        if (thing is Blueprint)
            return CivicSiteClearOrder.CancelBlueprint;
        if (thing.def.Minifiable)
            return CivicSiteClearOrder.Uninstall;
        if (thing.def.building != null && !thing.def.building.IsDeconstructible)
            return CivicSiteClearOrder.BlockedStructure;

        return CivicSiteClearOrder.Deconstruct;
    }

    private static string ClearanceDefName(Thing thing)
    {
        if (thing.def?.entityDefToBuild != null && (thing is Blueprint || thing is Frame))
            return thing.def.entityDefToBuild.defName;
        return thing.def?.defName ?? string.Empty;
    }

    private static bool ClearanceIsMineable(Thing thing)
    {
        if (thing is Blueprint || thing is Frame)
        {
            ThingDef built = thing.def?.entityDefToBuild as ThingDef;
            return built != null && built.mineable;
        }
        return thing.def != null && thing.def.mineable;
    }

    private void ScanSiteClearance(bool issueOrders, out int plants, out int items, out int structures)
    {
        plants = 0;
        items = 0;
        structures = 0;
        if (!Spawned || Destroyed || Map == null)
            return;

        List<IntVec3> cellsToCheck = GetActiveClearCells();
        if (cellsToCheck == null)
            return;

        Dictionary<IntVec3, List<string>> pendingByCell = PendingClearStepDefs();
        var counted = new HashSet<Thing>();
        List<Thing> blueprintsToCancel = null;
        for (int i = 0; i < cellsToCheck.Count; i++)
        {
            IntVec3 cell = cellsToCheck[i];
            if (!cell.InBounds(Map))
                continue;

            if (!pendingByCell.TryGetValue(cell, out List<string> pendingSteps))
                pendingSteps = NoPendingClearSteps;

            List<Thing> things = cell.GetThingList(Map);
            for (int j = 0; j < things.Count; j++)
            {
                Thing thing = things[j];
                if (thing == null || thing == this || thing.Destroyed || !thing.Spawned || !counted.Add(thing))
                    continue;

                CivicSiteClearOrder order = ClassifyClearance(thing, pendingSteps);
                switch (order)
                {
                    case CivicSiteClearOrder.CutPlant:
                        plants++;
                        break;
                    case CivicSiteClearOrder.Haul:
                    case CivicSiteClearOrder.BlockedItem:
                        items++;
                        break;
                    case CivicSiteClearOrder.Deconstruct:
                    case CivicSiteClearOrder.Uninstall:
                    case CivicSiteClearOrder.Mine:
                    case CivicSiteClearOrder.CancelBlueprint:
                    case CivicSiteClearOrder.BlockedStructure:
                        structures++;
                        break;
                    default:
                        continue;
                }

                if (!issueOrders)
                    continue;

                if (order == CivicSiteClearOrder.CancelBlueprint)
                {
                    blueprintsToCancel ??= new List<Thing>();
                    blueprintsToCancel.Add(thing);
                }
                else
                {
                    ApplyClearOrder(thing, cell, order);
                }
            }
        }

        if (blueprintsToCancel == null)
            return;

        for (int i = 0; i < blueprintsToCancel.Count; i++)
        {
            Thing blueprint = blueprintsToCancel[i];
            if (blueprint != null && !blueprint.Destroyed)
                blueprint.Destroy(DestroyMode.Cancel);
        }
    }

    public void CountSiteObstructions(out int plants, out int items, out int structures)
    {
        ScanSiteClearance(issueOrders: false, out plants, out items, out structures);
    }

    private void IssueSiteClearOrders()
    {
        ScanSiteClearance(issueOrders: true, out _, out _, out _);
    }

    private void ApplyClearOrder(Thing thing, IntVec3 cell, CivicSiteClearOrder order)
    {
        if (order == CivicSiteClearOrder.CancelBlueprint)
        {
            if (!thing.Destroyed)
                thing.Destroy(DestroyMode.Cancel);
            return;
        }

        DesignationDef designation = ClearOrderDesignation(order);
        if (designation == null || Map?.designationManager == null)
            return;

        if (Faction.OfPlayer != null && thing.IsForbidden(Faction.OfPlayer))
            thing.SetForbidden(false, false);

        DesignationManager designations = Map.designationManager;
        if (order == CivicSiteClearOrder.Mine)
        {
            if (designations.DesignationAt(cell, designation) == null)
                designations.AddDesignation(new Designation(cell, designation));
            return;
        }

        if (designations.DesignationOn(thing, designation) == null)
            designations.AddDesignation(new Designation(thing, designation));
    }

    private static DesignationDef ClearOrderDesignation(CivicSiteClearOrder order)
    {
        switch (order)
        {
            case CivicSiteClearOrder.CutPlant:
                return DesignationDefOf.CutPlant;
            case CivicSiteClearOrder.Haul:
                return DesignationDefOf.Haul;
            case CivicSiteClearOrder.Deconstruct:
                return DesignationDefOf.Deconstruct;
            case CivicSiteClearOrder.Uninstall:
                return DesignationDefOf.Uninstall;
            case CivicSiteClearOrder.Mine:
                return DesignationDefOf.Mine;
            default:
                return null;
        }
    }

    public bool IsSiteClear()
    {
        CountSiteObstructions(out int plants, out int items, out int structures);
        return ImperialCivicRules.IsSiteClearForImperialArrival(plants, items, structures);
    }

    public IEnumerable<Plant> GetPlantsBlockingFootprint()
    {
        if (!Spawned || Destroyed || Map == null || state != ImperialConstructionState.AwaitingSiteClear)
            yield break;

        List<IntVec3> cellsToCheck = GetActiveClearCells();
        if (cellsToCheck == null)
            yield break;

        for (int i = 0; i < cellsToCheck.Count; i++)
        {
            IntVec3 c = cellsToCheck[i];
            if (!c.InBounds(Map))
                continue;
            List<Thing> things = c.GetThingList(Map);
            for (int j = 0; j < things.Count; j++)
            {
                if (things[j] is Plant plant && !plant.Destroyed && plant.Spawned)
                    yield return plant;
            }
        }
    }

    public IEnumerable<Thing> GetItemsBlockingFootprint()
    {
        if (!Spawned || Destroyed || Map == null ||
            state == ImperialConstructionState.Commissioned ||
            state == ImperialConstructionState.Cancelled ||
            state == ImperialConstructionState.Disassembling)
        {
            yield break;
        }

        List<IntVec3> cellsToCheck = GetActiveClearCells();
        if (cellsToCheck == null)
            yield break;

        for (int i = 0; i < cellsToCheck.Count; i++)
        {
            IntVec3 c = cellsToCheck[i];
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

    private Thing FindBlockingBuildingForStep(CivicBuildStepState step)
    {
        if (Map == null || step == null ||
            step.phase == CivicBuildPhase.Floor ||
            step.phase == CivicBuildPhase.Roof)
        {
            return null;
        }

        List<(int Dx, int Dz)> relCells = ImperialCivicLayoutPlanner.GetOccupiedCells(step.ToBlueprintStep());
        for (int i = 0; i < relCells.Count; i++)
        {
            IntVec3 c = Position + new IntVec3(relCells[i].Dx, 0, relCells[i].Dz);
            if (!c.InBounds(Map))
                continue;

            List<Thing> things = c.GetThingList(Map);
            for (int j = 0; j < things.Count; j++)
            {
                Thing t = things[j];
                if (t == null || t == this || t.Destroyed || !t.Spawned || t is not Building)
                    continue;
                if (ImperialCivicConstructionUtility.IsIgnoredPlacementBuilding(t))
                    continue;
                if (builtUpToTier > 0 &&
                    t is Building_Bed bed &&
                    deployedBedrolls != null &&
                    deployedBedrolls.Contains(bed))
                {
                    continue;
                }
                if (IsSpawnedCivicStructure(t))
                    continue;
                if (ImperialCivicRules.StepRequiresClearingExisting(
                        step.defName,
                        t.def?.defName ?? string.Empty,
                        t.def?.mineable == true,
                        builtUpToTier > 0))
                {
                    return t;
                }
            }
        }

        return null;
    }

    private void ReleaseNonCivicBooksFromBookcase(Building_Bookcase bookcase)
    {
        ThingOwner held = bookcase?.GetDirectlyHeldThings();
        if (held == null || Map == null)
            return;

        for (int i = held.Count - 1; i >= 0; i--)
        {
            Thing item = held[i];
            if (item == null || item.Destroyed)
                continue;

            if (item.def?.defName == ImperialCivicLayoutPlanner.DefNovel)
            {
                held.Remove(item);
                item.Destroy(DestroyMode.Vanish);
                continue;
            }

            if (!held.TryDrop(item, bookcase.Position, Map, ThingPlaceMode.Near, out _))
            {
                held.Remove(item);
                GenPlace.TryPlaceThing(item, bookcase.Position, Map, ThingPlaceMode.Near);
            }
        }
    }

    private void CompleteStep(CivicBuildStepState step, Pawn worker)
    {
        if (Map == null)
            return;

        IntVec3 cell = StepCell(step);
        if (!cell.InBounds(Map))
            return;

        Thing blocker = FindBlockingBuildingForStep(step);
        if (blocker != null)
        {
            step.claimedBy = null;
            step.claimExpireTick = 0;
            statusDetail = $"Blocked by {blocker.LabelCap} at {blocker.Position}";
            return;
        }

        step.completed = true;
        step.workDone = step.workTotal;
        step.claimedBy = null;
        step.claimExpireTick = 0;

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

                    Rot4 rot = new Rot4(step.rotationByte);
                    IntVec3 spawnCell = cell;
                    if (def.building != null && def.building.isAttachment &&
                        !TryResolveAttachmentCell(cell, rot, out spawnCell))
                    {
                        // Spawning it anyway makes PowerConnectionMaker null-ref on the
                        // missing wall and Map.MapUpdate dies every frame (black map).
                        built.Destroy(DestroyMode.Cancel);
                        Log.Warning(
                            "[PoluxKeeper] Skipped " + def.defName + " at " + cell +
                            ": nothing there can hold a wall attachment.");
                    }
                    else
                    {
                        GenSpawn.Spawn(built, spawnCell, Map, rot, WipeMode.Vanish);
                        spawnedCivicStructures ??= new List<Thing>();
                        spawnedCivicStructures.Add(built);
                        hasTrackedCivicStructures = true;
                    }

                    if (built is Building_Bookcase bookcase)
                    {
                        StockBookcaseWithNovels(bookcase);
                    }
                }
                break;
            }
        }

        if (AreAllStepsCompleted())
            CompleteCompound();
    }

    private bool TryResolveAttachmentCell(IntVec3 preferred, Rot4 rot, out IntVec3 cell)
    {
        foreach ((int x, int z) in ImperialCivicRules.AttachmentSpawnCandidates(
                     preferred.x, preferred.z, rot.AsInt))
        {
            IntVec3 candidate = new IntVec3(x, 0, z);
            if (WallAttachmentSupported(candidate, rot))
            {
                cell = candidate;
                return true;
            }
        }

        cell = preferred;
        return false;
    }

    private bool WallAttachmentSupported(IntVec3 cell, Rot4 rot)
    {
        if (Map == null || !cell.InBounds(Map) || !cell.Standable(Map))
            return false;

        List<Thing> things = cell.GetThingList(Map);
        for (int i = 0; i < things.Count; i++)
        {
            Thing thing = things[i];
            if (thing?.def?.building == null)
                continue;
            if (thing.def.building.isAttachment || thing.def.IsEdifice())
                return false;
        }

        return GenConstruct.GetWallAttachedTo(cell, rot, Map) != null;
    }

    private static void StockBookcaseWithNovels(Building_Bookcase bookcase)
    {
        if (bookcase == null || bookcase.Destroyed)
            return;

        ThingDef novelDef = DefDatabase<ThingDef>.GetNamedSilentFail(ImperialCivicLayoutPlanner.DefNovel);
        if (novelDef == null)
            return;

        ThingOwner held = bookcase.GetDirectlyHeldThings();
        if (held == null)
            return;

        int target = bookcase.MaximumBooks;
        int guard = 0;
        while (bookcase.HeldBooks.Count < target && guard++ < target * 2)
        {
            Book book = BookUtility.MakeBook(novelDef, ArtGenerationContext.Outsider, QualityGenerator.Gift);
            if (book == null)
                break;
            if (!held.TryAdd(book))
            {
                book.Destroy(DestroyMode.Vanish);
                break;
            }
        }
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

        builtUpToTier = Mathf.Max(builtUpToTier, activeTargetTier);
        state = ImperialConstructionState.Commissioned;
        materialContainer.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();
        PackOrCleanupDeployedBedrolls();

        map.GetComponent<ImperialCivicReclamationMapComponent>()
            ?.RecordCompound(pos, originRotation, colonistCount, builtUpToTier);

        if (builtUpToTier >= ImperialCivicConstants.MaxTier)
        {
            Find.LetterStack.ReceiveLetter(
                "PoluxKeeper_ImperialCivic_LetterCompleteTitle".Translate(),
                "PoluxKeeper_ImperialCivic_LetterCompleteBody".Translate(),
                LetterDefOf.PositiveEvent,
                new LookTargets(pos, map));

            Destroy(DestroyMode.Vanish);
        }
        else
        {
            CivicTier completedTier = (CivicTier)builtUpToTier;
            CivicTier nextTier = ImperialCivicRules.GetNextTier(completedTier);
            int nextThreshold = ImperialLogisticsWorldComponent.GetCivicThresholdForMap(map, nextTier);

            Find.LetterStack.ReceiveLetter(
                "PoluxKeeper_ImperialCivic_LetterTierCompleteTitle".Translate(
                    builtUpToTier, ImperialCivicConstructionUtility.TierLabel(completedTier)),
                "PoluxKeeper_ImperialCivic_LetterTierCompleteBody".Translate(
                    builtUpToTier,
                    ImperialCivicConstructionUtility.TierLabel(completedTier),
                    (int)nextTier,
                    ImperialCivicConstructionUtility.TierLabel(nextTier),
                    nextThreshold.ToString("N0")),
                LetterDefOf.PositiveEvent,
                new LookTargets(pos, map));
        }
    }

    public void CancelAndRefundCharter()
    {
        if (Destroyed)
            return;

        Map map = Map;
        IntVec3 pos = Position;

        if (map != null)
        {
            ThingDef charterDef = ImperialLogisticsUtility.CivicCharterDef;
            if (charterDef != null)
            {
                Thing refunded = ThingMaker.MakeThing(charterDef);
                bool placed = GenPlace.TryPlaceThing(refunded, pos, map, ThingPlaceMode.Near);
                if (!placed)
                {
                    placed = GenPlace.TryPlaceThing(
                        refunded,
                        pos,
                        map,
                        ThingPlaceMode.Near,
                        extraValidator: c => !IsInsideCompoundFootprint(c));
                }
                if (!placed)
                {
                    refunded.Destroy(DestroyMode.Vanish);
                    Messages.Message(
                        "Cannot cancel site: no valid cell available to place the refunded charter.",
                        new TargetInfo(pos, map),
                        MessageTypeDefOf.RejectInput,
                        historical: false);
                    return;
                }
            }
        }

        state = ImperialConstructionState.Cancelled;
        materialContainer.ClearAndDestroyContents(DestroyMode.Vanish);
        CleanupUnusedImperialSupplies();
        PackOrCleanupDeployedBedrolls();
        map?.GetComponent<ImperialCivicReclamationMapComponent>()?.ClearCompoundRecord();

        if (map != null)
        {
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
            PackOrCleanupDeployedBedrolls();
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
        if (masterCraftsman != null && masterCraftsman.Destroyed)
            masterCraftsman = null;
        deployedBedrolls?.RemoveAll(b => b == null || b.Destroyed);
        spawnedCivicStructures?.RemoveAll(t => t == null || t.Destroyed);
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

    private bool IsMasterCraftsman(Pawn pawn)
    {
        if (pawn == null)
            return false;
        if (pawn == masterCraftsman)
            return true;
        return (pawn.skills?.GetSkill(SkillDefOf.Construction)?.Level ?? 0)
            >= ImperialCivicConstants.MasterCraftsmanConstructionLevel;
    }

    private int CountActiveMasterCraftsmen()
    {
        int count = 0;
        var seen = new HashSet<Pawn>();
        if (masterCraftsman != null &&
            !masterCraftsman.Destroyed &&
            masterCraftsman.Spawned &&
            masterCraftsman.Map == Map &&
            !masterCraftsman.Dead &&
            !masterCraftsman.Downed &&
            seen.Add(masterCraftsman))
        {
            count++;
        }

        for (int i = 0; i < assignedEngineers.Count; i++)
        {
            Pawn p = assignedEngineers[i];
            if (p != null && !p.Destroyed && p.Spawned && p.Map == Map && !p.Dead && !p.Downed &&
                IsMasterCraftsman(p) && seen.Add(p))
            {
                count++;
            }
        }
        return count;
    }

    private bool HasActiveMasterCraftsman()
    {
        return CountActiveMasterCraftsmen() > 0;
    }

    private bool HasPendingMasterCraftsmanSteps()
    {
        if (steps == null)
            return false;
        for (int i = 0; i < steps.Count; i++)
        {
            CivicBuildStepState s = steps[i];
            if (s != null && !s.completed && s.requiresMasterCraftsman)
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

        if (state == ImperialConstructionState.Disassembling)
        {
            CivicBuildPhase? disPhase = GetActiveDisassemblyPhase();
            if (disPhase.HasValue)
            {
                sb.AppendLine("PoluxKeeper_ImperialCivic_DisassemblyPhase".Translate(disPhase.Value.ToString()));
            }

            float disTotal = 0f;
            float disDone = 0f;
            for (int i = 0; i < steps.Count; i++)
            {
                CivicBuildStepState s = steps[i];
                if (s == null)
                    continue;
                disTotal += s.workTotal;
                disDone += s.completed ? s.workTotal : s.workDone;
            }
            int disPct = disTotal > 0f
                ? Mathf.Clamp(Mathf.RoundToInt(100f * disDone / disTotal), 0, 100)
                : 0;
            sb.AppendLine("PoluxKeeper_ImperialCivic_DisassemblyProgress".Translate(disPct));
            if (!string.IsNullOrEmpty(statusDetail))
                sb.AppendLine(statusDetail);
            return sb.ToString().TrimEnd();
        }

        if (state == ImperialConstructionState.Commissioned && builtUpToTier < ImperialCivicConstants.MaxTier)
        {
            CivicTier nextTier = ImperialCivicRules.GetNextTier((CivicTier)builtUpToTier);
            int nextThreshold = Map != null
                ? ImperialLogisticsWorldComponent.GetCivicThresholdForMap(Map, nextTier)
                : 0;
            sb.AppendLine("PoluxKeeper_ImperialCivic_SiteTierComplete".Translate(
                builtUpToTier, ImperialCivicConstants.MaxTier));
            sb.AppendLine("PoluxKeeper_ImperialCivic_SiteNextTier".Translate(
                (int)nextTier,
                ImperialCivicConstructionUtility.TierLabel(nextTier),
                nextThreshold.ToString("N0")));
            return sb.ToString().TrimEnd();
        }

        sb.AppendLine("PoluxKeeper_ImperialCivic_SiteActiveTier".Translate(
            activeTargetTier,
            ImperialCivicConstants.MaxTier,
            ImperialCivicConstructionUtility.TierLabel((CivicTier)activeTargetTier)));

        if (state == ImperialConstructionState.AwaitingSiteClear)
        {
            sb.AppendLine("PoluxKeeper_ImperialCivic_SiteClearRequired".Translate());
            CountSiteObstructions(out int plants, out int items, out int structures);
            var parts = new List<string>(3);
            if (plants > 0)
                parts.Add("PoluxKeeper_ImperialCivic_SiteClearPlants".Translate(plants).ToString());
            if (items > 0)
                parts.Add("PoluxKeeper_ImperialCivic_SiteClearItems".Translate(items).ToString());
            if (structures > 0)
                parts.Add("PoluxKeeper_ImperialCivic_SiteClearStructures".Translate(structures).ToString());
            if (parts.Count > 0)
                sb.AppendLine("PoluxKeeper_ImperialCivic_SiteClearRemaining".Translate(string.Join(", ", parts)));
            if (!string.IsNullOrEmpty(statusDetail))
                sb.AppendLine(statusDetail);
            return sb.ToString().TrimEnd();
        }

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
            DeliveredDevilstrand, requiredDevilstrand,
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
                    if (Map.GetComponent<ImperialCivicReclamationMapComponent>()?.ReclamationStatus == CivicReclamationStatus.Disassembling)
                    {
                        state = ImperialConstructionState.Disassembling;
                    }
                    else
                    {
                        state = !HasConstructionStarted && !IsSiteClear()
                            ? ImperialConstructionState.AwaitingSiteClear
                            : ImperialConstructionState.AwaitingSupplies;
                    }
                    nextActionTick = Find.TickManager.TicksGame + 60;
                }
            };
        }

        if (DebugSettings.godMode &&
            state == ImperialConstructionState.Commissioned &&
            builtUpToTier < ImperialCivicConstants.MaxTier)
        {
            yield return new Command_Action
            {
                defaultLabel = "PoluxKeeper_ImperialCivic_ExpandAllGizmo".Translate(),
                defaultDesc = "PoluxKeeper_ImperialCivic_ExpandAllGizmoDesc".Translate(),
                icon = TexCommand.Install,
                action = () => BeginTierExpansion(CivicTier.MovieRoom)
            };
        }

        if (builtUpToTier == 0 && state != ImperialConstructionState.Disassembling)
        {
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
        doneTransition.AddPreAction(new TransitionAction_Custom(() => site?.PackOrCleanupDeployedBedrolls()));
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
        if (site == null || site.Destroyed || !site.Spawned)
            return null;

        if (site.State != ImperialConstructionState.UnderConstruction &&
            site.State != ImperialConstructionState.Disassembling)
        {
            return null;
        }

        if (pawn.Map.skyManager != null &&
            !ImperialCivicRules.IsDaylightForWork(pawn.Map.skyManager.CurSkyGlow))
        {
            return null;
        }

        if (site.State == ImperialConstructionState.Disassembling)
        {
            JobDef disassembleDef = ImperialLogisticsUtility.CivicDisassembleStepJobDef;
            if (disassembleDef == null)
                return null;

            if (!site.TryClaimNextDisassemblyStep(pawn, out int disStepIndex))
                return null;

            CivicBuildStepState disStep = site.GetStep(disStepIndex);
            if (disStep == null)
                return null;

            IntVec3 disCell = site.StepCell(disStep);
            LocalTargetInfo disApproach = LocalTargetInfo.Invalid;
            if ((disStep.phase == CivicBuildPhase.Roof || disStep.phase == CivicBuildPhase.Structure) &&
                !pawn.CanReach(disCell, PathEndMode.Touch, Danger.Some) &&
                site.TryFindRoofApproachCell(pawn, disCell, out IntVec3 disApproachCell))
            {
                disApproach = disApproachCell;
            }
            Job disJob = JobMaker.MakeJob(disassembleDef, site, disCell, disApproach);
            disJob.count = disStepIndex;
            return disJob;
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
        LocalTargetInfo approachTarget = LocalTargetInfo.Invalid;
        if (step.phase == CivicBuildPhase.Roof &&
            !pawn.CanReach(cell, PathEndMode.Touch, Danger.Some) &&
            site.TryFindRoofApproachCell(pawn, cell, out IntVec3 approachCell))
        {
            approachTarget = approachCell;
        }
        Job buildJob = JobMaker.MakeJob(buildStepDef, site, cell, approachTarget);
        buildJob.count = stepIndex;
        return buildJob;
    }
}

public sealed class JobGiver_ImperialCivicGetFood : ThinkNode_JobGiver
{
    protected override Job TryGiveJob(Pawn pawn)
    {
        if (pawn?.Map == null || pawn.needs?.food == null)
            return null;

        Need_Food food = pawn.needs.food;
        float skyGlow = pawn.Map.skyManager?.CurSkyGlow ?? 1f;
        if (!ImperialCivicRules.ShouldEngineerEat(
                skyGlow, food.CurLevelPercentage, pawn.RaceProps.FoodLevelPercentageWantEat))
        {
            return null;
        }

        bool desperate = food.CurCategory == HungerCategory.Starving;
        Hediff malnutrition = pawn.health?.hediffSet?.GetFirstHediffOfDef(HediffDefOf.Malnutrition);
        bool allowCorpse = malnutrition != null && malnutrition.Severity > 0.4f;

        Thing foodSource = null;
        ThingDef foodDef = null;
        bool found = FoodUtility.TryFindBestFoodSourceFor(
            pawn, pawn, desperate, out foodSource, out foodDef,
            canRefillDispenser: false,
            canUseInventory: true,
            canUsePackAnimalInventory: false,
            allowForbidden: false,
            allowCorpse: allowCorpse,
            allowSociallyImproper: false,
            allowHarvest: false,
            forceScanWholeMap: true);

        if (!found || foodSource == null || foodDef == null)
        {
            // Fallback for colonies that rely exclusively on a player Nutrient Paste Dispenser.
            Building_NutrientPasteDispenser dispenser = FindReachableColonyDispenser(pawn);
            if (dispenser == null)
                return null;
            foodSource = dispenser;
            foodDef = dispenser.DispensableDef;
        }

        if (foodSource is Pawn || foodSource is Plant)
            return null;

        if (!Toils_Ingest.TryFindChairOrSpot(pawn, foodSource, out _))
            return null;

        float nutrition = FoodUtility.GetNutrition(pawn, foodSource, foodDef);
        if (nutrition <= 0f)
            return null;

        Job job = JobMaker.MakeJob(JobDefOf.Ingest, foodSource);
        job.count = FoodUtility.WillIngestStackCountOf(pawn, foodDef, nutrition);
        return job;
    }

    private static Building_NutrientPasteDispenser FindReachableColonyDispenser(Pawn pawn)
    {
        if (pawn?.Map == null || ThingDefOf.MealNutrientPaste == null)
            return null;
        if (!pawn.WillEat(ThingDefOf.MealNutrientPaste, pawn, careIfNotAcceptableForTitle: true))
            return null;

        List<Thing> dispensers = pawn.Map.listerThings.ThingsInGroup(ThingRequestGroup.FoodDispenser);
        Building_NutrientPasteDispenser best = null;
        int bestDistSq = int.MaxValue;
        for (int i = 0; i < dispensers.Count; i++)
        {
            if (dispensers[i] is not Building_NutrientPasteDispenser disp)
                continue;
            if (!disp.Spawned || disp.Destroyed || disp.Faction != Faction.OfPlayer)
                continue;
            if (!disp.CanDispenseNow || disp.IsForbidden(Faction.OfPlayer))
                continue;
            if (!disp.InteractionCell.Standable(pawn.Map) || !disp.IsSociallyProper(pawn))
                continue;
            if (!pawn.CanReach(disp.InteractionCell, PathEndMode.OnCell, Danger.Some))
                continue;

            int distSq = (disp.Position - pawn.Position).LengthHorizontalSquared;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                best = disp;
            }
        }
        return best;
    }
}

public sealed class JobGiver_ImperialCivicSleep : ThinkNode_JobGiver
{
    protected override Job TryGiveJob(Pawn pawn)
    {
        if (pawn?.Map == null || pawn.needs?.rest == null)
            return null;
        if (Find.TickManager.TicksGame < pawn.mindState.canSleepTick)
            return null;
        if (!RestUtility.CanFallAsleep(pawn) || RestUtility.DisturbancePreventsLyingDown(pawn))
            return null;

        float skyGlow = pawn.Map.skyManager?.CurSkyGlow ?? 1f;
        if (!ImperialCivicRules.ShouldEngineerSleep(skyGlow, pawn.needs.rest.CurLevel))
            return null;

        var site = pawn.mindState?.duty?.focus.Thing as Building_ImperialCivicSite;
        site?.RelocateOutdoorBedrollsToInventoryIfIndoorAvailable();

        // 1. Sleep in an already-deployed Imperial bedroll if available.
        Building_Bed existingBed = RestUtility.FindBedFor(pawn);
        if (existingBed != null)
            return JobMaker.MakeJob(JobDefOf.LayDown, existingBed);

        // 2. Otherwise, unroll the luxurious bedroll from inventory on the Civic Center tiles.
        MinifiedThing invBedroll = Building_ImperialCivicSite.FindMinifiedBedrollInInventory(pawn);
        JobDef deployDef = ImperialLogisticsUtility.CivicDeployBedrollJobDef;
        if (site != null && invBedroll != null && deployDef != null &&
            site.TryFindBedrollCampSpot(pawn, out IntVec3 campCell, out Rot4 campRot))
        {
            Job deployJob = JobMaker.MakeJob(deployDef, campCell, site);
            deployJob.count = campRot.AsInt;
            return deployJob;
        }

        // 3. Fallback: sleep on the ground near current position if bedroll was lost.
        if (CellFinder.TryRandomClosewalkCellNear(
                pawn.Position, pawn.Map, 6, out IntVec3 spot,
                c => !c.IsForbidden(pawn) && !c.GetTerrain(pawn.Map).avoidWander && pawn.CanReserve(c)))
        {
            return JobMaker.MakeJob(JobDefOf.LayDown, spot);
        }

        return null;
    }
}

public sealed class JobGiver_ImperialCivicRelax : ThinkNode_JobGiver
{
    private const int RelaxExpiryTicks = 1200;
    private static JobDef socialRelaxJobDef;

    protected override Job TryGiveJob(Pawn pawn)
    {
        if (pawn?.Map == null)
            return null;

        JobDef relaxDef = socialRelaxJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail("SocialRelax");
        if (relaxDef == null)
            return null;

        float skyGlow = pawn.Map.skyManager?.CurSkyGlow ?? 1f;
        if (ImperialCivicRules.IsDaylightForWork(skyGlow))
            return null;

        List<CompGatherSpot> spots = pawn.Map.gatherSpotLister?.activeSpots;
        if (spots == null || spots.Count == 0)
            return null;

        Thing bestSpot = null;
        Thing bestChair = null;
        int bestDistSq = int.MaxValue;

        for (int i = 0; i < spots.Count; i++)
        {
            Thing parent = spots[i]?.parent;
            if (parent == null || parent.Destroyed || !parent.Spawned)
                continue;
            if (parent.Fogged() || parent.HostileTo(pawn) || parent.IsForbidden(Faction.OfPlayer))
                continue;
            if (!parent.IsSociallyProper(pawn) || !parent.IsPoliticallyProper(pawn))
                continue;
            if (!pawn.CanReach(parent, PathEndMode.Touch, Danger.None))
                continue;

            Thing chair = FindChairForGatherSpot(parent, pawn);
            if (chair == null)
                continue;

            int distSq = (parent.Position - pawn.Position).LengthHorizontalSquared;
            // Prefer dining tables so Imperial engineers sit at the colony's tables.
            if (parent.def.surfaceType == SurfaceType.Eat)
                distSq /= 2;

            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestSpot = parent;
                bestChair = chair;
            }
        }

        if (bestSpot == null || bestChair == null)
            return null;

        Job job = JobMaker.MakeJob(relaxDef, bestSpot, bestChair);
        job.doUntilGatheringEnded = true;
        job.expiryInterval = RelaxExpiryTicks;
        job.checkOverrideOnExpire = true;
        return job;
    }

    private static Thing FindChairForGatherSpot(Thing gatherSpot, Pawn pawn)
    {
        Map map = gatherSpot.Map;
        if (map == null)
            return null;

        if (gatherSpot.def.surfaceType == SurfaceType.Eat)
        {
            foreach (IntVec3 adj in GenAdj.CellsAdjacentCardinal(gatherSpot))
            {
                if (!adj.InBounds(map))
                    continue;
                Building edifice = adj.GetEdifice(map);
                if (IsUsableChair(edifice, pawn))
                    return edifice;
            }
            return null;
        }

        int numCells = GenRadial.NumCellsInRadius(3.9f);
        for (int i = 1; i < numCells; i++)
        {
            IntVec3 c = gatherSpot.Position + GenRadial.RadialPattern[i];
            if (!c.InBounds(map))
                continue;
            Building edifice = c.GetEdifice(map);
            if (IsUsableChair(edifice, pawn))
                return edifice;
        }
        return null;
    }

    private static bool IsUsableChair(Building chair, Pawn pawn)
    {
        if (chair == null || chair.Destroyed || !chair.Spawned)
            return false;
        if (chair.def.building == null || !chair.def.building.isSittable)
            return false;
        if (chair.HostileTo(pawn) || chair.IsBurning() || chair.IsForbidden(Faction.OfPlayer))
            return false;
        if (!chair.IsSociallyProper(pawn) || !pawn.CanReserve(chair))
            return false;
        if (!Toils_Ingest.TryFindFreeSittingSpotOnThing(chair, pawn, out IntVec3 spot))
            return false;
        return pawn.CanReach(spot, PathEndMode.OnCell, Danger.None);
    }
}

public sealed class JobDriver_ImperialCivicDeployBedroll : JobDriver
{
    private const TargetIndex CellInd = TargetIndex.A;
    private const TargetIndex SiteInd = TargetIndex.B;
    private const int DeployDurationTicks = 45;

    private Building_ImperialCivicSite Site =>
        job.targetB.Thing as Building_ImperialCivicSite;

    private Rot4 BedRot => new Rot4(job.count);

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (ThingDefOf.Bedroll == null)
            return false;
        CellRect rect = GenAdj.OccupiedRect(job.targetA.Cell, BedRot, ThingDefOf.Bedroll.size);
        foreach (IntVec3 c in rect)
        {
            if (!pawn.Reserve(c, job, 1, -1, null, errorOnFailed))
                return false;
        }
        return true;
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOn(() => Building_ImperialCivicSite.FindMinifiedBedrollInInventory(pawn) == null);

        yield return Toils_Goto.GotoCell(CellInd, PathEndMode.Touch);

        Toil unroll = Toils_General.Wait(DeployDurationTicks, CellInd)
            .WithProgressBarToilDelay(CellInd);
        unroll.handlingFacing = true;
        yield return unroll;

        Toil spawn = ToilMaker.MakeToil("SpawnImperialBedroll");
        spawn.initAction = () =>
        {
            MinifiedThing minified = Building_ImperialCivicSite.FindMinifiedBedrollInInventory(pawn);
            if (minified == null || minified.InnerThing is not Building_Bed bed)
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            IntVec3 cell = job.targetA.Cell;
            Rot4 rot = BedRot;
            if (!cell.InBounds(Map))
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            minified.InnerThing = null;
            pawn.inventory.innerContainer.Remove(minified);
            minified.Destroy(DestroyMode.Vanish);

            if (pawn.Faction != null)
                bed.SetFaction(pawn.Faction);

            GenSpawn.Spawn(bed, cell, Map, rot, WipeMode.Vanish);
            Site?.RegisterDeployedBedroll(bed);
        };
        spawn.defaultCompleteMode = ToilCompleteMode.Instant;
        yield return spawn;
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

        Toil gotoSupply = Toils_Goto.GotoThing(SupplyInd, PathEndMode.ClosestTouch);
        gotoSupply.FailOn(() =>
            Map?.skyManager != null && !ImperialCivicRules.IsDaylightForWork(Map.skyManager.CurSkyGlow));
        yield return gotoSupply;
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
            if (Map?.skyManager != null && !ImperialCivicRules.IsDaylightForWork(Map.skyManager.CurSkyGlow))
                return true;
            CivicBuildStepState st = s.GetStep(StepIndex);
            return st == null || st.completed;
        });

        AddFinishAction(_ => Site?.ReleaseStepClaim(StepIndex, pawn));

        yield return job.targetC.IsValid
            ? Toils_Goto.GotoCell(TargetIndex.C, PathEndMode.OnCell)
            : Toils_Goto.GotoCell(CellInd, PathEndMode.Touch);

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

public sealed class JobDriver_ImperialCivicDisassembleStep : JobDriver
{
    private const TargetIndex SiteInd = TargetIndex.A;
    private const TargetIndex CellInd = TargetIndex.B;

    private Building_ImperialCivicSite Site =>
        job.targetA.Thing as Building_ImperialCivicSite;

    private int StepIndex => job.count;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        return true;
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDestroyedOrNull(SiteInd);
        this.FailOn(() =>
        {
            Building_ImperialCivicSite s = Site;
            if (s == null || s.State != ImperialConstructionState.Disassembling)
                return true;
            if (Map?.skyManager != null && !ImperialCivicRules.IsDaylightForWork(Map.skyManager.CurSkyGlow))
                return true;
            CivicBuildStepState st = s.GetStep(StepIndex);
            return st == null || st.completed;
        });

        AddFinishAction(_ => Site?.ReleaseStepClaim(StepIndex, pawn));

        yield return job.targetC.IsValid
            ? Toils_Goto.GotoCell(TargetIndex.C, PathEndMode.OnCell)
            : Toils_Goto.GotoCell(CellInd, PathEndMode.Touch);

        Toil disassemble = ToilMaker.MakeToil("ImperialCivicDisassembleStep");
        disassemble.initAction = () =>
        {
            Site?.RenewStepClaim(StepIndex, pawn);
        };
        disassemble.tickAction = () =>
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

            float speed = pawn.GetStatValue(StatDefOf.ConstructionSpeed) * 1.7f;
            if (s.DoDisassemblyStepWork(StepIndex, pawn, Mathf.Max(0.1f, speed)))
            {
                EndJobWith(JobCondition.Succeeded);
            }
        };
        disassemble.WithEffect(EffecterDefOf.ConstructMetal, CellInd);
        disassemble.WithProgressBar(CellInd, () =>
        {
            CivicBuildStepState st = Site?.GetStep(StepIndex);
            if (st == null)
                return 1f;
            return Mathf.Clamp01(st.workDone / Mathf.Max(1f, st.workTotal));
        });
        disassemble.defaultCompleteMode = ToilCompleteMode.Never;
        disassemble.activeSkill = () => SkillDefOf.Construction;
        disassemble.handlingFacing = true;
        yield return disassemble;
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
                site.State != ImperialConstructionState.Commissioned &&
                site.State != ImperialConstructionState.Cancelled &&
                site.State != ImperialConstructionState.Disassembling &&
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
        if (t.IsBurning() || t.IsForbidden(pawn))
            return false;
        if (!pawn.CanReserveAndReach(t, PathEndMode.ClosestTouch, pawn.NormalMaxDanger(), 1, -1, null, forced))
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

// Standard PlantCutting WorkGiver so colonists proactively cut all plants (trees, bushes, grass)
// inside an Imperial Civic Grant footprint while awaiting site preparation.
public sealed class WorkGiver_CutPlantsImperialCivicSite : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override bool ShouldSkip(Pawn pawn, bool forced = false)
    {
        if (pawn?.Map == null || !ImperialLogisticsUtility.FeatureAvailable)
            return true;
        ThingDef siteDef = ImperialLogisticsUtility.CivicSiteDef;
        if (siteDef == null)
            return true;

        List<Thing> sites = pawn.Map.listerThings.ThingsOfDef(siteDef);
        for (int i = 0; i < sites.Count; i++)
        {
            if (sites[i] is Building_ImperialCivicSite site &&
                !site.Destroyed &&
                site.Spawned &&
                site.State == ImperialConstructionState.AwaitingSiteClear)
            {
                return false;
            }
        }
        return true;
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
            if (sites[i] is Building_ImperialCivicSite site &&
                !site.Destroyed &&
                site.Spawned &&
                site.State == ImperialConstructionState.AwaitingSiteClear)
            {
                foreach (Plant plant in site.GetPlantsBlockingFootprint())
                    yield return plant;
            }
        }
    }

    private static Building_ImperialCivicSite FindAwaitingClearSite(Map map, Thing plant)
    {
        ThingDef siteDef = ImperialLogisticsUtility.CivicSiteDef;
        if (map == null || plant == null || siteDef == null)
            return null;

        List<Thing> sites = map.listerThings.ThingsOfDef(siteDef);
        for (int i = 0; i < sites.Count; i++)
        {
            if (sites[i] is Building_ImperialCivicSite site &&
                !site.Destroyed &&
                site.Spawned &&
                site.State == ImperialConstructionState.AwaitingSiteClear &&
                site.IsInsideCompoundFootprint(plant.Position))
            {
                return site;
            }
        }
        return null;
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (pawn?.Map == null || t is not Plant plant || plant.Destroyed || !plant.Spawned)
            return false;
        if (plant.IsBurning() || plant.IsForbidden(pawn))
            return false;
        if (!pawn.CanReserveAndReach(plant, PathEndMode.Touch, pawn.NormalMaxDanger(), 1, -1, null, forced))
            return false;

        return FindAwaitingClearSite(pawn.Map, plant) != null;
    }

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (t is not Plant plant || plant.Destroyed || !plant.Spawned)
            return null;
        return JobMaker.MakeJob(JobDefOf.CutPlant, plant);
    }
}
