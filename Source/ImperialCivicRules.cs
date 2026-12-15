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

public enum CivicTier
{
    None = 0,
    MessHall = 1,
    PowerAndLighting = 2,
    Library = 3,
    GameRoom = 4,
    MovieRoom = 5
}

public enum CivicReclamationStatus
{
    None = 0,
    OfferPending = 1,
    PaidToKeep = 2,
    Disassembling = 3,
    Disassembled = 4
}

public static class ImperialCivicConstants
{
    public const int MaxTier = 5;
    public const int ReferenceMapArea = 250 * 250; // 62,500 tiles
    public const int Tier1MessHallPercent = 15;
    public const int Tier2PowerLightingPercent = 22;
    public const int Tier3LibraryPercent = 30;
    public const int Tier4GameRoomPercent = 50;
    public const int Tier5MovieRoomPercent = 66;

    public const int MaxMilestoneWastepacks = 1563;
    public const int DefaultCellsPerWastepack = 6;
    public const int MinDiningSeats = 4;
    public const int MaxDiningSeats = 24;
    public const int EngineerCount = 4;
    public const int MasterCraftsmanCount = 6;
    public const int DisassemblyEngineerCount = 6;
    public const int MinEngineerConstructionLevel = 10;
    public const int MasterCraftsmanConstructionLevel = 20;
    public const int InitialDispatchDelayTicks = 120;
    public const int RetryCooldownTicks = 600;
    public const int MaxResupplyAttempts = 6;
    public const int MaxCrewDispatches = 4;

    // Zero-pollution Imperial Civic Reclamation & Buyout constants.
    public const int BuyoutSilverCost = 25000;
    public const float DefaultGoldMarketValue = 10f;
    public const int ReclamationCheckIntervalTicks = 60;

    // Engineer daily schedule & QoL thresholds.
    public const float MinWorkSkyGlow = 0.5f;
    public const float OffHoursEatThreshold = 0.65f;
    public const float DaySleepRestThreshold = 0.30f;
    public const float NightSleepRestThreshold = 0.75f;

    public static readonly string[] LuxuryBedrollStuffDefNames =
    {
        "Synthread",
        "DevilstrandCloth",
        "Hyperweave"
    };

    // Vanilla WorkToBuild values (used as fallback & for pure unit tests).
    public const float WorkMetalTile = 800f;
    public const float WorkHiddenConduit = 280f;
    public const float WorkSteelWall = 135f;
    public const float WorkSteelDoor = 850f;
    public const float WorkRoofCell = 30f;
    public const float WorkTable2x2 = 1500f;
    public const float WorkTable2x4 = 3000f;
    public const float WorkDiningChair = 8000f;
    public const float WorkArmchair = 14000f;
    public const int ArmchairDevilstrandCost = 110;
    public const float WorkBilliardsTable = 12000f;
    public const float WorkPokerTable = 10000f;
    public const float WorkHorseshoesPin = 100f;
    public const float WorkWallLamp = 330f;
    public const float WorkToxifierGenerator = 8000f;
    public const float WorkBookcase = 500f;
    public const int BookcaseWoodCost = 20;
    public const float WorkMegascreenTelevision = 80000f;
    public const int MegascreenSteelCost = 260;
    public const int MegascreenComponentCost = 22;
}

public enum CivicBuildPhase
{
    Floor = 0,
    Conduit = 1,
    Structure = 2,
    Roof = 3,
    Furniture = 4
}

public readonly struct CivicBlueprintStep
{
    public readonly int Dx;
    public readonly int Dz;
    public readonly CivicBuildPhase Phase;
    public readonly string DefName;
    public readonly string StuffDefName;
    public readonly byte RotationByte;
    public readonly int SizeX;
    public readonly int SizeZ;
    public readonly int SteelCost;
    public readonly int ClothCost;
    public readonly int DevilstrandCost;
    public readonly int WoodCost;
    public readonly int ComponentCost;
    public readonly float WorkAmount;
    public readonly bool IsRoofedCell;
    public readonly bool RequiresMasterCraftsman;
    public readonly CivicTier Tier;

    public CivicBlueprintStep(
        int dx,
        int dz,
        CivicBuildPhase phase,
        string defName,
        string stuffDefName,
        byte rotationByte,
        int sizeX,
        int sizeZ,
        int steelCost,
        int clothCost,
        int woodCost,
        int componentCost,
        float workAmount,
        bool isRoofedCell,
        int devilstrandCost = 0,
        bool requiresMasterCraftsman = false,
        CivicTier tier = CivicTier.MessHall)
    {
        Dx = dx;
        Dz = dz;
        Phase = phase;
        DefName = defName;
        StuffDefName = stuffDefName;
        RotationByte = rotationByte;
        SizeX = sizeX;
        SizeZ = sizeZ;
        SteelCost = steelCost;
        ClothCost = clothCost;
        DevilstrandCost = devilstrandCost;
        WoodCost = woodCost;
        ComponentCost = componentCost;
        WorkAmount = workAmount;
        IsRoofedCell = isRoofedCell;
        RequiresMasterCraftsman = requiresMasterCraftsman;
        Tier = tier;
    }
}

public sealed class CivicCompoundPlan
{
    public int ColonistCount { get; set; }
    public int TargetSeats { get; set; }
    public int TableColumns { get; set; }
    public int RotationSteps90 { get; set; }
    public int BuildingWidth { get; set; }
    public int BuildingHeight { get; set; }
    public CivicTier MinTier { get; set; } = CivicTier.MessHall;
    public CivicTier MaxTier { get; set; } = CivicTier.MovieRoom;
    public List<CivicBlueprintStep> Steps { get; } = new List<CivicBlueprintStep>();
    public List<(int Dx, int Dz)> AllFootprintCells { get; } = new List<(int Dx, int Dz)>();
    public List<(int Dx, int Dz)> HeavyAffordanceCells { get; } = new List<(int Dx, int Dz)>();
    public int TotalSteel { get; set; }
    public int TotalCloth { get; set; }
    public int TotalDevilstrand { get; set; }
    public int TotalWood { get; set; }
    public int TotalComponents { get; set; }
}

public static class ImperialCivicRules
{
    public static int GetTierPercent(CivicTier tier)
    {
        switch (tier)
        {
            case CivicTier.MessHall: return ImperialCivicConstants.Tier1MessHallPercent;
            case CivicTier.PowerAndLighting: return ImperialCivicConstants.Tier2PowerLightingPercent;
            case CivicTier.Library: return ImperialCivicConstants.Tier3LibraryPercent;
            case CivicTier.GameRoom: return ImperialCivicConstants.Tier4GameRoomPercent;
            case CivicTier.MovieRoom: return ImperialCivicConstants.Tier5MovieRoomPercent;
            default: return 0;
        }
    }

    public static CivicTier GetNextTier(CivicTier current)
    {
        if (current < CivicTier.MessHall)
            return CivicTier.MessHall;
        if (current >= CivicTier.MovieRoom)
            return CivicTier.None;
        return (CivicTier)((int)current + 1);
    }

