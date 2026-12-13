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

namespace BetterRimworlds.PoluxKeeper;

public enum ImperialFacilityRole
{
    Dispatch = 0,
    Receiving = 1
}

public enum ImperialConstructionState
{
    Requested = 0,
    AwaitingSupplies = 1,
    UnderConstruction = 2,
    Commissioned = 3,
    Blocked = 4,
    FailedRecoverable = 5,
    Cancelled = 6,
    AwaitingSiteClear = 7,
    Disassembling = 8
}

public enum ImperialTerminalState
{
    Commissioned = 0,
    Loading = 1,
    Ready = 2,
    InTransit = 3,
    Paused = 4,
    Blocked = 5,
    Suspended = 6
}

public enum ImperialBeaconState
{
    Commissioned = 0,
    Receiving = 1,
    Full = 2,
    Paused = 3,
    Blocked = 4,
    Suspended = 5
}

public enum ImperialShipmentState
{
    InTransit = 0,
    Holding = 1,
    Delivered = 2,
    Cancelled = 3
}

public enum ImperialHoldReason
{
    None = 0,
    DestinationFull = 1,
    DestinationBlocked = 2,
    DestinationUnloaded = 3,
    DestinationDestroyed = 4,
    DestinationPaused = 5,
    EmpireHostile = 6
}

public enum EligibilityRejectionReason
{
    None = 0,
    RequiresBiotech = 1,
    RequiresRoyalty = 2,
    NoEmpireFaction = 3,
    EmpireHostile = 4,
    InsufficientGoodwill = 5,
    NotPlayerSettlement = 6,
    FacilityLimitReached = 7,
    ConflictingRoleOnMap = 8,
    InsufficientMapPollution = 9,
    InvalidLocation = 10
}

public static class ImperialLogisticsConstants
{
    public const int MinGoodwillForRequest = 50;
    public const int MinEarlyShipmentPacks = 100;
    public const int MinShipmentPacks = 250;
    public const int MaxShipmentPacks = 500;
    public const int DefaultShipmentThreshold = 500;
    public const int MaxTerminalBufferPacks = 500;
    public const int DefaultReceivingLimit = 1000;
    public const int MinReceivingLimit = 250;
    public const int MaxReceivingLimit = 5000;
    public const int WastepackStackLimit = 5;
    public const int ReceivingZoneRadius = 7;

    // Imperial-supplied construction costs (never charged to the player).
    public const int DispatchSteelRequired = 120;
    public const int DispatchComponentsRequired = 4;
    public const float DispatchWorkTotal = 1800f;

    public const int ReceivingSteelRequired = 60;
    public const int ReceivingComponentsRequired = 2;
    public const float ReceivingWorkTotal = 900f;

    // Bounded recovery limits so projects never get permanently stuck
    // and cannot be farmed for infinite Imperial materials.
    public const int MaxResupplyAttempts = 3;
    public const int MaxCrewDispatches = 3;
    public const int InitialDispatchDelayTicks = 240;
    public const int RetryCooldownTicks = 2500;
    public const int HoldingRetryIntervalTicks = 2500;
    public const int MinFlightTicks = 600;
    public const int TicksPerWorldTile = 120;
}

public static class ImperialEligibility
{
    // Exact integer check matching poluxgrove-stats: polluted / map.Area > 0.5.
    // Exactly 50% (e.g. 31,250 / 62,500) is NOT eligible; 31,251 / 62,500 IS.
    public static bool IsStrictlyOverHalfPolluted(int pollutedCells, int totalMapCells)
    {
        if (totalMapCells <= 0 || pollutedCells <= 0)
            return false;
        return (long)pollutedCells * 2L > (long)totalMapCells;
    }

    public static double GroundPollutionPercent(int pollutedCells, int totalMapCells)
    {
        if (totalMapCells <= 0 || pollutedCells <= 0)
            return 0.0;
        double pct = 100.0 * pollutedCells / totalMapCells;
        return pct > 100.0 ? 100.0 : pct;
    }

