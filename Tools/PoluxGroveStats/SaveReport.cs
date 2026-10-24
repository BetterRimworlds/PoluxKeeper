/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

using System.Xml.Linq;

namespace BetterRimworlds.PoluxGroveStats;

public sealed record PoluxTree(int X, int Z, double Growth, int SpawnedTick, int Pumps);

public sealed class AdjacentPollution
{
    public int Tile;
    public string Direction = "";
    public double Heading;
    public double Latitude;
    public double Longitude;
    public double CurrentPercent;
    public double WorldgenPercent = -1;
}

public sealed class MapStats
{
    public int MapIndex;
    public int UniqueId;
    public int SizeX;
    public int SizeZ;
    public int GenerationTick;
    public string Parent = "";
    public int Tile = -1;
    public string Biome = "";

    public int PollutedCells;
    public double PollutionAtGen = -1;

    public double WorldTilePercent = -1;
    public double WorldgenPercent = -1;
    public int WorldTileRank = -1;
    public int WorldPollutedTiles = -1;

    public int AdjacentTiles;
    public readonly List<AdjacentPollution> Adjacent = new();

    public readonly List<PoluxTree> Trees = new();

    public int ReachableCells;
    public int UnreachableCells;

    public int Wastepacks;
    public int WastepackStacks;
    public int Atomizers;
    public int PollutionPumps;

    public int TotalCells => SizeX * SizeZ;
    public double GroundPercent => TotalCells > 0 ? 100.0 * PollutedCells / TotalCells : 0.0;
    public double AtGenPercent => TotalCells > 0 && PollutionAtGen >= 0 ? 100.0 * PollutionAtGen / TotalCells : -1.0;
    public int NetRemoved => PollutionAtGen >= 0 ? (int)Math.Round(PollutionAtGen) - PollutedCells : 0;

    public int TreeCount => Trees.Count;
    public int MatureTrees => Trees.Count(t => t.Growth >= 0.99);
    public int GrowingTrees => TreeCount - MatureTrees;
    public int PumpedTrees => Trees.Count(t => t.Pumps > 0);
    public int CellsCleaned => Trees.Sum(t => t.Pumps);
    public int MaxTreePumps => Trees.Count == 0 ? 0 : Trees.Max(t => t.Pumps);

    public int ParkedPackCells => Wastepacks * 6;

    public double TheoreticalCellsPerDay => MatureTrees * TicksPerPumpRate;
    public double HistoricalCellsPerDay => GroveAgeDays > 0 ? CellsCleaned / GroveAgeDays : 0;

    public double GroveAgeDays
    {
        get
        {
            int oldest = Trees.Where(t => t.SpawnedTick > 0).Select(t => t.SpawnedTick).DefaultIfEmpty(0).Min();
            return oldest > 0 ? (NowAbsTick - oldest) / 60000.0 : MapAgeDays;
        }
    }

    public int ReachPercent => PollutedCells > 0 ? (int)Math.Round(100.0 * ReachableCells / PollutedCells) : 0;

    public double MapAgeDays => (NowAbsTick - GenerationTick) / 60000.0;

    public static double TicksPerPumpRate => 60000.0 / 25000.0 * 1.0; // 1 cell / 25,000 ticks => 2.4/day

    public int NowAbsTick;

    public double EtaReachableDays => TheoreticalCellsPerDay > 0 ? ReachableCells / TheoreticalCellsPerDay : -1;
}

public sealed class SaveStats
{
    public string Path;
    public string GameVersion = "";
    public int StartingYear = 5500;
    public int NowAbsTick;
    public string DateString = "";

    public int WorldTileCount;
    public int WorldPollutedTiles;
    public double WorldPollutionUnits;
    public float WorldPollutionSetting = float.NaN;
    public bool WorldgenKnown;
    public double WorldgenPollutionUnits;
    public int WorldgenPollutedTiles;
    public int WorldTilesCleared;
    public int WorldTilesAppeared;
    public int WorldTilesIncreased;
    public int WorldTilesDecreased;
    public double WorldPollutionGained;
    public double WorldPollutionLost;

    public readonly List<MapStats> Maps = new();
    public readonly List<string> Warnings = new();
}