    /// <summary>
    /// Computes the cumulative delivered wastepack threshold for a given Civic Center tier,
    /// scaled proportionally by map area and capped at a 250x250 reference map (62,500 tiles):
    /// Tier 1 (15%): 1,563 | Tier 2 (22%): 2,292 | Tier 3 (30%): 3,125 |
    /// Tier 4 (50%): 5,209 | Tier 5 (66%): 6,875.
    /// </summary>
    public static int ComputeTierThreshold(
        int mapArea,
        CivicTier tier,
        int cellsPerWastepack = ImperialCivicConstants.DefaultCellsPerWastepack)
    {
        int percent = GetTierPercent(tier);
        if (percent <= 0)
            return 0;

        long effectiveArea = (mapArea <= 0 || mapArea > ImperialCivicConstants.ReferenceMapArea)
            ? ImperialCivicConstants.ReferenceMapArea
            : mapArea;

        int cellsPerPack = cellsPerWastepack > 0
            ? cellsPerWastepack
            : ImperialCivicConstants.DefaultCellsPerWastepack;

        long tierCells = (effectiveArea * percent + 99L) / 100L;
        long tierPacks = (tierCells + cellsPerPack - 1L) / cellsPerPack;
        return tierPacks < 1L ? 1 : (int)tierPacks;
    }

    /// <summary>
    /// Computes the Tier 1 (Mess Hall) delivered wastepack milestone for a settlement map.
    /// Capped at 1,563 packs (15% of a 250x250 map at 6 cells per wastepack).
    /// </summary>
    public static int ComputeMilestoneThreshold(
        int mapArea,
        int cellsPerWastepack = ImperialCivicConstants.DefaultCellsPerWastepack)
    {
        return ComputeTierThreshold(mapArea, CivicTier.MessHall, cellsPerWastepack);
    }

    /// <summary>
    /// Returns the highest Civic Center tier unlocked for the given shipped wastepack count.
    /// </summary>
    public static CivicTier ComputeUnlockedTier(
        int shippedPacks,
        int mapArea,
        int cellsPerWastepack = ImperialCivicConstants.DefaultCellsPerWastepack)
    {
        if (shippedPacks <= 0)
            return CivicTier.None;

        CivicTier unlocked = CivicTier.None;
        for (int t = (int)CivicTier.MessHall; t <= ImperialCivicConstants.MaxTier; t++)
        {
            CivicTier candidate = (CivicTier)t;
            if (shippedPacks >= ComputeTierThreshold(mapArea, candidate, cellsPerWastepack))
                unlocked = candidate;
            else
                break;
        }
        return unlocked;
    }

    /// <summary>
    /// Computes the Mess Hall chair count from ceil(colonistCount / 2), rounded up to
    /// full table capacity (4 for 1x Table2x2c, or 8/16/24 for 1/2/3x Table2x4c) so no
    /// dining table is ever left partially seated.
    /// </summary>
    public static int ComputeTargetDiningSeats(int colonistCount)
    {
        if (colonistCount <= 0)
            return ImperialCivicConstants.MinDiningSeats;

        int half = (colonistCount + 1) / 2;
        if (half <= ImperialCivicConstants.MinDiningSeats)
            return ImperialCivicConstants.MinDiningSeats;
        if (half <= 8)
            return 8;
        if (half <= 16)
            return 16;
        return ImperialCivicConstants.MaxDiningSeats;
    }

    /// <summary>
    /// Determines whether the Imperial Civic Center milestone is currently within reach
    /// for a settlement map, so the Pollution HUD can show its progress.
    /// </summary>
    public static bool IsCivicCenterWithinReach(
        bool serviceOperational,
        bool isPlayerSettlement,
        bool charterAwarded,
        bool hasReceivingFacility,
        bool hasDispatchFacility,
        int pollutedCells,
        int mapArea,
        int shippedPacks,
        int inTransitPacks,
        int bufferedPacks,
        int spawnedPacksOnMap,
        int thresholdPacks,
        int cellsPerWastepack = ImperialCivicConstants.DefaultCellsPerWastepack)
    {
        if (!serviceOperational || !isPlayerSettlement || charterAwarded || hasReceivingFacility)
            return false;

        if (mapArea <= 0 || thresholdPacks <= 0)
            return false;

        // Without a Dispatch Terminal (or marker/blueprint) on this map, the player can
        // only request one while ground pollution is strictly above 50%.
        if (!hasDispatchFacility && !ImperialEligibility.IsStrictlyOverHalfPolluted(pollutedCells, mapArea))
            return false;

        int cellsPerPack = cellsPerWastepack > 0
            ? cellsPerWastepack
            : ImperialCivicConstants.DefaultCellsPerWastepack;

        long remainingPolluted = pollutedCells > 0 ? pollutedCells : 0L;
        long packsFromGround = remainingPolluted > 0L
            ? (remainingPolluted + cellsPerPack - 1L) / cellsPerPack
            : 0L;

        long potentialPacks =
            Math.Max(0, shippedPacks) +
            Math.Max(0, inTransitPacks) +
            Math.Max(0, bufferedPacks) +
            Math.Max(0, spawnedPacksOnMap) +
            packsFromGround;

        return potentialPacks >= thresholdPacks;
    }

    /// <summary>
    /// Imperial engineers only work when outdoor sky glow meets or exceeds the
    /// plant-growth light threshold (50% light).
    /// </summary>
    public static bool IsDaylightForWork(float skyGlow)
    {
        return skyGlow >= ImperialCivicConstants.MinWorkSkyGlow;
    }

    /// <summary>
    /// Determines whether an Imperial engineer should seek a meal from the colony.
    /// During daylight they eat when hungry; during off-hours they also eat before
    /// bedding down if moderately hungry.
    /// </summary>
    public static bool ShouldEngineerEat(float skyGlow, float foodLevelPercentage, float wantEatThreshold)
    {
        float threshold = IsDaylightForWork(skyGlow)
            ? wantEatThreshold
            : Math.Max(wantEatThreshold, ImperialCivicConstants.OffHoursEatThreshold);
        return foodLevelPercentage < threshold;
    }

    /// <summary>
    /// Determines whether an Imperial engineer should sleep in their bedroll.
    /// During daylight they only sleep if tired; at night/dusk they sleep whenever
    /// rest is below the fall-asleep threshold.
    /// </summary>
    public static bool ShouldEngineerSleep(float skyGlow, float restLevel)
    {
        if (restLevel < ImperialCivicConstants.DaySleepRestThreshold)
            return true;
        return !IsDaylightForWork(skyGlow) && restLevel < ImperialCivicConstants.NightSleepRestThreshold;
    }

    /// <summary>
    /// Picks one of the Imperial luxury bedroll fabrics (Synthread, Devilstrand, Hyperweave).
    /// </summary>
    public static string PickLuxuryBedrollStuffDefName(int index)
    {
        string[] fabrics = ImperialCivicConstants.LuxuryBedrollStuffDefNames;
        int i = index % fabrics.Length;
        if (i < 0)
            i += fabrics.Length;
        return fabrics[i];
    }

    /// <summary>
    /// Returns true only when the marked Civic Center footprint has been completely
    /// cleared of plants, stone chunks/items, and blocking structures by colonists.
    /// </summary>
    public static bool IsSiteClearForImperialArrival(
        int blockingPlants,
        int blockingItems,
        int blockingStructures)
    {
        return blockingPlants <= 0 && blockingItems <= 0 && blockingStructures <= 0;
    }

