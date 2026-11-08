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

    // Per tree, on by default for both existing and new saves. A player can
    // switch individual trees off; that choice is persisted. The remaining two
    // fields are durable safety state for the automated wastepack cycle.
    private bool wasteAutomationEnabled = true;
    private bool wasteRuptureFailed;
    private int wasteNextDeliveryTick;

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
        Scribe_Values.Look(ref wasteAutomationEnabled, "poluxWasteAutomation", true);
        Scribe_Values.Look(ref wasteRuptureFailed, "poluxWasteRuptureFailed", false);
        Scribe_Values.Look(ref wasteNextDeliveryTick, "poluxWasteNextDeliveryTick", 0);
    }

    public bool WasteAutomationEnabled => wasteAutomationEnabled;

    public bool WasteRuptureFailed => wasteRuptureFailed;

    public int WasteNextDeliveryTick => wasteNextDeliveryTick;

    public void SetWasteAutomationEnabled(bool enabled)
    {
        if (wasteAutomationEnabled == enabled)
            return;

        wasteAutomationEnabled = enabled;
        wasteRuptureFailed = false;
        wasteNextDeliveryTick = 0;

        if (parent.Spawned && parent.Map != null)
            parent.Map.GetComponent<PoluxTreeMapComponent>()?.Waste
                .NotifyAutomationChanged(Plant);
    }

    internal void NotifyRupture(bool pollutionIncreased)
    {
        wasteNextDeliveryTick = Find.TickManager.TicksGame + 60;
        wasteRuptureFailed = !pollutionIncreased;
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
            PoluxTreeMapComponent component = Plant.Map.GetComponent<PoluxTreeMapComponent>();
            if (component != null && component.TryGetCleanEstimate(Plant, out int wastepacks, out string cleanDays))
            {
                result += "\n" + "PoluxKeeper_LocalPollution".Translate(wastepacks);
                result += "\n" + "PoluxKeeper_TimeToClean".Translate(cleanDays);
            }
        }
#endif
#if RIMWORLD16 || RIMWORLD17
        if (Plant.Spawned && Plant.Map != null &&
            PoluxWasteUtility.FeatureAvailable(Plant.Map))
        {
            PoluxWasteCoordinator coordinator =
                PoluxWasteUtility.CoordinatorFor(Plant.Map);
            if (coordinator != null)
            {
                PoluxWasteStatus status = coordinator.GetStatus(Plant);
                result += "\n" + PoluxWasteUtility.StatusKey(status).Translate();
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
#if RIMWORLD16 || RIMWORLD17
        if (Plant.Spawned && Plant.Map != null &&
            PoluxWasteUtility.FeatureAvailable(Plant.Map) &&
            PoluxWasteUtility.PumpProps(Plant) != null)
        {
            yield return new Command_Toggle
            {
                defaultLabel = "PoluxKeeper_WasteAutomation".Translate(),
                defaultDesc = "PoluxKeeper_WasteAutomationDesc".Translate(),
                groupable = false,
                icon = PoluxWasteUtility.WastepackDef?.uiIcon ?? TexButton.OpenInspector,
                isActive = () => wasteAutomationEnabled,
                toggleAction = () => SetWasteAutomationEnabled(!wasteAutomationEnabled)
            };
        }
#endif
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

    private readonly List<Plant> trees = new List<Plant>();
    private readonly Dictionary<int, CleanEstimate> cleanEstimates = new Dictionary<int, CleanEstimate>();
    private int cleanEstimateTick = -999999;
    private int cleanEstimatePollution = int.MinValue;

    public PoluxWasteCoordinator Waste { get; }

    public PoluxTreeMapComponent(Map map) : base(map)
    {
        Waste = new PoluxWasteCoordinator(this);
    }

    public void Register(Plant plant)
    {
        if (plant != null && !trees.Contains(plant))
        {
            trees.Add(plant);
            cleanEstimateTick = -999999;
            Waste.NotifyTreeAdded(plant);
        }
    }

    public void Deregister(Plant plant)
    {
        if (trees.Remove(plant))
        {
            cleanEstimateTick = -999999;
            Waste.NotifyTreeRemoved(plant);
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

        for (int i = 0; i < count; i++)
        {
            // A wastepack pollutes roughly five cells; this is deliberately an estimate.
            int wastepacks = Mathf.CeilToInt(pollutedCounts[i] / 5f);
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

    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (Find.TickManager.TicksGame % 60 == 0)
            Waste.Tick();
    }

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
        Waste.ResetForLoad();
        ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("Plant_TreePolux");
        if (def == null)
            return;
        trees.Clear();
        foreach (Thing thing in map.listerThings.ThingsOfDef(def))
            if (thing is Plant plant)
                Register(plant);
    }
}
