/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

using System.Globalization;
using System.Text.Json;

namespace BetterRimworlds.PoluxGroveStats;

public static class Reporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static bool Color(Options options)
        => !options.NoColor && !options.Json && !Console.IsOutputRedirected;

    private static string Paint(string text, string code, bool useColor)
        => useColor ? $"\u001b[{code}m{text}\u001b[0m" : text;

    public static void WriteText(List<SaveStats> saves, Options options)
    {
        bool color = Color(options);
        bool first = true;
        foreach (SaveStats save in saves)
        {
            if (!first) Console.WriteLine();
            first = false;

            Console.WriteLine(Paint($"Save: {save.Path}", "1;36", color));
            Console.WriteLine($"  RimWorld {save.GameVersion}    date {save.DateString}    tick {save.NowAbsTick:N0}");
            WriteWorld(save);

            var maps = save.Maps
                .Where(m => options.OnlyMap == null || m.MapIndex == options.OnlyMap)
                .Where(m => m.GroundPercent >= options.MinPollution)
                .ToList();

            if (maps.Count == 0)
            {
                Console.WriteLine("  (no maps matched the filter)");
            }

            foreach (MapStats map in maps)
                WriteMap(map, options, color);

            foreach (string warning in save.Warnings)
                Console.WriteLine(Paint("  ! " + warning, "33", color));
        }
    }

    private static void WriteWorld(SaveStats save)
    {
        if (save.WorldTileCount <= 0)
            return;

        Console.WriteLine("  " + WorldLine("world pollution", save.WorldPollutionUnits, save.WorldPollutedTiles, save.WorldTileCount));
        if (!save.WorldgenKnown)
            return;

        string setting = float.IsNaN(save.WorldPollutionSetting)
            ? ""
            : $"  ({save.WorldPollutionSetting * 100:0.#}% setting)";
        Console.WriteLine("  " + WorldLine("at worldgen", save.WorldgenPollutionUnits, save.WorldgenPollutedTiles, save.WorldTileCount) + setting);

        double delta = save.WorldPollutionUnits - save.WorldgenPollutionUnits;
        string ofPaint = save.WorldgenPollutionUnits > 0
            ? $" ({(100.0 * delta / save.WorldgenPollutionUnits).ToString("+0.0;-0.0", Inv)}% of the paint)"
            : "";
        Console.WriteLine($"  {"since worldgen",-16}{delta.ToString("+#,##0.0;-#,##0.0", Inv)} tile-units{ofPaint}");
        Console.WriteLine($"  {"",-16}{save.WorldTilesCleared:N0} painted tiles now clean, {save.WorldTilesAppeared:N0} newly polluted");
        Console.WriteLine($"  {"",-16}{save.WorldTilesDecreased:N0} tiles lost {save.WorldPollutionLost:N1} tile-units, {save.WorldTilesIncreased:N0} gained {save.WorldPollutionGained:N1}");
    }

    // One tile-unit is one tile at 100%. The first percent is that sum over every
    // tile; the second is how many tiles store any pollution at all.
    private static string WorldLine(string label, double units, int pollutedTiles, int tileCount)
    {
        double capacity = 100.0 * units / tileCount;
        double tilePct = 100.0 * pollutedTiles / tileCount;
        string average = pollutedTiles > 0
            ? $", averaging {100.0 * units / pollutedTiles:N1}%"
            : "";
        return $"{label,-16}{units:N1} tile-units ({capacity:0.00}% of a full planet)   " +
               $"{pollutedTiles:N0} tiles ({tilePct:N1}% of {tileCount:N0}){average}";
    }

    private static void WriteMap(MapStats map, Options options, bool color)
    {
        string title = $"Map {map.MapIndex} · uniqueID {map.UniqueId} · {map.SizeX}×{map.SizeZ}";
        if (!string.IsNullOrEmpty(map.Biome)) title += " · " + map.Biome;
        if (map.Tile >= 0) title += $" · tile {map.Tile}";
        Console.WriteLine();
        Console.WriteLine(Paint(title, "1;32", color));
        Console.WriteLine($"  Parent            {(string.IsNullOrEmpty(map.Parent) ? "(none)" : map.Parent)}");
        Console.WriteLine($"  Age               {map.MapAgeDays:N1} days" + (map.GenerationTick > 0 ? $" (founded tick {map.GenerationTick:N0})" : ""));

        string atGen = map.AtGenPercent >= 0
            ? $"{map.AtGenPercent:N1}%  ({map.PollutionAtGen:N0} cells)"
            : "n/a";
        Console.WriteLine($"  Ground pollution  {map.GroundPercent:N1}%  ({map.PollutedCells:N0} / {map.TotalCells:N0} cells)");
        Console.WriteLine($"  At generation     {atGen}    net removed {map.NetRemoved:N0}");

        if (map.WorldTilePercent >= 0)
        {
            string rank = map.WorldTileRank > 0
                ? $"  (#{map.WorldTileRank:N0} of {map.WorldPollutedTiles:N0} polluted tiles, most first)"
                : "";
            string worldgen = "";
            if (map.WorldgenPercent >= 0)
            {
                double delta = map.WorldTilePercent - map.WorldgenPercent;
                worldgen = Math.Abs(delta) < 0.05
                    ? "    at worldgen " + Percent(map.WorldgenPercent)
                    : $"    at worldgen {Percent(map.WorldgenPercent)} ({delta:+0.0;-0.0}%)";
            }
            Console.WriteLine($"  World tile        {map.WorldTilePercent:N1}%{worldgen}{rank}");
        }

        if (map.AdjacentTiles > 0)
        {
            Console.WriteLine($"  Adjacent tiles    {map.Adjacent.Count:N0} polluted of {map.AdjacentTiles:N0}");
            foreach (AdjacentPollution neighbor in map.Adjacent)
            {
                string place = $"{FormatLat(neighbor.Latitude)} {FormatLon(neighbor.Longitude)}";
                string level = Percent(neighbor.CurrentPercent);
                string origin = "";
                if (neighbor.WorldgenPercent >= 0)
                {
                    double delta = neighbor.CurrentPercent - neighbor.WorldgenPercent;
                    origin = Math.Abs(delta) < 0.05
                        ? "    at worldgen " + Percent(neighbor.WorldgenPercent)
                        : $"    at worldgen {Percent(neighbor.WorldgenPercent)} ({delta:+0.0;-0.0}%)";
                }
                Console.WriteLine($"    {neighbor.Direction,-2}  tile {neighbor.Tile,6}  {place,-20}{level,8}{origin}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"  Polux grove       {map.TreeCount:N0} trees  ({map.MatureTrees:N0} mature, {map.GrowingTrees:N0} growing)");
        Console.WriteLine($"    pumping         {map.PumpedTrees:N0} trees have cleaned {map.CellsCleaned:N0} cells" +
                          (map.MaxTreePumps > 0 ? $"  (busiest {map.MaxTreePumps:N0})" : ""));
        double reachPct = map.PollutedCells > 0 ? 100.0 * map.ReachableCells / map.PollutedCells : 0;
        string reachPctText = reachPct > 0 && reachPct < 0.1 ? "<0.1%" : reachPct.ToString("N1") + "%";
        Console.WriteLine($"    reach           {map.ReachableCells:N0} of {map.PollutedCells:N0} polluted cells are inside a {options.Radius:0.#} reach ({reachPctText})");
        Console.WriteLine($"    out of reach    {map.UnreachableCells:N0} cells beyond every tree's roots");
        Console.WriteLine($"    rate            theoretical {map.TheoreticalCellsPerDay:N1} cells/day; grove actual {map.HistoricalCellsPerDay:N1} cells/day over {map.GroveAgeDays:N0} days");
        if (map.EtaReachableDays >= 0)
            Console.WriteLine($"    ETA (reachable) {(map.EtaReachableDays < 1 ? "<1" : map.EtaReachableDays.ToString("N0"))} days at the theoretical rate");

        Console.WriteLine();
        Console.WriteLine($"  Wastepacks        {map.WastepackStacks:N0} stacks / {map.Wastepacks:N0} packs (~{map.ParkedPackCells:N0} cells parked)");
        Console.WriteLine($"  Atomizers         {map.Atomizers:N0}        pollution pumps {map.PollutionPumps:N0}");

        if (options.ShowTrees && map.Trees.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("  trees (x, z, growth, age days, cells cleaned):");
            foreach (PoluxTree tree in map.Trees
                         .OrderByDescending(t => t.Pumps)
                         .ThenByDescending(t => t.Growth))
            {
                double ageDays = map.NowAbsTick > tree.SpawnedTick && tree.SpawnedTick > 0
                    ? (map.NowAbsTick - tree.SpawnedTick) / 60000.0 : 0;
                Console.WriteLine($"    ({tree.X,3},{tree.Z,3})  {tree.Growth * 100,5:N0}%  {ageDays,6:N1}d  {tree.Pumps,5:N0}");
            }
        }
    }

    private static object WorldJson(SaveStats save)
    {
        double? capacity = save.WorldTileCount > 0
            ? Math.Round(100.0 * save.WorldPollutionUnits / save.WorldTileCount, 2)
            : null;
        double? average = save.WorldPollutedTiles > 0
            ? Math.Round(100.0 * save.WorldPollutionUnits / save.WorldPollutedTiles, 2)
            : null;
        return new
        {
            tiles = save.WorldTileCount,
            pollutedTiles = save.WorldPollutedTiles,
            pollutionUnits = Math.Round(save.WorldPollutionUnits, 2),
            capacityPercent = capacity,
            averagePercent = average,
            settingPercent = float.IsNaN(save.WorldPollutionSetting)
                ? (double?)null
                : Math.Round(save.WorldPollutionSetting * 100.0, 2),
            worldgen = save.WorldgenKnown ? WorldgenJson(save) : null,
        };
    }

    private static object WorldgenJson(SaveStats save)
    {
        double delta = save.WorldPollutionUnits - save.WorldgenPollutionUnits;
        double? capacity = save.WorldTileCount > 0
            ? Math.Round(100.0 * save.WorldgenPollutionUnits / save.WorldTileCount, 2)
            : null;
        double? average = save.WorldgenPollutedTiles > 0
            ? Math.Round(100.0 * save.WorldgenPollutionUnits / save.WorldgenPollutedTiles, 2)
            : null;
        double? ofPaint = save.WorldgenPollutionUnits > 0
            ? Math.Round(100.0 * delta / save.WorldgenPollutionUnits, 2)
            : null;
        return new
        {
            pollutedTiles = save.WorldgenPollutedTiles,
            pollutionUnits = Math.Round(save.WorldgenPollutionUnits, 2),
            capacityPercent = capacity,
            averagePercent = average,
            deltaUnits = Math.Round(delta, 2),
            deltaPercentOfPaint = ofPaint,
            tilesCleared = save.WorldTilesCleared,
            tilesAppeared = save.WorldTilesAppeared,
            tilesIncreased = save.WorldTilesIncreased,
            tilesDecreased = save.WorldTilesDecreased,
            unitsGained = Math.Round(save.WorldPollutionGained, 2),
            unitsLost = Math.Round(save.WorldPollutionLost, 2),
        };
    }

    private static string Percent(double value)
    {
        if (value > 0 && value < 0.05) return "<0.1%";
        return value.ToString("N1", Inv) + "%";
    }

    private static string FormatLat(double degrees)
        => $"{Math.Abs(degrees).ToString("0.00", Inv)}°{(degrees >= 0 ? "N" : "S")}";

    private static string FormatLon(double degrees)
        => $"{Math.Abs(degrees).ToString("0.00", Inv)}°{(degrees >= 0 ? "E" : "W")}";

    public static void WriteJson(List<SaveStats> saves, Options options)
    {
        var payload = saves.Select(save => new
        {
            path = save.Path,
            gameVersion = save.GameVersion,
            date = save.DateString,
            tick = save.NowAbsTick,
            world = WorldJson(save),
            maps = save.Maps
                .Where(m => options.OnlyMap == null || m.MapIndex == options.OnlyMap)
                .Where(m => m.GroundPercent >= options.MinPollution)
                .Select(m => new
                {
                    map = m.MapIndex,
                    uniqueId = m.UniqueId,
                    size = new { x = m.SizeX, z = m.SizeZ },
                    tile = m.Tile,
                    biome = m.Biome,
                    ageDays = Math.Round(m.MapAgeDays, 2),
                    pollution = new
                    {
                        cells = m.PollutedCells,
                        totalCells = m.TotalCells,
                        groundPercent = Math.Round(m.GroundPercent, 2),
                        atGenerationCells = m.PollutionAtGen >= 0 ? Math.Round(m.PollutionAtGen, 0) : (double?)null,
                        atGenerationPercent = m.AtGenPercent >= 0 ? Math.Round(m.AtGenPercent, 2) : (double?)null,
                        netRemoved = m.NetRemoved,
                        worldTilePercent = m.WorldTilePercent >= 0 ? Math.Round(m.WorldTilePercent, 2) : (double?)null,
                        worldgenPercent = m.WorldgenPercent >= 0 ? Math.Round(m.WorldgenPercent, 2) : (double?)null,
                        worldTileRank = m.WorldTileRank > 0 ? m.WorldTileRank : (int?)null,
                        adjacentCount = m.AdjacentTiles > 0 ? m.AdjacentTiles : (int?)null,
                        adjacentPolluted = m.AdjacentTiles > 0
                            ? m.Adjacent.Select(a => new
                            {
                                tile = a.Tile,
                                direction = a.Direction,
                                latitude = Math.Round(a.Latitude, 2),
                                longitude = Math.Round(a.Longitude, 2),
                                pollutionPercent = Math.Round(a.CurrentPercent, 2),
                                worldgenPercent = a.WorldgenPercent >= 0 ? Math.Round(a.WorldgenPercent, 2) : (double?)null,
                            }).ToArray()
                            : null,
                    },
                    grove = new
                    {
                        trees = m.TreeCount,
                        mature = m.MatureTrees,
                        growing = m.GrowingTrees,
                        pumping = m.PumpedTrees,
                        cellsCleaned = m.CellsCleaned,
                        busiest = m.MaxTreePumps,
                        reachableCells = m.ReachableCells,
                        unreachableCells = m.UnreachableCells,
                        theoreticalCellsPerDay = Math.Round(m.TheoreticalCellsPerDay, 1),
                        historicalCellsPerDay = Math.Round(m.HistoricalCellsPerDay, 1),
                        etaReachableDays = m.EtaReachableDays >= 0 ? Math.Round(m.EtaReachableDays, 0) : (double?)null,
                        trees_detail = options.ShowTrees
                            ? m.Trees.OrderByDescending(t => t.Pumps).Select(t => new
                            {
                                x = t.X,
                                z = t.Z,
                                growth = Math.Round(t.Growth, 3),
                                spawnedTick = t.SpawnedTick,
                                cellsCleaned = t.Pumps,
                            }).ToArray()
                            : null,
                    },
                    wastepacks = m.Wastepacks,
                    wastepackStacks = m.WastepackStacks,
                    atomizers = m.Atomizers,
                    pollutionPumps = m.PollutionPumps,
                }).ToArray(),
            warnings = save.Warnings,
        }).ToArray();

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        });
        Console.WriteLine(json);
    }
}