    /// <summary>
    /// A building, blueprint, or frame on a clearance cell has to go when any pending
    /// step on that cell cannot be built over it. Hidden conduits are placed under
    /// existing walls, doors, and furniture, so those stay. Mineable rock does not.
    /// An empty pending list means the cell is only reserved footprint, and anything
    /// standing there has to go. An existing hidden conduit never blocks.
    /// </summary>
    public static bool BuildingDefBlocksSiteClear(
        string existingDefName,
        bool existingIsMineable,
        bool expansionInProgress,
        IReadOnlyList<string> pendingStepDefNames)
    {
        if (string.IsNullOrEmpty(existingDefName) ||
            existingDefName == ImperialCivicLayoutPlanner.DefHiddenConduit)
        {
            return false;
        }

        if (pendingStepDefNames == null || pendingStepDefNames.Count == 0)
            return true;

        for (int i = 0; i < pendingStepDefNames.Count; i++)
        {
            if (StepRequiresClearingExisting(
                    pendingStepDefNames[i],
                    existingDefName,
                    existingIsMineable,
                    expansionInProgress))
            {
                return true;
            }
        }

        return false;
    }

    public static bool StepRequiresClearingExisting(
        string stepDefName,
        string existingDefName,
        bool existingIsMineable,
        bool expansionInProgress)
    {
        if (stepDefName == ImperialCivicLayoutPlanner.DefHiddenConduit)
            return existingIsMineable;

        if (stepDefName == ImperialCivicLayoutPlanner.DefRoofConstructed)
            return false;

        if (expansionInProgress &&
            stepDefName == ImperialCivicLayoutPlanner.DefDoor &&
            existingDefName == ImperialCivicLayoutPlanner.DefWall)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Cells to try when placing a wall attachment, preferred cell first.
    /// Later cells slide along the wall (perpendicular to the attachment's facing)
    /// so a door cut into the planned wall does not leave the lamp with nothing to mount on.
    /// </summary>
    public static IEnumerable<(int X, int Z)> AttachmentSpawnCandidates(
        int originX,
        int originZ,
        int rotationSteps90,
        int maxSlide = 4)
    {
        yield return (originX, originZ);
        AttachmentSlide(rotationSteps90, out int slideX, out int slideZ);
        int limit = maxSlide < 0 ? 0 : maxSlide;
        for (int dist = 1; dist <= limit; dist++)
        {
            yield return (originX + slideX * dist, originZ + slideZ * dist);
            yield return (originX - slideX * dist, originZ - slideZ * dist);
        }
    }

    public static void AttachmentSlide(int rotationSteps90, out int slideX, out int slideZ)
    {
        switch (ImperialCivicLayoutPlanner.NormalizeRotation(rotationSteps90))
        {
            case 1: // facing east, wall is +x, slide along z
                slideX = 0;
                slideZ = -1;
                return;
            case 2: // facing south, wall is -z, slide along x
                slideX = -1;
                slideZ = 0;
                return;
            case 3: // facing west, wall is -x, slide along z
                slideX = 0;
                slideZ = 1;
                return;
            default: // facing north, wall is +z, slide along x
                slideX = 1;
                slideZ = 0;
                return;
        }
    }

    /// <summary>
    /// Computes the number of Gold units equivalent to the given silver buyout cost.
    /// In vanilla RimWorld (Gold market value = 10), 25,000 silver = 2,500 Gold.
    /// </summary>
    public static int ComputeGoldBuyoutCount(
        int silverCost = ImperialCivicConstants.BuyoutSilverCost,
        float goldMarketValue = ImperialCivicConstants.DefaultGoldMarketValue)
    {
        if (silverCost <= 0)
            return 0;
        double rate = goldMarketValue > 0f
            ? goldMarketValue
            : ImperialCivicConstants.DefaultGoldMarketValue;
        return Math.Max(1, (int)Math.Ceiling(silverCost / rate));
    }

    public static bool CanAffordSilverBuyout(
        int availableSilver,
        int silverCost = ImperialCivicConstants.BuyoutSilverCost)
    {
        return silverCost > 0 && availableSilver >= silverCost;
    }

    public static bool CanAffordGoldBuyout(
        int availableGold,
        int silverCost = ImperialCivicConstants.BuyoutSilverCost,
        float goldMarketValue = ImperialCivicConstants.DefaultGoldMarketValue)
    {
        int goldNeeded = ComputeGoldBuyoutCount(silverCost, goldMarketValue);
        return goldNeeded > 0 && availableGold >= goldNeeded;
    }

    /// <summary>
    /// Computes a combined Silver + Gold payment that covers the buyout cost without
    /// overcharging Silver when Gold covers a chunk of the value.
    /// </summary>
    public static bool TryComputeCombinedBuyout(
        int availableSilver,
        int availableGold,
        out int silverToPay,
        out int goldToPay,
        int silverCost = ImperialCivicConstants.BuyoutSilverCost,
        float goldMarketValue = ImperialCivicConstants.DefaultGoldMarketValue)
    {
        silverToPay = 0;
        goldToPay = 0;
        if (silverCost <= 0)
            return true;

        int safeSilver = Math.Max(0, availableSilver);
        int safeGold = Math.Max(0, availableGold);
        double rate = goldMarketValue > 0f
            ? goldMarketValue
            : ImperialCivicConstants.DefaultGoldMarketValue;

        int silverUsed = Math.Min(safeSilver, silverCost);
        int remainingSilver = silverCost - silverUsed;
        if (remainingSilver <= 0)
        {
            silverToPay = silverCost;
            goldToPay = 0;
            return true;
        }

        int goldNeeded = (int)Math.Ceiling(remainingSilver / rate);
        if (goldNeeded > safeGold)
            return false;

        int goldValueCovered = (int)Math.Floor(goldNeeded * rate);
        silverToPay = Math.Max(0, silverCost - goldValueCovered);
        goldToPay = goldNeeded;
        return true;
    }

    /// <summary>
    /// Returns true when the Empire should initiate Civic Center reclamation on a
    /// settlement map because ground pollution has reached 0.00% (0 polluted tiles).
    /// </summary>
    public static bool ShouldTriggerCivicReclamation(
        bool featureAvailable,
        bool serviceOperational,
        bool isPlayerSettlement,
        bool hasCivicCompound,
        CivicReclamationStatus status,
        int pollutedCells)
    {
        return featureAvailable &&
            serviceOperational &&
            isPlayerSettlement &&
            hasCivicCompound &&
            status == CivicReclamationStatus.None &&
            pollutedCells == 0;
    }

    /// <summary>
    /// Computes the disassembly work required for a Civic Center blueprint step.
    /// Disassembly proceeds in reverse phase order:
    /// Furniture (4) -> Roof (3) -> Structure (2) -> Conduit (1) -> Floor (0).
    /// </summary>
    public static float ComputeDisassemblyWork(CivicBuildPhase phase, float buildWorkAmount)
    {
        switch (phase)
        {
            case CivicBuildPhase.Roof:
                return ImperialCivicConstants.WorkRoofCell;
            case CivicBuildPhase.Floor:
                return 120f;
            case CivicBuildPhase.Conduit:
                return 80f;
            case CivicBuildPhase.Structure:
                return Math.Min(Math.Max(60f, buildWorkAmount), 300f);
            case CivicBuildPhase.Furniture:
                return Math.Min(Math.Max(100f, buildWorkAmount * 0.20f), 2000f);
            default:
                return 120f;
        }
    }
}

public static class ImperialCivicLayoutPlanner
{
    public const string DefMetalTile = "MetalTile";
    public const string DefHiddenConduit = "HiddenConduit";
    public const string DefWall = "Wall";
    public const string DefDoor = "Door";
    public const string DefRoofConstructed = "RoofConstructed";
    public const string DefTable2x2 = "Table2x2c";
    public const string DefTable2x4 = "Table2x4c";
    public const string DefDiningChair = "DiningChair";
    public const string DefArmchair = "Armchair";
    public const string DefBilliardsTable = "BilliardsTable";
    public const string DefPokerTable = "PokerTable";
    public const string DefHorseshoesPin = "HorseshoesPin";
    public const string DefWallLamp = "WallLamp";
    public const string DefToxifierGenerator = "ToxifierGenerator";
    public const string DefBookcase = "Bookcase";
    public const string DefNovel = "Novel";
    public const string DefMegascreenTelevision = "MegascreenTelevision";
    public const string StuffSteel = "Steel";
    public const string StuffDevilstrand = "DevilstrandCloth";
    public const string StuffWoodLog = "WoodLog";

