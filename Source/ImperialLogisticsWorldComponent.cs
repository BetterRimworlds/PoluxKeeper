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

using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public sealed class ImperialFacilityRecord : IExposable
{
    public int settlementId = -1;
    public int mapUniqueId = -1;
    public ImperialFacilityRole role;
    public int receivingLimit = ImperialLogisticsConstants.DefaultReceivingLimit;
    public bool receivingPaused;
    public int lastKnownPacksInZone;
    public int lastKnownFreeCapacity;

    public void ExposeData()
    {
        Scribe_Values.Look(ref settlementId, "settlementId", -1);
        Scribe_Values.Look(ref mapUniqueId, "mapUniqueId", -1);
        Scribe_Values.Look(ref role, "role", ImperialFacilityRole.Dispatch);
        Scribe_Values.Look(ref receivingLimit, "receivingLimit", ImperialLogisticsConstants.DefaultReceivingLimit);
        Scribe_Values.Look(ref receivingPaused, "receivingPaused", false);
        Scribe_Values.Look(ref lastKnownPacksInZone, "lastKnownPacksInZone", 0);
        Scribe_Values.Look(ref lastKnownFreeCapacity, "lastKnownFreeCapacity", 0);
    }
}

public sealed class ImperialShipmentScribe : IExposable
{
    public int shipmentId;
    public int originSettlementId = -1;
    public int destinationSettlementId = -1;
    public int packCount;
    public int departureTick;
    public int arrivalTick;
    public int nextRetryTick;
    public ImperialShipmentState state;
    public ImperialHoldReason holdReason;
    public int worldObjectId = -1;

    public ImperialShipmentScribe() { }

    public ImperialShipmentScribe(ImperialShipmentEntry entry)
    {
        shipmentId = entry.ShipmentId;
        originSettlementId = entry.OriginSettlementId;
        destinationSettlementId = entry.DestinationSettlementId;
        packCount = entry.PackCount;
        departureTick = entry.DepartureTick;
        arrivalTick = entry.ArrivalTick;
        nextRetryTick = entry.NextRetryTick;
        state = entry.State;
        holdReason = entry.HoldReason;
        worldObjectId = entry.WorldObjectId;
    }

    public ImperialShipmentEntry ToEntry()
    {
        return new ImperialShipmentEntry
        {
            ShipmentId = shipmentId,
            OriginSettlementId = originSettlementId,
            DestinationSettlementId = destinationSettlementId,
            PackCount = packCount,
            DepartureTick = departureTick,
            ArrivalTick = arrivalTick,
            NextRetryTick = nextRetryTick,
            State = state,
            HoldReason = holdReason,
            WorldObjectId = worldObjectId
        };
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref shipmentId, "shipmentId", 0);
        Scribe_Values.Look(ref originSettlementId, "originSettlementId", -1);
        Scribe_Values.Look(ref destinationSettlementId, "destinationSettlementId", -1);
        Scribe_Values.Look(ref packCount, "packCount", 0);
        Scribe_Values.Look(ref departureTick, "departureTick", 0);
        Scribe_Values.Look(ref arrivalTick, "arrivalTick", 0);
        Scribe_Values.Look(ref nextRetryTick, "nextRetryTick", 0);
        Scribe_Values.Look(ref state, "state", ImperialShipmentState.InTransit);
        Scribe_Values.Look(ref holdReason, "holdReason", ImperialHoldReason.None);
        Scribe_Values.Look(ref worldObjectId, "worldObjectId", -1);
    }
}

public sealed class ImperialCivicProgressRecord : IExposable
{
    public int settlementId = -1;
    public int cumulativeShippedPacks;
    public bool charterAwarded;
    public bool charterDropped;

    public void ExposeData()
    {
        Scribe_Values.Look(ref settlementId, "settlementId", -1);
        Scribe_Values.Look(ref cumulativeShippedPacks, "cumulativeShippedPacks", 0);
        Scribe_Values.Look(ref charterAwarded, "charterAwarded", false);
        Scribe_Values.Look(ref charterDropped, "charterDropped", false);
    }
}

public sealed class ImperialLogisticsWorldComponent : WorldComponent
{
    private const int TickInterval = 60;

    private readonly ImperialShipmentLedger ledger = new ImperialShipmentLedger();
    private List<ImperialFacilityRecord> facilities = new List<ImperialFacilityRecord>();
    private List<ImperialShipmentScribe> scribeShipments = new List<ImperialShipmentScribe>();
    private List<ImperialCivicProgressRecord> civicGrants = new List<ImperialCivicProgressRecord>();
    private int savedNextShipmentId = 1;
    private int pendingSurvivalMealWastepacks;