    public static EligibilityRejectionReason CheckRequestEligibility(
        ImperialFacilityRole role,
        bool biotechActive,
        bool royaltyActive,
        bool empireExists,
        bool empireHostile,
        int empireGoodwill,
        bool isPlayerSettlement,
        int pollutedCells,
        int totalMapCells,
        bool alreadyHasSameRoleOnMap,
        bool hasConflictingRoleOnMap)
    {
        if (!biotechActive)
            return EligibilityRejectionReason.RequiresBiotech;
        if (!royaltyActive)
            return EligibilityRejectionReason.RequiresRoyalty;
        if (!empireExists)
            return EligibilityRejectionReason.NoEmpireFaction;
        if (empireHostile)
            return EligibilityRejectionReason.EmpireHostile;
        if (empireGoodwill < ImperialLogisticsConstants.MinGoodwillForRequest)
            return EligibilityRejectionReason.InsufficientGoodwill;
        if (!isPlayerSettlement)
            return EligibilityRejectionReason.NotPlayerSettlement;
        if (alreadyHasSameRoleOnMap)
            return EligibilityRejectionReason.FacilityLimitReached;
        if (hasConflictingRoleOnMap)
            return EligibilityRejectionReason.ConflictingRoleOnMap;

        if (role == ImperialFacilityRole.Dispatch &&
            !IsStrictlyOverHalfPolluted(pollutedCells, totalMapCells))
        {
            return EligibilityRejectionReason.InsufficientMapPollution;
        }

        return EligibilityRejectionReason.None;
    }

    // Once commissioned, cleaning below 50% or goodwill dropping from +50 to +49
    // does NOT destroy or suspend the facility. Only missing DLC, missing Empire,
    // or active hostility suspends Imperial service safely.
    public static EligibilityRejectionReason CheckOperationalServiceStatus(
        bool biotechActive,
        bool royaltyActive,
        bool empireExists,
        bool empireHostile)
    {
        if (!biotechActive)
            return EligibilityRejectionReason.RequiresBiotech;
        if (!royaltyActive)
            return EligibilityRejectionReason.RequiresRoyalty;
        if (!empireExists)
            return EligibilityRejectionReason.NoEmpireFaction;
        if (empireHostile)
            return EligibilityRejectionReason.EmpireHostile;
        return EligibilityRejectionReason.None;
    }

    // Destination must be a different, player-owned settlement with a commissioned
    // Receiving Beacon and no Dispatch Terminal (prevents cyclic re-export loops).
    public static bool CanAssignDestination(
        int originSettlementId,
        int destinationSettlementId,
        bool destinationIsPlayerOwned,
        bool destinationHasCommissionedBeacon,
        bool destinationHasDispatchTerminal)
    {
        if (originSettlementId < 0 || destinationSettlementId < 0)
            return false;
        if (originSettlementId == destinationSettlementId)
            return false;
        if (!destinationIsPlayerOwned)
            return false;
        if (!destinationHasCommissionedBeacon)
            return false;
        if (destinationHasDispatchTerminal)
            return false;
        return true;
    }
}

public static class ImperialShipmentRules
{
    public static int ClampThreshold(int threshold)
    {
        if (threshold < ImperialLogisticsConstants.MinShipmentPacks)
            return ImperialLogisticsConstants.MinShipmentPacks;
        if (threshold > ImperialLogisticsConstants.MaxShipmentPacks)
            return ImperialLogisticsConstants.MaxShipmentPacks;
        return threshold;
    }

    public static int ClampReceivingLimit(int limit)
    {
        if (limit < ImperialLogisticsConstants.MinReceivingLimit)
            return ImperialLogisticsConstants.MinReceivingLimit;
        if (limit > ImperialLogisticsConstants.MaxReceivingLimit)
            return ImperialLogisticsConstants.MaxReceivingLimit;
        return limit;
    }

    // Available capacity accounts for packs already in the receiving zone,
    // physical free space in the zone, and all in-transit/holding reservations
    // targeting this receiver so simultaneous origins cannot overbook it.
    public static int ComputeAvailableReceiverCapacity(
        int currentPacksInZone,
        int receiverLimit,
        int physicalFreeCapacityInPacks,
        int reservedInTransitPacks)
    {
        int clampedLimit = ClampReceivingLimit(receiverLimit);
        int limitRemaining = clampedLimit - Math.Max(0, currentPacksInZone) - Math.Max(0, reservedInTransitPacks);
        int physicalRemaining = Math.Max(0, physicalFreeCapacityInPacks) - Math.Max(0, reservedInTransitPacks);
        int available = Math.Min(limitRemaining, physicalRemaining);
        return available > 0 ? available : 0;
    }