    public const int SouthWingHeight = 10;  // z = 0..9 (interior z = 1..8)
    public const int BuildingHeight = 19;   // z = 0..18 (south interior z = 1..8, north interior z = 10..17)

    public static CivicCompoundPlan BuildPlan(
        int colonistCount,
        int rotationSteps90,
        CivicTier minTier = CivicTier.MessHall,
        CivicTier maxTier = CivicTier.MovieRoom)
    {
        if (minTier < CivicTier.MessHall)
            minTier = CivicTier.MessHall;
        if (maxTier > CivicTier.MovieRoom)
            maxTier = CivicTier.MovieRoom;

        bool Includes(CivicTier tier) => tier >= minTier && tier <= maxTier;

        int rot = NormalizeRotation(rotationSteps90);
        int targetSeats = ImperialCivicRules.ComputeTargetDiningSeats(colonistCount);
        int tableColumns = targetSeats <= 8 ? 1 : (targetSeats <= 16 ? 2 : 3);
        int messInteriorWidth = 1 + 5 * tableColumns; // 6, 11, 16
        int dividingWallX = messInteriorWidth + 1;    // 7, 12, 17
        int recOffset = dividingWallX + 1;            // 8, 13, 18
        int buildingWidth = dividingWallX + 13;       // 20, 25, 30

        // North wing spans Library (6x8 interior) + Movie Room (11x8 interior).
        // For 1-table compounds, northMinX == 0 so the complex is a clean 20x19 rectangle.
        // For 2- and 3-table compounds, the Mess Hall extends west while the Library stays cozy (6x8).
        int northMinX = dividingWallX - 7;            // 0, 5, 10
        int libOffset = northMinX + 1;                // 1, 6, 11

        // Anchor the site marker on (2, 2): always an open interior floor walkway cell inside
        // the Mess Hall from Tier 1 through Tier 5 so 4-way rotation pivots cleanly in place
        // and no building/furniture step ever spawns on top of the site marker cell (0, 0).
        const int anchorX = 2;
        const int anchorZ = 2;

        int messDoorX = dividingWallX / 2;            // 3, 6, 8
        int recDoorX = recOffset + 4;                 // 12, 17, 22
        int libDoorX = libOffset + 3;                 // 4, 9, 14 (never collides with Mess Hall north lamps at 3, 8, 13)
        int movieDoorX = recOffset + 4;               // 12, 17, 22
        const int southSharedDoorZ = 5;
        const int northSharedDoorZ = 13;

        var plan = new CivicCompoundPlan
        {
            ColonistCount = colonistCount,
            TargetSeats = targetSeats,
            TableColumns = tableColumns,
            RotationSteps90 = rot,
            BuildingWidth = buildingWidth,
            BuildingHeight = BuildingHeight,
            MinTier = minTier,
            MaxTier = maxTier
        };

        var footprintSet = new HashSet<(int, int)>();
        var heavySet = new HashSet<(int, int)>();

        void RecordFootprint(int ux, int uz, bool requiresHeavy)
        {
            var (rx, rz) = RotateCell(ux - anchorX, uz - anchorZ, rot);
            if (footprintSet.Add((rx, rz)))
                plan.AllFootprintCells.Add((rx, rz));
            if (requiresHeavy && heavySet.Add((rx, rz)))
                plan.HeavyAffordanceCells.Add((rx, rz));
        }

        // Always reserve the full 5-tier compound footprint at placement time so future
        // wings (Library, Game Room, Movie Room) and the outdoor ToxifierGenerator always fit.
        // South wing (Mess Hall + Game Room: x = 0..buildingWidth-1, z = 0..9)
        for (int z = 0; z < SouthWingHeight; z++)
        {
            for (int x = 0; x < buildingWidth; x++)
            {
                bool isWallOrDoor = z == 0 || z == SouthWingHeight - 1 ||
                                    x == 0 || x == buildingWidth - 1 ||
                                    x == dividingWallX;
                RecordFootprint(x, z, requiresHeavy: isWallOrDoor);
            }
        }
        // North wing (Library + Movie Room: x = northMinX..buildingWidth-1, z = 10..18)
        for (int z = SouthWingHeight; z < BuildingHeight; z++)
        {
            for (int x = northMinX; x < buildingWidth; x++)
            {
                bool isWallOrDoor = z == BuildingHeight - 1 ||
                                    x == northMinX || x == buildingWidth - 1 ||
                                    x == dividingWallX;
                RecordFootprint(x, z, requiresHeavy: isWallOrDoor);
            }
        }
        // Outdoor ToxifierGenerator (2x2) flush against Mess Hall west wall (x = -2..-1, z = 4..5)
        // Permanently outdoors from Tier 2 through Tier 5.
        for (int z = 4; z <= 5; z++)
        {
            for (int x = -2; x <= -1; x++)
            {
                RecordFootprint(x, z, requiresHeavy: true);
            }
        }

        if (minTier > maxTier)
            return plan;

        void AddSingleCellStep(
            int ux,
            int uz,
            CivicBuildPhase phase,
            string defName,
            string stuffDefName,
            byte baseRot,
            bool rotatable,
            int steelCost,
            int clothCost,
            int woodCost,
            int componentCost,
            float workAmount,
            bool isRoofedCell,
            CivicTier tier,
            int devilstrandCost = 0,
            bool requiresMasterCraftsman = false)
        {
            var (rx, rz) = RotateCell(ux - anchorX, uz - anchorZ, rot);
            byte finalRot = rotatable ? (byte)((baseRot + rot) & 3) : (byte)0;
            AddStep(plan, new CivicBlueprintStep(
                rx, rz, phase, defName, stuffDefName, finalRot,
                1, 1, steelCost, clothCost, woodCost, componentCost, workAmount, isRoofedCell,
                devilstrandCost, requiresMasterCraftsman, tier));
        }

        void AddRectStep(
            int uMinX,
            int uMinZ,
            int uMaxX,
            int uMaxZ,
            CivicBuildPhase phase,
            string defName,
            string stuffDefName,
            byte baseRot,
            bool rotatable,
            int sizeX,
            int sizeZ,
            int steelCost,
            int clothCost,
            int woodCost,
            int componentCost,
            float workAmount,
            bool isRoofedCell,
            CivicTier tier,
            bool requiresMasterCraftsman = false)
        {
            // Transform the 4 corners to obtain the exact rotated occupied bounding box.
            int rMinX = int.MaxValue;
            int rMaxX = int.MinValue;
            int rMinZ = int.MaxValue;
            int rMaxZ = int.MinValue;
            for (int z = uMinZ; z <= uMaxZ; z++)
            {
                for (int x = uMinX; x <= uMaxX; x++)
                {
                    var (rx, rz) = RotateCell(x - anchorX, z - anchorZ, rot);
                    if (rx < rMinX) rMinX = rx;
                    if (rx > rMaxX) rMaxX = rx;
                    if (rz < rMinZ) rMinZ = rz;
                    if (rz > rMaxZ) rMaxZ = rz;
                }
            }

            byte finalRot = rotatable ? (byte)((baseRot + rot) & 3) : (byte)0;
            var (cx, cz) = ComputeRimWorldCenterForRect(rMinX, rMinZ, sizeX, sizeZ, finalRot);
            AddStep(plan, new CivicBlueprintStep(
                cx, cz, phase, defName, stuffDefName, finalRot,
                sizeX, sizeZ, steelCost, clothCost, woodCost, componentCost, workAmount, isRoofedCell,
                requiresMasterCraftsman: requiresMasterCraftsman, tier: tier));
        }

        // =================================================================
        // TIER 1: MESS HALL (15% map area)
        // =================================================================
        if (Includes(CivicTier.MessHall))
        {
            // Floors: Mess Hall interior + south exterior doorway
            for (int z = 1; z <= 8; z++)
            {
                for (int x = 1; x <= dividingWallX - 1; x++)
                {
                    AddSingleCellStep(
                        x, z, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                        0, false, steelCost: 7, clothCost: 0, woodCost: 0, componentCost: 0,
                        workAmount: ImperialCivicConstants.WorkMetalTile, isRoofedCell: true,
                        tier: CivicTier.MessHall);
                }
            }
            AddSingleCellStep(
                messDoorX, 0, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                0, false, 7, 0, 0, 0, ImperialCivicConstants.WorkMetalTile, true,
                tier: CivicTier.MessHall);

            // Structure: Mess Hall perimeter walls & south exterior door
            // South wall (z = 0, x = 0..dividingWallX)
            for (int x = 0; x <= dividingWallX; x++)
            {
                if (x == messDoorX)
                {
                    AddSingleCellStep(
                        x, 0, CivicBuildPhase.Structure, DefDoor, StuffSteel,
                        0, true, 25, 0, 0, 0, ImperialCivicConstants.WorkSteelDoor, true,
                        tier: CivicTier.MessHall);
                }
                else
                {
                    AddSingleCellStep(
                        x, 0, CivicBuildPhase.Structure, DefWall, StuffSteel,
                        0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                        tier: CivicTier.MessHall);
                }
            }
            // North wall of Mess Hall (z = 9, x = 0..dividingWallX)
            // Skip (libDoorX, 9) when Tier 3 is included in the same plan (Tier 3 places the Door directly).
            for (int x = 0; x <= dividingWallX; x++)
            {
                if (x == libDoorX && Includes(CivicTier.Library))
                    continue;
                AddSingleCellStep(
                    x, 9, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.MessHall);
            }
            // West wall (x = 0) and East/Dividing wall (x = dividingWallX) for z = 1..8
            // Skip (dividingWallX, southSharedDoorZ) when Tier 4 is included in the same plan.
            for (int z = 1; z <= 8; z++)
            {
                AddSingleCellStep(
                    0, z, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.MessHall);

                if (z == southSharedDoorZ && Includes(CivicTier.GameRoom))
                    continue;
                AddSingleCellStep(
                    dividingWallX, z, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.MessHall);
            }

            // Roof: Mess Hall (x = 0..dividingWallX, z = 0..9)
            for (int z = 0; z < SouthWingHeight; z++)
            {
                for (int x = 0; x <= dividingWallX; x++)
                {
                    AddSingleCellStep(
                        x, z, CivicBuildPhase.Roof, DefRoofConstructed, string.Empty,
                        0, false, 0, 0, 0, 0, ImperialCivicConstants.WorkRoofCell, true,
                        tier: CivicTier.MessHall);
                }
            }

            // Furniture: Mess Hall tables & chairs
            if (targetSeats <= 4)
            {
                AddRectStep(
                    3, 4, 4, 5, CivicBuildPhase.Furniture, DefTable2x2, StuffSteel,
                    0, false, 2, 2, 50, 0, 0, 0, ImperialCivicConstants.WorkTable2x2, true,
                    tier: CivicTier.MessHall);

                var smallChairSlots = new (int x, int z, byte baseRot)[]
                {
                    (2, 4, 1), (5, 4, 3),
                    (2, 5, 1), (5, 5, 3)
                };
                for (int i = 0; i < targetSeats && i < smallChairSlots.Length; i++)
                {
                    var slot = smallChairSlots[i];
                    AddSingleCellStep(
                        slot.x, slot.z, CivicBuildPhase.Furniture, DefDiningChair, StuffSteel,
                        slot.baseRot, true, 45, 0, 0, 0, ImperialCivicConstants.WorkDiningChair, true,
                        tier: CivicTier.MessHall);
                }
            }
            else
            {
                var chairSlots = new List<(int x, int z, byte baseRot)>(tableColumns * 8);
                for (int col = 0; col < tableColumns; col++)
                {
                    int txMin = 3 + 5 * col;
                    int txMax = txMin + 1;
                    AddRectStep(
                        txMin, 3, txMax, 6, CivicBuildPhase.Furniture, DefTable2x4, StuffSteel,
                        0, true, 2, 4, 95, 0, 0, 0, ImperialCivicConstants.WorkTable2x4, true,
                        tier: CivicTier.MessHall);

                    for (int z = 3; z <= 6; z++)
                    {
                        chairSlots.Add((txMin - 1, z, 1)); // West side facing East
                        chairSlots.Add((txMax + 1, z, 3)); // East side facing West
                    }
                }

                for (int i = 0; i < targetSeats && i < chairSlots.Count; i++)
                {
                    var slot = chairSlots[i];
                    AddSingleCellStep(
                        slot.x, slot.z, CivicBuildPhase.Furniture, DefDiningChair, StuffSteel,
                        slot.baseRot, true, 45, 0, 0, 0, ImperialCivicConstants.WorkDiningChair, true,
                        tier: CivicTier.MessHall);
                }
            }
        }

        // =================================================================
        // TIER 2: TOXIFIER GENERATOR & MESS HALL LIGHTING (22% map area)
        // =================================================================
        if (Includes(CivicTier.PowerAndLighting))
        {
            // Conduits: Mess Hall west wall (x = 0, z = 0..9), north wall (z = 9, x = 1..dividingWallX-1),
            // and south wall (z = 0, x = 1..dividingWallX-1).
            for (int z = 0; z <= 9; z++)
            {
                AddSingleCellStep(
                    0, z, CivicBuildPhase.Conduit, DefHiddenConduit, string.Empty,
                    0, false, steelCost: 2, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkHiddenConduit, isRoofedCell: true,
                    tier: CivicTier.PowerAndLighting);
            }
            for (int x = 1; x <= dividingWallX - 1; x++)
            {
                AddSingleCellStep(
                    x, 9, CivicBuildPhase.Conduit, DefHiddenConduit, string.Empty,
                    0, false, steelCost: 2, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkHiddenConduit, isRoofedCell: true,
                    tier: CivicTier.PowerAndLighting);
                AddSingleCellStep(
                    x, 0, CivicBuildPhase.Conduit, DefHiddenConduit, string.Empty,
                    0, false, steelCost: 2, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkHiddenConduit, isRoofedCell: true,
                    tier: CivicTier.PowerAndLighting);
            }

            // WallLamps: Mess Hall (z = 8 north, z = 1 south)
            for (int col = 0; col < tableColumns; col++)
            {
                int lampX = 3 + 5 * col;
                AddSingleCellStep(
                    lampX, 8, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                    0, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                    tier: CivicTier.PowerAndLighting);

                int southLampX = lampX == messDoorX ? lampX + 1 : lampX;
                AddSingleCellStep(
                    southLampX, 1, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                    2, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                    tier: CivicTier.PowerAndLighting);
            }

            // Self-contained power: ToxifierGenerator (2x2) outdoors flush against Mess Hall west wall (-2..-1, 4..5)
            AddRectStep(
                -2, 4, -1, 5,
                CivicBuildPhase.Furniture, DefToxifierGenerator, string.Empty,
                0, false, 2, 2, steelCost: 125, clothCost: 0, woodCost: 0, componentCost: 3,
                workAmount: ImperialCivicConstants.WorkToxifierGenerator, isRoofedCell: false,
                tier: CivicTier.PowerAndLighting);
        }

        // =================================================================
        // TIER 3: LIBRARY (30% map area)
        // =================================================================
        if (Includes(CivicTier.Library))
        {
            // Floors: Library interior (6x8) + shared doorway from Mess Hall (libDoorX, 9)
            for (int z = 10; z <= 17; z++)
            {
                for (int x = northMinX + 1; x <= dividingWallX - 1; x++)
                {
                    AddSingleCellStep(
                        x, z, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                        0, false, steelCost: 7, clothCost: 0, woodCost: 0, componentCost: 0,
                        workAmount: ImperialCivicConstants.WorkMetalTile, isRoofedCell: true,
                        tier: CivicTier.Library);
                }
            }
            AddSingleCellStep(
                libDoorX, 9, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                0, false, 7, 0, 0, 0, ImperialCivicConstants.WorkMetalTile, true,
                tier: CivicTier.Library);

            // Conduits: Library west wall (x = northMinX, z = 10..18) + north wall (z = 18, x = northMinX+1..dividingWallX-1)
            // Connects directly into Mess Hall's z = 9 conduit at (northMinX, 9).
            for (int z = 10; z <= 18; z++)
            {
                AddSingleCellStep(
                    northMinX, z, CivicBuildPhase.Conduit, DefHiddenConduit, string.Empty,
                    0, false, steelCost: 2, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkHiddenConduit, isRoofedCell: true,
                    tier: CivicTier.Library);
            }
            for (int x = northMinX + 1; x <= dividingWallX - 1; x++)
            {
                AddSingleCellStep(
                    x, 18, CivicBuildPhase.Conduit, DefHiddenConduit, string.Empty,
                    0, false, steelCost: 2, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkHiddenConduit, isRoofedCell: true,
                    tier: CivicTier.Library);
            }

            // Structure: Library walls + shared door into Mess Hall at (libDoorX, 9)
            AddSingleCellStep(
                libDoorX, 9, CivicBuildPhase.Structure, DefDoor, StuffSteel,
                0, true, 25, 0, 0, 0, ImperialCivicConstants.WorkSteelDoor, true,
                tier: CivicTier.Library);
            for (int x = northMinX; x <= dividingWallX; x++)
            {
                AddSingleCellStep(
                    x, 18, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.Library);
            }
            for (int z = 10; z <= 17; z++)
            {
                AddSingleCellStep(
                    northMinX, z, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.Library);

                if (z == northSharedDoorZ && Includes(CivicTier.MovieRoom))
                    continue;
                AddSingleCellStep(
                    dividingWallX, z, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.Library);
            }

            // Roof: Library (x = northMinX..dividingWallX, z = 10..18)
            for (int z = SouthWingHeight; z < BuildingHeight; z++)
            {
                for (int x = northMinX; x <= dividingWallX; x++)
                {
                    AddSingleCellStep(
                        x, z, CivicBuildPhase.Roof, DefRoofConstructed, string.Empty,
                        0, false, 0, 0, 0, 0, ImperialCivicConstants.WorkRoofCell, true,
                        tier: CivicTier.Library);
                }
            }

            // Furniture: 2 WoodLog Bookcases (each stocked with 10 pure fiction Novels) + 2 Devilstrand Armchairs + 2 WallLamps
            AddRectStep(
                libOffset, 17, libOffset + 1, 17, CivicBuildPhase.Furniture, DefBookcase, StuffWoodLog,
                2, true, 2, 1, steelCost: 0, clothCost: 0, woodCost: ImperialCivicConstants.BookcaseWoodCost, componentCost: 0,
                workAmount: ImperialCivicConstants.WorkBookcase, isRoofedCell: true,
                tier: CivicTier.Library);
            AddRectStep(
                libOffset + 4, 17, libOffset + 5, 17, CivicBuildPhase.Furniture, DefBookcase, StuffWoodLog,
                2, true, 2, 1, steelCost: 0, clothCost: 0, woodCost: ImperialCivicConstants.BookcaseWoodCost, componentCost: 0,
                workAmount: ImperialCivicConstants.WorkBookcase, isRoofedCell: true,
                tier: CivicTier.Library);

            var libraryArmchairSlots = new (int x, int z, byte baseRot)[]
            {
                (libOffset + 1, 14, 0),
                (libOffset + 4, 14, 0)
            };
            for (int i = 0; i < libraryArmchairSlots.Length; i++)
            {
                var slot = libraryArmchairSlots[i];
                AddSingleCellStep(
                    slot.x, slot.z, CivicBuildPhase.Furniture, DefArmchair, StuffDevilstrand,
                    slot.baseRot, true,
                    steelCost: 0, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkArmchair, isRoofedCell: true,
                    tier: CivicTier.Library,
                    devilstrandCost: ImperialCivicConstants.ArmchairDevilstrandCost,
                    requiresMasterCraftsman: true);
            }

            AddSingleCellStep(
                libOffset + 2, 17, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                0, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.Library);
            AddSingleCellStep(
                libOffset + 1, 10, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                2, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.Library);
        }

        // =================================================================
        // TIER 4: GAME ROOM (50% map area)
        // =================================================================
        if (Includes(CivicTier.GameRoom))
        {
            // Floors: Game Room interior (11x8) + shared Mess doorway + south exterior doorway
            for (int z = 1; z <= 8; z++)
            {
                for (int x = recOffset; x <= buildingWidth - 2; x++)
                {
                    AddSingleCellStep(
                        x, z, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                        0, false, steelCost: 7, clothCost: 0, woodCost: 0, componentCost: 0,
                        workAmount: ImperialCivicConstants.WorkMetalTile, isRoofedCell: true,
                        tier: CivicTier.GameRoom);
                }
            }
            AddSingleCellStep(
                dividingWallX, southSharedDoorZ, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                0, false, 7, 0, 0, 0, ImperialCivicConstants.WorkMetalTile, true,
                tier: CivicTier.GameRoom);
            AddSingleCellStep(
                recDoorX, 0, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                0, false, 7, 0, 0, 0, ImperialCivicConstants.WorkMetalTile, true,
                tier: CivicTier.GameRoom);

            // Conduits: Game Room north (z = 9) and south (z = 0) from dividingWallX..buildingWidth-2
            // Connects directly into Tier 2's Mess Hall conduits at dividingWallX-1.
            for (int x = dividingWallX; x <= buildingWidth - 2; x++)
            {
                AddSingleCellStep(
                    x, 9, CivicBuildPhase.Conduit, DefHiddenConduit, string.Empty,
                    0, false, steelCost: 2, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkHiddenConduit, isRoofedCell: true,
                    tier: CivicTier.GameRoom);
                AddSingleCellStep(
                    x, 0, CivicBuildPhase.Conduit, DefHiddenConduit, string.Empty,
                    0, false, steelCost: 2, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkHiddenConduit, isRoofedCell: true,
                    tier: CivicTier.GameRoom);
            }

            // Structure: Game Room walls, exterior south door, and shared door into Mess Hall
            AddSingleCellStep(
                dividingWallX, southSharedDoorZ, CivicBuildPhase.Structure, DefDoor, StuffSteel,
                1, true, 25, 0, 0, 0, ImperialCivicConstants.WorkSteelDoor, true,
                tier: CivicTier.GameRoom);
            for (int x = recOffset; x < buildingWidth; x++)
            {
                if (x == recDoorX)
                {
                    AddSingleCellStep(
                        x, 0, CivicBuildPhase.Structure, DefDoor, StuffSteel,
                        0, true, 25, 0, 0, 0, ImperialCivicConstants.WorkSteelDoor, true,
                        tier: CivicTier.GameRoom);
                }
                else
                {
                    AddSingleCellStep(
                        x, 0, CivicBuildPhase.Structure, DefWall, StuffSteel,
                        0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                        tier: CivicTier.GameRoom);
                }

                if (x == movieDoorX && Includes(CivicTier.MovieRoom))
                    continue;
                AddSingleCellStep(
                    x, 9, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.GameRoom);
            }
            for (int z = 1; z <= 8; z++)
            {
                AddSingleCellStep(
                    buildingWidth - 1, z, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.GameRoom);
            }

            // Roof: Game Room (x = recOffset..buildingWidth-1, z = 0..9)
            for (int z = 0; z < SouthWingHeight; z++)
            {
                for (int x = recOffset; x < buildingWidth; x++)
                {
                    AddSingleCellStep(
                        x, z, CivicBuildPhase.Roof, DefRoofConstructed, string.Empty,
                        0, false, 0, 0, 0, 0, ImperialCivicConstants.WorkRoofCell, true,
                        tier: CivicTier.GameRoom);
                }
            }

            // Furniture: Billiards, Poker + 8 Master Craftsman Devilstrand Armchairs, Horseshoes, 4 WallLamps
            AddRectStep(
                recOffset + 1, 4, recOffset + 2, 6, CivicBuildPhase.Furniture, DefBilliardsTable, StuffSteel,
                0, true, 2, 3, steelCost: 80, clothCost: 80, woodCost: 30, componentCost: 0,
                workAmount: ImperialCivicConstants.WorkBilliardsTable, isRoofedCell: true,
                tier: CivicTier.GameRoom);

            AddRectStep(
                recOffset + 5, 4, recOffset + 6, 5, CivicBuildPhase.Furniture, DefPokerTable, StuffSteel,
                0, false, 2, 2, steelCost: 50, clothCost: 50, woodCost: 25, componentCost: 0,
                workAmount: ImperialCivicConstants.WorkPokerTable, isRoofedCell: true,
                tier: CivicTier.GameRoom);

            var pokerArmchairSlots = new (int x, int z, byte baseRot)[]
            {
                (recOffset + 5, 6, 2), (recOffset + 6, 6, 2), // North side facing South
                (recOffset + 5, 3, 0), (recOffset + 6, 3, 0), // South side facing North
                (recOffset + 4, 4, 1), (recOffset + 4, 5, 1), // West side facing East
                (recOffset + 7, 4, 3), (recOffset + 7, 5, 3), // East side facing West
            };
            for (int i = 0; i < pokerArmchairSlots.Length; i++)
            {
                var slot = pokerArmchairSlots[i];
                AddSingleCellStep(
                    slot.x, slot.z, CivicBuildPhase.Furniture, DefArmchair, StuffDevilstrand,
                    slot.baseRot, true,
                    steelCost: 0, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkArmchair, isRoofedCell: true,
                    tier: CivicTier.GameRoom,
                    devilstrandCost: ImperialCivicConstants.ArmchairDevilstrandCost,
                    requiresMasterCraftsman: true);
            }

            AddSingleCellStep(
                recOffset + 9, 7, CivicBuildPhase.Furniture, DefHorseshoesPin, StuffSteel,
                0, false, 10, 0, 0, 0, ImperialCivicConstants.WorkHorseshoesPin, true,
                tier: CivicTier.GameRoom);

            AddSingleCellStep(
                recOffset + 2, 8, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                0, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.GameRoom);
            AddSingleCellStep(
                recOffset + 8, 8, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                0, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.GameRoom);
            AddSingleCellStep(
                recOffset + 2, 1, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                2, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.GameRoom);
            AddSingleCellStep(
                recOffset + 8, 1, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                2, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.GameRoom);
        }

        // =================================================================
        // TIER 5: MOVIE ROOM (66% map area)
        // =================================================================
        if (Includes(CivicTier.MovieRoom))
        {
            // Floors: Movie Room interior (11x8) + shared doorways into Library & Game Room
            for (int z = 10; z <= 17; z++)
            {
                for (int x = recOffset; x <= buildingWidth - 2; x++)
                {
                    AddSingleCellStep(
                        x, z, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                        0, false, steelCost: 7, clothCost: 0, woodCost: 0, componentCost: 0,
                        workAmount: ImperialCivicConstants.WorkMetalTile, isRoofedCell: true,
                        tier: CivicTier.MovieRoom);
                }
            }
            AddSingleCellStep(
                dividingWallX, northSharedDoorZ, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                0, false, 7, 0, 0, 0, ImperialCivicConstants.WorkMetalTile, true,
                tier: CivicTier.MovieRoom);
            AddSingleCellStep(
                movieDoorX, 9, CivicBuildPhase.Floor, DefMetalTile, string.Empty,
                0, false, 7, 0, 0, 0, ImperialCivicConstants.WorkMetalTile, true,
                tier: CivicTier.MovieRoom);

            // Conduits: Movie Room north wall (z = 18, x = dividingWallX..buildingWidth-2)
            // Connects directly into Tier 3's Library conduit at (dividingWallX-1, 18).
            for (int x = dividingWallX; x <= buildingWidth - 2; x++)
            {
                AddSingleCellStep(
                    x, 18, CivicBuildPhase.Conduit, DefHiddenConduit, string.Empty,
                    0, false, steelCost: 2, clothCost: 0, woodCost: 0, componentCost: 0,
                    workAmount: ImperialCivicConstants.WorkHiddenConduit, isRoofedCell: true,
                    tier: CivicTier.MovieRoom);
            }

            // Structure: Movie Room north & east walls + shared doors into Library & Game Room
            AddSingleCellStep(
                dividingWallX, northSharedDoorZ, CivicBuildPhase.Structure, DefDoor, StuffSteel,
                1, true, 25, 0, 0, 0, ImperialCivicConstants.WorkSteelDoor, true,
                tier: CivicTier.MovieRoom);
            AddSingleCellStep(
                movieDoorX, 9, CivicBuildPhase.Structure, DefDoor, StuffSteel,
                0, true, 25, 0, 0, 0, ImperialCivicConstants.WorkSteelDoor, true,
                tier: CivicTier.MovieRoom);
            for (int x = recOffset; x < buildingWidth; x++)
            {
                AddSingleCellStep(
                    x, 18, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.MovieRoom);
            }
            for (int z = 10; z <= 17; z++)
            {
                AddSingleCellStep(
                    buildingWidth - 1, z, CivicBuildPhase.Structure, DefWall, StuffSteel,
                    0, false, 5, 0, 0, 0, ImperialCivicConstants.WorkSteelWall, true,
                    tier: CivicTier.MovieRoom);
            }

            // Roof: Movie Room (x = recOffset..buildingWidth-1, z = 10..18)
            for (int z = SouthWingHeight; z < BuildingHeight; z++)
            {
                for (int x = recOffset; x < buildingWidth; x++)
                {
                    AddSingleCellStep(
                        x, z, CivicBuildPhase.Roof, DefRoofConstructed, string.Empty,
                        0, false, 0, 0, 0, 0, ImperialCivicConstants.WorkRoofCell, true,
                        tier: CivicTier.MovieRoom);
                }
            }

            // Furniture: MegascreenTelevision + 10 Master Craftsman Devilstrand Armchairs + 4 WallLamps
            AddRectStep(
                recOffset + 4, 17, recOffset + 6, 17, CivicBuildPhase.Furniture, DefMegascreenTelevision, string.Empty,
                2, true, 3, 1,
                steelCost: ImperialCivicConstants.MegascreenSteelCost,
                clothCost: 0, woodCost: 0,
                componentCost: ImperialCivicConstants.MegascreenComponentCost,
                workAmount: ImperialCivicConstants.WorkMegascreenTelevision, isRoofedCell: true,
                tier: CivicTier.MovieRoom,
                requiresMasterCraftsman: true);

            int[] movieRowZs = { 14, 12 };
            for (int r = 0; r < movieRowZs.Length; r++)
            {
                int rowZ = movieRowZs[r];
                for (int x = recOffset + 3; x <= recOffset + 7; x++)
                {
                    AddSingleCellStep(
                        x, rowZ, CivicBuildPhase.Furniture, DefArmchair, StuffDevilstrand,
                        0, true,
                        steelCost: 0, clothCost: 0, woodCost: 0, componentCost: 0,
                        workAmount: ImperialCivicConstants.WorkArmchair, isRoofedCell: true,
                        tier: CivicTier.MovieRoom,
                        devilstrandCost: ImperialCivicConstants.ArmchairDevilstrandCost,
                        requiresMasterCraftsman: true);
                }
            }

            AddSingleCellStep(
                recOffset + 2, 17, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                0, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.MovieRoom);
            AddSingleCellStep(
                recOffset + 8, 17, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                0, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.MovieRoom);
            AddSingleCellStep(
                recOffset + 2, 10, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                2, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.MovieRoom);
            AddSingleCellStep(
                recOffset + 8, 10, CivicBuildPhase.Furniture, DefWallLamp, string.Empty,
                2, true, 15, 0, 0, 0, ImperialCivicConstants.WorkWallLamp, true,
                tier: CivicTier.MovieRoom);
        }

        return plan;
    }

