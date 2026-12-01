/*
 * This file is part of BetterRimworlds.PoluxKeeper.
 * Licensed under the MIT License.
 */

using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Fertilizer infrastructure keeps the old Light affordance while also allowing
// shallow water, so pipes and output terminals can cross rivers and ponds.
public sealed class PlaceWorker_PipelineTerrain : PlaceWorker
{
    public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot,
        Map map, Thing thingToIgnore = null, Thing thing = null)
    {
        TerrainAffordanceDef light = DefDatabase<TerrainAffordanceDef>.GetNamed("Light");
        TerrainAffordanceDef shallowWater = DefDatabase<TerrainAffordanceDef>.GetNamed("ShallowWater");

        foreach (IntVec3 cell in GenAdj.OccupiedRect(loc, rot, checkingDef.Size))
        {
            if (!cell.InBounds(map))
                return false;
            TerrainDef terrain = map.terrainGrid.TerrainAt(cell);
            if (!terrain.affordances.Contains(light) && !terrain.affordances.Contains(shallowWater))
                return "Fertilizer pipes must be built on solid ground or shallow water.";
        }

        return true;
    }
}
