using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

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

    // Once a tree has reached maturity the vanilla "prevent cutting" flag is
    // opened. It stays open so the player can still use the vanilla toggle to
    // protect the tree again after that point.
    private bool harvestUnlocked;

    public override void PostSpawnSetup(bool respawningAfterLoad)
    {
        base.PostSpawnSetup(respawningAfterLoad);
        parent.Map.GetComponent<PoluxTreeMapComponent>()?.Register(Plant);
        SyncHarvestGate();
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref harvestUnlocked, "poluxHarvestUnlocked", false);
    }

    public override void CompTick()
    {
        base.CompTick();
        if (parent.IsHashIntervalTick(60))
            SyncHarvestGate();
    }

    private void SyncHarvestGate()
    {
        if (!parent.Spawned || parent.Map == null)
            return;
        CompPlantPreventCutting preventCutting = parent.GetComp<CompPlantPreventCutting>();
        if (preventCutting == null)
            return;

        if (Plant.LifeStage != PlantLifeStage.Mature)
        {
            harvestUnlocked = false;
            if (!preventCutting.PreventCutting)
                preventCutting.PreventCutting = true;
            return;
        }

        if (!harvestUnlocked)
        {
            harvestUnlocked = true;
            preventCutting.PreventCutting = false;
        }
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
        bool canGrow = Plant.Spawned && EstimatedGrowthRate() > 0f &&
            (Plant.def.plant.vacuumResistant || Plant.Position.GetVacuum(Plant.Map) < 0.5f);
        string result = "PoluxKeeper_Growth".Translate(percent);
        if (Plant.LifeStage == PlantLifeStage.Growing && canGrow)
        {
            float days = (1f - Plant.Growth) * Plant.def.plant.growDays / EstimatedGrowthRate();
            result = "PoluxKeeper_GrowthWithRemaining".Translate(percent, days.ToString("0.0"));
        }
#if RIMWORLD14 || RIMWORLD15 || RIMWORLD16 || RIMWORLD17
        if (Plant.Spawned && Plant.Map != null)
        {
            int pollutedCells = 0;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Plant.Position, 7.9f, true))
                if (cell.InBounds(Plant.Map) && Plant.Map.pollutionGrid.IsPolluted(cell))
                    pollutedCells++;

            // A wastepack pollutes roughly five cells; this is deliberately an estimate.
            int wastepacks = Mathf.CeilToInt(pollutedCells / 5f);
            float cleanDays = pollutedCells * 25000f / GenDate.TicksPerDay;
            result += "\n" + "PoluxKeeper_LocalPollution".Translate(wastepacks);
            result += "\n" + "PoluxKeeper_TimeToClean".Translate(cleanDays.ToString("0.0"));
        }
#endif
        if (Plant.LifeStage == PlantLifeStage.Mature)
            result += "\n" + "PoluxKeeper_ReadyToHarvest".Translate();
        else
            result += "\n" + "PoluxKeeper_NotReadyToHarvest".Translate();
        return result;
    }

    private float EstimatedGrowthRate()
    {
        if (!Plant.Spawned || Plant.Map == null)
            return 0f;

        float nonLightRate = Plant.GrowthRateFactor_Fertility * Plant.GrowthRateFactor_Temperature;
        if (nonLightRate <= 0f)
            return 0f;

        // GrowthRate's light factor is zero at night. Sample the celestial glow
        // over the next 24 hours instead, so the estimate remains finite at night
        // and follows the map's latitude and the current season's day length.
        float averageGlow = 0f;
        int startTick = Find.TickManager.TicksAbs;
        for (int hour = 0; hour < GenDate.HoursPerDay; hour++)
            averageGlow += GenCelestial.CelestialSunGlow(Plant.Map, startTick + hour * GenDate.TicksPerHour);
        averageGlow /= GenDate.HoursPerDay;

        float averageLightRate = GenMath.InverseLerp(
            Plant.def.plant.growMinGlow, Plant.def.plant.growOptimalGlow, averageGlow);
        return nonLightRate * averageLightRate;
    }

    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_FindOtherTrees".Translate(),
            defaultDesc = "PoluxKeeper_FindOtherTreesDesc".Translate(),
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
        if (!PoluxKeeper.Settings.showFarZoomMarkers || Find.CurrentMap != map ||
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