    // Returns 0 if no valid shipment can depart; otherwise returns an exact batch
    // size in [100, 500] for manual early launches or [250, 500] for automatic
    // launches. Never exceeds 500, and leaves any excess in the terminal buffer.
    public static int ComputeDispatchBatchSize(
        int bufferedPacks,
        int configuredThreshold,
        int receiverAvailableCapacity,
        bool manualLaunch)
    {
        int minPacks = manualLaunch
            ? ImperialLogisticsConstants.MinEarlyShipmentPacks
            : ImperialLogisticsConstants.MinShipmentPacks;

        if (bufferedPacks < minPacks)
            return 0;

        int threshold = ClampThreshold(configuredThreshold);
        if (!manualLaunch && bufferedPacks < threshold)
            return 0;

        if (receiverAvailableCapacity < minPacks)
            return 0;

        int desiredCap = manualLaunch
            ? ImperialLogisticsConstants.MaxShipmentPacks
            : threshold;
        int batch = Math.Min(bufferedPacks, Math.Min(desiredCap, ImperialLogisticsConstants.MaxShipmentPacks));
        batch = Math.Min(batch, receiverAvailableCapacity);

        return batch >= minPacks ? batch : 0;
    }

    public static int EstimateFlightTicks(float worldTileDistance)
    {
        if (worldTileDistance < 0f || float.IsNaN(worldTileDistance) || float.IsInfinity(worldTileDistance))
            worldTileDistance = 0f;
        int ticks = (int)Math.Round(worldTileDistance * ImperialLogisticsConstants.TicksPerWorldTile);
        return ticks < ImperialLogisticsConstants.MinFlightTicks
            ? ImperialLogisticsConstants.MinFlightTicks
            : ticks;
    }
}

public sealed class ImperialShipmentEntry
{
    public int ShipmentId;
    public int OriginSettlementId;
    public int DestinationSettlementId;
    public int PackCount;
    public int DepartureTick;
    public int ArrivalTick;
    public int NextRetryTick;
    public ImperialShipmentState State;
    public ImperialHoldReason HoldReason;
    public int WorldObjectId = -1;

    public bool IsActive =>
        State == ImperialShipmentState.InTransit ||
        State == ImperialShipmentState.Holding;
}

// Pure, deterministic exactly-once shipment accounting ledger.
// RimWorld's ImperialLogisticsWorldComponent delegates all accounting and
// state transitions here and serializes the entries via Scribe.
public sealed class ImperialShipmentLedger
{
    private int nextShipmentId = 1;
    private readonly List<ImperialShipmentEntry> entries = new List<ImperialShipmentEntry>();

    public int NextShipmentId
    {
        get => nextShipmentId;
        set => nextShipmentId = value > 0 ? value : 1;
    }

    public IReadOnlyList<ImperialShipmentEntry> Entries => entries;

    public void LoadEntries(IEnumerable<ImperialShipmentEntry> loaded, int savedNextId)
    {
        entries.Clear();
        int maxId = 0;
        if (loaded != null)
        {
            foreach (ImperialShipmentEntry entry in loaded)
            {
                if (entry == null || entry.ShipmentId <= 0)
                    continue;
                entries.Add(entry);
                if (entry.ShipmentId > maxId)
                    maxId = entry.ShipmentId;
            }
        }
        nextShipmentId = Math.Max(Math.Max(1, savedNextId), maxId + 1);
    }

