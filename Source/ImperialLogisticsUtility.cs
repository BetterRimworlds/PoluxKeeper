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
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

public static class ImperialLogisticsUtility
{
    public const string DispatchMarkerDefName = "PoluxKeeper_ImperialDispatchMarker";
    public const string ReceivingMarkerDefName = "PoluxKeeper_ImperialReceivingMarker";
    public const string DispatchTerminalDefName = "PoluxKeeper_ImperialDispatchTerminal";
    public const string ReceivingBeaconDefName = "PoluxKeeper_ImperialReceivingBeacon";
    public const string FreightWorldObjectDefName = "PoluxKeeper_ImperialWasteFreight";
    public const string ConstructDutyDefName = "PoluxKeeper_ImperialConstruct";
    public const string HaulMaterialJobDefName = "PoluxKeeper_ImperialHaulMaterial";
    public const string BuildSiteJobDefName = "PoluxKeeper_ImperialBuildSite";
    public const string LoadTerminalJobDefName = "PoluxKeeper_LoadImperialDispatchTerminal";
    public const string ImperialLaborerKindDefName = "Empire_Common_Laborer";
    public const string CivicCharterDefName = "PoluxKeeper_ImperialCivicCharter";
    public const string CivicSiteDefName = "PoluxKeeper_ImperialCivicSite";
    public const string CivicConstructDutyDefName = "PoluxKeeper_ImperialCivicConstruct";
    public const string CivicHaulJobDefName = "PoluxKeeper_ImperialCivicHaul";
    public const string CivicBuildStepJobDefName = "PoluxKeeper_ImperialCivicBuildStep";
    public const string CivicDisassembleStepJobDefName = "PoluxKeeper_ImperialCivicDisassembleStep";
    public const string CivicDeployBedrollJobDefName = "PoluxKeeper_ImperialCivicDeployBedroll";

    private static ThingDef dispatchMarkerDef;
    private static ThingDef receivingMarkerDef;
    private static ThingDef dispatchTerminalDef;
    private static ThingDef receivingBeaconDef;
    private static WorldObjectDef freightWorldObjectDef;
    private static DutyDef constructDutyDef;
    private static JobDef haulMaterialJobDef;
    private static JobDef buildSiteJobDef;
    private static JobDef loadTerminalJobDef;
    private static PawnKindDef imperialLaborerKindDef;
    private static ThingDef civicCharterDef;
    private static ThingDef civicSiteDef;
    private static DutyDef civicConstructDutyDef;
    private static JobDef civicHaulJobDef;
    private static JobDef civicBuildStepJobDef;
    private static JobDef civicDisassembleStepJobDef;
    private static JobDef civicDeployBedrollJobDef;

    public static ThingDef DispatchMarkerDef =>
        dispatchMarkerDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(DispatchMarkerDefName);

    public static ThingDef ReceivingMarkerDef =>
        receivingMarkerDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(ReceivingMarkerDefName);

    public static ThingDef DispatchTerminalDef =>
        dispatchTerminalDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(DispatchTerminalDefName);

    public static ThingDef ReceivingBeaconDef =>
        receivingBeaconDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(ReceivingBeaconDefName);

    public static WorldObjectDef FreightWorldObjectDef =>
        freightWorldObjectDef ??= DefDatabase<WorldObjectDef>.GetNamedSilentFail(FreightWorldObjectDefName);

    public static DutyDef ConstructDutyDef =>
        constructDutyDef ??= DefDatabase<DutyDef>.GetNamedSilentFail(ConstructDutyDefName);

    public static JobDef HaulMaterialJobDef =>
        haulMaterialJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(HaulMaterialJobDefName);

    public static JobDef BuildSiteJobDef =>
        buildSiteJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(BuildSiteJobDefName);

    public static JobDef LoadTerminalJobDef =>
        loadTerminalJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(LoadTerminalJobDefName);

    public static PawnKindDef ImperialLaborerKindDef =>
        imperialLaborerKindDef ??= DefDatabase<PawnKindDef>.GetNamedSilentFail(ImperialLaborerKindDefName);

    public static ThingDef CivicCharterDef =>
        civicCharterDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(CivicCharterDefName);

    public static ThingDef CivicSiteDef =>
        civicSiteDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(CivicSiteDefName);

    public static DutyDef CivicConstructDutyDef =>
        civicConstructDutyDef ??= DefDatabase<DutyDef>.GetNamedSilentFail(CivicConstructDutyDefName);

    public static JobDef CivicHaulJobDef =>
        civicHaulJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(CivicHaulJobDefName);

    public static JobDef CivicBuildStepJobDef =>
        civicBuildStepJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(CivicBuildStepJobDefName);

