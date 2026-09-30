using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxStats;

public sealed class CompPropertiesPoluxTree : CompProperties
{
    public CompPropertiesPoluxTree()
    {
        compClass = typeof(CompPoluxTree);
    }
}

public sealed class CompPoluxTree : ThingComp
{
    private Plant Plant => (Plant)parent;

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        parent.Map.GetComponent<PoluxTreeMapComponent>()?.Register(Plant);
    }

    public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
    {
        map?.GetComponent<PoluxTreeMapComponent>()?.Deregister(Plant);
        base.PostDeSpawn(map, mode);
    }

    public override void PostDestroy(DestroyMode mode, Map previousMap)
    {
        previousMap?.GetComponent<PoluxTreeMapComponent>()?.Deregister(Plant);
        base.PostDestroy(mode, previousMap);
    }

    public override string CompInspectStringExtra()
    {
        int percent = Mathf.RoundToInt(Plant.Growth * 100f);
        bool canGrow = Plant.Spawned && Plant.GrowthRate > 0f &&
            (Plant.def.plant.vacuumResistant || Plant.Position.GetVacuum(Plant.Map) < 0.5f);
        string result = "PoluxStats_Growth".Translate(percent);
#if RIMWORLD14 || RIMWORLD15 || RIMWORLD16
        if (Plant.Spawned && Plant.Map != null)
        {
            int pollutedCells = 0;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Plant.Position, 7.9f, true))
                if (cell.InBounds(Plant.Map) && Plant.Map.pollutionGrid.IsPolluted(cell))
                    pollutedCells++;

            // A wastepack pollutes roughly five cells; this is deliberately an estimate.
            int wastepacks = Mathf.CeilToInt(pollutedCells / 5f);
            float cleanDays = pollutedCells * 25000f / GenDate.TicksPerDay;
            result += "\n" + "PoluxStats_LocalPollution".Translate(wastepacks, cleanDays.ToString("0.0"));
        }
#endif
        if (Plant.LifeStage == PlantLifeStage.Growing && canGrow)
        {
            // This is active growing time at the current rate. Night/rest and
            // future fertility or temperature changes can extend calendar time.
            float days = (1f - Plant.Growth) * Plant.def.plant.growDays / Plant.GrowthRate;
            result += "\n" + "PoluxStats_ActiveGrowthRemaining".Translate(days.ToString("0.0"));
        }
        return result;
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        yield return new Command_Action
        {
            defaultLabel = "PoluxStats_FindOtherTrees".Translate(),
            defaultDesc = "PoluxStats_FindOtherTreesDesc".Translate(),
            groupable = false,
            icon = TexButton.OpenInspector,
            action = FindNextTree
        };
    }

    private void FindNextTree()
    {
        if (!parent.Spawned || parent.Map == null)
            return;

        PoluxTreeMapComponent component = parent.Map.GetComponent<PoluxTreeMapComponent>();
        Plant next = component?.NextAfter(Plant);
        if (next != null)
            CameraJumper.TryJumpAndSelect(next);
    }
}

public sealed class PoluxTreeMapComponent : MapComponent
{
    private readonly List<Plant> trees = new List<Plant>();

    public PoluxTreeMapComponent(Map map) : base(map) { }

    public void Register(Plant plant)
    {
        if (plant != null && !trees.Contains(plant))
            trees.Add(plant);
    }

    public void Deregister(Plant plant) => trees.Remove(plant);

    public Plant NextAfter(Plant current)
    {
        List<Plant> live = trees.Where(IsLive).OrderBy(tree => tree.Position.z)
            .ThenBy(tree => tree.Position.x).ThenBy(tree => tree.thingIDNumber).ToList();
        if (live.Count == 0)
            return null;

        int index = live.IndexOf(current);
        return live[(index + 1 + live.Count) % live.Count];
    }

    private bool IsLive(Plant plant) => plant != null && plant.Spawned && plant.Map == map;

    public override void MapComponentOnGUI()
    {
        if (!PoluxStats.Settings.showFarZoomMarkers || Find.CurrentMap != map ||
            Find.CameraDriver.CurrentZoom < CameraZoomRange.Far)
            return;

        TextAnchor oldAnchor = Text.Anchor;
        GameFont oldFont = Text.Font;
        Color oldColor = GUI.color;
        try
        {
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            for (int i = 0; i < trees.Count; i++)
            {
                Plant plant = trees[i];
                if (!IsLive(plant))
                    continue;
                Vector2 center = GenMapUI.LabelDrawPosFor(plant, -0.25f);
                float size = Find.CameraDriver.CurrentZoom == CameraZoomRange.Furthest ? 48f : 42f;
                Rect marker = new Rect(center.x - size / 2f, center.y - size / 2f, size, size);
                if (marker.xMax < 0f || marker.yMax < 0f || marker.xMin > UI.screenWidth || marker.yMin > UI.screenHeight)
                    continue;
                GUI.color = new Color(0.12f, 0.65f, 0.35f, 0.92f);
                Widgets.DrawBoxSolid(marker, GUI.color);
                GUI.color = Color.white;
                Widgets.Label(marker, $"{Mathf.RoundToInt(plant.Growth * 100f)}%");
            }
        }
        finally
        {
            Text.Anchor = oldAnchor;
            Text.Font = oldFont;
            GUI.color = oldColor;
        }
    }

    public override void FinalizeInit()
    {
        base.FinalizeInit();
        ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreePolux");
        if (def == null)
            return;
        trees.Clear();
        foreach (Thing thing in map.listerThings.ThingsOfDef(def))
            if (thing is Plant plant)
                Register(plant);
    }
}
