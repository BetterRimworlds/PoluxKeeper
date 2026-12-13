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
        // 1. Milestone threshold math
        Check(ImperialCivicRules.ComputeMilestoneThreshold(150 * 150) == 938,
            "150x150 map requires 938 wastepacks");
        Check(ImperialCivicRules.ComputeMilestoneThreshold(200 * 200) == 1667,
            "200x200 map requires 1,667 wastepacks");
        Check(ImperialCivicRules.ComputeMilestoneThreshold(250 * 250) == 2605,
            "250x250 map requires 2,605 wastepacks");
        Check(ImperialCivicRules.ComputeMilestoneThreshold(275 * 275) == 2605,
            "275x275 map caps at 2,605 wastepacks");
        Check(ImperialCivicRules.ComputeMilestoneThreshold(325 * 325) == 2605,
            "325x325 map caps at 2,605 wastepacks");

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

        // 3. Compound layout invariants across all table sizes & all 4 rotations
        int[] colonistSamples = { 4, 10, 16, 20, 32, 48 };
        foreach (int colonists in colonistSamples)
        {
            for (int rot = 0; rot < 4; rot++)
            {
                VerifyPlan(colonists, rot);
            }
        }

        // 4. Civic Center HUD reachability rules
        const int area250 = 250 * 250; // 62,500
        const int threshold250 = 2605;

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
                shippedPacks: 1000,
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
                shippedPacks: 2400,
                inTransitPacks: 205,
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
                shippedPacks: 2000,
                inTransitPacks: 0,
                bufferedPacks: 400,
                spawnedPacksOnMap: 205,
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
}