    public static int NormalizeRotation(int rotationSteps90)
    {
        int r = rotationSteps90 % 4;
        return r < 0 ? r + 4 : r;
    }

    /// <summary>
    /// Rotates a relative cell (dx, dz) clockwise by rotationSteps90 * 90 degrees.
    /// Matches RimWorld Rot4 clockwise order: 0=North, 1=East, 2=South, 3=West.
    /// </summary>
    public static (int Rx, int Rz) RotateCell(int dx, int dz, int rotationSteps90)
    {
        switch (NormalizeRotation(rotationSteps90))
        {
            case 1: return (dz, -dx);
            case 2: return (-dx, -dz);
            case 3: return (-dz, dx);
            default: return (dx, dz);
        }
    }

    /// <summary>
    /// Computes the exact RimWorld center cell (cx, cz) such that GenAdj.OccupiedRect(center, rot, size)
    /// produces the rectangle starting at (minX, minZ) with rotated dimensions.
    /// </summary>
    public static (int Cx, int Cz) ComputeRimWorldCenterForRect(
        int minX, int minZ, int unrotatedSizeX, int unrotatedSizeZ, byte rotByte)
    {
        int rot = rotByte & 3;
        int sx = (rot == 1 || rot == 3) ? unrotatedSizeZ : unrotatedSizeX;
        int sz = (rot == 1 || rot == 3) ? unrotatedSizeX : unrotatedSizeZ;

        int shiftX = 0;
        int shiftZ = 0;
        switch (rot)
        {
            case 1: shiftX = 0; shiftZ = -1; break;
            case 2: shiftX = -1; shiftZ = -1; break;
            case 3: shiftX = -1; shiftZ = 0; break;
        }

        int adjX = minX + (sx - 1) / 2;
        int adjZ = minZ + (sz - 1) / 2;
        int cx = adjX - (sx % 2 == 0 ? shiftX : 0);
        int cz = adjZ - (sz % 2 == 0 ? shiftZ : 0);
        return (cx, cz);
    }

