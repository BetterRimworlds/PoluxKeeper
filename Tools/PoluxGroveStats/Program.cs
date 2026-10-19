/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

using System.Text.Json;

namespace BetterRimworlds.PoluxGroveStats;

public static class Program
{
    public static int Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("poluxgrove-stats: " + ex.Message);
            Options.PrintUsage();
            return 2;
        }

        if (options.Help || options.Files.Count == 0)
        {
            Options.PrintUsage();
            return options.Help ? 0 : 2;
        }

        var saves = new List<SaveStats>();
        bool failed = false;
        foreach (string file in options.Files)
        {
            try
            {
                saves.Add(SaveParser.Load(file, options.Radius));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"poluxgrove-stats: {file}: {ex.Message}");
                failed = true;
            }
        }

        if (saves.Count == 0)
            return 1;

        if (options.Json)
            Reporter.WriteJson(saves, options);
        else
            Reporter.WriteText(saves, options);

        return failed ? 1 : 0;
    }
}
