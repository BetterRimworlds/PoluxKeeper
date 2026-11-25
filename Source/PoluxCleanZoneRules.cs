using System;
using System.Collections.Generic;

namespace BetterRimworlds.PoluxKeeper;

// Pure rules for removing pollution-clearing area cells inside a Polux tree's
// cleaning radius. Kept free of Verse/RimWorld types so the standalone test
// suite can verify radius clearing, map-edge clipping, overlapping trees, and
// idempotence directly.
public static class PoluxCleanZoneRules
{
    // Clears every in-bounds cell in radialOffsets around (centerX, centerZ)
    // that the flat row-major areaGrid still marks as designated. Returns the
    // number of cells that actually changed, so repeat passes return zero.
    public static int ClearRadialCells(
        bool[] areaGrid,
        int mapWidth,
        int mapHeight,
        int centerX,
        int centerZ,
        IReadOnlyList<(int dx, int dz)> radialOffsets)
    {
        if (areaGrid == null || radialOffsets == null ||
            mapWidth <= 0 || mapHeight <= 0 ||
            areaGrid.Length < mapWidth * mapHeight)
            return 0;

        int cleared = 0;
        for (int i = 0; i < radialOffsets.Count; i++)
        {
            int x = centerX + radialOffsets[i].dx;
            int z = centerZ + radialOffsets[i].dz;
            if (x < 0 || x >= mapWidth || z < 0 || z >= mapHeight)
                continue;

            int index = z * mapWidth + x;
            if (!areaGrid[index])
                continue;

            areaGrid[index] = false;
            cleared++;
        }

        return cleared;
    }
}
