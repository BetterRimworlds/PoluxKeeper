/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

namespace BetterRimworlds.PoluxGroveStats;

/**
 * RimWorld 1.6 builds the planet in PlanetLayer.InitializeLayer: an icosahedron
 * subdivided `subdivisions + 1` times (the last pass emits hexes and pentagons).
 * Tile order is the order those faces are accepted, which is what the save's
 * tile-pollution grid is indexed by. Neighbors share an edge of that mesh.
 *
 * World-generation pollution is WorldGenStep_Pollution: Perlin noise over tile
 * centers, seeded with the Mono string hash of the world seed. The noisiest
 * fraction of tiles (the world pollution setting) is painted from 25% to 100%.
 * Vanilla biomes all allow pollution and have no pollution offset, so the
 * result does not depend on biome. A long game then drifts off that paint:
 * toxic rain, map pollution, and the daily world-pollution decay all edit the
 * stored value and leave the generated value behind.
 */
public sealed class PlanetTiles
{
    public int Count { get; }
    public Vec3[] Centers { get; }
    public float Radius { get; }
    private readonly int[] neighborOffsets;
    private readonly int[] neighborValues;

    private PlanetTiles(Vec3[] centers, float radius, int[] neighborOffsets, int[] neighborValues)
    {
        Centers = centers;
        Count = centers.Length;
        Radius = radius;
        this.neighborOffsets = neighborOffsets;
        this.neighborValues = neighborValues;
    }

    public int NeighborCount(int tile)
    {
        if ((uint)tile >= (uint)Count) return 0;
        return neighborOffsets[tile + 1] - neighborOffsets[tile];
    }

    public void CopyNeighbors(int tile, List<int> into)
    {
        into.Clear();
        if ((uint)tile >= (uint)Count) return;
        for (int i = neighborOffsets[tile]; i < neighborOffsets[tile + 1]; i++)
            into.Add(neighborValues[i]);
    }

    public static PlanetTiles Build(int subdivisions, float radius, Vec3 viewCenter, float viewAngle)
    {
        if (subdivisions < 0) subdivisions = 0;
        if (radius <= 0f) radius = 100f;

        var verts = new List<Vec3>(4096);
        var tris = new List<Tri>(4096);
        GenerateIcosahedron(verts, tris, radius, viewCenter, viewAngle);

        var generatedVerts = new List<Vec3>(1 << 16);
        var generatedOffsets = new List<int>(1 << 16);
        var vertToTileOffsets = new List<int>();
        var vertToTileValues = new List<int>();
        var tileToVertOffsets = new List<int>();
        var tileToVertValues = new List<int>();

        for (int pass = 0; pass <= subdivisions; pass++)
            Subdivide(verts, tris, pass == subdivisions, radius, viewCenter, viewAngle,
                generatedVerts, generatedOffsets, vertToTileOffsets, vertToTileValues,
                tileToVertOffsets, tileToVertValues);

        var centers = new Vec3[generatedOffsets.Count];
        for (int tile = 0; tile < generatedOffsets.Count; tile++)
        {
            int start = generatedOffsets[tile];
            int end = tile + 1 < generatedOffsets.Count ? generatedOffsets[tile + 1] : generatedVerts.Count;
            Vec3 sum = default;
            int n = 0;
            for (int i = start; i < end; i++)
            {
                sum += generatedVerts[i];
                n++;
            }
            centers[tile] = n > 0 ? sum / n : default;
        }

        BuildNeighbors(tileToVertOffsets, tileToVertValues, vertToTileOffsets, vertToTileValues,
            out int[] neighborOffsets, out int[] neighborValues);
        return new PlanetTiles(centers, radius, neighborOffsets, neighborValues);
    }

