using System.Collections.Generic;
using RimWorld;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public enum PoluxWasteStatus
{
    Off,
    Unavailable,
    NoPump,
    Failed,
    Delivering,
    Blocked,
    WaitingForCleanup,
    WaitingForOverlap,
    WaitingForCell,
    WaitingForPack,
    Ready
}

// Shared definitions and pure checks for the opt-in single-wastepack cycle.
// Everything here leans on the installed game's own pollution and dissolution
// components; there is no synthetic pollution anywhere in this feature.
public static class PoluxWasteUtility
{
    public const string TreeDefName = "Plant_TreePolux";
    public const string WastepackDefName = "Wastepack";
    public const string DeliveryJobDefName = "PoluxKeeper_DeliverWastepackJob";

    private static ThingDef treeDef;
    private static ThingDef wastepackDef;
    private static JobDef deliveryJobDef;
    private static CompProperties_DissolutionEffectPollution wastepackPollutionProps;
    private static bool wastepackPollutionPropsCached;
    private static bool featureAvailableChecked;
    private static bool featureAvailable;
    private const int ArtificialBuildingCacheTicks = 60;
    private const int MaxArtificialBuildingCacheEntries = 512;

    private struct ArtificialBuildingCacheEntry
    {
        public int mapId;
        public IntVec3 position;
        public float radius;
        public int tick;
        public bool blocked;
    }

    private static readonly Dictionary<ThingDef, CompProperties_PollutionPump> pumpProps =
        new Dictionary<ThingDef, CompProperties_PollutionPump>();
    private static readonly Dictionary<int, ArtificialBuildingCacheEntry> artificialBuildingCache =
        new Dictionary<int, ArtificialBuildingCacheEntry>();
    private static int lastArtificialBuildingCacheTick = -1;

    public static ThingDef TreeDef =>
        treeDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(TreeDefName);

    public static ThingDef WastepackDef =>
        wastepackDef ??= DefDatabase<ThingDef>.GetNamedSilentFail(WastepackDefName);

    public static JobDef DeliveryJobDef =>
        deliveryJobDef ??= DefDatabase<JobDef>.GetNamedSilentFail(DeliveryJobDefName);

    public static CompProperties_DissolutionEffectPollution WastepackPollutionProps
    {
        get
        {
            if (!wastepackPollutionPropsCached)
            {
                ThingDef def = WastepackDef;
                if (def == null)
                    return null;
                wastepackPollutionProps =
                    def.GetCompProperties<CompProperties_DissolutionEffectPollution>();
                wastepackPollutionPropsCached = true;
            }
            return wastepackPollutionProps;
        }
    }

    public static int CellsPerDissolution =>
        WastepackPollutionProps?.cellsToPollutePerDissolution ?? 0;

    public static CompProperties_PollutionPump PumpProps(Plant tree)
    {
        ThingDef def = tree?.def;
        if (def == null)
            return null;
        if (!pumpProps.TryGetValue(def, out CompProperties_PollutionPump props))
        {
            props = def.GetCompProperties<CompProperties_PollutionPump>();
            pumpProps[def] = props;
        }
        return props;
    }

    public static PoluxWasteCoordinator CoordinatorFor(Map map)
    {
        return map?.GetComponent<PoluxTreeMapComponent>()?.Waste;
    }

    // Biotech owns the pollution grid, the wastepack def, and the dissolution
    // components. If any of them is missing, the feature is simply hidden.
    public static bool FeatureAvailable(Map map)
    {
        if (map == null || map.pollutionGrid == null)
            return false;
        if (!ModsConfig.BiotechActive)
            return false;

        ThingDef pack = WastepackDef;
        if (pack == null || DeliveryJobDef == null)
            return false;

        if (!featureAvailableChecked)
        {
            featureAvailable =
                pack.GetCompProperties<CompProperties_Dissolution>() != null &&
                pack.GetCompProperties<CompProperties_DissolutionEffectPollution>() != null;
            featureAvailableChecked = true;
        }
        return featureAvailable;
    }

