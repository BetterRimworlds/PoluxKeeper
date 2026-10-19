/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

namespace BetterRimworlds.PoluxGroveStats;

public sealed class Options
{
    public readonly List<string> Files = new();
    public bool Json;
    public bool ShowTrees;
    public bool Help;
    public bool NoColor;
    public double Radius = 7.9;
    public double MinPollution;
    public int? OnlyMap;

    public static Options Parse(string[] args)
    {
        var options = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    options.Help = true;
                    break;
                case "--json":
                    options.Json = true;
                    break;
                case "--trees":
                    options.ShowTrees = true;
                    break;
                case "--no-color":
                    options.NoColor = true;
                    break;
                case "--radius":
                    options.Radius = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--min-pollution":
                    options.MinPollution = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--map":
                    options.OnlyMap = int.Parse(args[++i]);
                    break;
                default:
                    if (arg.StartsWith('-'))
                        throw new ArgumentException($"unknown option: {arg}");
                    options.Files.Add(arg);
                    break;
            }
        }
        return options;
    }

    public static void PrintUsage()
    {
        Console.WriteLine("poluxgrove-stats - per-map polux grove and pollution stats from a RimWorld save");
        Console.WriteLine();
        Console.WriteLine("Usage: poluxgrove-stats <save.rws> [more.rws ...] [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --trees                 list every polux tree (position, growth, cells cleaned)");
        Console.WriteLine("  --map <n>               only report map number <n> (1-based)");
        Console.WriteLine("  --radius <cells>        polux pump reach radius (default 7.9)");
        Console.WriteLine("  --min-pollution <pct>   hide maps whose ground pollution is below <pct>%");
        Console.WriteLine("  --json                  emit JSON instead of a text report");
        Console.WriteLine("  --no-color              disable ANSI colour");
        Console.WriteLine("  -h, --help              show this help");
    }
}