    public static JobDef CivicDisassembleStepJobDef =>
        civicDisassembleStepJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(CivicDisassembleStepJobDefName);

    public static JobDef CivicDeployBedrollJobDef =>
        civicDeployBedrollJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(CivicDeployBedrollJobDefName);

    public static bool FeatureAvailable =>
        ModsConfig.BiotechActive &&
        ModsConfig.RoyaltyActive &&
        PoluxWasteUtility.WastepackDef != null &&
        DispatchTerminalDef != null &&
        ReceivingBeaconDef != null;

    public static Faction GetEmpireFaction()
    {
        if (!ModsConfig.RoyaltyActive)
            return null;
        Faction empire = Faction.OfEmpire;
        if (empire == null || empire.defeated || empire.deactivated)
            return null;
        return empire;
    }

    public static bool IsEmpireHostile(Faction empire)
    {
        return empire != null && Faction.OfPlayer != null && empire.HostileTo(Faction.OfPlayer);
    }

    public static int GetEmpireGoodwill(Faction empire)
    {
        if (empire == null || Faction.OfPlayer == null)
            return -100;
        return empire.GoodwillWith(Faction.OfPlayer);
    }

    public static Settlement SettlementForMap(Map map)
    {
        return map?.Parent as Settlement;
    }

    public static bool IsPlayerSettlementMap(Map map)
    {
        Settlement settlement = SettlementForMap(map);
        return settlement != null && settlement.Faction == Faction.OfPlayer && !settlement.Destroyed;
    }

    public static Settlement FindSettlementById(int settlementId)
    {
        if (settlementId < 0 || Find.WorldObjects == null)
            return null;
        List<Settlement> settlements = Find.WorldObjects.Settlements;
        for (int i = 0; i < settlements.Count; i++)
        {
            Settlement s = settlements[i];
            if (s != null && !s.Destroyed && s.ID == settlementId)
                return s;
        }
        return null;
    }

    public static ImperialLogisticsWorldComponent WorldLogistics =>
        Find.World?.GetComponent<ImperialLogisticsWorldComponent>();

    public static bool HasFacilityOrMarkerOfRole(Map map, ImperialFacilityRole role, Thing ignore = null)
    {
        if (map == null)
            return false;

        ThingDef markerDef = role == ImperialFacilityRole.Dispatch ? DispatchMarkerDef : ReceivingMarkerDef;
        ThingDef buildingDef = role == ImperialFacilityRole.Dispatch ? DispatchTerminalDef : ReceivingBeaconDef;

        if (HasSpawnedThingOfDef(map, buildingDef, ignore))
            return true;
        if (HasSpawnedThingOfDef(map, markerDef, ignore))
            return true;
        if (HasBlueprintOrFrameOfDef(map, markerDef, ignore))
            return true;
        if (HasBlueprintOrFrameOfDef(map, buildingDef, ignore))
            return true;
        return false;
    }

    private static bool HasSpawnedThingOfDef(Map map, ThingDef def, Thing ignore)
    {
        if (def == null)
            return false;
        List<Thing> things = map.listerThings.ThingsOfDef(def);
        for (int i = 0; i < things.Count; i++)
        {
            Thing t = things[i];
            if (t != null && t != ignore && !t.Destroyed)
                return true;
        }
        return false;
    }

    private static bool HasBlueprintOrFrameOfDef(Map map, ThingDef def, Thing ignore)
    {
        if (def == null)
            return false;
        if (def.blueprintDef != null && HasSpawnedThingOfDef(map, def.blueprintDef, ignore))
            return true;
        if (def.frameDef != null && HasSpawnedThingOfDef(map, def.frameDef, ignore))
            return true;
        return false;
    }

    public static Building_ImperialDispatchTerminal FindDispatchTerminalOnMap(Map map)
    {
        if (map == null || DispatchTerminalDef == null)
            return null;
        List<Thing> things = map.listerThings.ThingsOfDef(DispatchTerminalDef);
        for (int i = 0; i < things.Count; i++)
        {
            if (things[i] is Building_ImperialDispatchTerminal t && !t.Destroyed && t.Spawned)
                return t;
        }
        return null;
    }

    public static Building_ImperialReceivingBeacon FindReceivingBeaconOnMap(Map map)
    {
        if (map == null || ReceivingBeaconDef == null)
            return null;
        List<Thing> things = map.listerThings.ThingsOfDef(ReceivingBeaconDef);
        for (int i = 0; i < things.Count; i++)
        {
            if (things[i] is Building_ImperialReceivingBeacon b && !b.Destroyed && b.Spawned)
                return b;
        }
        return null;
    }