    private static void GenerateIcosahedron(List<Vec3> verts, List<Tri> tris, float radius, Vec3 viewCenter, float viewAngle)
    {
        float phi = (1f + MathF.Sqrt(5f)) / 2f;
        verts.Add(new Vec3(-1f, phi, 0f).Normalized * radius);
        verts.Add(new Vec3(1f, phi, 0f).Normalized * radius);
        verts.Add(new Vec3(-1f, -phi, 0f).Normalized * radius);
        verts.Add(new Vec3(1f, -phi, 0f).Normalized * radius);
        verts.Add(new Vec3(0f, -1f, phi).Normalized * radius);
        verts.Add(new Vec3(0f, 1f, phi).Normalized * radius);
        verts.Add(new Vec3(0f, -1f, -phi).Normalized * radius);
        verts.Add(new Vec3(0f, 1f, -phi).Normalized * radius);
        verts.Add(new Vec3(phi, 0f, -1f).Normalized * radius);
        verts.Add(new Vec3(phi, 0f, 1f).Normalized * radius);
        verts.Add(new Vec3(-phi, 0f, -1f).Normalized * radius);
        verts.Add(new Vec3(-phi, 0f, 1f).Normalized * radius);

        ReadOnlySpan<Tri> faces = stackalloc Tri[]
        {
            new(0, 11, 5), new(0, 5, 1), new(0, 1, 7), new(0, 7, 10), new(0, 10, 11),
            new(1, 5, 9), new(5, 11, 4), new(11, 10, 2), new(10, 7, 6), new(7, 1, 8),
            new(3, 9, 4), new(3, 4, 2), new(3, 2, 6), new(3, 6, 8), new(3, 8, 9),
            new(4, 9, 5), new(2, 4, 11), new(6, 2, 10), new(8, 6, 7), new(9, 8, 1),
        };
        float faceAngle = viewAngle + 18f;
        foreach (Tri face in faces)
        {
            if (Visible(verts[face.V1], radius, viewCenter, faceAngle)
                || Visible(verts[face.V2], radius, viewCenter, faceAngle)
                || Visible(verts[face.V3], radius, viewCenter, faceAngle))
                tris.Add(face);
        }
        RemoveUnusedVertices(verts, tris);
    }

    private static void Subdivide(
        List<Vec3> verts, List<Tri> tris, bool lastPass, float radius, Vec3 viewCenter, float viewAngle,
        List<Vec3> generatedVerts, List<int> generatedOffsets,
        List<int> vertToTileOffsets, List<int> vertToTileValues,
        List<int> tileToVertOffsets, List<int> tileToVertValues)
    {
        GenerateVertToTris(verts, tris, out int[] vertToTrisOffsets, out int[] vertToTrisValues);
        int oldCount = verts.Count;
        for (int i = 0; i < tris.Count; i++)
        {
            Tri tri = tris[i];
            Vec3 average = (verts[tri.V1] + verts[tri.V2] + verts[tri.V3]) / 3f;
            verts.Add(average.Normalized * radius);
        }

        var generatedTris = new List<Tri>(lastPass ? 0 : tris.Count * 3);
        if (lastPass)
        {
            vertToTileOffsets.Clear();
            vertToTileValues.Clear();
            tileToVertOffsets.Clear();
            tileToVertValues.Clear();
            for (int j = 0; j < verts.Count; j++)
            {
                vertToTileOffsets.Add(vertToTileValues.Count);
                if (j >= oldCount)
                {
                    for (int k = 0; k < 6; k++)
                        vertToTileValues.Add(-1);
                }
            }
        }

        var adjacent = new List<int>(8);
        var tileCorners = new List<int>(6);
        for (int vert = 0; vert < oldCount; vert++)
        {
            GetPacked(vertToTrisOffsets, vertToTrisValues, vert, adjacent);
            int degree = adjacent.Count;
            if (!lastPass)
            {
                for (int m = 0; m < degree; m++)
                {
                    int triIndex = adjacent[m];
                    int centroid = oldCount + triIndex;
                    int nextVertex = tris[triIndex].NextFrom(vert);
                    int otherTri = -1;
                    for (int n = 0; n < degree; n++)
                    {
                        if (m == n) continue;
                        Tri candidate = tris[adjacent[n]];
                        if (candidate.V1 == nextVertex || candidate.V2 == nextVertex || candidate.V3 == nextVertex)
                        {
                            otherTri = adjacent[n];
                            break;
                        }
                    }
                    if (otherTri >= 0)
                        generatedTris.Add(new Tri(vert, oldCount + otherTri, centroid));
                }
            }
            else if (degree is 5 or 6)
            {
                int walk = 0;
                int currentVertex = tris[adjacent[walk]].NextFrom(vert);
                tileCorners.Clear();
                for (int step = 0; step < degree; step++)
                {
                    tileCorners.Add(oldCount + adjacent[walk]);
                    int nextTri = NextAdjacent(tris, adjacent, walk, currentVertex);
                    currentVertex = tris[adjacent[nextTri]].NextFrom(vert);
                    walk = nextTri;
                }
                AcceptTile(verts, tileCorners, radius, viewCenter, viewAngle,
                    generatedVerts, generatedOffsets, vertToTileOffsets, vertToTileValues,
                    tileToVertOffsets, tileToVertValues);
            }
        }

        tris.Clear();
        tris.AddRange(generatedTris);
    }