    // This mirrors CompPollutionPump.GetCellToUnpollute: it walks the pump's
    // radial pattern and asks whether any in-bounds cell is still polluted.
    // The rounded wastepack estimate in PoluxTreeMapComponent is not used.
    public static bool IsFootprintClean(Map map, Plant tree, CompProperties_PollutionPump props)
    {
        if (map == null || tree == null || props == null || props.radius <= 0f ||
            map.pollutionGrid == null)
            return false;

        return PollutedCellsInRadius(map, tree, props) == 0;
    }

    public static int PollutedCellsInRadius(
        Map map, Plant tree, CompProperties_PollutionPump props)
    {
        if (map?.pollutionGrid == null || tree == null || props == null || props.radius <= 0f)
            return 0;

        int count = GenRadial.NumCellsInRadius(props.radius);
        IntVec3 origin = tree.Position;
        int polluted = 0;
        for (int i = 0; i < count; i++)
        {
            IntVec3 cell = origin + GenRadial.RadialPattern[i];
            if (cell.InBounds(map) && map.pollutionGrid.IsPolluted(cell))
                polluted++;
        }
        return polluted;
    }

    // The farthest cell from the tree that may hold the dissolution root while
    // keeping the pack's growth inside the pump radius. Vanilla Polux trees
    // allow 2.9 tiles, but only the eight adjacent cells were used before.
    public static float MaxDropDistance(CompProperties_PollutionPump pumpProps)
    {
        int cells = CellsPerDissolution;
        if (pumpProps == null || cells <= 0)
            return 0f;
        return pumpProps.radius - (cells - 1);
    }

    // CompPollutionPump.Active is false while the footprint is clean, so it
    // cannot be used as the readiness predicate. These are the rest of its
    // activation rules, including the same artificial-building query the comp
    // uses. The pump does not require the tree to be mature.
    public static bool IsOperational(Map map, Plant tree, CompProperties_PollutionPump props)
    {
        if (map == null || tree == null || props == null)
            return false;
        if (!tree.Spawned || tree.Destroyed || tree.Map != map)
            return false;
        if (tree.Dying || tree.IsBurning())
            return false;
        if (props.radius <= 0f)
            return false;

        CompPowerTrader power = tree.GetComp<CompPowerTrader>();
        if (power != null && !power.PowerOn)
            return false;

        if (props.disabledByArtificialBuildings &&
            IsBlockedByArtificialBuildings(map, tree, props.radius))
            return false;

        return true;
    }

    private static bool IsBlockedByArtificialBuildings(Map map, Plant tree, float radius)
    {
        TickManager tickManager = Find.TickManager;
        if (tickManager == null)
        {
            return map.listerArtificialBuildingsForMeditation
                .GetForCell(tree.Position, radius).Count > 0;
        }

        int now = tickManager.TicksGame;
        if (now < lastArtificialBuildingCacheTick ||
            artificialBuildingCache.Count > MaxArtificialBuildingCacheEntries)
        {
            artificialBuildingCache.Clear();
        }
        lastArtificialBuildingCacheTick = now;

        int id = tree.thingIDNumber;
        if (artificialBuildingCache.TryGetValue(id, out ArtificialBuildingCacheEntry cached) &&
            cached.mapId == map.uniqueID &&
            cached.position == tree.Position &&
            cached.radius == radius &&
            now >= cached.tick &&
            now - cached.tick < ArtificialBuildingCacheTicks)
        {
            return cached.blocked;
        }

        bool blocked = map.listerArtificialBuildingsForMeditation
            .GetForCell(tree.Position, radius).Count > 0;
        artificialBuildingCache[id] = new ArtificialBuildingCacheEntry
        {
            mapId = map.uniqueID,
            position = tree.Position,
            radius = radius,
            tick = now,
            blocked = blocked
        };
        return blocked;
    }