    public static EligibilityRejectionReason CheckMapRequestEligibility(
        Map map, ImperialFacilityRole role, Thing ignore = null)
    {
        Faction empire = GetEmpireFaction();
        bool empireExists = empire != null;
        bool empireHostile = IsEmpireHostile(empire);
        int goodwill = GetEmpireGoodwill(empire);
        bool isPlayerSettlement = IsPlayerSettlementMap(map);

        int polluted = map?.pollutionGrid?.TotalPollution ?? 0;
        int totalCells = map?.Area ?? 0;

        ImperialFacilityRole otherRole = role == ImperialFacilityRole.Dispatch
            ? ImperialFacilityRole.Receiving
            : ImperialFacilityRole.Dispatch;

        bool hasSameRole = HasFacilityOrMarkerOfRole(map, role, ignore);
        bool hasOtherRole = HasFacilityOrMarkerOfRole(map, otherRole, ignore);

        return ImperialEligibility.CheckRequestEligibility(
            role,
            ModsConfig.BiotechActive,
            ModsConfig.RoyaltyActive,
            empireExists,
            empireHostile,
            goodwill,
            isPlayerSettlement,
            polluted,
            totalCells,
            hasSameRole,
            hasOtherRole);
    }

    public static EligibilityRejectionReason CheckOperationalServiceStatus()
    {
        Faction empire = GetEmpireFaction();
        return ImperialEligibility.CheckOperationalServiceStatus(
            ModsConfig.BiotechActive,
            ModsConfig.RoyaltyActive,
            empire != null,
            IsEmpireHostile(empire));
    }

    public static string RejectionReasonText(EligibilityRejectionReason reason, Map map = null)
    {
        switch (reason)
        {
            case EligibilityRejectionReason.None:
                return string.Empty;
            case EligibilityRejectionReason.RequiresBiotech:
                return "PoluxKeeper_ImperialReject_Biotech".Translate();
            case EligibilityRejectionReason.RequiresRoyalty:
                return "PoluxKeeper_ImperialReject_Royalty".Translate();
            case EligibilityRejectionReason.NoEmpireFaction:
                return "PoluxKeeper_ImperialReject_NoEmpire".Translate();
            case EligibilityRejectionReason.EmpireHostile:
                return "PoluxKeeper_ImperialReject_Hostile".Translate();
            case EligibilityRejectionReason.InsufficientGoodwill:
            {
                int gw = GetEmpireGoodwill(GetEmpireFaction());
                return "PoluxKeeper_ImperialReject_Goodwill".Translate(
                    gw, ImperialLogisticsConstants.MinGoodwillForRequest);
            }
            case EligibilityRejectionReason.NotPlayerSettlement:
                return "PoluxKeeper_ImperialReject_NotSettlement".Translate();
            case EligibilityRejectionReason.FacilityLimitReached:
                return "PoluxKeeper_ImperialReject_Limit".Translate();
            case EligibilityRejectionReason.ConflictingRoleOnMap:
                return "PoluxKeeper_ImperialReject_Conflict".Translate();
            case EligibilityRejectionReason.InsufficientMapPollution:
            {
                int polluted = map?.pollutionGrid?.TotalPollution ?? 0;
                int total = map?.Area ?? 0;
                double pct = ImperialEligibility.GroundPollutionPercent(polluted, total);
                return "PoluxKeeper_ImperialReject_Pollution".Translate(
                    pct.ToString("0.0"), polluted, total);
            }
            default:
                return "PoluxKeeper_ImperialReject_Location".Translate();
        }
    }

    public static string HoldReasonText(ImperialHoldReason reason)
    {
        switch (reason)
        {
            case ImperialHoldReason.DestinationFull:
                return "PoluxKeeper_ImperialHold_Full".Translate();
            case ImperialHoldReason.DestinationBlocked:
                return "PoluxKeeper_ImperialHold_Blocked".Translate();
            case ImperialHoldReason.DestinationUnloaded:
                return "PoluxKeeper_ImperialHold_Unloaded".Translate();
            case ImperialHoldReason.DestinationDestroyed:
                return "PoluxKeeper_ImperialHold_Destroyed".Translate();
            case ImperialHoldReason.DestinationPaused:
                return "PoluxKeeper_ImperialHold_Paused".Translate();
            case ImperialHoldReason.EmpireHostile:
                return "PoluxKeeper_ImperialHold_Hostile".Translate();
            default:
                return string.Empty;
        }
    }

    public static bool IsWastepack(Thing thing)
    {
        ThingDef wp = PoluxWasteUtility.WastepackDef;
        return thing != null && wp != null && thing.def == wp;
    }

