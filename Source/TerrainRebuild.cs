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

// Rebuild the natural terrain a map was generated with, then compare it to the
// map's current terrain. This is a direct port of poluxgrove/src/terrain.rs and
// the noise pieces it uses from poluxgrove/src/world.rs. It has no RimWorld
// dependency so the same code can be checked against the Rust tool.
//
// RimWorld seeds a map with Gen.HashCombineInt(worldSeed, tile.GetHashCode()).
// GenStep_ElevationFertility (seed part 826504671) rolls elevation and
// fertility; GenStep_Terrain (seed part 262606459) paints soft-sand patches,
// gravel, rock, and the biome's fertility bands. The save keeps only the
// current grid, so cells a terraformer has replaced are the difference between
// those two.

using System;
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

public enum TerrainSurface
{
    Sand,
    SoftSand,
    Gravel,
    Rock,
    Soil,
    RichSoil,
    /// <summary>Lichen-covered soil. Vanilla desert does not generate it.</summary>
    Mossy,
    Mud,
    Marshy,
    Other
}

public sealed class TerrainMix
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

    public void Add(TerrainSurface surface)
    {
        switch (surface)
        {
            case TerrainSurface.Sand: sand++; break;
            case TerrainSurface.SoftSand: softSand++; break;
            case TerrainSurface.Gravel: gravel++; break;
            case TerrainSurface.Rock: rock++; break;
            case TerrainSurface.Soil: soil++; break;
            case TerrainSurface.RichSoil: richSoil++; break;
            case TerrainSurface.Mossy: mossy++; break;
            case TerrainSurface.Mud: mud++; break;
            case TerrainSurface.Marshy: marshy++; break;
            default: other++; break;
        }
    }

    public double Percent(int count, int total)
    {
        return total <= 0 ? 0.0 : 100.0 * count / total;
    }
}

public sealed class TerrainGreening
{
    public string hilliness;
    public TerrainMix atGen;
    public TerrainMix now;

    /// <summary>Cells that are soil, rich soil, or lichen now and were not
    /// growable ground when the map was generated.</summary>
    public int growableGained;

    /// <summary>Cells that are rich soil now and were not rich soil at generation.</summary>
    public int richGained;

    /// <summary>Cells that are ordinary soil now and were sand, soft sand,
    /// gravel, or rock at generation.</summary>
    public int soilGained;

    /// <summary>Sand, soft sand, gravel, and rock cells still on the map.</summary>
    public int naturalCells;

    /// <summary>How many of those still match the terrain the seed generates.</summary>
    public int naturalMatched;

    public double NaturalAgreement()
    {
        return naturalCells <= 0 ? -1.0 : 100.0 * naturalMatched / naturalCells;
    }
}

public static class TerrainRebuild
{
    private const int ElevationSeedPart = 826504671;
    private const int TerrainSeedPart = 262606459;
    private const float RockElevation = 0.7f;

    public static int StableStringHash(string value)
    {
        int num = 23;
        foreach (char unit in value)
        {
            num = unchecked(num * 31 + unit);
        }
        return num;
    }

    public static int HashCombineInt(int seed, int value)
    {
        uint sum = unchecked((uint)value + 2654435769u);
        sum = unchecked(sum + (uint)(seed << 6));
        sum = unchecked(sum + (uint)(seed >> 2));
        return unchecked((int)((uint)seed ^ sum));
    }

    /// <summary>Surface-layer PlanetTile.GetHashCode for a root tile.</summary>
    public static int SurfaceTileHash(int tile)
    {
        return unchecked(tile * 397);
    }

    public static TerrainGreening Analyze(
        int mapSeed,
        int sizeX,
        int sizeZ,
        byte hilliness,
        string biome,
        Func<int, TerrainSurface> currentAt,
        Func<int, bool> ignoreCell = null)
    {
        if (sizeX <= 0 || sizeZ <= 0 || currentAt == null)
        {
            return null;
        }

        BiomeTerrain rules = BiomeRules(biome);
        if (rules == null)
        {
            return null;
        }

        float? factor = ElevationFactor(hilliness);
        if (!factor.HasValue)
        {
            return null;
        }

        long cells = (long)sizeX * sizeZ;
        if (cells <= 0 || cells > int.MaxValue)
        {
            return null;
        }

        int count = (int)cells;
        ElevationAndFertility(mapSeed, sizeX, sizeZ, factor.Value,
            out float[] elevation, out float[] fertility);
        TerrainSurface[] generated = PaintTerrain(mapSeed, sizeX, sizeZ, elevation, fertility, rules);

        TerrainMix atGen = new TerrainMix();
        TerrainMix now = new TerrainMix();
        int growableGained = 0;
        int richGained = 0;
        int soilGained = 0;
        int naturalCells = 0;
        int naturalMatched = 0;

        for (int index = 0; index < count; index++)
        {
            if (ignoreCell != null && ignoreCell(index))
                continue;

            TerrainSurface gen = generated[index];
            TerrainSurface cur = currentAt(index);

            atGen.Add(gen);
            now.Add(cur);

            if (cur == TerrainSurface.RichSoil && gen != TerrainSurface.RichSoil)
            {
                richGained++;
            }
            if (cur == TerrainSurface.Soil && NaturalGround(gen))
            {
                soilGained++;
            }
            if (Growable(cur) && !Growable(gen))
            {
                growableGained++;
            }
            if (NaturalGround(cur))
            {
                naturalCells++;
                if (cur == gen)
                {
                    naturalMatched++;
                }
            }
        }

        return new TerrainGreening
        {
            hilliness = HillinessName(hilliness) ?? "Flat",
            atGen = atGen,
            now = now,
            growableGained = growableGained,
            richGained = richGained,
            soilGained = soilGained,
            naturalCells = naturalCells,
            naturalMatched = naturalMatched
        };
    }