    public ImperialShipmentEntry Find(int shipmentId)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].ShipmentId == shipmentId)
                return entries[i];
        }
        return null;
    }

    public int ReservedInTransitFor(int destinationSettlementId)
    {
        if (destinationSettlementId < 0)
            return 0;
        int total = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            ImperialShipmentEntry e = entries[i];
            if (e.IsActive && e.DestinationSettlementId == destinationSettlementId)
                total += e.PackCount;
        }
        return total;
    }

    public int TotalActivePacks()
    {
        int total = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].IsActive)
                total += entries[i].PackCount;
        }
        return total;
    }

    public int CountActiveFrom(int originSettlementId)
    {
        int count = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            ImperialShipmentEntry e = entries[i];
            if (e.IsActive && e.OriginSettlementId == originSettlementId)
                count++;
        }
        return count;
    }

    public int ActivePacksFrom(int originSettlementId)
    {
        int total = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            ImperialShipmentEntry e = entries[i];
            if (e.IsActive && e.OriginSettlementId == originSettlementId)
                total += e.PackCount;
        }
        return total;
    }

    public int CountActiveTo(int destinationSettlementId)
    {
        int count = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            ImperialShipmentEntry e = entries[i];
            if (e.IsActive && e.DestinationSettlementId == destinationSettlementId)
                count++;
        }
        return count;
    }

    // Atomically validates capacity and creates a new InTransit shipment.
    // Returns null if capacity is insufficient or arguments violate invariants.
    public ImperialShipmentEntry TryReserveAndCreateShipment(
        int originSettlementId,
        int destinationSettlementId,
        int packCount,
        int currentPacksAtReceiver,
        int receiverLimit,
        int receiverPhysicalFreePacks,
        int departureTick,
        int arrivalTick)
    {
        if (originSettlementId < 0 || destinationSettlementId < 0 ||
            originSettlementId == destinationSettlementId)
            return null;

        if (packCount < ImperialLogisticsConstants.MinEarlyShipmentPacks ||
            packCount > ImperialLogisticsConstants.MaxShipmentPacks)
            return null;

        int reserved = ReservedInTransitFor(destinationSettlementId);
        int available = ImperialShipmentRules.ComputeAvailableReceiverCapacity(
            currentPacksAtReceiver, receiverLimit, receiverPhysicalFreePacks, reserved);
        if (available < packCount)
            return null;

        var entry = new ImperialShipmentEntry
        {
            ShipmentId = nextShipmentId++,
            OriginSettlementId = originSettlementId,
            DestinationSettlementId = destinationSettlementId,
            PackCount = packCount,
            DepartureTick = departureTick,
            ArrivalTick = Math.Max(departureTick + 1, arrivalTick),
            NextRetryTick = 0,
            State = ImperialShipmentState.InTransit,
            HoldReason = ImperialHoldReason.None,
            WorldObjectId = -1
        };
        entries.Add(entry);
        return entry;
    }

    public bool TryMarkHolding(int shipmentId, ImperialHoldReason reason, int nextRetryTick)
    {
        ImperialShipmentEntry entry = Find(shipmentId);
        if (entry == null || !entry.IsActive)
            return false;

        entry.State = ImperialShipmentState.Holding;
        entry.HoldReason = reason;
        entry.NextRetryTick = nextRetryTick;
        return true;
    }

    // Exactly-once delivery transition. Returns true ONLY on the first delivery.
    public bool TryMarkDelivered(int shipmentId)
    {
        ImperialShipmentEntry entry = Find(shipmentId);
        if (entry == null || !entry.IsActive)
            return false;

        entry.State = ImperialShipmentState.Delivered;
        entry.HoldReason = ImperialHoldReason.None;
        return true;
    }

    public bool TryRerouteHolding(
        int shipmentId,
        int newDestinationSettlementId,
        bool newDestIsPlayerOwned,
        bool newDestHasCommissionedBeacon,
        bool newDestHasDispatchTerminal,
        int currentTick,
        int newArrivalTick)
    {
        ImperialShipmentEntry entry = Find(shipmentId);
        if (entry == null || entry.State != ImperialShipmentState.Holding)
            return false;

        if (!ImperialEligibility.CanAssignDestination(
                entry.OriginSettlementId,
                newDestinationSettlementId,
                newDestIsPlayerOwned,
                newDestHasCommissionedBeacon,
                newDestHasDispatchTerminal))
            return false;

        entry.DestinationSettlementId = newDestinationSettlementId;
        entry.DepartureTick = currentTick;
        entry.ArrivalTick = Math.Max(currentTick + 1, newArrivalTick);
        entry.State = ImperialShipmentState.InTransit;
        entry.HoldReason = ImperialHoldReason.None;
        entry.NextRetryTick = 0;
        return true;
    }

    public int PruneCompleted(int keepRecentCount = 20)
    {
        int completed = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            if (!entries[i].IsActive)
                completed++;
        }
        int toRemove = completed - Math.Max(0, keepRecentCount);
        if (toRemove <= 0)
            return 0;

        int removed = 0;
        for (int i = 0; i < entries.Count && removed < toRemove; )
        {
            if (!entries[i].IsActive)
            {
                entries.RemoveAt(i);
                removed++;
            }
            else
            {
                i++;
            }
        }
        return removed;
    }
}
