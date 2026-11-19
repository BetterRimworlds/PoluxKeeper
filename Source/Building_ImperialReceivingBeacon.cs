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
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Commissioned Imperial Waste Receiving Beacon.
// Defines a 15x15 reserved unloading zone (radius 7, up to 224 cells / 1,120
// wastepacks at vanilla stackLimit 5) and enforces configurable backpressure.
// Unloads exact physical wastepack stacks; never deletes or auto-dissolves waste.
public sealed class Building_ImperialReceivingBeacon : Building
{
    private int receivingLimit = ImperialLogisticsConstants.DefaultReceivingLimit;
    private bool paused;
    private bool imperialCommissioned = true;
    private ImperialBeaconState state = ImperialBeaconState.Commissioned;
    private int cachedPacksInZone;
    private int cachedFreeCapacity;

    public int ReceivingLimit => ImperialShipmentRules.ClampReceivingLimit(receivingLimit);
    public bool Paused => paused;
    public bool ImperialCommissioned => imperialCommissioned;
    public ImperialBeaconState State => state;

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        RefreshStateAndRegistry();
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        Settlement settlement = ImperialLogisticsUtility.SettlementForMap(Map);
        if (settlement != null && mode != DestroyMode.Vanish)
        {
            ImperialLogisticsUtility.WorldLogistics?.UnregisterFacility(
                settlement.ID, ImperialFacilityRole.Receiving);
        }
        base.DeSpawn(mode);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref receivingLimit, "receivingLimit", ImperialLogisticsConstants.DefaultReceivingLimit);
        Scribe_Values.Look(ref paused, "paused", false);
        Scribe_Values.Look(ref imperialCommissioned, "imperialCommissioned", true);
        Scribe_Values.Look(ref state, "state", ImperialBeaconState.Commissioned);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            receivingLimit = ImperialShipmentRules.ClampReceivingLimit(receivingLimit);
    }

    public override void TickRare()
    {
        base.TickRare();
        if (!Spawned || Destroyed || Map == null)
            return;
        RefreshStateAndRegistry();
    }

    public void MeasureZone(out int currentPacksInZone, out int physicalFreeCapacityInPacks)
    {
        currentPacksInZone = 0;
        physicalFreeCapacityInPacks = 0;

        if (Map == null)
            return;

        ThingDef wp = PoluxWasteUtility.WastepackDef;
        int stackLimit = wp?.stackLimit ?? ImperialLogisticsConstants.WastepackStackLimit;

        CellRect zone = CellRect.CenteredOn(Position, ImperialLogisticsConstants.ReceivingZoneRadius);
        foreach (IntVec3 cell in zone)
        {
            if (!cell.InBounds(Map) || cell == Position)
                continue;

            Thing firstItem = cell.GetFirstItem(Map);
            if (firstItem != null && ImperialLogisticsUtility.IsWastepack(firstItem))
                currentPacksInZone += firstItem.stackCount;

            if (!ImperialLogisticsUtility.IsCellValidForUnloading(Map, cell, Position))
                continue;

            if (firstItem == null)
            {
                physicalFreeCapacityInPacks += stackLimit;
            }
            else if (ImperialLogisticsUtility.IsWastepack(firstItem))
            {
                int room = stackLimit - firstItem.stackCount;
                if (room > 0)
                    physicalFreeCapacityInPacks += room;
            }
        }
    }

    // Places exactly `count` physical wastepacks on validated cells inside the
    // beacon's unloading zone (merging into partial stacks first, then filling
    // empty cells). Returns the exact number placed.
    public int UnloadExactWastepacks(int count)
    {
        if (Map == null || count <= 0)
            return 0;

        ThingDef wp = PoluxWasteUtility.WastepackDef;
        if (wp == null)
            return 0;

        int stackLimit = wp.stackLimit;
        int remaining = count;
        int placed = 0;
        IntVec3 visualEffectCell = IntVec3.Invalid;

        CellRect zone = CellRect.CenteredOn(Position, ImperialLogisticsConstants.ReceivingZoneRadius);

        // Pass 1: top up partial wastepack stacks in the unloading zone.
        foreach (IntVec3 cell in zone)
        {
            if (remaining <= 0)
                break;
            if (!ImperialLogisticsUtility.IsCellValidForUnloading(Map, cell, Position))
                continue;

            Thing existing = cell.GetFirstItem(Map);
            if (existing != null && ImperialLogisticsUtility.IsWastepack(existing) &&
                existing.stackCount < stackLimit)
            {
                int add = Mathf.Min(remaining, stackLimit - existing.stackCount);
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
            if (!ImperialLogisticsUtility.IsCellValidForUnloading(Map, cell, Position))
                continue;
            if (cell.GetFirstItem(Map) != null)
                continue;

            int stackCount = Mathf.Min(remaining, stackLimit);
            Thing stack = ThingMaker.MakeThing(wp);
            stack.stackCount = stackCount;
            if (GenPlace.TryPlaceThing(stack, cell, Map, ThingPlaceMode.Direct))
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
            IntVec3 fxCell = visualEffectCell.IsValid ? visualEffectCell : Position;
            FleckMaker.ThrowLightningGlow(fxCell.ToVector3Shifted(), Map, 2.2f);
            FleckMaker.ThrowSmoke(fxCell.ToVector3Shifted(), Map, 2.0f);
            RefreshStateAndRegistry();
        }

        return placed;
    }

    private void RefreshStateAndRegistry()
    {
        MeasureZone(out cachedPacksInZone, out cachedFreeCapacity);

        Settlement settlement = ImperialLogisticsUtility.SettlementForMap(Map);
        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        if (settlement != null && logistics != null)
        {
            logistics.RegisterFacility(
                settlement.ID,
                Map.uniqueID,
                ImperialFacilityRole.Receiving,
                ReceivingLimit,
                paused,
                cachedPacksInZone,
                cachedFreeCapacity);
        }

        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
        {
            state = ImperialBeaconState.Suspended;
            return;
        }

        if (paused)
        {
            state = ImperialBeaconState.Paused;
            return;
        }

        int reserved = settlement != null && logistics != null
            ? logistics.Ledger.ReservedInTransitFor(settlement.ID)
            : 0;
        int available = ImperialShipmentRules.ComputeAvailableReceiverCapacity(
            cachedPacksInZone, ReceivingLimit, cachedFreeCapacity, reserved);

        if (cachedFreeCapacity < ImperialLogisticsConstants.MinShipmentPacks &&
            cachedPacksInZone < ReceivingLimit)
        {
            state = ImperialBeaconState.Blocked;
        }
        else if (available < ImperialLogisticsConstants.MinShipmentPacks)
        {
            state = ImperialBeaconState.Full;
        }
        else if (reserved > 0)
        {
            state = ImperialBeaconState.Receiving;
        }
        else
        {
            state = ImperialBeaconState.Commissioned;
        }
    }

    public override void DrawExtraSelectionOverlays()
    {
        base.DrawExtraSelectionOverlays();
        if (Map == null)
            return;

        var cells = new List<IntVec3>();
        CellRect zone = CellRect.CenteredOn(Position, ImperialLogisticsConstants.ReceivingZoneRadius);
        foreach (IntVec3 c in zone)
        {
            if (c.InBounds(Map) && c != Position)
                cells.Add(c);
        }
        GenDraw.DrawFieldEdges(cells, new Color(0.35f, 0.9f, 0.55f, 0.75f));
    }

    public override string GetInspectString()
    {
        var sb = new StringBuilder();
        string baseStr = base.GetInspectString();
        if (!string.IsNullOrEmpty(baseStr))
            sb.AppendLine(baseStr);

        Settlement settlement = ImperialLogisticsUtility.SettlementForMap(Map);
        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        int reserved = settlement != null && logistics != null
            ? logistics.Ledger.ReservedInTransitFor(settlement.ID)
            : 0;
        int available = ImperialShipmentRules.ComputeAvailableReceiverCapacity(
            cachedPacksInZone, ReceivingLimit, cachedFreeCapacity, reserved);

        sb.AppendLine("PoluxKeeper_ImperialBeacon_State".Translate(state.ToString()));
        sb.AppendLine("PoluxKeeper_ImperialBeacon_Capacity".Translate(
            cachedPacksInZone, ReceivingLimit, available));
        sb.AppendLine("PoluxKeeper_ImperialBeacon_PhysicalFree".Translate(cachedFreeCapacity));
        if (reserved > 0)
            sb.AppendLine("PoluxKeeper_ImperialBeacon_Inbound".Translate(reserved));

        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
            sb.AppendLine(ImperialLogisticsUtility.RejectionReasonText(serviceStatus, Map));

        return sb.ToString().TrimEnd();
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo g in base.GetGizmos())
            yield return g;

        // 1. Configure acceptance / backpressure limit
        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_ReceiveLimit".Translate(ReceivingLimit),
            defaultDesc = "PoluxKeeper_ImperialGizmo_ReceiveLimitDesc".Translate(),
            icon = TexCommand.ForbidOff,
            action = () =>
            {
                var options = new List<FloatMenuOption>();
                int[] presets = { 250, 500, 750, 1000, 1500, 2000, 3000, 5000 };
                for (int i = 0; i < presets.Length; i++)
                {
                    int val = presets[i];
                    options.Add(new FloatMenuOption(
                        "PoluxKeeper_ImperialGizmo_ReceiveLimitOption".Translate(val),
                        () =>
                        {
                            receivingLimit = ImperialShipmentRules.ClampReceivingLimit(val);
                            RefreshStateAndRegistry();
                        }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
        };

        // 2. Pause / Resume receiving
        yield return new Command_Toggle
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_PauseReceiving".Translate(),
            defaultDesc = "PoluxKeeper_ImperialGizmo_PauseReceivingDesc".Translate(),
            icon = TexCommand.PauseCaravan,
            isActive = () => paused,
            toggleAction = () =>
            {
                paused = !paused;
                RefreshStateAndRegistry();
            }
        };

        // 3. Retry holding shipments targeting this beacon
        Settlement settlement = ImperialLogisticsUtility.SettlementForMap(Map);
        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        if (settlement != null && logistics != null)
        {
            List<ImperialShipmentEntry> holding = logistics.GetHoldingShipmentsForDestination(settlement.ID);
            if (holding.Count > 0)
            {
                yield return new Command_Action
                {
                    defaultLabel = "PoluxKeeper_ImperialGizmo_RetryInbound".Translate(holding.Count),
                    defaultDesc = "PoluxKeeper_ImperialGizmo_RetryInboundDesc".Translate(),
                    icon = TexCommand.DesirePower,
                    action = () =>
                    {
                        for (int i = 0; i < holding.Count; i++)
                            logistics.TryDeliverShipment(holding[i]);
                        RefreshStateAndRegistry();
                    }
                };
            }
        }
    }
}