    /// <summary>
    /// Returns every relative cell occupied by a step using exact RimWorld GenAdj.OccupiedRect math.
    /// </summary>
    public static List<(int Dx, int Dz)> GetOccupiedCells(CivicBlueprintStep step)
    {
        int rot = step.RotationByte & 3;
        int sx = (rot == 1 || rot == 3) ? step.SizeZ : step.SizeX;
        int sz = (rot == 1 || rot == 3) ? step.SizeX : step.SizeZ;

        int adjX = step.Dx;
        int adjZ = step.Dz;
        if (step.SizeX != 1 || step.SizeZ != 1)
        {
            int shiftX = 0;
            int shiftZ = 0;
            switch (rot)
            {
                case 1: shiftX = 0; shiftZ = -1; break;
                case 2: shiftX = -1; shiftZ = -1; break;
                case 3: shiftX = -1; shiftZ = 0; break;
            }
            if (sx % 2 == 0) adjX += shiftX;
            if (sz % 2 == 0) adjZ += shiftZ;
        }

        int minX = adjX - (sx - 1) / 2;
        int minZ = adjZ - (sz - 1) / 2;

        var cells = new List<(int, int)>(sx * sz);
        for (int z = minZ; z < minZ + sz; z++)
        {
            for (int x = minX; x < minX + sx; x++)
            {
                cells.Add((x, z));
            }
        }
        return cells;
    }

    /// <summary>
    /// Returns the cardinal direction unit vector for a RimWorld Rot4 byte (0=N, 1=E, 2=S, 3=W).
    /// </summary>
    public static (int Dx, int Dz) CardinalOffset(byte rotByte)
    {
        switch (rotByte & 3)
        {
            case 0: return (0, 1);
            case 1: return (1, 0);
            case 2: return (0, -1);
            default: return (-1, 0);
        }
    }

    private static void AddStep(CivicCompoundPlan plan, CivicBlueprintStep step)
    {
        plan.Steps.Add(step);
        plan.TotalSteel += step.SteelCost;
        plan.TotalCloth += step.ClothCost;
        plan.TotalDevilstrand += step.DevilstrandCost;
        plan.TotalWood += step.WoodCost;
        plan.TotalComponents += step.ComponentCost;
    }
}
