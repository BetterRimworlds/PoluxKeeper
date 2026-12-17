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
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public sealed class BiomeTransitionMapComponent : MapComponent
{
    private const int CheckIntervalTicks = 2500;

    private static readonly FieldInfo[] WildPlantNullCacheFields =
    {
        typeof(WildPlantSpawner).GetField("cachedWildPlants", BindingFlags.Instance | BindingFlags.NonPublic),
        typeof(WildPlantSpawner).GetField("cachedMutatorWildPlants", BindingFlags.Instance | BindingFlags.NonPublic),
        typeof(WildPlantSpawner).GetField("cachedPlantCommonalities", BindingFlags.Instance | BindingFlags.NonPublic),
        typeof(WildPlantSpawner).GetField("cachedPlantsCommonalitiesSum", BindingFlags.Instance | BindingFlags.NonPublic),
        typeof(WildPlantSpawner).GetField("cachedCavePlantsCommonalitiesSum", BindingFlags.Instance | BindingFlags.NonPublic),
        typeof(WildPlantSpawner).GetField("cachedHaveAnyPlantsWhichIgnoreFertility", BindingFlags.Instance | BindingFlags.NonPublic),
        typeof(WildPlantSpawner).GetField("cachedOverrideDensityForFertilityCurve", BindingFlags.Instance | BindingFlags.NonPublic)
    };

    private static readonly FieldInfo HasWholeMapDesiredPlantsField =
        typeof(WildPlantSpawner).GetField(
            "hasWholeMapNumDesiredPlantsCalculated",
            BindingFlags.Instance | BindingFlags.NonPublic);

    private string originalBiomeDefName;
    private int transitionsApplied;
    private bool hasTerraformerActivity;

    private static FieldInfo cbcFertilizerChargesField;
    private static bool lookedUpCbcFertilizerCharges;

    private double lastGroundScore;
    private double lastPollutionFraction;
    private bool hasSample;
    private bool terrainChangedSinceSample = true;
    private bool fertilizerWorkSeen;

    public BiomeTransitionMapComponent(Map map) : base(map)
    {
    }

    public string OriginalBiomeDefName => originalBiomeDefName;
    public int TransitionsApplied => transitionsApplied;
    public bool HasRestorationActivity => hasTerraformerActivity || fertilizerWorkSeen;

    public double LastGroundScore
    {
        get
        {
            if (!hasSample && map?.Biome != null)
                SampleGroundCover(map.Biome.defName);
            return lastGroundScore;
        }
    }

    public double LastPollutionFraction
    {
        get
        {
            if (!hasSample && map?.Biome != null)
                SampleGroundCover(map.Biome.defName);
            return lastPollutionFraction;
        }
    }

    public void NotifyTerrainImproved()
    {
        hasTerraformerActivity = true;
        terrainChangedSinceSample = true;
        map?.GetComponent<EcoQuestMapComponent>()?.NotifyTerrainImproved();
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref originalBiomeDefName, "poluxBiomeOriginal", null);
        Scribe_Values.Look(ref transitionsApplied, "poluxBiomeTransitions", 0);
        Scribe_Values.Look(ref hasTerraformerActivity, "poluxBiomeHasTerraformerActivity", false);
    }

    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (!map.IsHashIntervalTick(CheckIntervalTicks))
            return;

        EvaluateAndApply();
    }

    public string GetInspectLine()
    {
        if (PoluxKeeper.Settings?.enableBiomeTransition != true)
            return null;

        if (!TryGetSurfaceTile(out Tile tile))
            return null;

        BiomeStep? maybeStep = BiomeProgressionRules.NextStepFor(tile.PrimaryBiome.defName, tile.temperature);
        if (!maybeStep.HasValue)
            return null;

        BiomeStep step = maybeStep.Value;
        BiomeDef nextBiome = DefDatabase<BiomeDef>.GetNamedSilentFail(step.TargetBiomeDefName);
        if (nextBiome == null)
            return null;

        if (!hasSample)
            SampleGroundCover(tile.PrimaryBiome.defName);

        string groundPct = Mathf.RoundToInt((float)(lastGroundScore * 100.0)).ToString();
        string requiredPct = Mathf.RoundToInt((float)(step.RequiredGroundScore * 100.0)).ToString();

        if (lastGroundScore >= step.RequiredGroundScore &&
            lastPollutionFraction > step.MaxPollutionFraction)
        {
            string pollutionPct = Mathf.RoundToInt((float)(lastPollutionFraction * 100.0)).ToString();
            string maxPollutionPct = Mathf.RoundToInt((float)(step.MaxPollutionFraction * 100.0)).ToString();
            return "PoluxKeeper_BiomeProgressBlockedByPollution".Translate(
                nextBiome.label,
                groundPct,
                requiredPct,
                pollutionPct,
                maxPollutionPct);
        }

        return "PoluxKeeper_BiomeProgress".Translate(nextBiome.label, groundPct, requiredPct);
    }

    private void EvaluateAndApply()
    {
        if (PoluxKeeper.Settings?.enableBiomeTransition != true)
            return;

        if (!TryGetSurfaceTile(out Tile tile))
            return;

        BiomeDef currentBiome = tile.PrimaryBiome;
        if (!BiomeProgressionRules.NextStepFor(currentBiome.defName, tile.temperature).HasValue)
            return;

        bool sampled = !hasSample || terrainChangedSinceSample;
        if (sampled)
            SampleGroundCover(currentBiome.defName);

        // Fertilizer packs enrich ground without a Polux tree or terraformer.
        // A transforming strike records activity immediately. A map that is
        // already past the threshold still qualifies when the ground, or a
        // stored pack charge, shows that work.
        if (!hasTerraformerActivity)
        {
            if (fertilizerWorkSeen || DetectExistingRestorationActivity())
                hasTerraformerActivity = true;
            else
                return;
        }

        if (!sampled)
            RefreshPollutionFraction();

        string targetDefName = BiomeProgressionRules.EvaluateTargetBiome(
            currentBiome.defName,
            tile.temperature,
            lastGroundScore,
            lastPollutionFraction,
            hasTerraformerActivity);

        if (string.IsNullOrEmpty(targetDefName))
            return;

        BiomeDef targetBiome = DefDatabase<BiomeDef>.GetNamedSilentFail(targetDefName);
        if (targetBiome == null || targetBiome == currentBiome)
            return;

        ApplyBiomeTransition(tile, currentBiome, targetBiome);
    }

    private bool TryGetSurfaceTile(out Tile tile)
    {
        tile = null;
        if (map == null || !map.IsPlayerHome || !map.Tile.Valid)
            return false;

        tile = Find.WorldGrid?[map.Tile];
        if (tile == null || !tile.OnSurface || tile.WaterCovered || tile.PrimaryBiome == null)
            return false;

        return true;
    }

    private bool DetectExistingRestorationActivity()
    {
        if (DetectExistingTerraformerActivity())
            return true;

        if (map.GetComponent<MapComponent_PoluxFertilizerCharge>()?.HasPendingCharges == true)
            return true;

        return CbcFertilizerChargesPending(map);
    }

    private bool DetectExistingTerraformerActivity()
    {
        ThingDef def = PoluxTerraformerUtility.BuildingDef;
        if (def == null || map?.listerThings == null)
            return false;

        List<Thing> terraformers = map.listerThings.ThingsOfDef(def);
        for (int i = 0; i < terraformers.Count; i++)
        {
            if (terraformers[i] is Building_PoluxRootEnricher enricher &&
                !enricher.Destroyed &&
                enricher.TotalPacksApplied > 0)
                return true;
        }

        return false;
    }

    private static bool CbcFertilizerChargesPending(Map map)
    {
        if (map?.components == null)
            return false;

        if (!lookedUpCbcFertilizerCharges)
        {
            lookedUpCbcFertilizerCharges = true;
            for (int i = 0; i < map.components.Count; i++)
            {
                MapComponent candidate = map.components[i];
                if (candidate == null || candidate.GetType().Name != "MapComponent_FertilizerCharge")
                    continue;

                cbcFertilizerChargesField = candidate.GetType().GetField(
                    "charges",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                break;
            }
        }

        if (cbcFertilizerChargesField == null)
            return false;

        for (int i = 0; i < map.components.Count; i++)
        {
            MapComponent candidate = map.components[i];
            if (candidate == null || candidate.GetType().Name != "MapComponent_FertilizerCharge")
                continue;

            return cbcFertilizerChargesField.GetValue(candidate) is IDictionary charges &&
                charges.Count > 0;
        }

        return false;
    }

    private void SampleGroundCover(string biomeDefName)
    {
        int sizeX = map.Size.x;
        int sizeZ = map.Size.z;
        double scoreSum = 0.0;
        int landCells = 0;
        int richSoilCells = 0;
        bool fertilizerTerrain = false;

        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                IntVec3 cell = new IntVec3(x, 0, z);
                TerrainDef ground = PoluxFertilizerSpread.GroundAt(map, cell);
                if (ground == null)
                    continue;

                bool isMountain = PoluxFertilizerSpread.IsMountainCell(map, cell, ground);
                if (isMountain)
                    continue;

                if (!fertilizerTerrain &&
                    BiomeProgressionRules.TerrainShowsFertilizerWork(biomeDefName, ground.defName))
                {
                    fertilizerTerrain = true;
                }

                double score = BiomeProgressionRules.TerrainGroundScore(
                    ground.defName,
                    ground.fertility,
                    ground.natural,
                    ground.IsWater,
                    ground.isFoundation,
                    ground.IsFloor,
                    PoluxFertilizerSpread.HasMineableRock(map, cell),
                    isMountain,
                    out bool counts);

                if (!counts)
                    continue;

                landCells++;
                scoreSum += score;
                if (ground.defName == "SoilRich")
                    richSoilCells++;
            }
        }

        if (fertilizerTerrain ||
            (landCells > 0 &&
             BiomeProgressionRules.RichSoilFractionShowsFertilizerWork(
                 biomeDefName,
                 (double)richSoilCells / landCells)))
        {
            fertilizerWorkSeen = true;
        }

        lastGroundScore = landCells > 0 ? scoreSum / landCells : 0.0;
        RefreshPollutionFraction();
        hasSample = true;
        terrainChangedSinceSample = false;
    }

    private void RefreshPollutionFraction()
    {
        if (ModsConfig.BiotechActive && map.pollutionGrid != null)
        {
            int pollutable = map.pollutionGrid.AllPollutableCells.Count;
            lastPollutionFraction = pollutable > 0
                ? (double)map.pollutionGrid.TotalPollution / pollutable
                : 0.0;
        }
        else
        {
            lastPollutionFraction = 0.0;
        }
    }

    private void ApplyBiomeTransition(Tile tile, BiomeDef oldBiome, BiomeDef targetBiome)
    {
        if (string.IsNullOrEmpty(originalBiomeDefName))
            originalBiomeDefName = oldBiome.defName;

        tile.PrimaryBiome = targetBiome;

        float minRainfall = BiomeProgressionRules.MinRainfallFor(targetBiome.defName);
        if (minRainfall > 0f && tile.rainfall < minRainfall)
            tile.rainfall = minRainfall;

        RefreshWorldTerrainLayer(map.Tile.Layer);
        ResetWildPlantSpawnerCaches(map.wildPlantSpawner);

        transitionsApplied++;
        map.GetComponent<RestorationMapComponent>()?.RecordSnapshot();

        string groundPct = Mathf.RoundToInt((float)(lastGroundScore * 100.0)).ToString();
        string letterBody = "PoluxKeeper_BiomeChangedLetter".Translate(oldBiome.label, targetBiome.label, groundPct);

        if (PoluxKeeper.Settings?.enableBiomeMealRewards == true)
        {
            BiomeMealReward reward = BiomeMealRewardRules.RewardForTransition(
                oldBiome.defName,
                targetBiome.defName,
                tile.temperature);
            if (reward.TotalMeals > 0)
            {
                map.GetComponent<BiomeMealRewardMapComponent>()?.EnqueueReward(reward);
                letterBody += "\n\n" + "PoluxKeeper_BiomeChangedMealRewardNote".Translate(
                    reward.SurvivalMeals,
                    reward.LavishMeals);
            }
        }

        Find.LetterStack?.ReceiveLetter(
            "PoluxKeeper_BiomeChangedLetterLabel".Translate(targetBiome.LabelCap),
            letterBody,
            LetterDefOf.PositiveEvent,
            new LookTargets(map.Parent));
    }

    private static void RefreshWorldTerrainLayer(PlanetLayer layer)
    {
        if (layer == null)
            return;

        try
        {
            Find.World?.renderer?.SetDirty<WorldDrawLayer_Terrain>(layer);
        }
        catch (Exception ex)
        {
            Log.Warning($"[PoluxKeeper] Could not dirty WorldDrawLayer_Terrain: {ex}");
        }
    }

    private static void ResetWildPlantSpawnerCaches(WildPlantSpawner spawner)
    {
        if (spawner == null)
            return;

        try
        {
            for (int i = 0; i < WildPlantNullCacheFields.Length; i++)
                WildPlantNullCacheFields[i]?.SetValue(spawner, null);

            HasWholeMapDesiredPlantsField?.SetValue(spawner, false);
        }
        catch (Exception ex)
        {
            Log.Warning($"[PoluxKeeper] Could not reset WildPlantSpawner caches: {ex}");
        }
    }
}
