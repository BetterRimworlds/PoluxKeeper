using System;
using System.Collections.Generic;
using BetterRimworlds.PoluxKeeper;

static class ImperialCivicRulesTests
{
    private static void Check(bool cond, string msg)
    {
        if (!cond)
            throw new Exception("ImperialCivicRulesTests: " + msg);
    }

    public static void Run()
    {
        // 1. 5-Tier Milestone threshold math (15% / 22% / 30% / 50% / 66%, capped at 250x250)
        Check(ImperialCivicRules.ComputeTierThreshold(250 * 250, CivicTier.MessHall) == 1563, "250x250 Tier 1 = 1,563");
        Check(ImperialCivicRules.ComputeTierThreshold(250 * 250, CivicTier.PowerAndLighting) == 2292, "250x250 Tier 2 = 2,292");
        Check(ImperialCivicRules.ComputeTierThreshold(250 * 250, CivicTier.Library) == 3125, "250x250 Tier 3 = 3,125");
        Check(ImperialCivicRules.ComputeTierThreshold(250 * 250, CivicTier.GameRoom) == 5209, "250x250 Tier 4 = 5,209");
        Check(ImperialCivicRules.ComputeTierThreshold(250 * 250, CivicTier.MovieRoom) == 6875, "250x250 Tier 5 = 6,875");

        Check(ImperialCivicRules.ComputeTierThreshold(200 * 200, CivicTier.MessHall) == 1000, "200x200 Tier 1 = 1,000");
        Check(ImperialCivicRules.ComputeTierThreshold(200 * 200, CivicTier.PowerAndLighting) == 1467, "200x200 Tier 2 = 1,467");
        Check(ImperialCivicRules.ComputeTierThreshold(200 * 200, CivicTier.Library) == 2000, "200x200 Tier 3 = 2,000");
        Check(ImperialCivicRules.ComputeTierThreshold(200 * 200, CivicTier.GameRoom) == 3334, "200x200 Tier 4 = 3,334");
        Check(ImperialCivicRules.ComputeTierThreshold(200 * 200, CivicTier.MovieRoom) == 4400, "200x200 Tier 5 = 4,400");

        Check(ImperialCivicRules.ComputeTierThreshold(150 * 150, CivicTier.MessHall) == 563, "150x150 Tier 1 = 563");
        Check(ImperialCivicRules.ComputeTierThreshold(150 * 150, CivicTier.PowerAndLighting) == 825, "150x150 Tier 2 = 825");
        Check(ImperialCivicRules.ComputeTierThreshold(150 * 150, CivicTier.Library) == 1125, "150x150 Tier 3 = 1,125");
        Check(ImperialCivicRules.ComputeTierThreshold(150 * 150, CivicTier.GameRoom) == 1875, "150x150 Tier 4 = 1,875");
        Check(ImperialCivicRules.ComputeTierThreshold(150 * 150, CivicTier.MovieRoom) == 2475, "150x150 Tier 5 = 2,475");

        Check(ImperialCivicRules.ComputeMilestoneThreshold(275 * 275) == 1563, "275x275 Tier 1 caps at 1,563");
        Check(ImperialCivicRules.ComputeTierThreshold(325 * 325, CivicTier.MovieRoom) == 6875, "325x325 Tier 5 caps at 6,875");

        Check(ImperialCivicRules.ComputeUnlockedTier(1562, 250 * 250) == CivicTier.None, "1562 -> None");
        Check(ImperialCivicRules.ComputeUnlockedTier(1563, 250 * 250) == CivicTier.MessHall, "1563 -> Tier 1");
        Check(ImperialCivicRules.ComputeUnlockedTier(2292, 250 * 250) == CivicTier.PowerAndLighting, "2292 -> Tier 2");
        Check(ImperialCivicRules.ComputeUnlockedTier(3125, 250 * 250) == CivicTier.Library, "3125 -> Tier 3");
        Check(ImperialCivicRules.ComputeUnlockedTier(5209, 250 * 250) == CivicTier.GameRoom, "5209 -> Tier 4");
        Check(ImperialCivicRules.ComputeUnlockedTier(6875, 250 * 250) == CivicTier.MovieRoom, "6875 -> Tier 5");
        Check(ImperialCivicRules.GetNextTier(CivicTier.None) == CivicTier.MessHall, "Next(None) -> MessHall");
        Check(ImperialCivicRules.GetNextTier(CivicTier.GameRoom) == CivicTier.MovieRoom, "Next(GameRoom) -> MovieRoom");
        Check(ImperialCivicRules.GetNextTier(CivicTier.MovieRoom) == CivicTier.None, "Next(MovieRoom) -> None");

        // 2. Dining seat calculation (rounded up to full table capacity: 4, 8, 16, or 24)
        Check(ImperialCivicRules.ComputeTargetDiningSeats(1) == 4, "1 colonist -> 4 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(4) == 4, "4 colonists -> 4 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(8) == 4, "8 colonists -> 4 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(9) == 8, "9 colonists -> 8 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(10) == 8, "10 colonists -> 8 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(16) == 8, "16 colonists -> 8 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(17) == 16, "17 colonists -> 16 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(20) == 16, "20 colonists -> 16 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(30) == 16, "30 colonists -> 16 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(33) == 24, "33 colonists -> 24 seats");
        Check(ImperialCivicRules.ComputeTargetDiningSeats(100) == 24, "100 colonists -> 24 seats");

        // 3. Compound layout invariants across all table sizes & all 4 rotations (full + tiered)
        int[] colonistSamples = { 4, 10, 16, 20, 32, 48 };
        foreach (int colonists in colonistSamples)
        {
            for (int rot = 0; rot < 4; rot++)
            {
                VerifyPlan(colonists, rot);
                VerifyTieredSequence(colonists, rot);
            }
        }

        // 4. Civic Center HUD reachability rules
        const int area250 = 250 * 250; // 62,500
        const int threshold250 = 1563;

        Check(ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: true,
                charterAwarded: false,
                hasReceivingFacility: false,
                hasDispatchFacility: false,
                pollutedCells: 31251,
                mapArea: area250,
                shippedPacks: 0,
                inTransitPacks: 0,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            ">50% polluted player settlement without terminal has Civic Center within reach");

        Check(!ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: true,
                charterAwarded: false,
                hasReceivingFacility: false,
                hasDispatchFacility: false,
                pollutedCells: 31250,
                mapArea: area250,
                shippedPacks: 0,
                inTransitPacks: 0,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            "<=50% polluted map without terminal cannot request dispatch, so not within reach");

        Check(ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: true,
                charterAwarded: false,
                hasReceivingFacility: false,
                hasDispatchFacility: true,
                pollutedCells: 10000, // 1,667 packs from ground
                mapArea: area250,
                shippedPacks: 1000,
                inTransitPacks: 0,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            "Map with terminal below 50% stays within reach when shipped + remaining ground >= threshold");

        Check(!ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: true,
                charterAwarded: false,
                hasReceivingFacility: false,
                hasDispatchFacility: true,
                pollutedCells: 6000, // 1,000 packs from ground
                mapArea: area250,
                shippedPacks: 500,
                inTransitPacks: 0,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            "Map with terminal is no longer within reach when shipped + remaining packs < threshold");

        Check(ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: true,
                charterAwarded: false,
                hasReceivingFacility: false,
                hasDispatchFacility: true,
                pollutedCells: 0,
                mapArea: area250,
                shippedPacks: 1400,
                inTransitPacks: 163,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            "0% polluted map stays within reach while final shipment is in transit");

        Check(ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: true,
                charterAwarded: false,
                hasReceivingFacility: false,
                hasDispatchFacility: true,
                pollutedCells: 0,
                mapArea: area250,
                shippedPacks: 1000,
                inTransitPacks: 0,
                bufferedPacks: 400,
                spawnedPacksOnMap: 163,
                thresholdPacks: threshold250),
            "Buffered + spawned wastepacks count toward reachability");

        Check(!ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: true,
                charterAwarded: true,
                hasReceivingFacility: false,
                hasDispatchFacility: true,
                pollutedCells: 50000,
                mapArea: area250,
                shippedPacks: threshold250,
                inTransitPacks: 0,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            "Already-awarded charter hides Civic HUD readout");

        Check(!ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: true,
                charterAwarded: false,
                hasReceivingFacility: true,
                hasDispatchFacility: false,
                pollutedCells: 50000,
                mapArea: area250,
                shippedPacks: 0,
                inTransitPacks: 0,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            "Receiving hub map never shows Civic HUD readout");

        Check(!ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: false,
                isPlayerSettlement: true,
                charterAwarded: false,
                hasReceivingFacility: false,
                hasDispatchFacility: true,
                pollutedCells: 50000,
                mapArea: area250,
                shippedPacks: 1000,
                inTransitPacks: 0,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            "Non-operational Imperial service hides Civic HUD readout");

        Check(!ImperialCivicRules.IsCivicCenterWithinReach(
                serviceOperational: true,
                isPlayerSettlement: false,
                charterAwarded: false,
                hasReceivingFacility: false,
                hasDispatchFacility: false,
                pollutedCells: 50000,
                mapArea: area250,
                shippedPacks: 0,
                inTransitPacks: 0,
                bufferedPacks: 0,
                spawnedPacksOnMap: 0,
                thresholdPacks: threshold250),
            "Non-settlement map hides Civic HUD readout");

        // 5. Ledger ActivePacksFrom counts only active shipments from the given origin
        var ledger = new ImperialShipmentLedger();
        var s1 = ledger.TryReserveAndCreateShipment(10, 2, 300, 0, 2000, 2000, 100, 500);
        var s2 = ledger.TryReserveAndCreateShipment(10, 2, 250, 0, 2000, 2000, 100, 600);
        var s3 = ledger.TryReserveAndCreateShipment(11, 2, 400, 0, 2000, 2000, 100, 700);
        Check(s1 != null && s2 != null && s3 != null, "Shipments created");
        Check(ledger.ActivePacksFrom(10) == 550, "Origin 10 has 550 active packs in transit");
        Check(ledger.ActivePacksFrom(11) == 400, "Origin 11 has 400 active packs in transit");
        ledger.TryMarkDelivered(s1.ShipmentId);
        Check(ledger.ActivePacksFrom(10) == 250, "Delivered shipment no longer counted in ActivePacksFrom");

        // 6. Engineer daylight schedule & QoL rules
        Check(!ImperialCivicRules.IsDaylightForWork(0.0f), "Pitch dark is not daylight for work");
        Check(!ImperialCivicRules.IsDaylightForWork(0.499f), "Below 50% light (plant growth threshold) stops work");
        Check(ImperialCivicRules.IsDaylightForWork(0.50f), "50% light allows work");
        Check(ImperialCivicRules.IsDaylightForWork(1.0f), "Full sunlight allows work");

        Check(ImperialCivicRules.ShouldEngineerEat(0.8f, 0.25f, 0.30f), "Hungry engineer eats during daylight");
        Check(!ImperialCivicRules.ShouldEngineerEat(0.8f, 0.50f, 0.30f), "Fed engineer keeps working during daylight");
        Check(ImperialCivicRules.ShouldEngineerEat(0.2f, 0.60f, 0.30f), "Moderately hungry engineer eats during off-hours");
        Check(!ImperialCivicRules.ShouldEngineerEat(0.2f, 0.70f, 0.30f), "Well-fed engineer does not eat during off-hours");

        Check(!ImperialCivicRules.ShouldEngineerSleep(0.8f, 0.50f), "Engineer stays awake at 50% rest during daylight");
        Check(ImperialCivicRules.ShouldEngineerSleep(0.8f, 0.25f), "Exhausted engineer sleeps during daylight");
        Check(ImperialCivicRules.ShouldEngineerSleep(0.2f, 0.60f), "Engineer sleeps at night below 75% rest");
        Check(!ImperialCivicRules.ShouldEngineerSleep(0.2f, 0.85f), "Well-rested engineer does not force-sleep at night");

        Check(ImperialCivicRules.PickLuxuryBedrollStuffDefName(0) == "Synthread", "Index 0 -> Synthread");
        Check(ImperialCivicRules.PickLuxuryBedrollStuffDefName(1) == "DevilstrandCloth", "Index 1 -> DevilstrandCloth");
        Check(ImperialCivicRules.PickLuxuryBedrollStuffDefName(2) == "Hyperweave", "Index 2 -> Hyperweave");
        Check(ImperialCivicRules.PickLuxuryBedrollStuffDefName(3) == "Synthread", "Index 3 wraps to Synthread");
        Check(ImperialCivicRules.PickLuxuryBedrollStuffDefName(-1) == "Hyperweave", "Negative index wraps cleanly");

        // 7. Site clearing gate before Imperial arrival
        Check(ImperialCivicRules.IsSiteClearForImperialArrival(0, 0, 0),
            "Site with 0 plants, 0 items, 0 structures is clear");
        Check(!ImperialCivicRules.IsSiteClearForImperialArrival(1, 0, 0),
            "Site with remaining plants is not clear");
        Check(!ImperialCivicRules.IsSiteClearForImperialArrival(0, 1, 0),
            "Site with remaining stone chunks/items is not clear");
        Check(!ImperialCivicRules.IsSiteClearForImperialArrival(0, 0, 1),
            "Site with remaining blocking structures is not clear");

        string[] conduitOnly = { ImperialCivicLayoutPlanner.DefHiddenConduit };
        string[] lampOnly = { ImperialCivicLayoutPlanner.DefWallLamp };
        string[] doorOnly = { ImperialCivicLayoutPlanner.DefDoor };
        string[] floorAndDoor =
        {
            ImperialCivicLayoutPlanner.DefMetalTile,
            ImperialCivicLayoutPlanner.DefDoor
        };
        string[] generatorOnly = { ImperialCivicLayoutPlanner.DefToxifierGenerator };
        string[] roofOnly = { ImperialCivicLayoutPlanner.DefRoofConstructed };

        Check(!ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, false, true, conduitOnly),
            "Mess Hall wall under a hidden conduit stays");
        Check(!ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefDoor, false, true, conduitOnly),
            "Mess Hall door under a hidden conduit stays");
        Check(!ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefDiningChair, false, true, conduitOnly),
            "Furniture under a hidden conduit stays");
        Check(ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, true, true, conduitOnly),
            "Mineable rock on a conduit cell still has to be cleared");
        Check(ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, false, true, lampOnly),
            "A wall on a wall-lamp cell has to be cleared");
        Check(ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, false, true, generatorOnly),
            "A wall on the toxifier pad has to be cleared");
        Check(!ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, false, true, doorOnly),
            "Expansion door replaces an existing wall without a colonist deconstruct");
        Check(ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, false, false, doorOnly),
            "Initial placement still clears a wall where a door will be built");
        Check(ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, false, true, floorAndDoor),
            "A floor step on a doorway still requires the wall to be cleared");
        Check(!ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, false, true, roofOnly),
            "A roof step does not require the wall under it to be cleared");
        Check(ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefWall, false, true, Array.Empty<string>()),
            "Reserved footprint with no pending step still requires clearance");
        Check(!ImperialCivicRules.BuildingDefBlocksSiteClear(
                ImperialCivicLayoutPlanner.DefHiddenConduit, false, true, lampOnly),
            "An existing hidden conduit never blocks clearance");

        // A lamp that faces a door (player cut one into the mess-hall wall) must
        // slide along that wall instead of spawning with nothing to mount on.
        var eastFacing = new List<(int X, int Z)>(
            ImperialCivicRules.AttachmentSpawnCandidates(69, 114, rotationSteps90: 1, maxSlide: 2));
        Check(eastFacing.Count == 5, "East-facing attachment tries the planned cell plus two slides each way");
        Check(eastFacing[0].X == 69 && eastFacing[0].Z == 114, "First attachment candidate is the planned cell");
        Check(eastFacing[1].X == 69 && eastFacing[1].Z == 113, "East-facing lamp slides south along the wall");
        Check(eastFacing[2].X == 69 && eastFacing[2].Z == 115, "East-facing lamp slides north along the wall");
        ImperialCivicRules.AttachmentSlide(0, out int northSlideX, out int northSlideZ);
        Check(northSlideX == 1 && northSlideZ == 0, "North-facing lamp slides along x");

        // 8. Zero-pollution Imperial Civic Reclamation & Buyout rules
        Check(ImperialCivicConstants.BuyoutSilverCost == 25000,
            "Buyout silver cost must be 25,000");
        Check(ImperialCivicRules.ComputeGoldBuyoutCount() == 2500,
            "25,000 silver at 10 silver/gold equals 2,500 gold");
        Check(ImperialCivicRules.ComputeGoldBuyoutCount(25000, 12.5f) == 2000,
            "25,000 silver at 12.5 silver/gold equals 2,000 gold");
        Check(ImperialCivicRules.ComputeGoldBuyoutCount(25000, 0f) == 2500,
            "Zero gold market value falls back to default rate (10)");

        Check(!ImperialCivicRules.CanAffordSilverBuyout(24999), "24,999 silver cannot afford buyout");
        Check(ImperialCivicRules.CanAffordSilverBuyout(25000), "25,000 silver affords buyout");
        Check(!ImperialCivicRules.CanAffordGoldBuyout(2499), "2,499 gold cannot afford buyout");
        Check(ImperialCivicRules.CanAffordGoldBuyout(2500), "2,500 gold affords buyout");

        Check(ImperialCivicRules.TryComputeCombinedBuyout(15000, 1000, out int cs1, out int cg1) &&
              cs1 == 15000 && cg1 == 1000,
            "15,000 silver + 1,000 gold covers 25,000 silver");
        Check(ImperialCivicRules.TryComputeCombinedBuyout(15005, 1000, out int cs2, out int cg2) &&
              cs2 == 15000 && cg2 == 1000,
            "Combined buyout avoids overcharging silver when gold covers remainder");
        Check(ImperialCivicRules.TryComputeCombinedBuyout(4, 2500, out int cs3, out int cg3) &&
              cs3 == 0 && cg3 == 2500,
            "Full gold coverage requires 0 silver");
        Check(!ImperialCivicRules.TryComputeCombinedBuyout(5, 2499, out _, out _),
            "5 silver + 2,499 gold (24,995 value) is insufficient");

        Check(ImperialCivicRules.ShouldTriggerCivicReclamation(
                featureAvailable: true,
                serviceOperational: true,
                isPlayerSettlement: true,
                hasCivicCompound: true,
                status: CivicReclamationStatus.None,
                pollutedCells: 0),
            "Reclamation triggers at 0 polluted cells with an active Civic Center");
        Check(!ImperialCivicRules.ShouldTriggerCivicReclamation(
                featureAvailable: true,
                serviceOperational: true,
                isPlayerSettlement: true,
                hasCivicCompound: true,
                status: CivicReclamationStatus.None,
                pollutedCells: 1),
            "Reclamation does not trigger while 1 polluted cell remains");
        Check(!ImperialCivicRules.ShouldTriggerCivicReclamation(
                featureAvailable: true,
                serviceOperational: true,
                isPlayerSettlement: true,
                hasCivicCompound: true,
                status: CivicReclamationStatus.PaidToKeep,
                pollutedCells: 0),
            "Reclamation never triggers again after buyout");
        Check(!ImperialCivicRules.ShouldTriggerCivicReclamation(
                featureAvailable: true,
                serviceOperational: true,
                isPlayerSettlement: true,
                hasCivicCompound: true,
                status: CivicReclamationStatus.Disassembling,
                pollutedCells: 0),
            "Reclamation does not re-trigger while disassembling");
        Check(!ImperialCivicRules.ShouldTriggerCivicReclamation(
                featureAvailable: true,
                serviceOperational: false,
                isPlayerSettlement: true,
                hasCivicCompound: true,
                status: CivicReclamationStatus.None,
                pollutedCells: 0),
            "Reclamation does not trigger when Empire is unavailable/hostile");

        Check(ImperialCivicRules.ComputeDisassemblyWork(CivicBuildPhase.Roof, 30f) == 30f,
            "Roof disassembly work is 30");
        Check(ImperialCivicRules.ComputeDisassemblyWork(CivicBuildPhase.Floor, 800f) == 120f,
            "Floor disassembly work is 120");
        Check(ImperialCivicRules.ComputeDisassemblyWork(CivicBuildPhase.Conduit, 280f) == 80f,
            "Conduit disassembly work is 80");
        Check(ImperialCivicRules.ComputeDisassemblyWork(CivicBuildPhase.Structure, 850f) == 300f,
            "Door disassembly work caps at 300");
        Check(ImperialCivicRules.ComputeDisassemblyWork(CivicBuildPhase.Furniture, 80000f) == 2000f,
            "Megascreen TV disassembly work caps at 2,000");

        Console.WriteLine("All Imperial Civic Grant rules & layout assertions passed.");
    }

    private static void VerifyPlan(int colonists, int rot)
    {
        string tag = $"(colonists={colonists}, rot={rot})";
        CivicCompoundPlan plan = ImperialCivicLayoutPlanner.BuildPlan(colonists, rot);

        int expectedSeats = ImperialCivicRules.ComputeTargetDiningSeats(colonists);
        int expectedCols = expectedSeats <= 8 ? 1 : (expectedSeats <= 16 ? 2 : 3);
        Check(plan.TargetSeats == expectedSeats, $"TargetSeats mismatch {tag}");
        Check(plan.TableColumns == expectedCols, $"TableColumns mismatch {tag}");

        var floorCells = new HashSet<(int, int)>();
        var conduitCells = new HashSet<(int, int)>();
        var wallCells = new HashSet<(int, int)>();
        var doorCells = new HashSet<(int, int)>();
        var roofCells = new HashSet<(int, int)>();
        var solidOccupied = new HashSet<(int, int)>(); // walls, doors, furniture, generator

        var billiardsCells = new List<(int, int)>();
        var pokerCells = new HashSet<(int, int)>();
        var chairSteps = new List<CivicBlueprintStep>();
        var armchairSteps = new List<CivicBlueprintStep>();
        var bookcaseSteps = new List<CivicBlueprintStep>();
        var wallLampSteps = new List<CivicBlueprintStep>();
        var toxifierCells = new List<(int, int)>();
        CivicBlueprintStep? horseshoesStep = null;
        CivicBlueprintStep? megascreenStep = null;
        var megascreenCells = new List<(int, int)>();

        int sumSteel = 0, sumCloth = 0, sumDevilstrand = 0, sumWood = 0, sumComp = 0;
        int tableCount = 0;

        foreach (CivicBlueprintStep step in plan.Steps)
        {
            sumSteel += step.SteelCost;
            sumCloth += step.ClothCost;
            sumDevilstrand += step.DevilstrandCost;
            sumWood += step.WoodCost;
            sumComp += step.ComponentCost;

            List<(int Dx, int Dz)> cells = ImperialCivicLayoutPlanner.GetOccupiedCells(step);
            Check(cells.Count == step.SizeX * step.SizeZ, $"Occupied cell count mismatch for {step.DefName} {tag}");

            switch (step.Phase)
            {
                case CivicBuildPhase.Floor:
                    foreach (var c in cells)
                        Check(floorCells.Add(c), $"Duplicate floor cell {c} {tag}");
                    break;
                case CivicBuildPhase.Conduit:
                    foreach (var c in cells)
                        Check(conduitCells.Add(c), $"Duplicate conduit cell {c} {tag}");
                    break;
                case CivicBuildPhase.Roof:
                    foreach (var c in cells)
                        Check(roofCells.Add(c), $"Duplicate roof cell {c} {tag}");
                    break;
                case CivicBuildPhase.Structure:
                    foreach (var c in cells)
                    {
                        Check(solidOccupied.Add(c), $"Overlapping structure cell {c} ({step.DefName}) {tag}");
                        Check(c != (0, 0), $"Structure overlaps site origin (0,0) {tag}");
                        if (step.DefName == ImperialCivicLayoutPlanner.DefWall)
                            wallCells.Add(c);
                        else if (step.DefName == ImperialCivicLayoutPlanner.DefDoor)
                            doorCells.Add(c);
                    }
                    break;
                case CivicBuildPhase.Furniture:
                    foreach (var c in cells)
                    {
                        Check(solidOccupied.Add(c), $"Overlapping furniture/generator cell {c} ({step.DefName}) {tag}");
                        Check(c != (0, 0), $"Furniture overlaps site origin (0,0) {tag}");
                    }
                    if (step.DefName == ImperialCivicLayoutPlanner.DefBilliardsTable)
                        billiardsCells.AddRange(cells);
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefPokerTable)
                        foreach (var c in cells) pokerCells.Add(c);
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefDiningChair)
                        chairSteps.Add(step);
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefArmchair)
                        armchairSteps.Add(step);
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefBookcase)
                        bookcaseSteps.Add(step);
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefMegascreenTelevision)
                    {
                        megascreenStep = step;
                        megascreenCells.AddRange(cells);
                    }
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefWallLamp)
                        wallLampSteps.Add(step);
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefToxifierGenerator)
                        toxifierCells.AddRange(cells);
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefHorseshoesPin)
                        horseshoesStep = step;
                    else if (step.DefName == ImperialCivicLayoutPlanner.DefTable2x2 ||
                             step.DefName == ImperialCivicLayoutPlanner.DefTable2x4)
                        tableCount++;
                    break;
            }
        }

        // Exact material totals
        Check(sumSteel == plan.TotalSteel && plan.TotalSteel > 0, $"Steel total mismatch {tag}");
        Check(sumCloth == plan.TotalCloth && plan.TotalCloth == 130, $"Cloth total mismatch (expected 130) {tag}");
        Check(sumDevilstrand == plan.TotalDevilstrand && plan.TotalDevilstrand == 2200,
            $"Devilstrand total mismatch (expected 2200, got {plan.TotalDevilstrand}) {tag}");
        Check(sumWood == plan.TotalWood && plan.TotalWood == 95,
            $"Wood total mismatch (expected 95, got {plan.TotalWood}) {tag}");
        Check(sumComp == plan.TotalComponents && plan.TotalComponents == 25,
            $"Components total mismatch (expected 25, got {plan.TotalComponents}) {tag}");

        // Expected counts
        Check(doorCells.Count == 6, $"Expected 6 doors, got {doorCells.Count} {tag}");
        Check(tableCount == expectedCols, $"Expected {expectedCols} dining tables, got {tableCount} {tag}");
        Check(chairSteps.Count == expectedSeats, $"Expected {expectedSeats} Mess Hall dining chairs, got {chairSteps.Count} {tag}");
        Check(armchairSteps.Count == 20, $"Expected 20 Devilstrand armchairs (8 Poker + 2 Library + 10 Movie), got {armchairSteps.Count} {tag}");
        Check(bookcaseSteps.Count == 2, $"Expected 2 Library bookcases, got {bookcaseSteps.Count} {tag}");
        Check(megascreenStep.HasValue && megascreenCells.Count == 3, $"MegascreenTelevision should occupy 3 cells {tag}");
        Check(billiardsCells.Count == 6, $"Billiards table should occupy 6 cells {tag}");
        Check(pokerCells.Count == 4, $"Poker table should occupy 4 cells {tag}");
        Check(toxifierCells.Count == 4, $"ToxifierGenerator should occupy 4 cells {tag}");
        Check(horseshoesStep.HasValue, $"HorseshoesPin missing {tag}");
        Check(wallLampSteps.Count == 2 * (expectedCols + 2) + 6,
            $"Expected {2 * (expectedCols + 2) + 6} wall lamps, got {wallLampSteps.Count} {tag}");

        // Site origin (0, 0) is open interior floor & roofed
        Check(floorCells.Contains((0, 0)) && roofCells.Contains((0, 0)), $"Origin (0,0) must be open roofed floor {tag}");

        // Billiards table 1-tile 8-way perimeter is 100% clear interior floor
        var billiardsSet = new HashSet<(int, int)>(billiardsCells);
        foreach (var (bx, bz) in billiardsCells)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    var adj = (bx + dx, bz + dz);
                    if (billiardsSet.Contains(adj))
                        continue;
                    Check(floorCells.Contains(adj), $"Billiards perimeter {adj} must be interior floor {tag}");
                    Check(!solidOccupied.Contains(adj), $"Billiards perimeter {adj} must be completely clear {tag}");
                }
            }
        }

        // All 20 Devilstrand Armchairs use DevilstrandCloth and require the Master Craftsman (level 20).
        // 8 face inward around the PokerTable, 10 sit inside the MegascreenTelevision watch zone facing the TV,
        // and 2 sit in the Library.
        var tv = megascreenStep.Value;
        var (tvFwdDx, tvFwdDz) = ImperialCivicLayoutPlanner.CardinalOffset(tv.RotationByte);
        var (tvSideDx, tvSideDz) = ImperialCivicLayoutPlanner.RotateCell(1, 0, rot);
        byte tvOppositeRot = (byte)((tv.RotationByte + 2) & 3);
        var tvWatchRect = new HashSet<(int, int)>();
        for (int dist = 2; dist <= 7; dist++)
        {
            for (int side = -3; side <= 3; side++)
            {
                tvWatchRect.Add((tv.Dx + tvFwdDx * dist + tvSideDx * side, tv.Dz + tvFwdDz * dist + tvSideDz * side));
            }
        }

        int pokerFacingArmchairs = 0;
        int movieRoomArmchairs = 0;
        foreach (CivicBlueprintStep ch in armchairSteps)
        {
            Check(ch.StuffDefName == ImperialCivicLayoutPlanner.StuffDevilstrand,
                $"Armchair must use DevilstrandCloth {tag}");
            Check(ch.DevilstrandCost == ImperialCivicConstants.ArmchairDevilstrandCost,
                $"Armchair must cost 110 devilstrand {tag}");
            Check(ch.RequiresMasterCraftsman,
                $"Armchair must require Master Craftsman {tag}");
            var (fx, fz) = ImperialCivicLayoutPlanner.CardinalOffset(ch.RotationByte);
            var target = (ch.Dx + fx, ch.Dz + fz);
            if (pokerCells.Contains(target))
                pokerFacingArmchairs++;
            else if (tvWatchRect.Contains((ch.Dx, ch.Dz)) && ch.RotationByte == tvOppositeRot)
                movieRoomArmchairs++;
        }
        Check(pokerFacingArmchairs == 8, $"Poker table must have 8 inward-facing adjacent armchairs, got {pokerFacingArmchairs} {tag}");
        Check(movieRoomArmchairs == 10, $"Movie Room must have 10 armchairs facing the Megascreen TV inside watch zone, got {movieRoomArmchairs} {tag}");

        // Library bookcases use WoodLog and are inside the roofed floor area
        foreach (CivicBlueprintStep bc in bookcaseSteps)
        {
            Check(bc.StuffDefName == ImperialCivicLayoutPlanner.StuffWoodLog, $"Bookcase must use WoodLog {tag}");
            foreach (var c in ImperialCivicLayoutPlanner.GetOccupiedCells(bc))
            {
                Check(floorCells.Contains(c) && roofCells.Contains(c), $"Bookcase cell {c} must be roofed interior floor {tag}");
            }
        }

        // MegascreenTelevision is roofed and orthogonally adjacent to the HiddenConduit spine
        bool tvAdjacentToConduit = false;
        foreach (var (tx, tz) in megascreenCells)
        {
            Check(floorCells.Contains((tx, tz)) && roofCells.Contains((tx, tz)),
                $"MegascreenTelevision cell ({tx},{tz}) must be roofed interior floor {tag}");
            if (conduitCells.Contains((tx + 1, tz)) ||
                conduitCells.Contains((tx - 1, tz)) ||
                conduitCells.Contains((tx, tz + 1)) ||
                conduitCells.Contains((tx, tz - 1)))
            {
                tvAdjacentToConduit = true;
            }
        }
        Check(tvAdjacentToConduit, $"MegascreenTelevision must be orthogonally adjacent to HiddenConduit spine {tag}");

        // HorseshoesPin has a 3-tile-wide, 5-tile-long unobstructed throwing lane inside the Rec Room
        // In unrotated space, throwing direction is South (0, -1), width axis is East (1, 0).
        var pin = horseshoesStep.Value;
        var (throwDx, throwDz) = ImperialCivicLayoutPlanner.RotateCell(0, -1, rot);
        var (sideDx, sideDz) = ImperialCivicLayoutPlanner.RotateCell(1, 0, rot);
        for (int dist = 1; dist <= 5; dist++)
        {
            for (int side = -1; side <= 1; side++)
            {
                var laneCell = (pin.Dx + throwDx * dist + sideDx * side, pin.Dz + throwDz * dist + sideDz * side);
                Check(floorCells.Contains(laneCell), $"Horseshoes lane cell {laneCell} must be interior floor {tag}");
                Check(!solidOccupied.Contains(laneCell), $"Horseshoes lane cell {laneCell} must be unobstructed {tag}");
            }
        }

        // Every roofed cell is within 6 tiles (Chebyshev/Euclidean <= 6) of a wall (valid RimWorld roof support)
        foreach (var (rx, rz) in roofCells)
        {
            bool supported = false;
            foreach (var (wx, wz) in wallCells)
            {
                int dx = rx - wx;
                int dz = rz - wz;
                if (dx * dx + dz * dz <= 36)
                {
                    supported = true;
                    break;
                }
            }
            Check(supported, $"Roofed cell ({rx},{rz}) lacks wall support within 6 tiles {tag}");
        }

        // WallLamps attach to a Wall in their facing direction and are orthogonally adjacent to a HiddenConduit
        foreach (CivicBlueprintStep lamp in wallLampSteps)
        {
            var (fx, fz) = ImperialCivicLayoutPlanner.CardinalOffset(lamp.RotationByte);
            var wallTarget = (lamp.Dx + fx, lamp.Dz + fz);
            Check(wallCells.Contains(wallTarget), $"WallLamp at ({lamp.Dx},{lamp.Dz}) rot={lamp.RotationByte} must attach to wall at {wallTarget} {tag}");
            Check(conduitCells.Contains(wallTarget), $"WallLamp at ({lamp.Dx},{lamp.Dz}) must be adjacent to HiddenConduit at {wallTarget} {tag}");
        }

        // ToxifierGenerator is outdoors (unroofed) and orthogonally adjacent to the HiddenConduit spine
        bool toxAdjacentToConduit = false;
        foreach (var (tx, tz) in toxifierCells)
        {
            Check(!roofCells.Contains((tx, tz)), $"ToxifierGenerator cell ({tx},{tz}) must be unroofed {tag}");
            if (conduitCells.Contains((tx + 1, tz)) ||
                conduitCells.Contains((tx - 1, tz)) ||
                conduitCells.Contains((tx, tz + 1)) ||
                conduitCells.Contains((tx, tz - 1)))
            {
                toxAdjacentToConduit = true;
            }
        }
        Check(toxAdjacentToConduit, $"ToxifierGenerator must be orthogonally adjacent to HiddenConduit spine {tag}");

        // Verify HiddenConduit spine is a single orthogonally connected component
        var visited = new HashSet<(int, int)>();
        var queue = new Queue<(int, int)>();
        using (var e = conduitCells.GetEnumerator())
        {
            if (e.MoveNext())
            {
                visited.Add(e.Current);
                queue.Enqueue(e.Current);
            }
        }
        while (queue.Count > 0)
        {
            var (cx, cz) = queue.Dequeue();
            var neighbors = new (int, int)[] { (cx + 1, cz), (cx - 1, cz), (cx, cz + 1), (cx, cz - 1) };
            foreach (var n in neighbors)
            {
                if (conduitCells.Contains(n) && visited.Add(n))
                    queue.Enqueue(n);
            }
        }
        Check(visited.Count == conduitCells.Count, $"HiddenConduit spine must be fully connected {tag}");
    }

    private static void VerifyTieredSequence(int colonists, int rot)
    {
        string tag = $"(tiered colonists={colonists}, rot={rot})";
        var cumulativeConduits = new HashSet<(int, int)>();
        var toxCells = new List<(int, int)>();

        for (int t = (int)CivicTier.MessHall; t <= ImperialCivicConstants.MaxTier; t++)
        {
            CivicTier tier = (CivicTier)t;
            CivicCompoundPlan delta = ImperialCivicLayoutPlanner.BuildPlan(colonists, rot, tier, tier);
            Check(delta.Steps.Count > 0, $"Tier {tier} delta must have steps {tag}");

            int masterSteps = 0;
            int doorSteps = 0;
            int conduitSteps = 0;
            foreach (CivicBlueprintStep step in delta.Steps)
            {
                Check(step.Tier == tier, $"Step in Tier {tier} delta had unexpected tier {step.Tier} {tag}");
                if (step.RequiresMasterCraftsman)
                    masterSteps++;
                if (step.Phase == CivicBuildPhase.Structure && step.DefName == ImperialCivicLayoutPlanner.DefDoor)
                    doorSteps++;
                if (step.Phase == CivicBuildPhase.Conduit)
                {
                    conduitSteps++;
                    foreach (var c in ImperialCivicLayoutPlanner.GetOccupiedCells(step))
                        Check(cumulativeConduits.Add(c), $"Duplicate conduit cell {c} across tiers at Tier {tier} {tag}");
                }
                if (step.DefName == ImperialCivicLayoutPlanner.DefToxifierGenerator)
                    toxCells.AddRange(ImperialCivicLayoutPlanner.GetOccupiedCells(step));
            }

            switch (tier)
            {
                case CivicTier.MessHall:
                    Check(conduitSteps == 0, $"Tier 1 Mess Hall should have 0 conduits {tag}");
                    Check(masterSteps == 0, $"Tier 1 Mess Hall should have 0 Master Craftsman steps {tag}");
                    Check(doorSteps == 1, $"Tier 1 Mess Hall should have 1 exterior door {tag}");
                    break;
                case CivicTier.PowerAndLighting:
                    Check(conduitSteps > 0, $"Tier 2 Power & Lighting must add conduits {tag}");
                    Check(toxCells.Count == 4, $"Tier 2 Power & Lighting must place 2x2 ToxifierGenerator {tag}");
                    Check(masterSteps == 0, $"Tier 2 Power & Lighting should have 0 Master Craftsman steps {tag}");
                    break;
                case CivicTier.Library:
                    Check(doorSteps == 1, $"Tier 3 Library should add 1 shared door into Mess Hall {tag}");
                    Check(masterSteps == 2, $"Tier 3 Library should have 2 Master Craftsman armchairs {tag}");
                    break;
                case CivicTier.GameRoom:
                    Check(doorSteps == 2, $"Tier 4 Game Room should add 2 doors (shared + exterior) {tag}");
                    Check(masterSteps == 8, $"Tier 4 Game Room should have 8 Master Craftsman armchairs {tag}");
                    break;
                case CivicTier.MovieRoom:
                    Check(doorSteps == 2, $"Tier 5 Movie Room should add 2 shared doors {tag}");
                    Check(masterSteps == 11, $"Tier 5 Movie Room should have 11 Master Craftsman steps (TV + 10 armchairs) {tag}");
                    break;
            }

            if (t >= (int)CivicTier.PowerAndLighting)
            {
                // Verify cumulative conduit network is always 1 connected component touching ToxifierGenerator
                var visited = new HashSet<(int, int)>();
                var queue = new Queue<(int, int)>();
                using (var e = cumulativeConduits.GetEnumerator())
                {
                    if (e.MoveNext())
                    {
                        visited.Add(e.Current);
                        queue.Enqueue(e.Current);
                    }
                }
                while (queue.Count > 0)
                {
                    var (cx, cz) = queue.Dequeue();
                    var neighbors = new (int, int)[] { (cx + 1, cz), (cx - 1, cz), (cx, cz + 1), (cx, cz - 1) };
                    foreach (var n in neighbors)
                    {
                        if (cumulativeConduits.Contains(n) && visited.Add(n))
                            queue.Enqueue(n);
                    }
                }
                Check(visited.Count == cumulativeConduits.Count,
                    $"Cumulative conduit network must stay connected after Tier {tier} {tag}");
            }
        }
    }
}