    /// <summary>Classify a terrain defName using the same categories the Rust
    /// tool builds from a save's terrain grid.</summary>
    public static TerrainSurface ClassifyName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return TerrainSurface.Other;
        }

        switch (name)
        {
            case "Sand": return TerrainSurface.Sand;
            case "SoftSand": return TerrainSurface.SoftSand;
            case "Gravel": return TerrainSurface.Gravel;
            case "Soil": return TerrainSurface.Soil;
            case "SoilRich": return TerrainSurface.RichSoil;
            case "MossyTerrain": return TerrainSurface.Mossy;
            case "Mud": return TerrainSurface.Mud;
            case "MarshyTerrain": return TerrainSurface.Marshy;
        }

        if (name.EndsWith("_Rough")
            || name.EndsWith("_RoughHewn")
            || name.EndsWith("_Smooth"))
        {
            return TerrainSurface.Rock;
        }

        return TerrainSurface.Other;
    }

    private static bool Growable(TerrainSurface surface)
    {
        return surface == TerrainSurface.Soil
            || surface == TerrainSurface.RichSoil
            || surface == TerrainSurface.Mossy;
    }

    private static bool NaturalGround(TerrainSurface surface)
    {
        return surface == TerrainSurface.Sand
            || surface == TerrainSurface.SoftSand
            || surface == TerrainSurface.Gravel
            || surface == TerrainSurface.Rock;
    }

    private static string HillinessName(byte value)
    {
        switch (value)
        {
            case 1: return "Flat";
            case 2: return "SmallHills";
            case 3: return "LargeHills";
            case 4: return "Mountainous";
            case 5: return "Impassable";
            default: return null;
        }
    }

    private static float? ElevationFactor(byte value)
    {
        switch (value)
        {
            case 1: return 0.8f;
            case 2: return 0.9f;
            case 3: return 1.0f;
            case 4: return 1.1f;
            case 5: return 1.2f;
            default: return null;
        }
    }

    private sealed class Band
    {
        public float min;
        public float max;
        public TerrainSurface surface;
    }

    private sealed class Patch
    {
        public double frequency;
        public float minFertility;
        public float maxFertility;
        public float noiseMin;
        public float noiseMax;
        public int minSize;
    }

    private sealed class BiomeTerrain
    {
        public Band[] bands;
        public Patch patch;
    }

    private static BiomeTerrain BiomeRules(string biome)
    {
        switch (biome)
        {
            case "Desert":
                return new BiomeTerrain
                {
                    bands = new[]
                    {
                        new Band { min = -999.0f, max = 0.80f, surface = TerrainSurface.Sand },
                        new Band { min = 0.80f, max = 999.0f, surface = TerrainSurface.Soil }
                    },
                    patch = new Patch
                    {
                        frequency = 0.05,
                        minFertility = -999.0f,
                        maxFertility = 0.8f,
                        noiseMin = 0.65f,
                        noiseMax = 999.0f,
                        minSize = 13
                    }
                };
            case "ExtremeDesert":
                return new BiomeTerrain
                {
                    bands = new[]
                    {
                        new Band { min = -999.0f, max = 999.0f, surface = TerrainSurface.Sand }
                    },
                    patch = new Patch
                    {
                        frequency = 0.05,
                        minFertility = -999.0f,
                        maxFertility = 999.0f,
                        noiseMin = 0.65f,
                        noiseMax = 999.0f,
                        minSize = 13
                    }
                };
            case "AridShrubland":
                return new BiomeTerrain
                {
                    bands = new[]
                    {
                        new Band { min = -999.0f, max = 0.45f, surface = TerrainSurface.Sand },
                        new Band { min = 0.45f, max = 0.90f, surface = TerrainSurface.Soil },
                        new Band { min = 0.90f, max = 999.0f, surface = TerrainSurface.RichSoil }
                    },
                    patch = null
                };
            default:
                return null;
        }
    }

    private static TerrainSurface[] PaintTerrain(
        int mapSeed,
        int sizeX,
        int sizeZ,
        float[] elevation,
        float[] fertility,
        BiomeTerrain rules)
    {
        int cells = elevation.Length;
        bool[] soft = new bool[cells];

        if (rules.patch != null)
        {
            Patch patch = rules.patch;
            Rng rand = new Rng(HashCombineInt(mapSeed, TerrainSeedPart));
            int noiseSeed = rand.RangeInt(0, int.MaxValue);
            Perlin noise = new Perlin(patch.frequency, 2.0, 0.5, 6, noiseSeed, Quality.Medium);

            bool[] member = new bool[cells];
            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    int index = IndexOf(x, z, sizeX);
                    float value = (float)noise.GetValue(x, 0.0, z);
                    member[index] = patch.noiseMin <= value && value <= patch.noiseMax;
                }
            }

            bool[] big = LargePatches(member, sizeX, sizeZ, patch.minSize);
            for (int index = 0; index < cells; index++)
            {
                float fert = fertility[index];
                soft[index] = big[index]
                    && fert >= patch.minFertility
                    && fert <= patch.maxFertility
                    && member[index];
            }
        }

        TerrainSurface[] painted = new TerrainSurface[cells];
        for (int index = 0; index < cells; index++)
        {
            float elev = elevation[index];
            TerrainSurface surface;
            if (soft[index])
            {
                surface = TerrainSurface.SoftSand;
            }
            else if (elev > 0.55f && elev < 0.61f)
            {
                surface = TerrainSurface.Gravel;
            }
            else if (elev >= 0.61f)
            {
                surface = TerrainSurface.Rock;
            }
            else
            {
                surface = FertilitySurface(rules.bands, fertility[index]);
            }

            // A full rock wall is placed wherever elevation is above 0.7, and
            // that forces the natural terrain to rock when the terrain supports it.
            if (elev > RockElevation && surface != TerrainSurface.Other)
            {
                surface = TerrainSurface.Rock;
            }

            painted[index] = surface;
        }

        return painted;
    }

    private static TerrainSurface FertilitySurface(Band[] bands, float fertility)
    {
        for (int i = 0; i < bands.Length; i++)
        {
            Band band = bands[i];
            if (band.min <= fertility && fertility <= band.max)
            {
                return band.surface;
            }
        }
        return TerrainSurface.Sand;
    }

    private static bool[] LargePatches(bool[] member, int sizeX, int sizeZ, int minSize)
    {
        bool[] seen = new bool[member.Length];
        bool[] keep = new bool[member.Length];
        if (minSize <= 1)
        {
            return (bool[])member.Clone();
        }

        Queue<int> queue = new Queue<int>();
        List<int> component = new List<int>();
        for (int start = 0; start < member.Length; start++)
        {
            if (seen[start] || !member[start])
            {
                continue;
            }

            component.Clear();
            queue.Clear();
            seen[start] = true;
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                component.Add(index);
                int x = index % sizeX;
                int z = index / sizeX;
                int[] neighborsX = { x - 1, x + 1, x, x };
                int[] neighborsZ = { z, z, z - 1, z + 1 };
                for (int n = 0; n < 4; n++)
                {
                    int nx = neighborsX[n];
                    int nz = neighborsZ[n];
                    if (nx < 0 || nz < 0 || nx >= sizeX || nz >= sizeZ)
                    {
                        continue;
                    }
                    int next = IndexOf(nx, nz, sizeX);
                    if (!seen[next] && member[next])
                    {
                        seen[next] = true;
                        queue.Enqueue(next);
                    }
                }
            }

            if (component.Count >= minSize)
            {
                for (int i = 0; i < component.Count; i++)
                {
                    keep[component[i]] = true;
                }
            }
        }

        return keep;
    }

    private static int IndexOf(int x, int z, int sizeX)
    {
        return z * sizeX + x;
    }

    private static void ElevationAndFertility(
        int mapSeed,
        int sizeX,
        int sizeZ,
        float hillFactor,
        out float[] elevation,
        out float[] fertility)
    {
        Rng rand = new Rng(HashCombineInt(mapSeed, ElevationSeedPart));
        float freq = rand.RangeF32(0.015f, 0.0225f);
        int elevSeed = rand.RangeInt(0, int.MaxValue);
        float detailFreq = rand.RangeF32(0.03f, 0.06f);
        float detailStrength = rand.RangeF32(5.0f, 10.0f);
        int detailOctaves = rand.RangeInclusive(4, 5);
        int detailSeed = rand.Int();
        float preStretch = rand.RangeF32(1.0f, 1.15f);
        float rot1 = rand.RangeF32(0.0f, 180.0f);
        float warpFreq = rand.RangeF32(0.01f, 0.02f);
        float warpStrength = rand.RangeF32(0.0f, 15.0f);
        int warpOctaves = rand.RangeInclusive(3, 4);
        int warpSeed = rand.Int();
        float postStretch = rand.RangeF32(1.0f, 1.15f);
        float rot2 = rand.RangeF32(0.0f, 180.0f);
        int fertilitySeed = rand.RangeInt(0, int.MaxValue);

        NoiseNode elevationNoise = ElevationModule(
            freq,
            elevSeed,
            detailFreq,
            detailStrength,
            detailOctaves,
            detailSeed,
            preStretch,
            rot1,
            warpFreq,
            warpStrength,
            warpOctaves,
            warpSeed,
            postStretch,
            rot2,
            hillFactor);

        NoiseNode fertilityNoise = new ScaleBiasNode(
            0.5,
            0.5,
            new PerlinNode(new Perlin(0.021, 2.0, 0.5, 6, fertilitySeed, Quality.High)));

        int cells = sizeX * sizeZ;
        elevation = new float[cells];
        fertility = new float[cells];
        int index = 0;
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                elevation[index] = (float)elevationNoise.Get(x, 0.0, z);
                fertility[index] = (float)fertilityNoise.Get(x, 0.0, z);
                index++;
            }
        }
    }

    private static NoiseNode ElevationModule(
        float freq,
        int elevSeed,
        float detailFreq,
        float detailStrength,
        int detailOctaves,
        int detailSeed,
        float preStretch,
        float rot1,
        float warpFreq,
        float warpStrength,
        int warpOctaves,
        int warpSeed,
        float postStretch,
        float rot2,
        float hillFactor)
    {
        NoiseNode baseShape = new PerlinNode(new Perlin(freq, 2.0, 0.5, 3, elevSeed, Quality.High));
        NoiseNode detailed = Displace(baseShape, detailFreq, detailStrength, detailOctaves, detailSeed);
        NoiseNode stretched = new ScaleNode(preStretch, 1.0, 1.0, detailed);
        NoiseNode rotated = new RotateNode(RotateY(rot1), stretched);
        NoiseNode warped = Displace(rotated, warpFreq, warpStrength, warpOctaves, warpSeed);
        NoiseNode stretchedAgain = new ScaleNode(postStretch, 1.0, 1.0, warped);
        NoiseNode rotatedAgain = new RotateNode(RotateY(rot2), stretchedAgain);
        NoiseNode biased = new ScaleBiasNode(0.5, 0.5, rotatedAgain);
        return new MulConstNode(hillFactor, biased);
    }

    private static NoiseNode Displace(
        NoiseNode inner,
        float frequency,
        float strength,
        int octaves,
        int seed)
    {
        NoiseNode x = new MulConstNode(strength,
            new PerlinNode(new Perlin(frequency, 2.0, 0.5, octaves, seed, Quality.Medium)));
        NoiseNode z = new MulConstNode(strength,
            new PerlinNode(new Perlin(frequency, 2.0, 0.5, octaves, unchecked(seed + 1), Quality.Medium)));
        return new DisplaceNode(inner, x, new ConstNode(0.0), z);
    }

    private static double[] RotateY(double degrees)
    {
        double x = 0.0;
        double y = degrees;
        double z = 0.0;
        double cosX = Math.Cos(x * Math.PI / 180.0);
        double cosY = Math.Cos(y * Math.PI / 180.0);
        double cosZ = Math.Cos(z * Math.PI / 180.0);
        double sinX = Math.Sin(x * Math.PI / 180.0);
        double sinY = Math.Sin(y * Math.PI / 180.0);
        double sinZ = Math.Sin(z * Math.PI / 180.0);
        return new[]
        {
            sinY * sinX * sinZ + cosY * cosZ,
            cosX * sinZ,
            sinY * cosZ - cosY * sinX * sinZ,
            sinY * sinX * cosZ - cosY * sinZ,
            cosX * cosZ,
            -cosY * sinX * cosZ - sinY * sinZ,
            -sinY * cosX,
            sinX,
            cosY * cosX
        };
    }

    private abstract class NoiseNode
    {
        public abstract double Get(double x, double y, double z);
    }

    private sealed class PerlinNode : NoiseNode
    {
        private readonly Perlin perlin;

        public PerlinNode(Perlin perlin)
        {
            this.perlin = perlin;
        }

        public override double Get(double x, double y, double z)
        {
            return perlin.GetValue(x, y, z);
        }
    }

    private sealed class ScaleNode : NoiseNode
    {
        private readonly double x;
        private readonly double y;
        private readonly double z;
        private readonly NoiseNode inner;

        public ScaleNode(double x, double y, double z, NoiseNode inner)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.inner = inner;
        }

        public override double Get(double px, double py, double pz)
        {
            return inner.Get(px * x, py * y, pz * z);
        }
    }

    private sealed class ScaleBiasNode : NoiseNode
    {
        private readonly double scale;
        private readonly double bias;
        private readonly NoiseNode inner;

        public ScaleBiasNode(double scale, double bias, NoiseNode inner)
        {
            this.scale = scale;
            this.bias = bias;
            this.inner = inner;
        }

        public override double Get(double x, double y, double z)
        {
            return inner.Get(x, y, z) * scale + bias;
        }
    }

    private sealed class RotateNode : NoiseNode
    {
        private readonly double[] matrix;
        private readonly NoiseNode inner;

        public RotateNode(double[] matrix, NoiseNode inner)
        {
            this.matrix = matrix;
            this.inner = inner;
        }

        public override double Get(double x, double y, double z)
        {
            double xr = matrix[0] * x + matrix[1] * y + matrix[2] * z;
            double yr = matrix[3] * x + matrix[4] * y + matrix[5] * z;
            double zr = matrix[6] * x + matrix[7] * y + matrix[8] * z;
            return inner.Get(xr, yr, zr);
        }
    }

    private sealed class DisplaceNode : NoiseNode
    {
        private readonly NoiseNode inner;
        private readonly NoiseNode x;
        private readonly NoiseNode y;
        private readonly NoiseNode z;

        public DisplaceNode(NoiseNode inner, NoiseNode x, NoiseNode y, NoiseNode z)
        {
            this.inner = inner;
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public override double Get(double px, double py, double pz)
        {
            return inner.Get(
                px + x.Get(px, py, pz),
                py + y.Get(px, py, pz),
                pz + z.Get(px, py, pz));
        }
    }

    private sealed class MulConstNode : NoiseNode
    {
        private readonly double value;
        private readonly NoiseNode inner;

        public MulConstNode(double value, NoiseNode inner)
        {
            this.value = value;
            this.inner = inner;
        }

        public override double Get(double x, double y, double z)
        {
            return inner.Get(x, y, z) * value;
        }
    }

    private sealed class ConstNode : NoiseNode
    {
        private readonly double value;

        public ConstNode(double value)
        {
            this.value = value;
        }

        public override double Get(double x, double y, double z)
        {
            return value;
        }
    }

    private sealed class Rng
    {
        private uint seed;
        private uint iterations;

        public Rng(int seed)
        {
            this.seed = unchecked((uint)seed);
            iterations = 0;
        }

        public int Int()
        {
            int value = Murmur(seed, iterations);
            iterations = unchecked(iterations + 1);
            return value;
        }

        public float Value()
        {
            double hashed = Int();
            return (float)((hashed - -2147483648.0) / 4294967295.0);
        }

        public int RangeInt(int min, int maxExclusive)
        {
            if (maxExclusive <= min)
            {
                return min;
            }
            int span = unchecked(maxExclusive - min);
            int rem = unchecked(Int() % span);
            int abs = rem == int.MinValue ? int.MinValue : Math.Abs(rem);
            return unchecked(min + abs);
        }

        public int RangeInclusive(int min, int max)
        {
            if (max <= min)
            {
                return min;
            }
            return RangeInt(min, unchecked(max + 1));
        }

        public float RangeF32(float min, float max)
        {
            if (max <= min)
            {
                return min;
            }
            return Value() * (max - min) + min;
        }
    }

    private static int Murmur(uint seed, uint input)
    {
        unchecked
        {
            uint num = input * 3432918353u;
            num = RotateLeft(num, 15);
            num *= 461845907u;
            uint mixed = seed ^ num;
            mixed = RotateLeft(mixed, 13);
            mixed = mixed * 5u + 3864292196u;
            mixed ^= 0xA8F3B65Au;
            mixed ^= mixed >> 16;
            mixed *= 2246822507u;
            mixed ^= mixed >> 13;
            mixed *= 3266489909u;
            return (int)(mixed ^ (mixed >> 16));
        }
    }

    private static uint RotateLeft(uint value, int count)
    {
        return (value << count) | (value >> (32 - count));
    }

    private enum Quality
    {
        Low,
        Medium,
        High
    }

    /// <summary>Verse.Noise.Perlin, the libnoise gradient noise RimWorld uses.</summary>
    private sealed class Perlin
    {
        private readonly double frequency;
        private readonly double lacunarity;
        private readonly double persistence;
        private readonly int octaveCount;
        private readonly int seed;
        private readonly Quality quality;

        public Perlin(
            double frequency,
            double lacunarity,
            double persistence,
            int octaves,
            int seed,
            Quality quality)
        {
            this.frequency = frequency;
            this.lacunarity = lacunarity;
            this.persistence = persistence;
            octaveCount = octaves;
            this.seed = seed;
            this.quality = quality;
        }

        public double GetValue(double x, double y, double z)
        {
            double sum = 0.0;
            double amplitude = 1.0;
            x *= frequency;
            y *= frequency;
            z *= frequency;

            for (int i = 0; i < octaveCount; i++)
            {
                long octaveSeed = unchecked((uint)(seed + i));
                sum += GradientCoherentNoise3D(
                    MakeInt32Range(x),
                    MakeInt32Range(y),
                    MakeInt32Range(z),
                    octaveSeed,
                    quality) * amplitude;
                x *= lacunarity;
                y *= lacunarity;
                z *= lacunarity;
                amplitude *= persistence;
            }

            return sum;
        }
    }

    private static double GradientCoherentNoise3D(double x, double y, double z, long seed, Quality quality)
    {
        int x0 = x > 0.0 ? (int)x : (int)x - 1;
        int y0 = y > 0.0 ? (int)y : (int)y - 1;
        int z0 = z > 0.0 ? (int)z : (int)z - 1;
        int x1 = x0 + 1;
        int y1 = y0 + 1;
        int z1 = z0 + 1;

        double u;
        double v;
        double w;
        switch (quality)
        {
            case Quality.High:
                u = Quintic(x - x0);
                v = Quintic(y - y0);
                w = Quintic(z - z0);
                break;
            case Quality.Low:
                u = x - x0;
                v = y - y0;
                w = z - z0;
                break;
            default:
                u = Cubic(x - x0);
                v = Cubic(y - y0);
                w = Cubic(z - z0);
                break;
        }

        double xy0 = Lerp(
            Lerp(
                Gradient(x, y, z, x0, y0, z0, seed),
                Gradient(x, y, z, x1, y0, z0, seed),
                u),
            Lerp(
                Gradient(x, y, z, x0, y1, z0, seed),
                Gradient(x, y, z, x1, y1, z0, seed),
                u),
            v);
        double xy1 = Lerp(
            Lerp(
                Gradient(x, y, z, x0, y0, z1, seed),
                Gradient(x, y, z, x1, y0, z1, seed),
                u),
            Lerp(
                Gradient(x, y, z, x0, y1, z1, seed),
                Gradient(x, y, z, x1, y1, z1, seed),
                u),
            v);
        return Lerp(xy0, xy1, w);
    }

    private static double Gradient(double fx, double fy, double fz, int ix, int iy, int iz, long seed)
    {
        int prod;
        unchecked
        {
            prod = 1619 * ix + 31337 * iy + 6971 * iz;
        }
        long hash = unchecked((long)prod + 1013L * seed) & 0xFFFFFFFFL;
        hash ^= hash >> 8;
        hash &= 0xFF;
        int index = (int)(hash << 2);
        double[] randoms = RandomTable.Values;
        double dx = fx - ix;
        double dy = fy - iy;
        double dz = fz - iz;
        return (randoms[index] * dx + randoms[index + 1] * dy + randoms[index + 2] * dz) * 2.12;
    }

    private static double MakeInt32Range(double value)
    {
        if (value >= 1073741824.0)
        {
            return 2.0 * IeeeRemainder(value, 1073741824.0) - 1073741824.0;
        }
        if (value <= -1073741824.0)
        {
            return 2.0 * IeeeRemainder(value, 1073741824.0) + 1073741824.0;
        }
        return value;
    }

    private static double IeeeRemainder(double x, double y)
    {
        return x - y * Math.Round(x / y, MidpointRounding.ToEven);
    }

    private static double Cubic(double value)
    {
        return value * value * (3.0 - 2.0 * value);
    }

    private static double Quintic(double value)
    {
        double cube = value * value * value;
        double fourth = cube * value;
        double fifth = fourth * value;
        return 6.0 * fifth - 15.0 * fourth + 10.0 * cube;
    }

    private static double Lerp(double a, double b, double t)
    {
        return (1.0 - t) * a + t * b;
    }
}