public static class SaveParser
{
    public static SaveStats Load(string path, double radius)
    {
        var stats = new SaveStats { Path = path };
        XDocument doc = XDocument.Load(path, LoadOptions.None);
        XElement root = doc.Root ?? throw new InvalidDataException("not a savegame");

        XElement tickManager = root.Descendants("tickManager").FirstOrDefault();
        int ticksGame = ReadInt(tickManager, "ticksGame");
        int startAbs = ReadInt(tickManager, "gameStartAbsTick");
        stats.StartingYear = ReadInt(tickManager, "startingYear", 5500);
        stats.NowAbsTick = ticksGame + startAbs;
        stats.DateString = FormatDate(stats.NowAbsTick, stats.StartingYear);

        XElement meta = root.Element("meta") ?? root.Descendants("meta").FirstOrDefault();
        stats.GameVersion = meta?.Element("gameVersion")?.Value?.Trim() ?? "";

        XElement world = root.Descendants("world").FirstOrDefault();
        XElement worldInfo = world?.Element("info");
        XElement surface = root.Descendants("li").FirstOrDefault(li =>
            (string)li.Attribute("Class") == "SurfaceLayer" &&
            string.Equals(li.Element("isRootSurface")?.Value?.Trim(), "True", StringComparison.OrdinalIgnoreCase));
        surface ??= root.Descendants("li").FirstOrDefault(li => (string)li.Attribute("Class") == "SurfaceLayer");

        // ---- world tile pollution ------------------------------------------
        UShortGrid worldPollution = null;
        var tilePollution = surface?.Element("tilePollutionDeflate")
            ?? root.Descendants("tilePollutionDeflate").FirstOrDefault();
        if (tilePollution != null)
        {
            byte[] raw = Compressed.Inflate(tilePollution.Value);
            worldPollution = new UShortGrid(raw, 0, 0);
            stats.WorldTileCount = worldPollution.Length;

            double sum = 0;
            int polluted = 0;
            for (int i = 0; i < worldPollution.Length; i++)
            {
                ushort v = worldPollution[i];
                if (v > 0) polluted++;
                sum += v / 65535.0;
            }

            stats.WorldPollutionUnits = sum;
            stats.WorldPollutedTiles = polluted;
        }

        // world object id -> tile
        var worldObjectTiles = new Dictionary<string, int>();
        foreach (var li in root.Descendants("li"))
        {
            XElement id = li.Element("ID");
            XElement tile = li.Element("tile");
            if (id != null && tile != null)
                worldObjectTiles[id.Value.Trim()] = ParseTile(tile.Value);
        }

        // biome lookup from recorded surroundings
        var tileBiomes = CollectTileBiomes(root);

        // ---- maps ----------------------------------------------------------
        XElement maps = root.Descendants("maps").FirstOrDefault();
        int index = 0;
        foreach (var mapElement in maps?.Elements("li") ?? Enumerable.Empty<XElement>())
        {
            index++;
            MapStats map = new MapStats
            {
                MapIndex = index,
                UniqueId = ParseInt(mapElement.Element("uniqueID")?.Value),
                GenerationTick = ParseInt(mapElement.Element("generationTick")?.Value),
                NowAbsTick = stats.NowAbsTick,
            };

            XElement mapInfo = mapElement.Element("mapInfo");
            XElement size = mapInfo?.Element("size");
            (map.SizeX, map.SizeZ) = ParseSize(size?.Value);
            if (map.SizeX == 0) { map.SizeX = 250; map.SizeZ = 250; }

            XElement parent = mapInfo?.Element("parent");
            if (parent != null)
            {
                map.Parent = parent.Value.Trim();
                string id = TrailingNumber(map.Parent);
                if (id != null && worldObjectTiles.TryGetValue(id, out int tileId))
                    map.Tile = tileId;
            }

            if (map.Tile >= 0 && tileBiomes.TryGetValue(map.Tile, out string biome))
                map.Biome = biome;

            // pollution grid
            XElement grid = mapElement.Element("pollutionGrid")?.Element("grid");
            int gridX = ReadInt(grid, "mapSizeX", map.SizeX);
            int gridZ = ReadInt(grid, "mapSizeZ", map.SizeZ);
            XElement arr = grid?.Element("arrDeflate");
            if (arr != null)
            {
                var bits = new BitGrid(Compressed.Inflate(arr.Value), gridX, gridZ);
                map.PollutedCells = ReadInt(grid, "trueCount", bits.CountSet());
                AnalyzeTrees(mapElement, map, bits, radius);
            }
            else
            {
                map.PollutedCells = 0;
            }

            // pollution at generation
            var pollutionInfo = mapElement.Descendants("li")
                .FirstOrDefault(li => (string)li.Attribute("Class") == "PollutionInfo");
            if (pollutionInfo != null)
                map.PollutionAtGen = ParseDouble(pollutionInfo.Element("pollutionAtGen")?.Value);

            if (map.Tile >= 0 && worldPollution != null && map.Tile < worldPollution.Length)
                map.WorldTilePercent = 100.0 * worldPollution[map.Tile] / 65535.0;
            map.WorldPollutedTiles = stats.WorldPollutedTiles;

            stats.Maps.Add(map);
        }

        // world-tile rank (among polluted tiles)
        if (worldPollution != null)
        {
            int[] order = Enumerable.Range(0, worldPollution.Length)
                .Where(i => worldPollution[i] > 0)
                .OrderByDescending(i => worldPollution[i])
                .ToArray();
            var rankOf = new Dictionary<int, int>();
            for (int i = 0; i < order.Length; i++)
                rankOf[order[i]] = i + 1;
            foreach (var map in stats.Maps)
                if (map.Tile >= 0 && rankOf.TryGetValue(map.Tile, out int rank))
                    map.WorldTileRank = rank;
        }

        AttachAdjacent(stats, worldPollution, surface, worldInfo);

        // optional light checks
        foreach (var map in stats.Maps)
        {
            if (map.PollutedCells > 0 && map.Trees.Count > 0 && map.ReachableCells == 0)
                stats.Warnings.Add($"map {map.MapIndex}: no tree can reach any of the {map.PollutedCells:N0} polluted cells.");
            if (map.Wastepacks > 0)
                stats.Warnings.Add($"map {map.MapIndex}: {map.Wastepacks:N0} wastepacks still parked (~{map.ParkedPackCells:N0} cells of pollution in transit).");
        }

        return stats;
    }

