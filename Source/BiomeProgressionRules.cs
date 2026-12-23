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

namespace BetterRimworlds.PoluxKeeper;

public readonly struct BiomeStep
{
    public string TargetBiomeDefName { get; }
    public double RequiredGroundScore { get; }
    public double MaxPollutionFraction { get; }
    public float MinRainfall { get; }

    public BiomeStep(
        string targetBiomeDefName,
        double requiredGroundScore,
        double maxPollutionFraction,
        float minRainfall)
    {
        TargetBiomeDefName = targetBiomeDefName;
        RequiredGroundScore = requiredGroundScore;
        MaxPollutionFraction = maxPollutionFraction;
        MinRainfall = minRainfall;
    }
}

public static class BiomeProgressionRules
{
    public const float TropicalMinTemperature = 24f;
    public const float BorealMaxTemperature = 0f;
    public const float TundraToTemperateMinTemperature = 10f;

    /// <summary>
    /// Arid shrubland and scarlands do generate rich soil, but only on the
    /// high-fertility tail. Half the open land as rich soil is fertilizer work.
    /// </summary>
    public const double FertilizedRichSoilFraction = 0.50;

    public static double TerrainGroundScore(
        string defName,
        float fertility,
        bool isNatural,
        bool isWater,
        bool isFoundation,
        bool isFloor,
        bool hasMineableRock,
        out bool countsTowardLand)
    {
        return TerrainGroundScore(
            defName,
            fertility,
            isNatural,
            isWater,
            isFoundation,
            isFloor,
            hasMineableRock,
            isMountain: false,
            out countsTowardLand);
    }

    public static double TerrainGroundScore(
        string defName,
        float fertility,
        bool isNatural,
        bool isWater,
        bool isFoundation,
        bool isFloor,
        bool hasMineableRock,
        bool isMountain,
        out bool countsTowardLand)
    {
        countsTowardLand = false;
        if (isMountain || string.IsNullOrEmpty(defName) || hasMineableRock || isWater || isFoundation || isFloor)
            return 0.0;

        if (!isNatural && !FertilizerTerrainRules.IsRoughStone(defName))
            return 0.0;

        countsTowardLand = true;

        switch (defName)
        {
            case "SoilRich":
            case "Riverbank":
                return 1.0;
            case "Soil":
                return 0.90;
            case "MarshyTerrain":
                return 0.75;
            case "MossyTerrain":
                return 0.50;
            case "Gravel":
                return 0.25;
            case "Sand":
            case "SoftSand":
            case "Ice":
                return 0.0;
            default:
                if (FertilizerTerrainRules.IsRoughStone(defName))
                    return 0.0;
                if (fertility >= 1.4f)
                    return 1.0;
                if (fertility >= 1.0f)
                    return 0.90;
                if (fertility >= 0.7f)
                    return 0.25;
                return 0.0;
        }
    }

    public static string LushBiomeForTemperature(float averageTemperature)
    {
        if (averageTemperature >= TropicalMinTemperature)
            return "TropicalRainforest";
        if (averageTemperature <= BorealMaxTemperature)
            return "BorealForest";
        return "TemperateForest";
    }

    public static float MinRainfallFor(string biomeDefName)
    {
        switch (biomeDefName)
        {
            case "Desert":
                return 200f;
            case "Tundra":
                return 400f;
            case "AridShrubland":
                return 600f;
            case "TemperateForest":
            case "BorealForest":
                return 1000f;
            case "TropicalRainforest":
                return 2000f;
            default:
                return 0f;
        }
    }

    public static BiomeStep? NextStepFor(string currentBiomeDefName, float averageTemperature)
    {
        if (string.IsNullOrEmpty(currentBiomeDefName))
            return null;

        switch (currentBiomeDefName)
        {
            case "ExtremeDesert":
                return new BiomeStep("Desert", 0.25, 0.50, MinRainfallFor("Desert"));
            case "Desert":
                return new BiomeStep("AridShrubland", 0.50, 0.50, MinRainfallFor("AridShrubland"));
            case "AridShrubland":
            {
                string lush = LushBiomeForTemperature(averageTemperature);
                return new BiomeStep(lush, 0.75, 0.25, MinRainfallFor(lush));
            }
            case "Scarlands":
            {
                string lush = LushBiomeForTemperature(averageTemperature);
                return new BiomeStep(lush, 0.65, 0.25, MinRainfallFor(lush));
            }
            case "IceSheet":
                return new BiomeStep("Tundra", 0.25, 0.50, MinRainfallFor("Tundra"));
            case "Tundra":
            {
                string target = averageTemperature >= TundraToTemperateMinTemperature
                    ? "TemperateForest"
                    : "BorealForest";
                return new BiomeStep(target, 0.65, 0.25, MinRainfallFor(target));
            }
            default:
                return null;
        }
    }

    public static string EvaluateTargetBiome(
        string currentBiomeDefName,
        float averageTemperature,
        double groundCoverScore,
        double pollutionFraction,
        bool hasTerraformerActivity)
    {
        if (!hasTerraformerActivity || string.IsNullOrEmpty(currentBiomeDefName))
            return null;

        string cursor = currentBiomeDefName;
        for (int guard = 0; guard < 10; guard++)
        {
            BiomeStep? maybeStep = NextStepFor(cursor, averageTemperature);
            if (!maybeStep.HasValue)
                break;

            BiomeStep step = maybeStep.Value;
            if (groundCoverScore < step.RequiredGroundScore ||
                pollutionFraction > step.MaxPollutionFraction)
                break;

            if (string.Equals(step.TargetBiomeDefName, cursor, StringComparison.Ordinal))
                break;

            cursor = step.TargetBiomeDefName;
        }

        return string.Equals(cursor, currentBiomeDefName, StringComparison.Ordinal) ? null : cursor;
    }

    /// <summary>
    /// Terrain a fertilizer pack writes that this biome's fertility table does
    /// not place. A finished desert of rich soil still matches. Natural soil
    /// and rich soil on arid shrubland do not.
    /// </summary>
    public static bool TerrainShowsFertilizerWork(string biomeDefName, string terrainDefName)
    {
        if (string.IsNullOrEmpty(biomeDefName) || string.IsNullOrEmpty(terrainDefName))
            return false;

        switch (biomeDefName)
        {
            case "ExtremeDesert":
            case "IceSheet":
                return terrainDefName == "MossyTerrain" ||
                    terrainDefName == "MarshyTerrain" ||
                    terrainDefName == "Soil" ||
                    terrainDefName == "SoilRich";
            case "Desert":
                return terrainDefName == "MossyTerrain" ||
                    terrainDefName == "MarshyTerrain" ||
                    terrainDefName == "SoilRich";
            case "AridShrubland":
            case "Scarlands":
                return terrainDefName == "MossyTerrain" ||
                    terrainDefName == "MarshyTerrain";
            case "Tundra":
                return terrainDefName == "MarshyTerrain";
            default:
                return false;
        }
    }

    public static bool RichSoilFractionShowsFertilizerWork(string biomeDefName, double richSoilFraction)
    {
        if (biomeDefName != "AridShrubland" && biomeDefName != "Scarlands")
            return false;

        return richSoilFraction >= FertilizedRichSoilFraction;
    }
}
