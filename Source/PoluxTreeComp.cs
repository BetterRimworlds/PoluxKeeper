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
        SyncHarvestGate();
        parent.Map.GetComponent<PoluxTreeMapComponent>()?.Register(Plant);
        if (parent.Map != null &&
            PoluxTerraformerUtility.FindTerraformerAt(parent.Map, parent.Position) != null)
            PoluxTerraformerUtility.ClearReplantTask(parent.Map, parent.Position);
        TryClearPollutionRemovalArea(parent.Map?.areaManager?.PollutionClear);
    }

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref harvestUnlocked, "poluxHarvestUnlocked", false);
    }

    internal bool IsHarvestUnlocked => harvestUnlocked;

    // Vanilla cancels pollution-cleaning jobs whose cell leaves the
    // PollutionClear area, so carving the tree's radius out of the area both
    // stops new cleaners and aborts anyone already walking to those cells.
    internal void TryClearPollutionRemovalArea(Area_PollutionClear area)
    {
        if (!ModsConfig.BiotechActive ||
            !PoluxKeeper.Settings.clearPollutionAreaInPoluxRadius)
            return;
        if (!parent.Spawned || parent.Map == null)
            return;

        if (area == null || area.TrueCount == 0)
            return;

        Map map = parent.Map;
        CompProperties_PollutionPump props = PoluxWasteUtility.PumpProps(Plant);
        if (!PoluxWasteUtility.IsOperational(map, Plant, props))
            return;

        int count = GenRadial.NumCellsInRadius(props.radius);
        IntVec3 origin = parent.Position;
        for (int i = 0; i < count; i++)
        {
            IntVec3 cell = origin + GenRadial.RadialPattern[i];
            if (cell.InBounds(map) && area[cell])
                area[cell] = false;
        }
    }

    private CompPlantPreventCutting cachedPreventCutting;
    private bool preventCuttingLookedUp;
    private int cachedGrowthRateTick = -1;
    private float cachedGrowthRate;

    internal void SyncHarvestGate()
    {
        if (!parent.Spawned || parent.Map == null)
            return;
        if (!preventCuttingLookedUp)
        {
            preventCuttingLookedUp = true;
            cachedPreventCutting = parent.GetComp<CompPlantPreventCutting>();
        }
        CompPlantPreventCutting preventCutting = cachedPreventCutting;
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
        float growthRate = Plant.Spawned ? EstimatedGrowthRate() : 0f;
        bool canGrow = Plant.Spawned && growthRate > 0f &&
            (Plant.def.plant.vacuumResistant || Plant.Position.GetVacuum(Plant.Map) < 0.5f);
        string result = "PoluxKeeper_Growth".Translate(percent);
        if (Plant.LifeStage == PlantLifeStage.Growing && canGrow)
        {
            float days = (1f - Plant.Growth) * Plant.def.plant.growDays / growthRate;
            result = "PoluxKeeper_GrowthWithRemaining".Translate(percent, days.ToString("0.0"));
        }
#if RIMWORLD14 || RIMWORLD15 || RIMWORLD16 || RIMWORLD17
        if (Plant.Spawned && Plant.Map != null)
        {
            PoluxTreeMapComponent component = Plant.Map.GetComponent<PoluxTreeMapComponent>();
            if (component != null && component.TryGetCleanEstimate(Plant, out int wastepacks, out string cleanDays))
            {
                result += "\n" + "PoluxKeeper_LocalPollution".Translate(wastepacks);
                result += "\n" + "PoluxKeeper_TimeToClean".Translate(cleanDays);
            }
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

        int now = Find.TickManager?.TicksGame ?? -1;
        if (now >= 0 && cachedGrowthRateTick >= 0 && now >= cachedGrowthRateTick && now - cachedGrowthRateTick < 60)
            return cachedGrowthRate;

        float nonLightRate = Plant.GrowthRateFactor_Fertility * Plant.GrowthRateFactor_Temperature;
        if (nonLightRate <= 0f)
        {
            cachedGrowthRateTick = now;
            cachedGrowthRate = 0f;
            return 0f;
        }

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
        cachedGrowthRateTick = now;
        cachedGrowthRate = nonLightRate * averageLightRate;
        return cachedGrowthRate;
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
    private struct CleanEstimate
    {
        public int wastepacks;
        public string cleanDays;
    }

    private const int LongMaintenanceBuckets = 33; // 33 * 60 = 1980 ticks (~GenTicks.TickLongInterval)

    private readonly List<Plant> trees = new List<Plant>();
    private readonly List<CompPoluxTree> treeComps = new List<CompPoluxTree>();
    private readonly List<CompPoluxTree> pendingHarvestComps = new List<CompPoluxTree>();
    private readonly Dictionary<int, CleanEstimate> cleanEstimates = new Dictionary<int, CleanEstimate>();
    private int cleanEstimateTick = -999999;
    private int cleanEstimatePollution = int.MinValue;

    public PoluxWasteCoordinator Waste { get; }
    public PollutionCleanCoordinator CleanSpacing { get; }
    public PoluxTerraformerTendrilRenderer Tendrils { get; }
    public PoluxTeamworkService Teamwork { get; }

    public PoluxTreeMapComponent(Map map) : base(map)
    {
        Waste = new PoluxWasteCoordinator(this);
        CleanSpacing = new PollutionCleanCoordinator(this);
        Teamwork = new PoluxTeamworkService(map);
        Tendrils = new PoluxTerraformerTendrilRenderer(map, Teamwork);
    }

    public void Register(Plant plant)
    {
        if (plant != null && !trees.Contains(plant))
        {
            trees.Add(plant);
            CompPoluxTree comp = plant.GetComp<CompPoluxTree>();
            if (comp != null)
            {
                treeComps.Add(comp);
                if (!comp.IsHarvestUnlocked)
                    pendingHarvestComps.Add(comp);
            }
            cleanEstimateTick = -999999;
            Waste.NotifyTreeAdded(plant);
            Teamwork.NotifyTreeSpawned(plant);
        }
    }

    public void Deregister(Plant plant)
    {
        if (trees.Remove(plant))
        {
            CompPoluxTree comp = plant?.GetComp<CompPoluxTree>();
            if (comp != null)
            {
                treeComps.Remove(comp);
                pendingHarvestComps.Remove(comp);
            }
            cleanEstimateTick = -999999;
            Waste.NotifyTreeRemoved(plant);
            Teamwork.NotifyTreeRemoved(plant);
        }
    }

    // Area pollution counts each polluted cell in this tree's radius once.
    // Clean time follows the vanilla pump: every tree that buildings are not
    // blocking clears the nearest polluted cell in its radius once per
    // intervalTicks. When several trees cover one cell, the first to reach
    // it clears it.
    public bool TryGetCleanEstimate(Plant plant, out int wastepacks, out string cleanDays)
    {
        wastepacks = 0;
        cleanDays = "0.0";
        if (!IsLive(plant) || map.pollutionGrid == null)
            return false;

        CompProperties_PollutionPump pumpProps = PoluxWasteUtility.PumpProps(plant);
        if (pumpProps != null &&
            PoluxTerraformerUtility.FindTerraformerAt(map, plant.Position) != null)
        {
            int polluted = PoluxWasteUtility.PollutedCellsInRadius(map, plant, pumpProps);
            int cellsPerPack = PoluxWasteUtility.CellsPerDissolution;
            if (cellsPerPack <= 0)
                cellsPerPack = 6;
            wastepacks = Mathf.CeilToInt(polluted / (float)cellsPerPack);
            if (polluted == 0)
            {
                cleanDays = "0.0";
            }
            else if (PoluxWasteUtility.IsOperational(map, plant, pumpProps))
            {
                float days = polluted * (float)Teamwork.CurrentInterval(plant) / GenDate.TicksPerDay;
                cleanDays = days.ToString("0.0");
            }
            else
            {
                cleanDays = "—";
            }
            return true;
        }

        EnsureCleanEstimates();
        if (!cleanEstimates.TryGetValue(plant.thingIDNumber, out CleanEstimate estimate))
            return false;

        wastepacks = estimate.wastepacks;
        cleanDays = estimate.cleanDays;
        return true;
    }

    private void EnsureCleanEstimates()
    {
        int pollution = map.pollutionGrid.TotalPollution;
        int tick = Find.TickManager.TicksGame;
        if (tick - cleanEstimateTick < 60 && pollution == cleanEstimatePollution)
            return;

        cleanEstimateTick = tick;
        cleanEstimatePollution = pollution;
        RebuildCleanEstimates();
    }

    private void RebuildCleanEstimates()
    {
        cleanEstimates.Clear();

        ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreePolux");
        CompProperties_PollutionPump props = def?.GetCompProperties<CompProperties_PollutionPump>();
        if (props == null || props.radius <= 0f)
            return;

        float radius = props.radius;
        int intervalTicks = props.intervalTicks;
        int cellsInRadius = GenRadial.NumCellsInRadius(radius);

        List<Plant> live = new List<Plant>();
        for (int i = 0; i < trees.Count; i++)
            if (IsLive(trees[i]))
                live.Add(trees[i]);
        if (live.Count == 0)
            return;

        int count = live.Count;
        int[] remaining = new int[count];
        List<int>[] orders = new List<int>[count];
        Dictionary<int, List<int>> owners = new Dictionary<int, List<int>>();
        List<int> pumping = new List<int>();

        for (int i = 0; i < count; i++)
        {
            Plant plant = live[i];
            bool pumps = !props.disabledByArtificialBuildings ||
                map.listerArtificialBuildingsForMeditation.GetForCell(plant.Position, radius).Count == 0;
            if (pumps)
            {
                pumping.Add(i);
                orders[i] = new List<int>();
            }

            for (int n = 0; n < cellsInRadius; n++)
            {
                IntVec3 cell = plant.Position + GenRadial.RadialPattern[n];
                if (!cell.InBounds(map) || !map.pollutionGrid.IsPolluted(cell))
                    continue;

                remaining[i]++;
                int index = map.cellIndices.CellToIndex(cell);
                if (!owners.TryGetValue(index, out List<int> coveredBy))
                {
                    coveredBy = new List<int>(2);
                    owners.Add(index, coveredBy);
                }
                coveredBy.Add(i);
                orders[i]?.Add(index);
            }
        }

        // Same-tick pumps run one tree after another. Lower thing ids stand in
        // for that order so the estimate does not flicker.
        pumping.Sort((a, b) => live[a].thingIDNumber.CompareTo(live[b].thingIDNumber));

        int[] pollutedCounts = (int[])remaining.Clone();
        HashSet<int> dirty = new HashSet<int>(owners.Keys);
        int[] intervals = new int[count];
        for (int i = 0; i < count; i++)
            intervals[i] = remaining[i] == 0 ? 0 : -1;

        int[] cursor = new int[pumping.Count];
        int interval = 0;
        while (interval < cellsInRadius)
        {
            bool removed = false;
            for (int p = 0; p < pumping.Count; p++)
            {
                int tree = pumping[p];
                List<int> order = orders[tree];
                int n = cursor[p];
                while (n < order.Count && !dirty.Contains(order[n]))
                    n++;
                if (n < order.Count)
                {
                    int cell = order[n];
                    dirty.Remove(cell);
                    n++;
                    removed = true;
                    List<int> coveredBy = owners[cell];
                    for (int c = 0; c < coveredBy.Count; c++)
                    {
                        int owner = coveredBy[c];
                        if (remaining[owner] <= 0)
                            continue;
                        remaining[owner]--;
                        if (remaining[owner] == 0)
                            intervals[owner] = interval + 1;
                    }
                }
                cursor[p] = n;
            }

            if (!removed)
                break;
            interval++;
        }

        int cellsPerPack = PoluxWasteUtility.CellsPerDissolution;
        if (cellsPerPack <= 0)
            cellsPerPack = 6;

        for (int i = 0; i < count; i++)
        {
            int wastepacks = Mathf.CeilToInt(pollutedCounts[i] / (float)cellsPerPack);
            bool finishes = intervals[i] >= 0;
            string days = finishes
                ? (intervals[i] * (float)intervalTicks / GenDate.TicksPerDay).ToString("0.0")
                : "—";
            cleanEstimates[live[i].thingIDNumber] = new CleanEstimate
            {
                wastepacks = wastepacks,
                cleanDays = days
            };
        }
    }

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

    internal IEnumerable<Plant> LiveTrees()
    {
        for (int i = 0; i < trees.Count; i++)
        {
            Plant plant = trees[i];
            if (IsLive(plant))
                yield return plant;
        }
    }

    public override void MapComponentUpdate()
    {
        base.MapComponentUpdate();
        Tendrils.Draw();
    }

    public override void MapComponentTick()
    {
        base.MapComponentTick();
        int tick = Find.TickManager.TicksGame;
        if (tick % 60 == 0)
        {
            Waste.Tick();
            CleanSpacing.Tick();
            Teamwork.Tick();
            TickPoluxTrees(tick);
        }
    }

    private void TickPoluxTrees(int tick)
    {
        for (int i = pendingHarvestComps.Count - 1; i >= 0; i--)
        {
            CompPoluxTree comp = pendingHarvestComps[i];
            if (comp?.parent == null || !comp.parent.Spawned || comp.parent.Map != map)
            {
                int last = pendingHarvestComps.Count - 1;
                pendingHarvestComps[i] = pendingHarvestComps[last];
                pendingHarvestComps.RemoveAt(last);
                continue;
            }

            comp.SyncHarvestGate();
            if (comp.IsHarvestUnlocked)
            {
                int last = pendingHarvestComps.Count - 1;
                pendingHarvestComps[i] = pendingHarvestComps[last];
                pendingHarvestComps.RemoveAt(last);
            }
        }

        if (treeComps.Count == 0)
            return;

        Area_PollutionClear clearArea = ModsConfig.BiotechActive &&
            PoluxKeeper.Settings.clearPollutionAreaInPoluxRadius
            ? map.areaManager?.PollutionClear
            : null;
        bool shouldClearArea = clearArea != null && clearArea.TrueCount > 0;

        int bucket = (tick / 60) % LongMaintenanceBuckets;
        for (int i = bucket; i < treeComps.Count; i += LongMaintenanceBuckets)
        {
            CompPoluxTree comp = treeComps[i];
            if (comp?.parent == null || !comp.parent.Spawned || comp.parent.Map != map)
                continue;

            comp.SyncHarvestGate();
            if (!comp.IsHarvestUnlocked && !pendingHarvestComps.Contains(comp))
                pendingHarvestComps.Add(comp);

            if (shouldClearArea)
                comp.TryClearPollutionRemovalArea(clearArea);
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Teamwork.ExposeData();
    }

    private static readonly string[] GrowthPercentLabels = BuildGrowthPercentLabels();

    private static string[] BuildGrowthPercentLabels()
    {
        string[] labels = new string[101];
        for (int i = 0; i <= 100; i++)
            labels[i] = i + "%";
        return labels;
    }

    public override void MapComponentOnGUI()
    {
        if (Event.current.type != EventType.Repaint ||
            !PoluxKeeper.Settings.showFarZoomMarkers ||
            Find.CurrentMap != map ||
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
                int pct = Mathf.Clamp(Mathf.RoundToInt(plant.Growth * 100f), 0, 100);
                Widgets.Label(marker, GrowthPercentLabels[pct]);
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
        Waste.ResetForLoad();
        CleanSpacing.ResetForLoad();
        Tendrils.ResetForLoad();
        ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreePolux");
        if (def != null)
        {
            trees.Clear();
            treeComps.Clear();
            pendingHarvestComps.Clear();
            foreach (Thing thing in map.listerThings.ThingsOfDef(def))
                if (thing is Plant plant)
                    Register(plant);
        }
        Teamwork.InitializeOnMapReady();
    }
}
