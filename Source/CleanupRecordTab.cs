/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxKeeper
 *
 * This file is licensed under the MIT License.
 *
 */

using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public class MainTabWindow_CleanupRecord : MainTabWindow
{
    private enum TileColonyState
    {
        None,
        OtherActiveColony,
        CurrentColony
    }

    private const float TileTextPadding = 4f;

    private static readonly Color CurrentColonyBackground = new Color(0.65f, 0.10f, 0.10f, 0.25f);
    private static readonly Color CurrentColonyText = new Color(1f, 0.42f, 0.40f);
    private static readonly Color ActiveColonyBackground = new Color(0.80f, 0.40f, 0.05f, 0.25f);
    private static readonly Color ActiveColonyText = new Color(1f, 0.68f, 0.22f);

    private readonly List<RestoredTile> tiles = new List<RestoredTile>();
    private readonly List<AbandonedMapStats> leftMaps = new List<AbandonedMapStats>();
    private Vector2 scroll;

    public override Vector2 RequestedTabSize => new Vector2(640f, 520f);

    public override void DoWindowContents(Rect inRect)
    {
        PlanetRestoration ledger = Find.World?.GetComponent<PlanetRestoration>();
        if (ledger == null)
        {
            Widgets.Label(inRect, "PoluxKeeper_CleanupMissing".Translate());
            return;
        }

        ledger.CopyTiles(tiles);
        ledger.CopyLeftMaps(leftMaps);
        tiles.Sort((a, b) => b.removed.CompareTo(a.removed));

        float width = inRect.width - 16f;
        float height = ContentHeight(width);
        Rect view = new Rect(0f, 0f, width, height);
        Widgets.BeginScrollView(inRect, ref scroll, view);

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.UpperLeft;
        var listing = new Listing_Standard();
        listing.Begin(view);

        float removed = 0f;
        int cleared = 0;
        for (int i = 0; i < tiles.Count; i++)
        {
            removed += tiles[i].removed;
            if (tiles[i].cleared)
                cleared++;
        }

        listing.Label("PoluxKeeper_CleanupSummary".Translate(
            tiles.Count,
            cleared,
            removed.ToString("0.0")));

        listing.GapLine(12f);
        listing.Label("PoluxKeeper_CleanupTiles".Translate());
        if (tiles.Count == 0)
            listing.Label("PoluxKeeper_CleanupNoTiles".Translate());
        for (int i = 0; i < tiles.Count; i++)
            DrawTileLine(listing, tiles[i]);

        listing.GapLine(12f);
        listing.Label("PoluxKeeper_LeftMaps".Translate());
        if (leftMaps.Count == 0)
            listing.Label("PoluxKeeper_CleanupNoMaps".Translate());
        for (int i = 0; i < leftMaps.Count; i++)
        {
            listing.Label(MapTitle(leftMaps[i]));
            listing.Label(MapPollution(leftMaps[i]));
            listing.Label(MapGeneration(leftMaps[i]));
            listing.Gap(6f);
        }

        listing.End();
        Widgets.EndScrollView();
    }

    private float ContentHeight(float width)
    {
        float height = LineHeight("PoluxKeeper_CleanupSummary".Translate("0", "0", "0.0"), width);
        height += 12f;
        height += LineHeight("PoluxKeeper_CleanupTiles".Translate(), width);
        if (tiles.Count == 0)
            height += LineHeight("PoluxKeeper_CleanupNoTiles".Translate(), width);
        float tileTextWidth = Mathf.Max(width - TileTextPadding * 2f, 1f);
        for (int i = 0; i < tiles.Count; i++)
            height += LineHeight(TileLine(tiles[i]), tileTextWidth) + 2f;

        height += 12f;
        height += LineHeight("PoluxKeeper_LeftMaps".Translate(), width);
        if (leftMaps.Count == 0)
            height += LineHeight("PoluxKeeper_CleanupNoMaps".Translate(), width);
        for (int i = 0; i < leftMaps.Count; i++)
        {
            height += LineHeight(MapTitle(leftMaps[i]), width);
            height += LineHeight(MapPollution(leftMaps[i]), width);
            height += LineHeight(MapGeneration(leftMaps[i]), width);
            height += 6f;
        }

        return Mathf.Max(height + 8f, 1f);
    }

    private static void DrawTileLine(Listing_Standard listing, RestoredTile tile)
    {
        string text = TileLine(tile);
        float textWidth = Mathf.Max(listing.ColumnWidth - TileTextPadding * 2f, 1f);
        float height = LineHeight(text, textWidth);
        Rect rect = listing.GetRect(height);

        TileColonyState state = GetColonyState(tile);
        if (state != TileColonyState.None)
        {
            Color bgColor = state == TileColonyState.CurrentColony
                ? CurrentColonyBackground
                : ActiveColonyBackground;
            Widgets.DrawBoxSolid(rect, bgColor);
        }

        Rect labelRect = new Rect(rect.x + TileTextPadding, rect.y, textWidth, rect.height);
        Color prevColor = GUI.color;
        if (state == TileColonyState.CurrentColony)
            GUI.color = CurrentColonyText;
        else if (state == TileColonyState.OtherActiveColony)
            GUI.color = ActiveColonyText;

        try
        {
            Widgets.Label(labelRect, text);
        }
        finally
        {
            GUI.color = prevColor;
        }

        listing.Gap(listing.verticalSpacing);
    }

    private static TileColonyState GetColonyState(RestoredTile tile)
    {
        if (tile == null || tile.tileId < 0)
            return TileColonyState.None;

        Map currentMap = Find.CurrentMap;
        if (IsColonyOnTile(currentMap, tile))
            return TileColonyState.CurrentColony;

        List<Map> maps = Find.Maps;
        if (maps == null)
            return TileColonyState.None;

        for (int i = 0; i < maps.Count; i++)
        {
            Map map = maps[i];
            if (map != currentMap && IsColonyOnTile(map, tile))
                return TileColonyState.OtherActiveColony;
        }

        return TileColonyState.None;
    }

    private static bool IsColonyOnTile(Map map, RestoredTile tile)
    {
        if (map == null || !map.IsPlayerHome || !map.Tile.Valid)
            return false;

        int mapLayerId = map.Tile.Layer?.LayerID ?? 0;
        return map.Tile.tileId == tile.tileId && mapLayerId == tile.layerId;
    }

    private static float LineHeight(string text, float width)
    {
        return Text.CalcHeight(text, width);
    }

    private static string TileLine(RestoredTile tile)
    {
        string percent = (tile.removed * 100f).ToString("0.0");
        string place = Place(tile.tileId, tile.layerId, out float now, out bool haveNow);
        string key;
        if (place == null)
            key = tile.cleared ? "PoluxKeeper_CleanupTilePlainClear" : "PoluxKeeper_CleanupTilePlain";
        else
            key = tile.cleared ? "PoluxKeeper_CleanupTileClear" : "PoluxKeeper_CleanupTile";

        string line = place == null
            ? key.Translate(tile.tileId, percent).ToString()
            : key.Translate(tile.tileId, place, percent).ToString();

        if (!haveNow)
            return line;

        string nowText = "PoluxKeeper_CleanupNow".Translate((now * 100f).ToString("0.0"));
        return line + " " + nowText;
    }

    private static string MapTitle(AbandonedMapStats stats)
    {
        string biome = BiomeDisplay(stats);
        string place = Place(stats.tileId, stats.layerId, out _, out _);
        string where = place == null
            ? "PoluxKeeper_LeftMapTile".Translate(stats.tileId).ToString()
            : "PoluxKeeper_LeftMapPlace".Translate(stats.tileId, place).ToString();
        if (string.IsNullOrEmpty(biome))
            return "PoluxKeeper_LeftMapTitle".Translate(where, stats.sizeX, stats.sizeZ);

        return "PoluxKeeper_LeftMapTitleBiome".Translate(biome, where, stats.sizeX, stats.sizeZ);
    }

    private static string BiomeDisplay(AbandonedMapStats stats)
    {
        string current = BiomeLabel(stats.biome);
        if (string.IsNullOrEmpty(stats.originalBiome) ||
            string.Equals(stats.originalBiome, stats.biome, StringComparison.Ordinal))
            return current;

        string original = BiomeLabel(stats.originalBiome);
        if (string.IsNullOrEmpty(current))
            return original;

        return original + " → " + current;
    }

    private static string MapPollution(AbandonedMapStats stats)
    {
        int cells = stats.sizeX * stats.sizeZ;
        if (stats.pollutionNow < 0 || cells <= 0)
            return "PoluxKeeper_LeftPollutionUnknown".Translate();

        float percent = 100f * stats.pollutionNow / cells;
        return "PoluxKeeper_LeftPollution".Translate(
            percent.ToString("0.0"),
            stats.pollutionNow,
            cells);
    }

    private static string MapGeneration(AbandonedMapStats stats)
    {
        int cells = stats.sizeX * stats.sizeZ;
        if (stats.pollutionAtGen < 0f || cells <= 0)
            return "PoluxKeeper_LeftAtGenUnknown".Translate();

        float percent = 100f * stats.pollutionAtGen / cells;
        int net = Mathf.RoundToInt(stats.pollutionAtGen) - Math.Max(stats.pollutionNow, 0);
        return "PoluxKeeper_LeftAtGen".Translate(
            percent.ToString("0.0"),
            Mathf.RoundToInt(stats.pollutionAtGen),
            net);
    }

    private static string BiomeLabel(string defName)
    {
        if (string.IsNullOrEmpty(defName))
            return "";

        BiomeDef biome = DefDatabase<BiomeDef>.GetNamedSilentFail(defName);
        return biome == null ? defName : biome.LabelCap;
    }

    // place is latitude and longitude. now is the tile's current pollution fraction.
    private static string Place(int tileId, int layerId, out float now, out bool haveNow)
    {
        now = 0f;
        haveNow = false;
        if (tileId < 0 || Find.WorldGrid == null)
            return null;

        try
        {
            PlanetTile tile = new PlanetTile(tileId, layerId);
            if (!tile.Valid || tile.Layer == null || tile.Tile == null)
                return null;

            now = tile.Tile.pollution;
            haveNow = true;
            Vector2 longLat = Find.WorldGrid.LongLatOf(tile);
            string north = longLat.y >= 0f ? "N" : "S";
            string east = longLat.x >= 0f ? "E" : "W";
            string coords = Mathf.Abs(longLat.y).ToString("0.0") + "°" + north
                + ", " + Mathf.Abs(longLat.x).ToString("0.0") + "°" + east;
            if (layerId == 0)
                return coords;

            return coords + ", " + "PoluxKeeper_CleanupLayer".Translate(layerId);
        }
        catch (Exception)
        {
            now = 0f;
            haveNow = false;
            return null;
        }
    }
}