    public ImperialShipmentLedger Ledger => ledger;
    public int PendingSurvivalMealWastepacks => pendingSurvivalMealWastepacks;

    public ImperialLogisticsWorldComponent(World world) : base(world) { }

    public override void ExposeData()
    {
        base.ExposeData();

        if (Scribe.mode == LoadSaveMode.Saving)
        {
            savedNextShipmentId = ledger.NextShipmentId;
            scribeShipments = new List<ImperialShipmentScribe>(ledger.Entries.Count);
            for (int i = 0; i < ledger.Entries.Count; i++)
                scribeShipments.Add(new ImperialShipmentScribe(ledger.Entries[i]));
        }

        Scribe_Values.Look(ref savedNextShipmentId, "nextShipmentId", 1);
        Scribe_Values.Look(ref pendingSurvivalMealWastepacks, "pendingSurvivalMealWastepacks", 0);
        Scribe_Collections.Look(ref facilities, "facilities", LookMode.Deep);
        Scribe_Collections.Look(ref scribeShipments, "shipments", LookMode.Deep);
        Scribe_Collections.Look(ref civicGrants, "civicGrants", LookMode.Deep);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            if (facilities == null)
                facilities = new List<ImperialFacilityRecord>();
            if (scribeShipments == null)
                scribeShipments = new List<ImperialShipmentScribe>();
            if (civicGrants == null)
                civicGrants = new List<ImperialCivicProgressRecord>();

            var loaded = new List<ImperialShipmentEntry>(scribeShipments.Count);
            for (int i = 0; i < scribeShipments.Count; i++)
            {
                if (scribeShipments[i] != null)
                    loaded.Add(scribeShipments[i].ToEntry());
            }
            ledger.LoadEntries(loaded, savedNextShipmentId);
        }
    }

    public override void FinalizeInit(bool fromLoad)
    {
        base.FinalizeInit(fromLoad);
        if (!ImperialLogisticsUtility.FeatureAvailable)
            return;

        // Reconcile active shipments with their world objects after reload.
        for (int i = 0; i < ledger.Entries.Count; i++)
        {
            ImperialShipmentEntry entry = ledger.Entries[i];
            if (entry.IsActive)
                EnsureWorldObjectForShipment(entry);
        }
    }

    public override void WorldComponentTick()
    {
        base.WorldComponentTick();
        if (!ImperialLogisticsUtility.FeatureAvailable)
            return;

        int now = Find.TickManager.TicksGame;
        if (now % TickInterval != 0)
            return;

        for (int i = 0; i < ledger.Entries.Count; i++)
        {
            ImperialShipmentEntry entry = ledger.Entries[i];
            if (entry.State == ImperialShipmentState.InTransit && now >= entry.ArrivalTick)
            {
                TryDeliverShipment(entry);
            }
            else if (entry.State == ImperialShipmentState.Holding &&
                     entry.NextRetryTick > 0 && now >= entry.NextRetryTick)
            {
                TryDeliverShipment(entry);
            }
        }

        // Evaluate & drop any pending Civic Charters once their origin settlement map is loaded.
        for (int i = 0; i < civicGrants.Count; i++)
        {
            ImperialCivicProgressRecord record = civicGrants[i];
            if (record == null || record.charterDropped)
                continue;

            if (!record.charterAwarded && record.cumulativeShippedPacks > 0)
            {
                Settlement origin = ImperialLogisticsUtility.FindSettlementById(record.settlementId);
                if (origin != null && !origin.Destroyed && origin.HasMap && origin.Map != null &&
                    record.cumulativeShippedPacks >= GetCivicThresholdForMap(origin.Map))
                {
                    record.charterAwarded = true;
                }
            }

            if (record.charterAwarded && !record.charterDropped)
            {
                TryDropCivicCharter(record);
            }
        }
    }

    public void RegisterFacility(
        int settlementId,
        int mapUniqueId,
        ImperialFacilityRole role,
        int receivingLimit = ImperialLogisticsConstants.DefaultReceivingLimit,
        bool receivingPaused = false,
        int packsInZone = 0,
        int freeCapacity = 0)
    {
        if (settlementId < 0)
            return;

        for (int i = 0; i < facilities.Count; i++)
        {
            ImperialFacilityRecord r = facilities[i];
            if (r.settlementId == settlementId && r.role == role)
            {
                r.mapUniqueId = mapUniqueId;
                r.receivingLimit = receivingLimit;
                r.receivingPaused = receivingPaused;
                r.lastKnownPacksInZone = packsInZone;
                r.lastKnownFreeCapacity = freeCapacity;
                return;
            }
        }

        facilities.Add(new ImperialFacilityRecord
        {
            settlementId = settlementId,
            mapUniqueId = mapUniqueId,
            role = role,
            receivingLimit = receivingLimit,
            receivingPaused = receivingPaused,
            lastKnownPacksInZone = packsInZone,
            lastKnownFreeCapacity = freeCapacity
        });
    }

    public void UnregisterFacility(int settlementId, ImperialFacilityRole role)
    {
        facilities.RemoveAll(r => r == null || (r.settlementId == settlementId && r.role == role));
    }

    public bool HasCommissionedFacility(int settlementId, ImperialFacilityRole role)
    {
        if (settlementId < 0)
            return false;

        Settlement settlement = ImperialLogisticsUtility.FindSettlementById(settlementId);
        if (settlement == null || settlement.Destroyed || settlement.Faction != Faction.OfPlayer)
            return false;

        // If the settlement map is loaded, trust the live building state.
        if (settlement.HasMap && settlement.Map != null)
        {
            return role == ImperialFacilityRole.Dispatch
                ? ImperialLogisticsUtility.FindDispatchTerminalOnMap(settlement.Map) != null
                : ImperialLogisticsUtility.FindReceivingBeaconOnMap(settlement.Map) != null;
        }

        // Otherwise fall back to the persisted registry.
        for (int i = 0; i < facilities.Count; i++)
        {
            ImperialFacilityRecord r = facilities[i];
            if (r != null && r.settlementId == settlementId && r.role == role)
                return true;
        }
        return false;
    }

    public bool IsValidReceivingDestination(int originSettlementId, Settlement candidate)
    {
        if (candidate == null || candidate.Destroyed)
            return false;
        bool isPlayer = candidate.Faction == Faction.OfPlayer;
        bool hasBeacon = HasCommissionedFacility(candidate.ID, ImperialFacilityRole.Receiving);
        bool hasDispatch = HasCommissionedFacility(candidate.ID, ImperialFacilityRole.Dispatch);
        return ImperialEligibility.CanAssignDestination(
            originSettlementId, candidate.ID, isPlayer, hasBeacon, hasDispatch);
    }

    public bool TryGetReceiverCapacity(
        int destinationSettlementId,
        out int currentPacksInZone,
        out int receiverLimit,
        out int physicalFreeCapacity,
        out bool receiverPaused,
        out int availableCapacity)
    {
        currentPacksInZone = 0;
        receiverLimit = ImperialLogisticsConstants.DefaultReceivingLimit;
        physicalFreeCapacity = 0;
        receiverPaused = false;
        availableCapacity = 0;

        Settlement dest = ImperialLogisticsUtility.FindSettlementById(destinationSettlementId);
        if (dest == null || dest.Destroyed || dest.Faction != Faction.OfPlayer)
            return false;

        if (dest.HasMap && dest.Map != null)
        {
            Building_ImperialReceivingBeacon beacon =
                ImperialLogisticsUtility.FindReceivingBeaconOnMap(dest.Map);
            if (beacon != null)
            {
                beacon.MeasureZone(out currentPacksInZone, out physicalFreeCapacity);
                receiverLimit = beacon.ReceivingLimit;
                receiverPaused = beacon.Paused;
                RegisterFacility(
                    dest.ID, dest.Map.uniqueID, ImperialFacilityRole.Receiving,
                    receiverLimit, receiverPaused, currentPacksInZone, physicalFreeCapacity);
            }
            else
            {
                IntVec3 center = ImperialLogisticsUtility.FallbackUnloadingCenter(dest.Map);
                ImperialLogisticsUtility.MeasureUnloadingZone(
                    dest.Map,
                    center,
                    ImperialLogisticsConstants.ReceivingZoneRadius,
                    out currentPacksInZone,
                    out physicalFreeCapacity);
                receiverLimit = ImperialLogisticsConstants.DefaultReceivingLimit;
                receiverPaused = false;
            }
        }
        else
        {
            ImperialFacilityRecord rec = FindFacilityRecord(destinationSettlementId, ImperialFacilityRole.Receiving);
            if (rec != null)
            {
                currentPacksInZone = rec.lastKnownPacksInZone;
                receiverLimit = rec.receivingLimit;
                physicalFreeCapacity = rec.lastKnownFreeCapacity;
                receiverPaused = rec.receivingPaused;
            }
            else
            {
                receiverLimit = ImperialLogisticsConstants.DefaultReceivingLimit;
                physicalFreeCapacity = receiverLimit;
                receiverPaused = false;
            }
        }

        if (receiverPaused)
        {
            availableCapacity = 0;
            return true;
        }

        int reserved = ledger.ReservedInTransitFor(destinationSettlementId);
        availableCapacity = ImperialShipmentRules.ComputeAvailableReceiverCapacity(
            currentPacksInZone, receiverLimit, physicalFreeCapacity, reserved);
        return true;
    }

    public bool TryLaunchShipment(
        Building_ImperialDispatchTerminal terminal,
        bool manualLaunch,
        out string failureReason)
    {
        failureReason = string.Empty;
        if (terminal == null || terminal.Destroyed || !terminal.Spawned || terminal.Map == null)
        {
            failureReason = "PoluxKeeper_ImperialBlock_Unavailable".Translate();
            return false;
        }

        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
        {
            failureReason = ImperialLogisticsUtility.RejectionReasonText(serviceStatus, terminal.Map);
            return false;
        }

        if (terminal.Paused && !manualLaunch)
        {
            failureReason = "PoluxKeeper_ImperialBlock_Paused".Translate();
            return false;
        }

        Settlement origin = ImperialLogisticsUtility.SettlementForMap(terminal.Map);
        if (origin == null || origin.Faction != Faction.OfPlayer)
        {
            failureReason = "PoluxKeeper_ImperialReject_NotSettlement".Translate();
            return false;
        }

        Settlement dest = ImperialLogisticsUtility.FindSettlementById(terminal.DestinationSettlementId);
        if (!IsValidReceivingDestination(origin.ID, dest))
        {
            failureReason = "PoluxKeeper_ImperialBlock_NoDestination".Translate();
            return false;
        }

        if (!TryGetReceiverCapacity(
                dest.ID,
                out int currentPacks,
                out int receiverLimit,
                out int physicalFree,
                out bool receiverPaused,
                out int availableCapacity))
        {
            failureReason = "PoluxKeeper_ImperialBlock_NoDestination".Translate();
            return false;
        }

        if (receiverPaused)
        {
            failureReason = "PoluxKeeper_ImperialHold_Paused".Translate();
            return false;
        }

        int minPacks = manualLaunch
            ? ImperialLogisticsConstants.MinEarlyShipmentPacks
            : ImperialLogisticsConstants.MinShipmentPacks;

        int buffered = terminal.BufferedWastepackCount;
        if (buffered < minPacks)
        {
            failureReason = "PoluxKeeper_ImperialBlock_BelowMin".Translate(
                buffered, minPacks);
            return false;
        }

        int batch = ImperialShipmentRules.ComputeDispatchBatchSize(
            buffered, terminal.LaunchThreshold, availableCapacity, manualLaunch);
        if (batch < minPacks)
        {
            if (availableCapacity < minPacks)
            {
                failureReason = "PoluxKeeper_ImperialBlock_DestFull".Translate(
                    dest.LabelCap, availableCapacity);
            }
            else
            {
                failureReason = "PoluxKeeper_ImperialBlock_BelowThreshold".Translate(
                    buffered, terminal.LaunchThreshold);
            }
            return false;
        }

        int now = Find.TickManager.TicksGame;
        float dist = Find.WorldGrid.ApproxDistanceInTiles(origin.Tile, dest.Tile);
        int flightTicks = ImperialShipmentRules.EstimateFlightTicks(dist);

        // Atomically reserve receiver capacity and create the shipment record
        // BEFORE removing packs; if pack extraction fails for any reason, cancel.
        ImperialShipmentEntry entry = ledger.TryReserveAndCreateShipment(
            origin.ID,
            dest.ID,
            batch,
            currentPacks,
            receiverLimit,
            physicalFree,
            now,
            now + flightTicks);

        if (entry == null)
        {
            failureReason = "PoluxKeeper_ImperialBlock_DestFull".Translate(
                dest.LabelCap, availableCapacity);
            return false;
        }

        if (!terminal.TryConsumeExactWastepacks(batch))
        {
            entry.State = ImperialShipmentState.Cancelled;
            failureReason = "PoluxKeeper_ImperialBlock_BufferMismatch".Translate();
            return false;
        }

        terminal.PlayDepartureEffect();
        EnsureWorldObjectForShipment(entry);
        ledger.PruneCompleted();

        Messages.Message(
            "PoluxKeeper_ImperialMsg_Dispatched".Translate(batch, origin.LabelCap, dest.LabelCap),
            new GlobalTargetInfo(terminal),
            MessageTypeDefOf.NeutralEvent,
            historical: false);

        return true;
    }

    public bool TryDeliverShipment(ImperialShipmentEntry entry)
    {
        if (entry == null || !entry.IsActive)
            return false;

        int now = Find.TickManager.TicksGame;
        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
        {
            ledger.TryMarkHolding(entry.ShipmentId, ImperialHoldReason.EmpireHostile,
                now + ImperialLogisticsConstants.HoldingRetryIntervalTicks);
            SyncWorldObjectTile(entry);
            return false;
        }

        Settlement dest = ImperialLogisticsUtility.FindSettlementById(entry.DestinationSettlementId);
        if (dest == null || dest.Destroyed || dest.Faction != Faction.OfPlayer)
        {
            ledger.TryMarkHolding(entry.ShipmentId, ImperialHoldReason.DestinationDestroyed, 0);
            SyncWorldObjectTile(entry);
            return false;
        }

        if (!dest.HasMap || dest.Map == null)
        {
            ledger.TryMarkHolding(entry.ShipmentId, ImperialHoldReason.DestinationUnloaded,
                now + ImperialLogisticsConstants.HoldingRetryIntervalTicks);
            SyncWorldObjectTile(entry);
            return false;
        }

        Building_ImperialReceivingBeacon beacon =
            ImperialLogisticsUtility.FindReceivingBeaconOnMap(dest.Map);
        IntVec3 unloadCenter = IntVec3.Invalid;
        int receiverLimit = ImperialLogisticsConstants.DefaultReceivingLimit;
        int currentPacks;
        int physicalFree;

        if (beacon != null && !beacon.Destroyed && beacon.Spawned)
        {
            if (beacon.Paused)
            {
                ledger.TryMarkHolding(entry.ShipmentId, ImperialHoldReason.DestinationPaused,
                    now + ImperialLogisticsConstants.HoldingRetryIntervalTicks);
                SyncWorldObjectTile(entry);
                return false;
            }

            beacon.MeasureZone(out currentPacks, out physicalFree);
            receiverLimit = beacon.ReceivingLimit;
        }
        else
        {
            unloadCenter = ImperialLogisticsUtility.FallbackUnloadingCenter(dest.Map);
            ImperialLogisticsUtility.MeasureUnloadingZone(
                dest.Map,
                unloadCenter,
                ImperialLogisticsConstants.ReceivingZoneRadius,
                out currentPacks,
                out physicalFree);
        }

        int limitRemaining = receiverLimit - currentPacks;
        if (limitRemaining < entry.PackCount)
        {
            ledger.TryMarkHolding(entry.ShipmentId, ImperialHoldReason.DestinationFull,
                now + ImperialLogisticsConstants.HoldingRetryIntervalTicks);
            SyncWorldObjectTile(entry);
            return false;
        }

        if (physicalFree < entry.PackCount)
        {
            ledger.TryMarkHolding(entry.ShipmentId, ImperialHoldReason.DestinationBlocked,
                now + ImperialLogisticsConstants.HoldingRetryIntervalTicks);
            SyncWorldObjectTile(entry);
            return false;
        }

        // Exactly-once transition BEFORE spawning items so a re-entrant tick
        // or reload can never double-deliver.
        if (!ledger.TryMarkDelivered(entry.ShipmentId))
            return false;

        int placed;
        IntVec3 deliveryPosition;
        if (beacon != null && !beacon.Destroyed && beacon.Spawned)
        {
            placed = beacon.UnloadExactWastepacks(entry.PackCount);
            deliveryPosition = beacon.Position;
        }
        else
        {
            placed = ImperialLogisticsUtility.UnloadExactWastepacks(
                dest.Map,
                unloadCenter,
                ImperialLogisticsConstants.ReceivingZoneRadius,
                entry.PackCount);
            deliveryPosition = unloadCenter;
        }

        if (placed != entry.PackCount)
        {
            Log.Error($"[PoluxKeeper] Imperial shipment #{entry.ShipmentId}: expected {entry.PackCount} packs placed, got {placed}.");
        }

        RemoveWorldObjectForShipment(entry);
        ledger.PruneCompleted();

        Messages.Message(
            "PoluxKeeper_ImperialMsg_Delivered".Translate(entry.PackCount, dest.LabelCap),
            new GlobalTargetInfo(deliveryPosition, dest.Map),
            MessageTypeDefOf.NeutralEvent,
            historical: false);

        AwardSurvivalMealsForDelivery(dest.Map, deliveryPosition, dest, placed);
        RecordOriginPacksDelivered(entry.OriginSettlementId, placed);

        return true;
    }

    public ImperialCivicProgressRecord GetCivicProgress(int settlementId)
    {
        if (settlementId < 0 || civicGrants == null)
            return null;
        for (int i = 0; i < civicGrants.Count; i++)
        {
            ImperialCivicProgressRecord r = civicGrants[i];
            if (r != null && r.settlementId == settlementId)
                return r;
        }
        return null;
    }

    public static int GetCivicThresholdForMap(Map map, CivicTier tier = CivicTier.MessHall)
    {
        int mapArea = map != null ? map.Area : 0;
        return ImperialCivicRules.ComputeTierThreshold(
            mapArea, tier, ImperialCivicConstants.DefaultCellsPerWastepack);
    }

    public CivicTier GetCivicUnlockedTierForMap(Map map)
    {
        if (map == null)
            return CivicTier.None;
        Settlement origin = ImperialLogisticsUtility.SettlementForMap(map);
        if (origin == null)
            return CivicTier.None;
        ImperialCivicProgressRecord record = GetCivicProgress(origin.ID);
        int shipped = record != null ? record.cumulativeShippedPacks : 0;
        return ImperialCivicRules.ComputeUnlockedTier(
            shipped, map.Area, ImperialCivicConstants.DefaultCellsPerWastepack);
    }

    private ImperialCivicProgressRecord GetOrCreateCivicProgress(int settlementId)
    {
        ImperialCivicProgressRecord existing = GetCivicProgress(settlementId);
        if (existing != null)
            return existing;

        var record = new ImperialCivicProgressRecord
        {
            settlementId = settlementId,
            cumulativeShippedPacks = 0,
            charterAwarded = false,
            charterDropped = false
        };
        civicGrants.Add(record);
        return record;
    }

    private void RecordOriginPacksDelivered(int originSettlementId, int deliveredPacks)
    {
        if (originSettlementId < 0 || deliveredPacks <= 0)
            return;

        ImperialCivicProgressRecord record = GetOrCreateCivicProgress(originSettlementId);
        record.cumulativeShippedPacks += deliveredPacks;

        if (record.charterAwarded)
            return;

        Settlement origin = ImperialLogisticsUtility.FindSettlementById(originSettlementId);
        int threshold = origin != null && origin.HasMap && origin.Map != null
            ? GetCivicThresholdForMap(origin.Map)
            : ImperialCivicConstants.MaxMilestoneWastepacks;

        if (record.cumulativeShippedPacks >= threshold)
        {
            record.charterAwarded = true;
            TryDropCivicCharter(record);
        }
    }

    private bool TryDropCivicCharter(ImperialCivicProgressRecord record)
    {
        if (record == null || record.charterDropped)
            return false;

        ThingDef charterDef = ImperialLogisticsUtility.CivicCharterDef;
        if (charterDef == null)
            return false;

        if (ImperialLogisticsUtility.CheckOperationalServiceStatus() != EligibilityRejectionReason.None)
            return false;

        Settlement origin = ImperialLogisticsUtility.FindSettlementById(record.settlementId);
        if (origin == null || origin.Destroyed || origin.Faction != Faction.OfPlayer ||
            !origin.HasMap || origin.Map == null)
        {
            return false;
        }

        Map map = origin.Map;
        Building_ImperialDispatchTerminal terminal =
            ImperialLogisticsUtility.FindDispatchTerminalOnMap(map);
        IntVec3 anchor = terminal != null ? terminal.Position : DropCellFinder.TradeDropSpot(map);

        if (!DropCellFinder.TryFindDropSpotNear(
                anchor, map, out IntVec3 dropSpot,
                allowFogged: false, canRoofPunch: false, allowIndoors: false))
        {
            dropSpot = DropCellFinder.TradeDropSpot(map);
        }

        if (!dropSpot.IsValid || !dropSpot.InBounds(map))
            return false;

        Thing charter = ThingMaker.MakeThing(charterDef);

        Faction empire = ImperialLogisticsUtility.GetEmpireFaction();
        DropPodUtility.DropThingsNear(
            dropSpot,
            map,
            new List<Thing> { charter },
            openDelay: 60,
            canInstaDropDuringInit: false,
            leaveSlag: false,
            canRoofPunch: false,
            forbid: false,
            allowFogged: false,
            faction: empire);

        record.charterDropped = true;

        TaggedString grantBody = "PoluxKeeper_ImperialCivic_LetterGrantBody".Translate(
            origin.LabelCap, record.cumulativeShippedPacks);
        LookTargets lookTargets = new LookTargets(dropSpot, map);

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_ImperialCivic_LetterGrantTitle".Translate(),
            grantBody,
            LetterDefOf.PositiveEvent,
            lookTargets);

        PresentCivicGrantAnnouncement(grantBody);

        return true;
    }

    private static void PresentCivicGrantAnnouncement(TaggedString body)
    {
        Find.TickManager?.Pause();
        if (Find.WindowStack == null)
            return;

        var dialog = new Dialog_MessageBox(
            text: body,
            buttonAText: "PoluxKeeper_ImperialCivic_DialogAccept".Translate(),
            buttonAAction: null,
            title: "PoluxKeeper_ImperialCivic_DialogGrantTitle".Translate())
        {
            forcePause = true,
            absorbInputAroundWindow = true,
            closeOnClickedOutside = false,
            interactionDelay = 0.75f
        };

        Find.WindowStack.Add(dialog);
    }

    private void AwardSurvivalMealsForDelivery(
        Map map,
        IntVec3 position,
        Settlement dest,
        int deliveredPacks)
    {
        int ratio = PoluxKeeper.Settings?.wastepacksPerSurvivalMeal ?? 0;
        if (ratio <= 0 || deliveredPacks <= 0 || map == null || !position.IsValid)
            return;

        int totalPacks = pendingSurvivalMealWastepacks + deliveredPacks;
        int mealCount = totalPacks / ratio;
        if (mealCount <= 0)
        {
            pendingSurvivalMealWastepacks = totalPacks;
            return;
        }

        ThingDef mealDef = ThingDefOf.MealSurvivalPack;
        if (mealDef == null)
        {
            pendingSurvivalMealWastepacks = totalPacks;
            return;
        }

        int remaining = mealCount;
        int spawned = 0;
        while (remaining > 0)
        {
            int stack = System.Math.Min(remaining, mealDef.stackLimit);
            Thing meal = ThingMaker.MakeThing(mealDef);
            meal.stackCount = stack;
            if (GenPlace.TryPlaceThing(meal, position, map, ThingPlaceMode.Near))
            {
                spawned += stack;
            }
            else
            {
                meal.Destroy(DestroyMode.Vanish);
                break;
            }
            remaining -= stack;
        }

        pendingSurvivalMealWastepacks = totalPacks - (spawned * ratio);

        if (spawned > 0)
        {
            map.GetComponent<EcoQuestMapComponent>()?.NoteFreightMealsDelivered(spawned);
            Messages.Message(
                "PoluxKeeper_ImperialMsg_MealReward".Translate(spawned, deliveredPacks, dest.LabelCap),
                new GlobalTargetInfo(position, map),
                MessageTypeDefOf.PositiveEvent,
                historical: false);
        }
    }

    public bool TryRerouteHoldingShipment(int shipmentId, Settlement newDestination)
    {
        ImperialShipmentEntry entry = ledger.Find(shipmentId);
        if (entry == null || entry.State != ImperialShipmentState.Holding || newDestination == null)
            return false;

        bool isPlayer = newDestination.Faction == Faction.OfPlayer;
        bool hasBeacon = HasCommissionedFacility(newDestination.ID, ImperialFacilityRole.Receiving);
        bool hasDispatch = HasCommissionedFacility(newDestination.ID, ImperialFacilityRole.Dispatch);

        int now = Find.TickManager.TicksGame;
        WorldObject_ImperialWasteFreight wo = FindWorldObject(entry.WorldObjectId);
        PlanetTile fromTile = wo != null ? wo.Tile : newDestination.Tile;
        float dist = Find.WorldGrid.ApproxDistanceInTiles(fromTile, newDestination.Tile);
        int flightTicks = ImperialShipmentRules.EstimateFlightTicks(dist);

        if (!ledger.TryRerouteHolding(
                shipmentId,
                newDestination.ID,
                isPlayer,
                hasBeacon,
                hasDispatch,
                now,
                now + flightTicks))
        {
            return false;
        }

        if (wo != null)
            wo.ConfigureFlight(fromTile, newDestination.Tile);
        else
            EnsureWorldObjectForShipment(entry);

        Messages.Message(
            "PoluxKeeper_ImperialMsg_Rerouted".Translate(entry.PackCount, newDestination.LabelCap),
            new GlobalTargetInfo(newDestination),
            MessageTypeDefOf.NeutralEvent,
            historical: false);
        return true;
    }

    public List<ImperialShipmentEntry> GetHoldingShipmentsForOrigin(int originSettlementId)
    {
        var list = new List<ImperialShipmentEntry>();
        for (int i = 0; i < ledger.Entries.Count; i++)
        {
            ImperialShipmentEntry e = ledger.Entries[i];
            if (e.State == ImperialShipmentState.Holding && e.OriginSettlementId == originSettlementId)
                list.Add(e);
        }
        return list;
    }

    public List<ImperialShipmentEntry> GetHoldingShipmentsForDestination(int destSettlementId)
    {
        var list = new List<ImperialShipmentEntry>();
        for (int i = 0; i < ledger.Entries.Count; i++)
        {
            ImperialShipmentEntry e = ledger.Entries[i];
            if (e.State == ImperialShipmentState.Holding && e.DestinationSettlementId == destSettlementId)
                list.Add(e);
        }
        return list;
    }

    public bool TryGetNextInboundShipmentFor(
        int destinationSettlementId,
        out ImperialShipmentEntry earliestInTransit)
    {
        earliestInTransit = null;
        if (destinationSettlementId < 0)
            return false;

        IReadOnlyList<ImperialShipmentEntry> entries = ledger.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            ImperialShipmentEntry entry = entries[i];
            if (entry == null
                || entry.State != ImperialShipmentState.InTransit
                || entry.DestinationSettlementId != destinationSettlementId)
            {
                continue;
            }

            if (earliestInTransit == null || entry.ArrivalTick < earliestInTransit.ArrivalTick)
                earliestInTransit = entry;
        }

        return earliestInTransit != null;
    }

    private ImperialFacilityRecord FindFacilityRecord(int settlementId, ImperialFacilityRole role)
    {
        for (int i = 0; i < facilities.Count; i++)
        {
            ImperialFacilityRecord r = facilities[i];
            if (r != null && r.settlementId == settlementId && r.role == role)
                return r;
        }
        return null;
    }

    private void EnsureWorldObjectForShipment(ImperialShipmentEntry entry)
    {
        if (entry == null || !entry.IsActive)
            return;

        WorldObject_ImperialWasteFreight existing = FindWorldObject(entry.WorldObjectId);
        if (existing != null && !existing.Destroyed)
            return;

        WorldObjectDef def = ImperialLogisticsUtility.FreightWorldObjectDef;
        if (def == null)
            return;

        Settlement origin = ImperialLogisticsUtility.FindSettlementById(entry.OriginSettlementId);
        Settlement dest = ImperialLogisticsUtility.FindSettlementById(entry.DestinationSettlementId);
        PlanetTile startTile = origin != null ? origin.Tile : (dest != null ? dest.Tile : PlanetTile.Invalid);
        PlanetTile endTile = dest != null ? dest.Tile : startTile;
        if (!startTile.Valid)
            return;

        var wo = (WorldObject_ImperialWasteFreight)WorldObjectMaker.MakeWorldObject(def);
        wo.Tile = entry.State == ImperialShipmentState.Holding && endTile.Valid ? endTile : startTile;
        wo.SetFaction(ImperialLogisticsUtility.GetEmpireFaction() ?? Faction.OfPlayer);
        wo.Initialize(entry.ShipmentId, startTile, endTile);
        Find.WorldObjects.Add(wo);
        entry.WorldObjectId = wo.ID;
    }

    private void SyncWorldObjectTile(ImperialShipmentEntry entry)
    {
        WorldObject_ImperialWasteFreight wo = FindWorldObject(entry.WorldObjectId);
        if (wo == null)
        {
            EnsureWorldObjectForShipment(entry);
            return;
        }

        Settlement dest = ImperialLogisticsUtility.FindSettlementById(entry.DestinationSettlementId);
        if (dest != null && !dest.Destroyed && dest.Tile.Valid)
            wo.Tile = dest.Tile;
    }

    private void RemoveWorldObjectForShipment(ImperialShipmentEntry entry)
    {
        WorldObject_ImperialWasteFreight wo = FindWorldObject(entry.WorldObjectId);
        if (wo != null && !wo.Destroyed)
            wo.Destroy();
        entry.WorldObjectId = -1;
    }

    private static WorldObject_ImperialWasteFreight FindWorldObject(int worldObjectId)
    {
        if (worldObjectId < 0 || Find.WorldObjects == null)
            return null;
        List<WorldObject> all = Find.WorldObjects.AllWorldObjects;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] is WorldObject_ImperialWasteFreight f && f.ID == worldObjectId)
                return f;
        }
        return null;
    }
}
