/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

using System.IO.Compression;

namespace BetterRimworlds.PoluxGroveStats;

/**
 * RimWorld writes every grid in a save as a base64 string wrapping a raw
 * DEFLATE stream. A few grids (pollution, roofs, terrain) are bit-packed bool
 * arrays; others are little-endian ushort arrays. These helpers decode both.
 */
public static class Compressed
{
    public static byte[] Inflate(string base64)
    {
        byte[] raw = Convert.FromBase64String(StripWhitespace(base64));

        using var input = new MemoryStream(raw);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        deflate.CopyTo(output);

        return output.ToArray();
    }

    private static string StripWhitespace(string value)
    {
        if (value.IndexOf('\n') < 0 && value.IndexOf('\r') < 0 &&
            value.IndexOf(' ') < 0 && value.IndexOf('\t') < 0)
            return value;

        var builder = new System.Text.StringBuilder(value.Length);
        foreach (char c in value)
            if (!char.IsWhiteSpace(c))
                builder.Append(c);

        return builder.ToString();
    }
}

/**
 * A BoolGrid: one bit per cell, LSB-first inside each byte, indexed
 * z * SizeX + x (the game's CellIndicesUtility.CellToIndex).
 */
public sealed class BitGrid
{
    private readonly byte[] bits;

    public int SizeX { get; }
    public int SizeZ { get; }

    public BitGrid(byte[] packed, int sizeX, int sizeZ)
    {
        bits = packed;
        SizeX = sizeX;
        SizeZ = sizeZ;
    }

    public int CellCount => SizeX * SizeZ;

    public bool IsSet(int x, int z)
    {
        int index = z * SizeX + x;
        return (bits[index >> 3] & (1 << (index & 7))) != 0;
    }

    public int CountSet()
    {
        int count = 0;
        foreach (byte b in bits)
            count += System.Numerics.BitOperations.PopCount(b);

        return count;
    }
}

/** A ushort grid addressed by flat index or by (x, z). */
public sealed class UShortGrid
{
    private readonly ushort[] values;

    public int SizeX { get; }
    public int SizeZ { get; }

    public UShortGrid(byte[] raw, int sizeX, int sizeZ)
    {
        SizeX = sizeX;
        SizeZ = sizeZ;
        values = new ushort[raw.Length / 2];
        Buffer.BlockCopy(raw, 0, values, 0, raw.Length);
    }

    public int Length => values.Length;

    public ushort this[int index] => values[index];

    public ushort[] Copy()
    {
        var copy = new ushort[values.Length];
        Array.Copy(values, copy, values.Length);
        return copy;
    }
}