    private static void AttachAdjacent(SaveStats stats, UShortGrid worldPollution, XElement surface, XElement worldInfo)
    {
        if (worldPollution == null || surface == null)
            return;

        int subdivisions = ReadInt(surface, "subdivisions", 10);
        float radius = ReadFloat(surface, "radius", 100f);
        float viewAngle = ReadFloat(surface, "viewAngle", 180f);
        Vec3 viewCenter = ParseVec3(surface.Element("viewCenter")?.Value, new Vec3(0f, 0f, -1f));

        PlanetTiles planet;
        try
        {
            planet = PlanetTiles.Build(subdivisions, radius, viewCenter, viewAngle);
        }
        catch (Exception ex)
        {
            stats.Warnings.Add("could not rebuild the planet mesh (" + ex.Message + ").");
            return;
        }

        if (planet.Count != worldPollution.Length)
        {
            stats.Warnings.Add(
                $"could not list neighboring tiles: the rebuilt planet has {planet.Count:N0} tiles and the save has {worldPollution.Length:N0}.");
            return;
        }

        string seed = worldInfo?.Element("seedString")?.Value?.Trim() ?? "";
        float setting = float.NaN;
        if (float.TryParse(worldInfo?.Element("pollution")?.Value,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float parsed))
            setting = parsed;
        stats.WorldPollutionSetting = setting;

        ushort[] current = worldPollution.Copy();
        ushort[] worldgen = null;
        if (!float.IsNaN(setting))
        {
            worldgen = WorldgenPollution.TryQuantized(planet, setting, seed, current, out string failure);
            if (worldgen == null)
                stats.Warnings.Add("neighbor pollution is the current value; world-generation levels could not be reconstructed (" + failure + ").");
            else
                RecordWorldgen(stats, current, worldgen);
        }

        var neighbors = new List<int>();
        foreach (MapStats map in stats.Maps)
        {
            if (map.Tile < 0 || map.Tile >= planet.Count)
                continue;

            if (worldgen != null)
                map.WorldgenPercent = 100.0 * worldgen[map.Tile] / 65535.0;

            planet.CopyNeighbors(map.Tile, neighbors);
            var unique = new List<int>();
            foreach (int tile in neighbors)
                if (tile != map.Tile && !unique.Contains(tile))
                    unique.Add(tile);
            map.AdjacentTiles = unique.Count;

            foreach (int tile in unique)
            {
                if (worldPollution[tile] == 0)
                    continue;

                (double longitude, double latitude) = LonLat(planet, tile);
                double heading = Heading(planet, map.Tile, tile);
                map.Adjacent.Add(new AdjacentPollution
                {
                    Tile = tile,
                    Direction = Compass(heading),
                    Heading = heading,
                    Latitude = latitude,
                    Longitude = longitude,
                    CurrentPercent = 100.0 * worldPollution[tile] / 65535.0,
                    WorldgenPercent = worldgen == null ? -1 : 100.0 * worldgen[tile] / 65535.0,
                });
            }

            map.Adjacent.Sort((a, b) =>
            {
                int cmp = a.Heading.CompareTo(b.Heading);
                return cmp != 0 ? cmp : a.Tile.CompareTo(b.Tile);
            });
        }
    }