    private static int NextAdjacent(List<Tri> tris, List<int> adjacent, int current, int currentVertex)
    {
        for (int i = 0; i < adjacent.Count; i++)
        {
            if (i == current) continue;
            Tri tri = tris[adjacent[i]];
            if (tri.V1 == currentVertex || tri.V2 == currentVertex || tri.V3 == currentVertex)
                return i;
        }
        return current;
    }

    private static void AcceptTile(
        List<Vec3> verts, List<int> corners, float radius, Vec3 viewCenter, float viewAngle,
        List<Vec3> generatedVerts, List<int> generatedOffsets,
        List<int> vertToTileOffsets, List<int> vertToTileValues,
        List<int> tileToVertOffsets, List<int> tileToVertValues)
    {
        if (corners.Count is not (5 or 6))
            return;

        Vec3 sum = default;
        for (int i = 0; i < corners.Count; i++)
            sum += verts[corners[i]];
        if (!VisibleForWorldgen(sum / corners.Count, radius, viewCenter, viewAngle))
            return;

        int tileId = generatedOffsets.Count;
        generatedOffsets.Add(generatedVerts.Count);
        for (int i = 0; i < corners.Count; i++)
        {
            int corner = corners[i];
            generatedVerts.Add(verts[corner]);
            int slot = IndexOf(vertToTileValues, -1, vertToTileOffsets[corner]);
            vertToTileValues[slot] = tileId;
        }
        tileToVertOffsets.Add(tileToVertValues.Count);
        tileToVertValues.AddRange(corners);
    }

    private static void BuildNeighbors(
        List<int> tileToVertOffsets, List<int> tileToVertValues,
        List<int> vertToTileOffsets, List<int> vertToTileValues,
        out int[] neighborOffsets, out int[] neighborValues)
    {
        int tiles = tileToVertOffsets.Count;
        var offsets = new int[tiles + 1];
        var values = new List<int>(tiles * 6);
        var edgeVerts = new List<int>(6);
        var tilesHere = new List<int>(6);
        var tilesNext = new List<int>(6);
        var add = new List<int>(6);
        for (int tile = 0; tile < tiles; tile++)
        {
            offsets[tile] = values.Count;
            GetPacked(tileToVertOffsets, tileToVertValues, tile, edgeVerts);
            add.Clear();
            for (int j = 0; j < edgeVerts.Count; j++)
            {
                GetPacked(vertToTileOffsets, vertToTileValues, edgeVerts[j], tilesHere);
                GetPacked(vertToTileOffsets, vertToTileValues, edgeVerts[(j + 1) % edgeVerts.Count], tilesNext);
                for (int k = 0; k < tilesHere.Count; k++)
                {
                    int other = tilesHere[k];
                    if (other != tile && other != -1 && tilesNext.Contains(other))
                        add.Add(other);
                }
            }
            values.AddRange(add);
        }
        offsets[tiles] = values.Count;
        neighborOffsets = offsets;
        neighborValues = values.ToArray();
    }

