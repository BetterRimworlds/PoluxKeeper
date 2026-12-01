/*
 * This file is part of BetterRimworlds.PoluxKeeper.
 * Licensed under the MIT License.
 */

using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// The terminal opts out of the default designator so it stays action-only.
// Ideoligions treat that opt-out as "members may not build this def", which
// blocks construction entirely. Let members build this one def normally.
[HarmonyPatch(typeof(Ideo), nameof(Ideo.MembersCanBuild))]
internal static class PoluxPipelineIdeoBuildPatch
{
    private static bool Prefix(Thing thing, ref bool __result)
    {
        BuildableDef def = thing.def.entityDefToBuild ?? thing.def;
        if (def != FertilizerPipeline.TerminalDef)
            return true;
        __result = true;
        return false;
    }
}

public static class FertilizerPipeline
{
    public static ThingDef PipeDef => DefDatabase<ThingDef>.GetNamed("PoluxKeeper_FertilizerPipe");
    public static ThingDef TerminalDef => DefDatabase<ThingDef>.GetNamed("PoluxKeeper_FertilizerOutput");

    public static bool IsNode(Thing thing)
    {
        BuildableDef def = thing.def.entityDefToBuild ?? thing.def;
        return def == PipeDef || def == TerminalDef || def == PoluxTerraformerUtility.BuildingDef;
    }

    public static Command OutputCommand(Building_PoluxRootEnricher source) => new Command_Action
    {
        defaultLabel = "PoluxKeeper_PipelineBuildOutput".Translate(),
        defaultDesc = "PoluxKeeper_PipelineBuildOutputDesc".Translate(),
        icon = TerminalDef.uiIcon,
        alsoClickIfOtherInGroupClicked = false,
        action = () => Find.DesignatorManager.Select(new Designator_PoluxFertilizerOutput(
            PoluxTerraformerUtility.SelectedTerraformers(source)))
    };

    public static Command ConnectCommand(Building_PoluxRootEnricher source) => new Command_Action
    {
        defaultLabel = "PoluxKeeper_PipelineConnect".Translate(),
        defaultDesc = "PoluxKeeper_PipelineConnectDesc".Translate(),
        icon = PipeDef.uiIcon,
        alsoClickIfOtherInGroupClicked = false,
        action = () =>
        {
            var pipeline = source.Map?.GetComponent<MapComponent_FertilizerPipeline>();
            if (pipeline == null)
                return;

            List<Building_PoluxRootEnricher> sources =
                PoluxTerraformerUtility.SelectedTerraformers(source);
            bool failed = false;
            for (int i = 0; i < sources.Count; i++)
            {
                Building_PoluxRootEnricher terraformer = sources[i];
                if (pipeline.HasOutput(terraformer))
                    continue;
                if (!pipeline.TryConnectToNearest(terraformer))
                    failed = true;
            }
            if (failed)
                Messages.Message("PoluxKeeper_PipelineNoRoute".Translate(),
                    MessageTypeDefOf.RejectInput, historical: false);
        }
    };
}

// Two topology caches: completed buildings for transport, and buildings plus
// blueprints/frames for planning and suppressing duplicate output commands.
// Vanilla's lister revision counters let us detect construction/cancellation
// without patching spawning or polling the map every tick.
public sealed class MapComponent_FertilizerPipeline : MapComponent
{
    private int buildingRevision;
    private int blueprintRevision;
    private int frameRevision;
    private bool dirty = true;
    private HashSet<int> plannedNodes = new();
    private Dictionary<int, int> plannedComponents = new();
    private HashSet<int> componentsWithOutput = new();
    private Dictionary<int, int> builtComponents = new();
    private readonly Dictionary<int, List<Building_FertilizerOutput>> outputs = new();

    public MapComponent_FertilizerPipeline(Map map) : base(map) { }

    public void Invalidate() => dirty = true;

    private int Index(IntVec3 cell) => cell.x + cell.z * map.Size.x;
    private IntVec3 Cell(int index) => new(index % map.Size.x, 0, index / map.Size.x);