    // One tile-unit is one tile at 100%. Cleared tiles are also counted in the decrease.
    private static void RecordWorldgen(SaveStats stats, ushort[] current, ushort[] worldgen)
    {
        double genSum = 0;
        int genTiles = 0;
        int cleared = 0, appeared = 0, increased = 0, decreased = 0;
        double gained = 0, lost = 0;
        for (int i = 0; i < current.Length; i++)
        {
            ushort generated = worldgen[i];
            ushort now = current[i];
            genSum += generated / 65535.0;
            if (generated > 0) genTiles++;
            if (generated > 0 && now == 0) cleared++;
            if (generated == 0 && now > 0) appeared++;
            if (now > generated)
            {
                increased++;
                gained += (now - generated) / 65535.0;
            }
            else if (now < generated)
            {
                decreased++;
                lost += (generated - now) / 65535.0;
            }
        }

        stats.WorldgenKnown = true;
        stats.WorldgenPollutionUnits = genSum;
        stats.WorldgenPollutedTiles = genTiles;
        stats.WorldTilesCleared = cleared;
        stats.WorldTilesAppeared = appeared;
        stats.WorldTilesIncreased = increased;
        stats.WorldTilesDecreased = decreased;
        stats.WorldPollutionGained = gained;
        stats.WorldPollutionLost = lost;
    }

    private static (double longitude, double latitude) LonLat(PlanetTiles planet, int tile)
    {
        Vec3 center = planet.Centers[tile];
        double longitude = MathF.Atan2(center.X, -center.Z) * 57.29578f;
        float y = center.Y / planet.Radius;
        if (y < -1f) y = -1f;
        if (y > 1f) y = 1f;
        double latitude = MathF.Asin(y) * 57.29578f;
        return (longitude, latitude);
    }

    private static double Heading(PlanetTiles planet, int from, int to)
    {
        (double lon1, double lat1) = LonLat(planet, from);
        (double lon2, double lat2) = LonLat(planet, to);
        double lat1r = lat1 * Math.PI / 180.0;
        double lat2r = lat2 * Math.PI / 180.0;
        double dLon = (lon2 - lon1) * Math.PI / 180.0;
        double y = Math.Sin(dLon) * Math.Cos(lat2r);
        double x = Math.Cos(lat1r) * Math.Sin(lat2r) - Math.Sin(lat1r) * Math.Cos(lat2r) * Math.Cos(dLon);
        double degrees = Math.Atan2(y, x) * 180.0 / Math.PI;
        if (degrees < 0) degrees += 360.0;
        return degrees;
    }

    private static string Compass(double heading)
    {
        if (heading >= 337.5 || heading < 22.5) return "N";
        if (heading < 67.5) return "NE";
        if (heading < 112.5) return "E";
        if (heading < 157.5) return "SE";
        if (heading < 202.5) return "S";
        if (heading < 247.5) return "SW";
        if (heading < 292.5) return "W";
        return "NW";
    }