    private static void GenerateVertToTris(List<Vec3> verts, List<Tri> tris, out int[] offsets, out int[] values)
    {
        var counts = new int[verts.Count];
        for (int i = 0; i < tris.Count; i++)
        {
            Tri tri = tris[i];
            counts[tri.V1]++;
            counts[tri.V2]++;
            counts[tri.V3]++;
        }
        offsets = new int[verts.Count];
        int cursor = 0;
        for (int i = 0; i < verts.Count; i++)
        {
            offsets[i] = cursor;
            cursor += counts[i];
            counts[i] = 0;
        }
        values = new int[cursor];
        for (int i = 0; i < tris.Count; i++)
        {
            Tri tri = tris[i];
            values[offsets[tri.V1] + counts[tri.V1]++] = i;
            values[offsets[tri.V2] + counts[tri.V2]++] = i;
            values[offsets[tri.V3] + counts[tri.V3]++] = i;
        }
    }

    private static void GetPacked(int[] offsets, int[] values, int index, List<int> into)
    {
        into.Clear();
        int start = offsets[index];
        int end = index + 1 < offsets.Length ? offsets[index + 1] : values.Length;
        for (int i = start; i < end; i++)
            into.Add(values[i]);
    }

    private static void GetPacked(List<int> offsets, List<int> values, int index, List<int> into)
    {
        into.Clear();
        if ((uint)index >= (uint)offsets.Count) return;
        int start = offsets[index];
        int end = index + 1 < offsets.Count ? offsets[index + 1] : values.Count;
        for (int i = start; i < end; i++)
            into.Add(values[i]);
    }

    private static int IndexOf(List<int> values, int item, int start)
    {
        for (int i = start; i < values.Count; i++)
            if (values[i] == item) return i;
        return -1;
    }

    private static void RemoveUnusedVertices(List<Vec3> verts, List<Tri> tris)
    {
        var used = new bool[verts.Count];
        for (int i = 0; i < tris.Count; i++)
        {
            used[tris[i].V1] = true;
            used[tris[i].V2] = true;
            used[tris[i].V3] = true;
        }
        var shift = new int[verts.Count];
        int dropped = 0;
        for (int i = 0; i < verts.Count; i++)
        {
            if (!used[i]) dropped++;
            shift[i] = dropped;
        }
        if (dropped == 0) return;
        for (int i = 0; i < tris.Count; i++)
        {
            Tri tri = tris[i];
            tris[i] = new Tri(tri.V1 - shift[tri.V1], tri.V2 - shift[tri.V2], tri.V3 - shift[tri.V3]);
        }
        var kept = new List<Vec3>(verts.Count - dropped);
        for (int i = 0; i < verts.Count; i++)
            if (used[i]) kept.Add(verts[i]);
        verts.Clear();
        verts.AddRange(kept);
    }

    private static bool Visible(Vec3 point, float radius, Vec3 viewCenter, float viewAngle)
    {
        if (viewAngle >= 180f) return true;
        return Vec3.Angle(viewCenter * radius, point) <= viewAngle;
    }

    private static bool VisibleForWorldgen(Vec3 point, float radius, Vec3 viewCenter, float viewAngle)
    {
        if (viewAngle >= 180f) return true;
        return Vec3.Angle(viewCenter * radius, point) - 1E-05f <= viewAngle;
    }
}

/**
 * The pollution paint applied when the planet is generated. Returned as the
 * same 0..65535 quantization the save uses, or null when the regenerated
 * planet does not agree with the pollution already in the save.
 */