    // A single pack dissolves into cellsToPollutePerDissolution cells. Every
    // new cell is adjacent to an already polluted cell, so no polluted cell
    // can be farther than (root distance + cells - 1) from the tree. If that
    // bound is inside the pump radius, the release cannot escape the cleaning
    // footprint. We also require the root itself to be pollutable; otherwise
    // GrowPollutionAt releases nothing and the cycle would loop.
    public static bool PollutionWillStayInFootprint(
        Map map, Plant tree, CompProperties_PollutionPump pumpProps, IntVec3 root)
    {
        CompProperties_DissolutionEffectPollution pollution = WastepackPollutionProps;
        if (map == null || tree == null || pumpProps == null || pollution == null)
            return false;

        int cells = pollution.cellsToPollutePerDissolution;
        if (cells <= 0 || !root.InBounds(map) || !root.CanPollute(map))
            return false;

        float maxDistance = root.DistanceTo(tree.Position) + (cells - 1);
        return maxDistance <= pumpProps.radius;
    }

    // GrowPollutionAt first floods the polluted region connected to the root
    // before it adds new cells. With an unpolluted root and unpolluted cardinal
    // neighbours, that flood cannot reach older pollution, so the per-pack
    // distance bound above still contains the release even when the rest of the
    // footprint is dirty. This is what lets a tree be topped up without waiting
    // for a completely clean footprint.
    public static bool HasCleanDissolutionPocket(
        Map map, Plant tree, CompProperties_PollutionPump pumpProps, IntVec3 root)
    {
        if (!PollutionWillStayInFootprint(map, tree, pumpProps, root))
            return false;

        for (int i = 0; i < GenAdj.CardinalDirections.Length; i++)
        {
            IntVec3 neighbour = root + GenAdj.CardinalDirections[i];
            if (neighbour.InBounds(map) && neighbour.IsPolluted(map))
                return false;
        }
        return true;
    }

    public static bool IsCellClearForDrop(Map map, IntVec3 cell)
    {
        if (map == null || !cell.InBounds(map) || cell.Fogged(map))
            return false;
        if (!cell.Standable(map))
            return false;
        if (cell.GetFirstItem(map) != null)
            return false;
        if (cell.GetFirstBuilding(map) != null)
            return false;
        if (cell.GetFirstThing<Fire>(map) != null)
            return false;
        if (cell.GetFirstThing<Blueprint>(map) != null)
            return false;
        if (cell.GetFirstThing<Frame>(map) != null)
            return false;
        // Player stockpiles and shelves are deliberately skipped so vanilla
        // hauling cannot start a refill loop during the drop-to-rupture window.
        if (cell.GetSlotGroup(map) != null)
            return false;
        return true;
    }

    public static string StatusKey(PoluxWasteStatus status)
    {
        switch (status)
        {
            case PoluxWasteStatus.Off: return "PoluxKeeper_WasteStatus_Off";
            case PoluxWasteStatus.Unavailable: return "PoluxKeeper_WasteStatus_Unavailable";
            case PoluxWasteStatus.NoPump: return "PoluxKeeper_WasteStatus_NoPump";
            case PoluxWasteStatus.Failed: return "PoluxKeeper_WasteStatus_Failed";
            case PoluxWasteStatus.Delivering: return "PoluxKeeper_WasteStatus_Delivering";
            case PoluxWasteStatus.Blocked: return "PoluxKeeper_WasteStatus_Blocked";
            case PoluxWasteStatus.WaitingForCleanup: return "PoluxKeeper_WasteStatus_WaitingForCleanup";
            case PoluxWasteStatus.WaitingForOverlap: return "PoluxKeeper_WasteStatus_WaitingForOverlap";
            case PoluxWasteStatus.WaitingForCell: return "PoluxKeeper_WasteStatus_WaitingForCell";
            case PoluxWasteStatus.WaitingForPack: return "PoluxKeeper_WasteStatus_WaitingForPack";
            default: return "PoluxKeeper_WasteStatus_Ready";
        }
    }
}