    private void EnsureNetworks()
    {
        int buildings = map.listerThings.StateHashOfGroup(ThingRequestGroup.BuildingArtificial);
        int blueprints = map.listerThings.StateHashOfGroup(ThingRequestGroup.Blueprint);
        int frames = map.listerThings.StateHashOfGroup(ThingRequestGroup.BuildingFrame);
        if (!dirty && buildings == buildingRevision && blueprints == blueprintRevision &&
            frames == frameRevision)
            return;
        dirty = false;
        buildingRevision = buildings;
        blueprintRevision = blueprints;
        frameRevision = frames;

        var builtNodes = new HashSet<int>();
        plannedNodes.Clear();
        var terminals = new List<Building_FertilizerOutput>();
        var plannedTerminals = new List<int>();
        AddDef(FertilizerPipeline.PipeDef);
        AddDef(FertilizerPipeline.TerminalDef);
        AddDef(PoluxTerraformerUtility.BuildingDef);
        builtComponents = FertilizerPipelineRules.Components(map.Size.x, map.Size.z, builtNodes);
        plannedComponents = FertilizerPipelineRules.Components(map.Size.x, map.Size.z, plannedNodes);
        outputs.Clear();
        componentsWithOutput.Clear();
        foreach (int cell in plannedTerminals)
            componentsWithOutput.Add(plannedComponents[cell]);
        // Stable ordering also makes multiple outlets deterministic after loading.
        terminals.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
        foreach (Building_FertilizerOutput terminal in terminals)
        {
            int component = builtComponents[Index(terminal.Position)];
            if (!outputs.TryGetValue(component, out var list))
                outputs.Add(component, list = new List<Building_FertilizerOutput>());
            list.Add(terminal);
        }

        void AddDef(ThingDef def)
        {
            if (def == null)
                return;
            AddThings(def, true);
            if (def.blueprintDef != null)
                AddThings(def.blueprintDef, false);
            if (def.frameDef != null)
                AddThings(def.frameDef, false);
        }

        void AddThings(ThingDef def, bool built)
        {
            List<Thing> things = map.listerThings.ThingsOfDef(def);
            foreach (Thing thing in things)
            {
                if (!thing.Spawned || thing.Faction != Faction.OfPlayer)
                    continue;
                int cell = Index(thing.Position);
                plannedNodes.Add(cell);
                if (built)
                    builtNodes.Add(cell);
                if ((thing.def.entityDefToBuild ?? thing.def) == FertilizerPipeline.TerminalDef)
                    plannedTerminals.Add(cell);
                if (thing is Building_FertilizerOutput terminal)
                    terminals.Add(terminal);
            }
        }
    }

    public bool HasOutput(Thing source, bool includePlans = true)
    {
        EnsureNetworks();
        int cell = Index(source.Position);
        return includePlans
            ? plannedComponents.TryGetValue(cell, out int planned) && componentsWithOutput.Contains(planned)
            : builtComponents.TryGetValue(cell, out int built) && outputs.ContainsKey(built);
    }

    public bool TryDeliver(Thing source, Thing packs)
    {
        EnsureNetworks();
        if (!builtComponents.TryGetValue(Index(source.Position), out int component) ||
            !outputs.TryGetValue(component, out var terminals))
            return false;
        for (int i = 0; i < terminals.Count; i++)
        {
            Building_FertilizerOutput terminal = terminals[i];
            if (terminal.Spawned && terminal.Faction == Faction.OfPlayer && terminal.TryOutput(packs))
                return true;
        }
        // Partial absorption is allowed; the caller ejects only what remains.
        return packs.Destroyed || packs.stackCount == 0;
    }

    public bool HasTerminalNetwork()
    {
        EnsureNetworks();
        return outputs.Count > 0;
    }

    public bool TryPlan(Building_PoluxRootEnricher source, IntVec3 destination) =>
        TryPlan(new List<Building_PoluxRootEnricher> { source }, destination);

    // Plans one shared terminal and a route from every selected terraformer
    // that still needs an output. All routes are found before anything is
    // placed, so one blocked terraformer cannot leave a half-built network.
    public bool TryPlan(IReadOnlyList<Building_PoluxRootEnricher> sources, IntVec3 destination)
    {
        if (sources == null || sources.Count == 0)
            return false;
        EnsureNetworks();
        if (!GenConstruct.CanPlaceBlueprintAt(FertilizerPipeline.TerminalDef, destination,
                Rot4.North, map, false).Accepted)
            return false;

        int end = Index(destination);
        var planned = new HashSet<int>(plannedNodes);
        var paths = new List<List<int>>();
        for (int i = 0; i < sources.Count; i++)
        {
            Building_PoluxRootEnricher source = sources[i];
            if (source == null || !source.Spawned || source.Map != map ||
                source.Faction != Faction.OfPlayer || HasOutput(source))
                continue;

            List<int> path = FindPath(source.Position, end, planned);
            if (path == null)
                return false;
            paths.Add(path);
            for (int j = 0; j < path.Count; j++)
            {
                if (path[j] != end)
                    planned.Add(path[j]);
            }
        }
        if (paths.Count == 0)
            return false;

        // Every new cell was validated during the synchronous searches above.
        // Only now create plans, so a failed route leaves nothing behind.
        GenConstruct.PlaceBlueprintForBuild(FertilizerPipeline.TerminalDef,
            destination, map, Rot4.North, Faction.OfPlayer, null);
        var placed = new HashSet<int>(plannedNodes);
        for (int i = 0; i < paths.Count; i++)
        {
            List<int> path = paths[i];
            for (int j = 0; j < path.Count; j++)
            {
                int index = path[j];
                if (index != end && placed.Add(index))
                    GenConstruct.PlaceBlueprintForBuild(FertilizerPipeline.PipeDef,
                        Cell(index), map, Rot4.North, Faction.OfPlayer, null);
            }
        }
        Invalidate();
        return true;
    }