public static class WorldgenPollution
{
    public static ushort[] TryQuantized(PlanetTiles planet, float worldPollution, string seed, ushort[] current, out string failure)
    {
        failure = null;
        if (planet == null || current == null || planet.Count != current.Length)
        {
            failure = "planet mesh tile count does not match the save";
            return null;
        }

        float[] raw = new float[planet.Count];
        if (worldPollution > 0f)
        {
            var perlin = new Perlin((double)0.1f, 2.0, 0.5, 6, MonoStringHash(seed ?? ""), Quality.Medium);
            var noise = new float[planet.Count];
            var order = new int[planet.Count];
            for (int i = 0; i < planet.Count; i++)
            {
                Vec3 center = planet.Centers[i];
                noise[i] = (float)perlin.GetValue(center.X, center.Y, center.Z);
                order[i] = i;
            }
            Array.Sort(order, (a, b) =>
            {
                int cmp = noise[b].CompareTo(noise[a]);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });
            int painted = RoundToInt((float)planet.Count * worldPollution);
            if (painted > planet.Count) painted = planet.Count;
            if (painted < 0) painted = 0;
            for (int n = 0; n < painted; n++)
            {
                int tile = order[n];
                float value = 0.25f + (1f - 0.25f) * noise[tile];
                if (value < 0f) value = 0f;
                if (value > 1f) value = 1f;
                raw[tile] = value;
            }
        }

        var quantized = new ushort[planet.Count];
        int high = 0;
        int stillHigh = 0;
        for (int i = 0; i < planet.Count; i++)
        {
            quantized[i] = Quantize(raw[i]);
            if (raw[i] < 0.5f) continue;
            high++;
            if (current[i] / 65535f >= 0.2f)
                stillHigh++;
        }

        // A tile painted at 50% or more stays visibly polluted unless something
        // is wrong with the seed, the mesh, or the noise. Decay and toxic rain
        // nibble at it; they do not wipe the whole set.
        if (worldPollution > 0f && high >= 20 && stillHigh < high * 0.8)
        {
            failure = "regenerated world-generation pollution does not match the save";
            return null;
        }
        return quantized;
    }

    public static ushort Quantize(float pollution)
    {
        int rounded = RoundToInt(pollution * 65535f);
        if (rounded < 0) return 0;
        if (rounded > 65535) return 65535;
        return (ushort)rounded;
    }

    public static int RoundToInt(float value)
        => (int)Math.Round(value, MidpointRounding.ToEven);

    /// Unity Mono's String.GetHashCode. WorldGenStep_Pollution seeds Perlin with it.
    public static int MonoStringHash(string value)
    {
        if (string.IsNullOrEmpty(value))
            return unchecked(5381 + 5381 * 1566083941);

        unchecked
        {
            int hash1 = 5381;
            int hash2 = 5381;
            int i = 0;
            while (i < value.Length)
            {
                hash1 = ((hash1 << 5) + hash1) ^ value[i];
                if (i + 1 >= value.Length)
                    break;
                hash2 = ((hash2 << 5) + hash2) ^ value[i + 1];
                i += 2;
            }
            return hash1 + hash2 * 1566083941;
        }
    }
}

public enum Quality
{
    Low,
    Medium,
    High,
}

/**
 * Verse.Noise.Perlin, the libnoise gradient noise RimWorld uses for world
 * pollution. Only the evaluation path is kept.
 */
public sealed class Perlin
{
    private readonly double frequency;
    private readonly double lacunarity;
    private readonly double persistence;
    private readonly int octaveCount;
    private readonly int seed;
    private readonly Quality quality;

    public Perlin(double frequency, double lacunarity, double persistence, int octaves, int seed, Quality quality)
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
        double sum = 0;
        double amplitude = 1;
        x *= frequency;
        y *= frequency;
        z *= frequency;
        for (int i = 0; i < octaveCount; i++)
        {
            long octaveSeed = (uint)unchecked(seed + i);
            sum += Noise.GradientCoherentNoise3D(
                Noise.MakeInt32Range(x), Noise.MakeInt32Range(y), Noise.MakeInt32Range(z),
                octaveSeed, quality) * amplitude;
            x *= lacunarity;
            y *= lacunarity;
            z *= lacunarity;
            amplitude *= persistence;
        }
        return sum;
    }
}