    public static bool IsCellValidForUnloading(Map map, IntVec3 cell, IntVec3 beaconPos)
    {
        if (map == null || !cell.InBounds(map) || cell == beaconPos)
            return false;
        if (cell.Fogged(map) || !cell.Standable(map) || cell.Roofed(map))
            return false;
        if (cell.GetFirstBuilding(map) != null)
            return false;
        if (cell.GetFirstThing<Fire>(map) != null)
            return false;
        if (cell.GetFirstThing<Blueprint>(map) != null)
            return false;
        if (cell.GetFirstThing<Frame>(map) != null)
            return false;

        Thing firstItem = cell.GetFirstItem(map);
        if (firstItem != null && !IsWastepack(firstItem))
            return false;
        return true;
    }

    public static IntVec3 FallbackUnloadingCenter(Map map)
    {
        if (map == null)
            return IntVec3.Invalid;
        IntVec3 spot = DropCellFinder.TradeDropSpot(map);
        return spot.IsValid && spot.InBounds(map) ? spot : map.Center;
    }

    public static void MeasureUnloadingZone(
        Map map,
        IntVec3 center,
        int radius,
        out int currentPacksInZone,
        out int physicalFreeCapacityInPacks)
    {
        currentPacksInZone = 0;
        physicalFreeCapacityInPacks = 0;

        if (map == null || !center.IsValid)
            return;

        ThingDef wp = PoluxWasteUtility.WastepackDef;
        int stackLimit = wp?.stackLimit ?? ImperialLogisticsConstants.WastepackStackLimit;

        CellRect zone = CellRect.CenteredOn(center, radius);
        foreach (IntVec3 cell in zone)
        {
            if (!cell.InBounds(map) || cell == center)
                continue;

            Thing firstItem = cell.GetFirstItem(map);
            if (firstItem != null && IsWastepack(firstItem))
                currentPacksInZone += firstItem.stackCount;

            if (!IsCellValidForUnloading(map, cell, center))
                continue;

            if (firstItem == null)
            {
                physicalFreeCapacityInPacks += stackLimit;
            }
            else if (IsWastepack(firstItem))
            {
                int room = stackLimit - firstItem.stackCount;
                if (room > 0)
                    physicalFreeCapacityInPacks += room;
            }
        }
    }

    // Places exactly `count` physical wastepacks on validated cells around
    // `center` (merging into partial stacks first, then filling empty cells).
    public static int UnloadExactWastepacks(Map map, IntVec3 center, int radius, int count)
    {
        if (map == null || !center.IsValid || count <= 0)
            return 0;

        ThingDef wp = PoluxWasteUtility.WastepackDef;
        if (wp == null)
            return 0;

        int stackLimit = wp.stackLimit;
        int remaining = count;
        int placed = 0;
        IntVec3 visualEffectCell = IntVec3.Invalid;

        CellRect zone = CellRect.CenteredOn(center, radius);

        // Pass 1: top up partial wastepack stacks in the unloading zone.
        foreach (IntVec3 cell in zone)
        {
            if (remaining <= 0)
                break;
            if (!IsCellValidForUnloading(map, cell, center))
                continue;

            Thing existing = cell.GetFirstItem(map);
            if (existing != null && IsWastepack(existing) &&
                existing.stackCount < stackLimit)
            {
                int add = UnityEngine.Mathf.Min(remaining, stackLimit - existing.stackCount);
                existing.stackCount += add;
                remaining -= add;
                placed += add;
                if (!visualEffectCell.IsValid)
                    visualEffectCell = cell;
            }
        }

        // Pass 2: spawn full/partial stacks on empty validated cells in the zone.
        foreach (IntVec3 cell in zone)
        {
            if (remaining <= 0)
                break;
            if (!IsCellValidForUnloading(map, cell, center))
                continue;
            if (cell.GetFirstItem(map) != null)
                continue;

            int stackCount = UnityEngine.Mathf.Min(remaining, stackLimit);
            Thing stack = ThingMaker.MakeThing(wp);
            stack.stackCount = stackCount;
            if (GenPlace.TryPlaceThing(stack, cell, map, ThingPlaceMode.Direct))
            {
                remaining -= stackCount;
                placed += stackCount;
                if (!visualEffectCell.IsValid)
                    visualEffectCell = cell;
            }
            else
            {
                stack.Destroy(DestroyMode.Vanish);
            }
        }

        if (placed > 0)
        {
            IntVec3 fxCell = visualEffectCell.IsValid ? visualEffectCell : center;
            FleckMaker.ThrowLightningGlow(fxCell.ToVector3Shifted(), map, 2.2f);
            FleckMaker.ThrowSmoke(fxCell.ToVector3Shifted(), map, 2.0f);
        }

        return placed;
    }
}
