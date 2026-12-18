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
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Terrain counts for one map, before or after the colony changed it.
public sealed class TerrainCounts : IExposable
{
    public int sand;
    public int softSand;
    public int gravel;
    public int rock;
    public int soil;
    public int richSoil;
    public int mossy;
    public int mud;
    public int marshy;
    public int other;

    public void CopyFrom(TerrainMix mix)
    {
        sand = mix.sand;
        softSand = mix.softSand;
        gravel = mix.gravel;
        rock = mix.rock;
        soil = mix.soil;
        richSoil = mix.richSoil;
        mossy = mix.mossy;
        mud = mix.mud;
        marshy = mix.marshy;
        other = mix.other;
    }

    public void ExposeData()
    {
        Scribe_Values.Look(ref sand, "sand", 0);
        Scribe_Values.Look(ref softSand, "softSand", 0);
        Scribe_Values.Look(ref gravel, "gravel", 0);
        Scribe_Values.Look(ref rock, "rock", 0);
        Scribe_Values.Look(ref soil, "soil", 0);
        Scribe_Values.Look(ref richSoil, "richSoil", 0);
        Scribe_Values.Look(ref mossy, "mossy", 0);
        Scribe_Values.Look(ref mud, "mud", 0);
        Scribe_Values.Look(ref marshy, "marshy", 0);
        Scribe_Values.Look(ref other, "other", 0);
    }
}

// Final numbers for a colony map the player abandoned. A map is destroyed when
// it is abandoned, so the terrain grid and pollution grid are gone from the
// save; this record is taken in MapRemoved, while both still exist.
public sealed class AbandonedMapStats : IExposable
{
    public int uniqueId = -1;
    public int tileId = -1;
    public int layerId;
    public int sizeX;
    public int sizeZ;
    public string biome = "";
    public string originalBiome = "";
    public string hilliness = "";
    public int generationTick = -1;
    public int removedTick = -1;

    public string GenerationBiome =>
        !string.IsNullOrEmpty(originalBiome) ? originalBiome : biome;

    // Pollution before and after. pollutionAtGen is negative when the value
    // predates this feature and PollutionInfo could not be read.
    public float pollutionAtGen = -1f;
    public int pollutionNow = -1;

    public bool terrainKnown;
    public TerrainCounts terrainAtGen = new TerrainCounts();
    public TerrainCounts terrainNow = new TerrainCounts();
    public int growableGained;
    public int richGained;
    public int soilGained;
    public int naturalCells;
    public int naturalMatched;

    public void ExposeData()
    {
        Scribe_Values.Look(ref uniqueId, "uniqueId", -1);
        Scribe_Values.Look(ref tileId, "tileId", -1);
        Scribe_Values.Look(ref layerId, "layerId", 0);
        Scribe_Values.Look(ref sizeX, "sizeX", 0);
        Scribe_Values.Look(ref sizeZ, "sizeZ", 0);
        Scribe_Values.Look(ref biome, "biome", "");
        Scribe_Values.Look(ref originalBiome, "originalBiome", "");
        Scribe_Values.Look(ref hilliness, "hilliness", "");
        Scribe_Values.Look(ref generationTick, "generationTick", -1);
        Scribe_Values.Look(ref removedTick, "removedTick", -1);
        Scribe_Values.Look(ref pollutionAtGen, "pollutionAtGen", -1f);
        Scribe_Values.Look(ref pollutionNow, "pollutionNow", -1);
        Scribe_Values.Look(ref terrainKnown, "terrainKnown", false);
        Scribe_Deep.Look(ref terrainAtGen, "terrainAtGen");
        Scribe_Deep.Look(ref terrainNow, "terrainNow");
        Scribe_Values.Look(ref growableGained, "growableGained", 0);
        Scribe_Values.Look(ref richGained, "richGained", 0);
        Scribe_Values.Look(ref soilGained, "soilGained", 0);
        Scribe_Values.Look(ref naturalCells, "naturalCells", 0);
        Scribe_Values.Look(ref naturalMatched, "naturalMatched", 0);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            if (terrainAtGen == null)
                terrainAtGen = new TerrainCounts();
            if (terrainNow == null)
                terrainNow = new TerrainCounts();
        }
    }

    public static AbandonedMapStats Capture(Map map, float pollutionAtGen, bool isRemoval = false)
    {
        if (map?.pollutionGrid == null || map.TileInfo == null)
            return null;

        PlanetTile tile = map.Tile;
        string currentBiome = map.Biome?.defName ?? "";
        string original = map.GetComponent<BiomeTransitionMapComponent>()?.OriginalBiomeDefName;
        if (string.IsNullOrEmpty(original) || string.Equals(original, currentBiome, StringComparison.Ordinal))
            original = "";

        AbandonedMapStats stats = new AbandonedMapStats
        {
            uniqueId = map.uniqueID,
            tileId = tile.Valid ? tile.tileId : -1,
            layerId = tile.Valid ? tile.Layer.LayerID : 0,
            sizeX = map.Size.x,
            sizeZ = map.Size.z,
            biome = currentBiome,
            originalBiome = original,
            generationTick = map.generationTick,
            removedTick = isRemoval ? (Find.TickManager?.TicksGame ?? -1) : -1,
            pollutionAtGen = pollutionAtGen,
            pollutionNow = map.pollutionGrid.TotalPollution
        };

        Hilliness hilliness = map.TileInfo.HillinessForElevationGen;
        stats.hilliness = hilliness.ToString();
        if (!tile.Valid)
            return stats;

        int worldSeed = Find.World?.info?.Seed ?? 0;
        int mapSeed = Gen.HashCombineInt(worldSeed, tile.GetHashCode());
        TerrainGreening greening;
        try
        {
            greening = TerrainRebuild.Analyze(
                mapSeed,
                stats.sizeX,
                stats.sizeZ,
                (byte)hilliness,
                stats.GenerationBiome,
                index => Classify(map.terrainGrid.TopTerrainAt(index)));
        }
        catch (Exception ex)
        {
            // Pollution numbers still stand when the terrain rebuild cannot run.
            Log.Warning("PoluxKeeper could not read terrain for map " + map.uniqueID + ": " + ex);
            return stats;
        }

        if (greening == null)
            return stats;

        stats.terrainKnown = true;
        stats.hilliness = greening.hilliness;
        stats.terrainAtGen.CopyFrom(greening.atGen);
        stats.terrainNow.CopyFrom(greening.now);
        stats.growableGained = greening.growableGained;
        stats.richGained = greening.richGained;
        stats.soilGained = greening.soilGained;
        stats.naturalCells = greening.naturalCells;
        stats.naturalMatched = greening.naturalMatched;
        return stats;
    }

    public static TerrainSurface Classify(TerrainDef def)
    {
        return TerrainRebuild.ClassifyName(def?.defName);
    }
}