internal static class RandomTable
{
    // Gradient table from Verse.Noise.Utils._randoms (RimWorld 1.6).
    public static readonly double[] Values =
    {
        -0.763874, -0.596439, -0.246489, 0.0, 0.396055, 0.904518, -0.158073, 0.0,
        -0.499004, -0.8665, -0.0131631, 0.0, 0.468724, -0.824756, 0.316346, 0.0,
        0.829598, 0.43195, 0.353816, 0.0, -0.454473, 0.629497, -0.630228, 0.0,
        -0.162349, -0.869962, -0.465628, 0.0, 0.932805, 0.253451, 0.256198, 0.0,
        -0.345419, 0.927299, -0.144227, 0.0, -0.715026, -0.293698, -0.634413, 0.0,
        -0.245997, 0.717467, -0.651711, 0.0, -0.967409, -0.250435, -0.037451, 0.0,
        0.901729, 0.397108, -0.170852, 0.0, 0.892657, -0.0720622, -0.444938, 0.0,
        0.0260084, -0.0361701, 0.999007, 0.0, 0.949107, -0.19486, 0.247439, 0.0,
        0.471803, -0.807064, -0.355036, 0.0, 0.879737, 0.141845, 0.453809, 0.0,
        0.570747, 0.696415, 0.435033, 0.0, -0.141751, -0.988233, -0.0574584, 0.0,
        -0.58219, -0.0303005, 0.812488, 0.0, -0.60922, 0.239482, -0.755975, 0.0,
        0.299394, -0.197066, -0.933557, 0.0, -0.851615, -0.220702, -0.47544, 0.0,
        0.848886, 0.341829, -0.403169, 0.0, -0.156129, -0.687241, 0.709453, 0.0,
        -0.665651, 0.626724, 0.405124, 0.0, 0.595914, -0.674582, 0.43569, 0.0,
        0.171025, -0.509292, 0.843428, 0.0, 0.78605, 0.536414, -0.307222, 0.0,
        0.18905, -0.791613, 0.581042, 0.0, -0.294916, 0.844994, 0.446105, 0.0,
        0.342031, -0.58736, -0.7335, 0.0, 0.57155, 0.7869, 0.232635, 0.0,
        0.885026, -0.408223, 0.223791, 0.0, -0.789518, 0.571645, 0.223347, 0.0,
        0.774571, 0.31566, 0.548087, 0.0, -0.79695, -0.0433603, -0.602487, 0.0,
        -0.142425, -0.473249, -0.869339, 0.0, -0.0698838, 0.170442, 0.982886, 0.0,
        0.687815, -0.484748, 0.540306, 0.0, 0.543703, -0.534446, -0.647112, 0.0,
        0.97186, 0.184391, -0.146588, 0.0, 0.707084, 0.485713, -0.513921, 0.0,
        0.942302, 0.331945, 0.043348, 0.0, 0.499084, 0.599922, 0.625307, 0.0,
        -0.289203, 0.211107, 0.9337, 0.0, 0.412433, -0.71667, -0.56239, 0.0,
        0.87721, -0.082816, 0.47291, 0.0, -0.420685, -0.214278, 0.881538, 0.0,
        0.752558, -0.0391579, 0.657361, 0.0, 0.0765725, -0.996789, 0.0234082, 0.0,
        -0.544312, -0.309435, -0.779727, 0.0, -0.455358, -0.415572, 0.787368, 0.0,
        -0.874586, 0.483746, 0.0330131, 0.0, 0.245172, -0.0838623, 0.965846, 0.0,
        0.382293, -0.432813, 0.81641, 0.0, -0.287735, -0.905514, 0.311853, 0.0,
        -0.667704, 0.704955, -0.239186, 0.0, 0.717885, -0.464002, -0.518983, 0.0,
        0.976342, -0.214895, 0.0240053, 0.0, -0.0733096, -0.921136, 0.382276, 0.0,
        -0.986284, 0.151224, -0.0661379, 0.0, -0.899319, -0.429671, 0.0812908, 0.0,
        0.652102, -0.724625, 0.222893, 0.0, 0.203761, 0.458023, -0.865272, 0.0,
        -0.030396, 0.698724, -0.714745, 0.0, -0.460232, 0.839138, 0.289887, 0.0,
        -0.0898602, 0.837894, 0.538386, 0.0, -0.731595, 0.0793784, 0.677102, 0.0,
        -0.447236, -0.788397, 0.422386, 0.0, 0.186481, 0.645855, -0.740335, 0.0,
        -0.259006, 0.935463, 0.240467, 0.0, 0.445839, 0.819655, -0.359712, 0.0,
        0.349962, 0.755022, -0.554499, 0.0, -0.997078, -0.0359577, 0.0673977, 0.0,
        -0.431163, -0.147516, -0.890133, 0.0, 0.299648, -0.63914, 0.708316, 0.0,
        0.397043, 0.566526, -0.722084, 0.0, -0.502489, 0.438308, -0.745246, 0.0,
        0.0687235, 0.354097, 0.93268, 0.0, -0.0476651, -0.462597, 0.885286, 0.0,
        -0.221934, 0.900739, -0.373383, 0.0, -0.956107, -0.225676, 0.186893, 0.0,
        -0.187627, 0.391487, -0.900852, 0.0, -0.224209, -0.315405, 0.92209, 0.0,
        -0.730807, -0.537068, 0.421283, 0.0, -0.0353135, -0.816748, 0.575913, 0.0,
        -0.941391, 0.176991, -0.287153, 0.0, -0.154174, 0.390458, 0.90762, 0.0,
        -0.283847, 0.533842, 0.796519, 0.0, -0.482737, -0.850448, 0.209052, 0.0,
        -0.649175, 0.477748, 0.591886, 0.0, 0.885373, -0.405387, -0.227543, 0.0,
        -0.147261, 0.181623, -0.972279, 0.0, 0.0959236, -0.115847, -0.988624, 0.0,
        -0.89724, -0.191348, 0.397928, 0.0, 0.903553, -0.428461, -0.00350461, 0.0,
        0.849072, -0.295807, -0.437693, 0.0, 0.65551, 0.741754, -0.141804, 0.0,
        0.61598, -0.178669, 0.767232, 0.0, 0.0112967, 0.932256, -0.361623, 0.0,
        -0.793031, 0.258012, 0.551845, 0.0, 0.421933, 0.454311, 0.784585, 0.0,
        -0.319993, 0.0401618, -0.946568, 0.0, -0.81571, 0.551307, -0.175151, 0.0,
        -0.377644, 0.00322313, 0.925945, 0.0, 0.129759, -0.666581, -0.734052, 0.0,
        0.601901, -0.654237, -0.457919, 0.0, -0.927463, -0.0343576, -0.372334, 0.0,
        -0.438663, -0.868301, -0.231578, 0.0, -0.648845, -0.749138, -0.133387, 0.0,
        0.507393, -0.588294, 0.629653, 0.0, 0.726958, 0.623665, 0.287358, 0.0,
        0.411159, 0.367614, -0.834151, 0.0, 0.806333, 0.585117, -0.0864016, 0.0,
        0.263935, -0.880876, 0.392932, 0.0, 0.421546, -0.201336, 0.884174, 0.0,
        -0.683198, -0.569557, -0.456996, 0.0, -0.117116, -0.0406654, -0.992285, 0.0,
        -0.643679, -0.109196, -0.757465, 0.0, -0.561559, -0.62989, 0.536554, 0.0,
        0.0628422, 0.104677, -0.992519, 0.0, 0.480759, -0.2867, -0.828658, 0.0,
        -0.228559, -0.228965, -0.946222, 0.0, -0.10194, -0.65706, -0.746914, 0.0,
        0.0689193, -0.678236, 0.731605, 0.0, 0.401019, -0.754026, 0.52022, 0.0,
        -0.742141, 0.547083, -0.387203, 0.0, -0.00210603, -0.796417, -0.604745, 0.0,
        0.296725, -0.409909, -0.862513, 0.0, -0.260932, -0.798201, 0.542945, 0.0,
        -0.641628, 0.742379, 0.192838, 0.0, -0.186009, -0.101514, 0.97729, 0.0,
        0.106711, -0.962067, 0.251079, 0.0, -0.743499, 0.30988, -0.592607, 0.0,
        -0.795853, -0.605066, -0.0226607, 0.0, -0.828661, -0.419471, -0.370628, 0.0,
        0.0847218, -0.489815, -0.8677, 0.0, -0.381405, 0.788019, -0.483276, 0.0,
        0.282042, -0.953394, 0.107205, 0.0, 0.530774, 0.847413, 0.0130696, 0.0,
        0.0515397, 0.922524, 0.382484, 0.0, -0.631467, -0.709046, 0.313852, 0.0,
        0.688248, 0.517273, 0.508668, 0.0, 0.646689, -0.333782, -0.685845, 0.0,
        -0.932528, -0.247532, -0.262906, 0.0, 0.630609, 0.68757, -0.359973, 0.0,
        0.577805, -0.394189, 0.714673, 0.0, -0.887833, -0.437301, -0.14325, 0.0,
        0.690982, 0.174003, 0.701617, 0.0, -0.866701, 0.0118182, 0.498689, 0.0,
        -0.482876, 0.727143, 0.487949, 0.0, -0.577567, 0.682593, -0.447752, 0.0,
        0.373768, 0.0982991, 0.922299, 0.0, 0.170744, 0.964243, -0.202687, 0.0,
        0.993654, -0.035791, -0.106632, 0.0, 0.587065, 0.4143, -0.695493, 0.0,
        -0.396509, 0.26509, -0.878924, 0.0, -0.0866853, 0.83553, -0.542563, 0.0,
        0.923193, 0.133398, -0.360443, 0.0, 0.00379108, -0.258618, 0.965972, 0.0,
        0.239144, 0.245154, -0.939526, 0.0, 0.758731, -0.555871, 0.33961, 0.0,
        0.295355, 0.309513, 0.903862, 0.0, 0.0531222, -0.91003, -0.411124, 0.0,
        0.270452, 0.0229439, -0.96246, 0.0, 0.563634, 0.0324352, 0.825387, 0.0,
        0.156326, 0.147392, 0.976646, 0.0, -0.0410141, 0.981824, 0.185309, 0.0,
        -0.385562, -0.576343, -0.720535, 0.0, 0.388281, 0.904441, 0.176702, 0.0,
        0.945561, -0.192859, -0.262146, 0.0, 0.844504, 0.520193, 0.127325, 0.0,
        0.0330893, 0.999121, -0.0257505, 0.0, -0.592616, -0.482475, -0.644999, 0.0,
        0.539471, 0.631024, -0.557476, 0.0, 0.655851, -0.027319, -0.754396, 0.0,
        0.274465, 0.887659, 0.369772, 0.0, -0.123419, 0.975177, -0.183842, 0.0,
        -0.223429, 0.708045, 0.66989, 0.0, -0.908654, 0.196302, 0.368528, 0.0,
        -0.95759, -0.00863708, 0.288005, 0.0, 0.960535, 0.030592, 0.276472, 0.0,
        -0.413146, 0.907537, 0.0754161, 0.0, -0.847992, 0.350849, -0.397259, 0.0,
        0.614736, 0.395841, 0.68221, 0.0, -0.503504, -0.666128, -0.550234, 0.0,
        -0.268833, -0.738524, -0.618314, 0.0, 0.792737, -0.60001, -0.107502, 0.0,
        -0.637582, 0.508144, -0.579032, 0.0, 0.750105, 0.282165, -0.598101, 0.0,
        -0.351199, -0.392294, -0.850155, 0.0, 0.250126, -0.960993, -0.118025, 0.0,
        -0.732341, 0.680909, -0.0063274, 0.0, -0.760674, -0.141009, 0.633634, 0.0,
        0.222823, -0.304012, 0.926243, 0.0, 0.209178, 0.505671, 0.836984, 0.0,
        0.757914, -0.56629, -0.323857, 0.0, -0.782926, -0.339196, 0.52151, 0.0,
        -0.462952, 0.585565, 0.665424, 0.0, 0.61879, 0.194119, -0.761194, 0.0,
        0.741388, -0.276743, 0.611357, 0.0, 0.707571, 0.702621, 0.0752872, 0.0,
        0.156562, 0.819977, 0.550569, 0.0, -0.793606, 0.440216, 0.42, 0.0,
        0.234547, 0.885309, -0.401517, 0.0, 0.132598, 0.80115, -0.58359, 0.0,
        -0.377899, -0.639179, 0.669808, 0.0, -0.865993, -0.396465, 0.304748, 0.0,
        -0.624815, -0.44283, 0.643046, 0.0, -0.485705, 0.825614, -0.287146, 0.0,
        -0.971788, 0.175535, 0.157529, 0.0, -0.456027, 0.392629, 0.798675, 0.0,
        -0.0104443, 0.521623, -0.853112, 0.0, -0.660575, -0.74519, 0.091282, 0.0,
        -0.0157698, -0.307475, -0.951425, 0.0, -0.603467, -0.250192, 0.757121, 0.0,
        0.506876, 0.25006, 0.824952, 0.0, 0.255404, 0.966794, 0.00884498, 0.0,
        0.466764, -0.874228, -0.133625, 0.0, 0.475077, -0.0682351, -0.877295, 0.0,
        -0.224967, -0.938972, -0.260233, 0.0, -0.377929, -0.814757, -0.439705, 0.0,
        -0.305847, 0.542333, -0.782517, 0.0, 0.26658, -0.902905, -0.337191, 0.0,
        0.0275773, 0.322158, -0.946284, 0.0, 0.0185422, 0.716349, 0.697496, 0.0,
        -0.20483, 0.978416, 0.0273371, 0.0, -0.898276, 0.373969, 0.230752, 0.0,
        -0.00909378, 0.546594, 0.837349, 0.0, 0.6602, -0.751089, 0.000959236, 0.0,
        0.855301, -0.303056, 0.420259, 0.0, 0.797138, 0.0623013, -0.600574, 0.0,
        0.48947, -0.866813, 0.0951509, 0.0, 0.251142, 0.674531, 0.694216, 0.0,
        -0.578422, -0.737373, -0.348867, 0.0, -0.254689, -0.514807, 0.818601, 0.0,
        0.374972, 0.761612, 0.528529, 0.0, 0.640303, -0.734271, -0.225517, 0.0,
        -0.638076, 0.285527, 0.715075, 0.0, 0.772956, -0.15984, -0.613995, 0.0,
        0.798217, -0.590628, 0.118356, 0.0, -0.986276, -0.0578337, -0.154644, 0.0,
        -0.312988, -0.94549, 0.0899272, 0.0, -0.497338, 0.178325, 0.849032, 0.0,
        -0.101136, -0.981014, 0.165477, 0.0, -0.521688, 0.0553434, -0.851339, 0.0,
        -0.786182, -0.583814, 0.202678, 0.0, -0.565191, 0.821858, -0.0714658, 0.0,
        0.437895, 0.152598, -0.885981, 0.0, -0.92394, 0.353436, -0.14635, 0.0,
        0.212189, -0.815162, -0.538969, 0.0, -0.859262, 0.143405, -0.491024, 0.0,
        0.991353, 0.112814, 0.0670273, 0.0, 0.0337884, -0.979891, -0.196654, 0.0,
    };
}