    // Joins an unconnected terraformer to the nearest completed terminal that
    // already has a network. No second terminal is needed, so several
    // terraformers can share one grid without extra output buildings.
    public bool TryConnectToNearest(Building_PoluxRootEnricher source)
    {
        if (!source.Spawned || source.Map != map || source.Faction != Faction.OfPlayer ||
            HasOutput(source))
            return false;
        EnsureNetworks();
        List<IntVec3> candidates = outputs.Values.SelectMany(list => list)
            .Where(terminal => terminal.Spawned && terminal.Faction == Faction.OfPlayer)
            .Select(terminal => terminal.Position)
            .OrderBy(position => (position - source.Position).LengthHorizontalSquared)
            .ToList();
        for (int i = 0; i < candidates.Count; i++)
        {
            int end = Index(candidates[i]);
            List<int> path = FindPath(source.Position, end);
            if (path == null)
                continue;
            PlacePipes(path, end);
            return true;
        }
        return false;
    }

    private List<int> FindPath(IntVec3 start, int end) =>
        FindPath(start, end, plannedNodes);

    private List<int> FindPath(IntVec3 start, int end, HashSet<int> planned) =>
        FertilizerPipelineRules.Plan(map.Size.x, map.Size.z, Index(start), end, index =>
        {
            if (index == end)
                return 1;
            if (planned.Contains(index))
                return 1;
            IntVec3 cell = Cell(index);
            // Do not route through fog or impassable cells. Pipes can
            // coexist with floors, zones, conduits, and compatible buildings.
            if (cell.Fogged(map) || !cell.Walkable(map))
                return -1;
            return GenConstruct.CanPlaceBlueprintAt(FertilizerPipeline.PipeDef,
                cell, Rot4.North, map, false).Accepted ? 5 : -1;
        });

    private void PlacePipes(List<int> path, int end)
    {
        foreach (int index in path)
        {
            if (index != end && !plannedNodes.Contains(index))
                GenConstruct.PlaceBlueprintForBuild(FertilizerPipeline.PipeDef,
                    Cell(index), map, Rot4.North, Faction.OfPlayer, null);
        }
        Invalidate();
    }
}

// This designator is constructed only by the selected terraformer's action.
// canGenerateDefaultDesignator=false also prevents architect/build-copy access.
public sealed class Designator_PoluxFertilizerOutput : Designator_Build
{
    private readonly List<Building_PoluxRootEnricher> sources;

    public Designator_PoluxFertilizerOutput(IReadOnlyList<Building_PoluxRootEnricher> sources)
        : base(FertilizerPipeline.TerminalDef)
    {
        this.sources = new List<Building_PoluxRootEnricher>(sources);
    }

    private bool HasEligibleSource()
    {
        MapComponent_FertilizerPipeline pipeline = Map.GetComponent<MapComponent_FertilizerPipeline>();
        for (int i = 0; i < sources.Count; i++)
        {
            Building_PoluxRootEnricher source = sources[i];
            if (source != null && source.Spawned && source.Map == Map &&
                source.Faction == Faction.OfPlayer && !pipeline.HasOutput(source))
                return true;
        }
        return false;
    }

    public override AcceptanceReport CanDesignateCell(IntVec3 cell)
    {
        if (!HasEligibleSource())
            return "PoluxKeeper_PipelineAlreadyConnected".Translate();
        return base.CanDesignateCell(cell);
    }

    public override void DesignateSingleCell(IntVec3 cell)
    {
        if (!CanDesignateCell(cell).Accepted ||
            !Map.GetComponent<MapComponent_FertilizerPipeline>().TryPlan(sources, cell))
        {
            Messages.Message("PoluxKeeper_PipelineNoRoute".Translate(),
                MessageTypeDefOf.RejectInput, historical: false);
            return;
        }
        Find.DesignatorManager.Deselect();
    }
}

public class Building_FertilizerPipe : Building
{
    public override void SetFaction(Faction newFaction, Pawn recruiter = null)
    {
        base.SetFaction(newFaction, recruiter);
        Map?.GetComponent<MapComponent_FertilizerPipeline>()?.Invalidate();
    }
}