    private static void AnalyzeTrees(XElement mapElement, MapStats map, BitGrid bits, double radius)
    {
        XElement things = mapElement.Element("things");
        if (things == null)
            return;

        foreach (var thing in things.Elements("thing"))
        {
            string def = thing.Element("def")?.Value?.Trim();
            string posRaw = thing.Element("pos")?.Value;
            (int x, int z) = ParsePos(posRaw);

            switch (def)
            {
                case "Plant_TreePolux":
                    if (x < 0) break;
                    map.Trees.Add(new PoluxTree(
                        x, z,
                        ParseDouble(thing.Element("growth")?.Value),
                        ParseInt(thing.Element("spawnedTick")?.Value),
                        ParseInt(thing.Element("currentIntervalPumps")?.Value)));
                    break;
                case "Wastepack":
                    map.Wastepacks += Math.Max(1, ParseInt(thing.Element("stackCount")?.Value));
                    map.WastepackStacks++;
                    break;
                case "WastepackAtomizer":
                    map.Atomizers++;
                    break;
                case "PollutionPump":
                    map.PollutionPumps++;
                    break;
            }
        }

        // which polluted cells sit inside some tree's reach?
        var covered = new bool[bits.CellCount];
        int r = (int)Math.Ceiling(radius);
        double r2 = radius * radius;
        foreach (var tree in map.Trees)
        {
            for (int dz = -r; dz <= r; dz++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dz * dz > r2) continue;
                    int x = tree.X + dx;
                    int z = tree.Z + dz;
                    if (x < 0 || z < 0 || x >= bits.SizeX || z >= bits.SizeZ) continue;
                    covered[z * bits.SizeX + x] = true;
                }
            }
        }

        for (int z = 0; z < bits.SizeZ; z++)
        {
            for (int x = 0; x < bits.SizeX; x++)
            {
                if (!bits.IsSet(x, z)) continue;
                if (covered[z * bits.SizeX + x]) map.ReachableCells++;
                else map.UnreachableCells++;
            }
        }
    }

    private static Dictionary<int, string> CollectTileBiomes(XElement root)
    {
        var result = new Dictionary<int, string>();
        foreach (var surroundings in root.Descendants("surroundings"))
        {
            XElement tile = surroundings.Element("tile");
            XElement biome = surroundings.Element("biome");
            if (tile != null && biome != null)
                result[ParseTile(tile.Value)] = biome.Value.Trim();
        }
        return result;
    }

    public static string FormatDate(int absTick, int startingYear)
    {
        int year = startingYear + absTick / 3_600_000;
        int dayOfYear = (absTick % 3_600_000) / 60_000;
        int quadrum = dayOfYear / 15;
        int day = dayOfYear % 15 + 1;
        string[] quadrumNames = { "Aprimay", "Jugust", "Septober", "Decembary" };
        return $"{Ordinal(day)} of {quadrumNames[quadrum]}, {year}";
    }

    private static string Ordinal(int n)
    {
        int mod100 = n % 100;
        if (mod100 is >= 11 and <= 13) return n + "th";
        return (n % 10) switch { 1 => n + "st", 2 => n + "nd", 3 => n + "rd", _ => n + "th" };
    }

    private static (int, int) ParseSize(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (0, 0);
        string inner = raw.Trim().Trim('(', ')');
        string[] parts = inner.Split(',');
        if (parts.Length >= 3 && int.TryParse(parts[0], out int x) && int.TryParse(parts[2], out int z))
            return (x, z);
        return (0, 0);
    }

    private static (int, int) ParsePos(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (-1, -1);
        string inner = raw.Trim().Trim('(', ')');
        string[] parts = inner.Split(',');
        if (parts.Length >= 3 && int.TryParse(parts[0], out int x) && int.TryParse(parts[2], out int z))
            return (x, z);
        return (-1, -1);
    }

    private static int ParseTile(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return -1;
        int comma = raw.IndexOf(',');
        string head = comma >= 0 ? raw[..comma] : raw;
        return int.TryParse(head.Trim(), out int tile) ? tile : -1;
    }

    private static string TrailingNumber(string value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        int i = value.Length;
        while (i > 0 && char.IsDigit(value[i - 1])) i--;
        return i < value.Length ? value[i..] : null;
    }

    private static int ReadInt(XElement element, string name, int fallback = 0)
        => element == null ? fallback : ParseInt(element.Element(name)?.Value, fallback);

    private static float ReadFloat(XElement element, string name, float fallback)
    {
        if (element == null) return fallback;
        return float.TryParse(element.Element(name)?.Value,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out float value) ? value : fallback;
    }

    private static Vec3 ParseVec3(string raw, Vec3 fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string inner = raw.Trim().Trim('(', ')');
        string[] parts = inner.Split(',');
        if (parts.Length >= 3
            && float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x)
            && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y)
            && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
            return new Vec3(x, y, z);
        return fallback;
    }

    private static int ParseInt(string raw, int fallback = 0)
        => int.TryParse(raw, out int value) ? value : fallback;

    private static double ParseDouble(string raw)
        => double.TryParse(raw, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double value) ? value : 0;
}