static class Noise
{
    private static readonly double[] Randoms = BuildRandoms();

    internal static double GradientCoherentNoise3D(double x, double y, double z, long seed, Quality quality)
    {
        int x0 = x > 0.0 ? (int)x : (int)x - 1;
        int y0 = y > 0.0 ? (int)y : (int)y - 1;
        int z0 = z > 0.0 ? (int)z : (int)z - 1;
        int x1 = x0 + 1;
        int y1 = y0 + 1;
        int z1 = z0 + 1;
        double u, v, w;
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
            Lerp(Gradient(x, y, z, x0, y0, z0, seed), Gradient(x, y, z, x1, y0, z0, seed), u),
            Lerp(Gradient(x, y, z, x0, y1, z0, seed), Gradient(x, y, z, x1, y1, z0, seed), u),
            v);
        double xy1 = Lerp(
            Lerp(Gradient(x, y, z, x0, y0, z1, seed), Gradient(x, y, z, x1, y0, z1, seed), u),
            Lerp(Gradient(x, y, z, x0, y1, z1, seed), Gradient(x, y, z, x1, y1, z1, seed), u),
            v);
        return Lerp(xy0, xy1, w);
    }

    private static double Gradient(double fx, double fy, double fz, int ix, int iy, int iz, long seed)
    {
        unchecked
        {
            int prod = 1619 * ix + 31337 * iy + 6971 * iz;
            long hash = (prod + 1013L * seed) & 0xFFFFFFFFL;
            hash ^= hash >> 8;
            hash &= 0xFF;
            int index = (int)hash << 2;
            double dx = fx - ix;
            double dy = fy - iy;
            double dz = fz - iz;
            return (Randoms[index] * dx + Randoms[index + 1] * dy + Randoms[index + 2] * dz) * 2.12;
        }
    }

    internal static double MakeInt32Range(double value)
    {
        if (value >= 1073741824.0)
            return 2.0 * Math.IEEERemainder(value, 1073741824.0) - 1073741824.0;
        if (value <= -1073741824.0)
            return 2.0 * Math.IEEERemainder(value, 1073741824.0) + 1073741824.0;
        return value;
    }

    private static double Cubic(double value) => value * value * (3.0 - 2.0 * value);

    private static double Quintic(double value)
    {
        double cube = value * value * value;
        double fourth = cube * value;
        double fifth = fourth * value;
        return 6.0 * fifth - 15.0 * fourth + 10.0 * cube;
    }

    private static double Lerp(double a, double b, double t) => (1.0 - t) * a + t * b;

    // The 1024-entry gradient table is Verse.Noise.Utils._randoms. It is a
    // fixed table, so it is loaded from the same literal the game ships.
    private static double[] BuildRandoms() => RandomTable.Values;
}

public readonly struct Vec3
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    public Vec3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public float Sqr => X * X + Y * Y + Z * Z;

    public Vec3 Normalized
    {
        get
        {
            float mag = MathF.Sqrt(Sqr);
            if (mag > 1E-05f)
                return new Vec3(X / mag, Y / mag, Z / mag);
            return default;
        }
    }

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator *(Vec3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator /(Vec3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);

    public static float Angle(Vec3 from, Vec3 to)
    {
        float denom = MathF.Sqrt(from.Sqr * to.Sqr);
        if (denom < 1E-15f) return 0f;
        float cos = (from.X * to.X + from.Y * to.Y + from.Z * to.Z) / denom;
        if (cos < -1f) cos = -1f;
        if (cos > 1f) cos = 1f;
        return MathF.Acos(cos) * 57.29578f;
    }
}

public readonly struct Tri
{
    public readonly int V1;
    public readonly int V2;
    public readonly int V3;

    public Tri(int v1, int v2, int v3)
    {
        V1 = v1;
        V2 = v2;
        V3 = v3;
    }

    public int NextFrom(int root)
    {
        if (V1 == root) return V2;
        if (V2 == root) return V3;
        return V1;
    }
}