public sealed class Building_FertilizerOutput : Building_FertilizerPipe
{
    // Older builds could place output in the terminal's own cell, hiding packs
    // under the box. On load, move any such packs out to a neighbor.
    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        if (!respawningAfterLoad)
            return;
        List<Thing> stranded = Position.GetThingList(map)
            .Where(thing => thing.def == PoluxFertilizerSpread.FertilizerPackDef).ToList();
        for (int i = 0; i < stranded.Count; i++)
            TryOutput(stranded[i]);
    }

    private const int PartialStackLookahead = 16;

    // Never use the terminal's own cell: items would sit beneath the building
    // sprite, look as if they vanished, and be awkward to haul. Spiral outward
    // across the terminal's room (or up to the full radial pattern outdoors),
    // topping up partial stacks near the frontier and filling every open floor
    // or shelf slot until full.
    public bool TryOutput(Thing packs)
    {
        if (Map == null || packs == null || packs.Destroyed || packs.stackCount <= 0)
            return false;

        Room terminalRoom = Position.GetRoom(Map);
        bool indoorRoom = terminalRoom != null && !terminalRoom.TouchesMapEdge;

        float searchRadius;
        if (indoorRoom)
        {
            CellRect extents = terminalRoom.ExtentsClose;
            int dx = Mathf.Max(Mathf.Abs(Position.x - extents.minX), Mathf.Abs(extents.maxX - Position.x));
            int dz = Mathf.Max(Mathf.Abs(Position.z - extents.minZ), Mathf.Abs(extents.maxZ - Position.z));
            searchRadius = Mathf.Min(Mathf.Sqrt(dx * dx + dz * dz) + 1f, GenRadial.MaxRadialPatternRadius);
        }
        else
        {
            searchRadius = GenRadial.MaxRadialPatternRadius;
        }

        int cellCount = GenRadial.NumCellsInRadius(searchRadius);
        int stopIndex = cellCount;
        IntVec3 firstOpenCell = IntVec3.Invalid;

        for (int i = 1; i < stopIndex; i++)
        {
            IntVec3 cell = Position + GenRadial.RadialPattern[i];
            if (!cell.InBounds(Map) || !cell.Walkable(Map))
                continue;
            if (indoorRoom && cell.GetRoom(Map) != terminalRoom)
                continue;
            if (cell.GetDoor(Map) != null)
                continue;

            Building edifice = cell.GetEdifice(Map);
            if (edifice != null && edifice is not Building_Storage)
                continue;

            SlotGroup slotGroup = cell.GetSlotGroup(Map);
            if (slotGroup != null && !slotGroup.Settings.AllowedToAccept(packs))
                continue;

            List<Thing> things = cell.GetThingList(Map);
            int itemCount = 0;
            for (int j = 0; j < things.Count; j++)
            {
                Thing existing = things[j];
                if (existing.def.category != ThingCategory.Item)
                    continue;
                itemCount++;
                if (existing.def == packs.def &&
                    existing.stackCount < existing.def.stackLimit && existing.CanStackWith(packs))
                {
                    existing.TryAbsorbStack(packs, respectStackLimit: true);
                    if (packs.Destroyed || packs.stackCount == 0)
                        return true;
                }
            }

            if (!firstOpenCell.IsValid && itemCount < cell.GetMaxItemsAllowedInCell(Map))
            {
                firstOpenCell = cell;
                int lookaheadStop = i + PartialStackLookahead;
                if (lookaheadStop < stopIndex)
                    stopIndex = lookaheadStop;
            }
        }

        if (firstOpenCell.IsValid &&
            GenPlace.TryPlaceThing(packs, firstOpenCell, Map, ThingPlaceMode.Direct))
            return true;

        return false;
    }

    public override string GetInspectString()
    {
        string text = base.GetInspectString();
        return (string.IsNullOrEmpty(text) ? "" : text + "\n") +
            "PoluxKeeper_PipelineOutputInspect".Translate();
    }
}

// Use vanilla's conduit atlas, but link only to this network's buildings/plans.
// No global link flags are consumed, so unrelated mod pipes cannot visually join.
public sealed class Graphic_FertilizerPipe : Graphic_Linked
{
    public override void Init(GraphicRequest req)
    {
        data = req.graphicData;
        subGraphic = GraphicDatabase.Get<Graphic_Single>(req.path, req.shader,
            req.drawSize, req.color, req.colorTwo, req.graphicData);
    }

    public override Graphic GetColoredVersion(Shader shader, Color color, Color colorTwo) =>
        GraphicDatabase.Get<Graphic_FertilizerPipe>(subGraphic.path, shader,
            subGraphic.drawSize, color, colorTwo, data);

    public override bool ShouldLinkWith(IntVec3 cell, Thing parent)
    {
        if (!parent.Spawned || !cell.InBounds(parent.Map))
            return false;
        List<Thing> things = cell.GetThingList(parent.Map);
        for (int i = 0; i < things.Count; i++)
            if (FertilizerPipeline.IsNode(things[i]))
                return true;
        return false;
    }
}
