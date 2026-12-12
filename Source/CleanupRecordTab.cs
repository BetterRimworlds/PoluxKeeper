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
    private const int LivePollutionRefreshTicks = 60;

    private static readonly Color CurrentColonyBackground = new Color(0.65f, 0.10f, 0.10f, 0.25f);
    private static readonly Color CurrentColonyText = new Color(1f, 0.42f, 0.40f);
    private static readonly Color ActiveColonyBackground = new Color(0.80f, 0.40f, 0.05f, 0.25f);
    private static readonly Color ActiveColonyText = new Color(1f, 0.68f, 0.22f);

    private struct CachedTileRow
    {
        public string Text;
        public float Height;
        public TileColonyState State;
    }

    private struct CachedLeftMapRow
    {
        public string Title;
        public float TitleHeight;
        public string Pollution;
        public float PollutionHeight;
        public string Generation;
        public float GenerationHeight;
    }

    private readonly List<RestoredTile> tiles = new List<RestoredTile>();
    private readonly List<AbandonedMapStats> leftMaps = new List<AbandonedMapStats>();
    private readonly List<CachedTileRow> cachedTileRows = new List<CachedTileRow>();
    private readonly List<CachedLeftMapRow> cachedLeftMapRows = new List<CachedLeftMapRow>();
    private readonly Dictionary<long, string> placeCache = new Dictionary<long, string>();
    private readonly Listing_Standard listing = new Listing_Standard();
    private Vector2 scroll;

    private World cachedWorld;
    private PlanetRestoration cachedLedger;
    private int cachedLedgerVersion = -1;
    private float cachedWidth = -1f;
    private Map cachedCurrentMap;
    private int cachedMapCount = -1;
    private int cachedRefreshTick = int.MinValue;
    private float cachedContentHeight = 1f;
    private string cachedSummaryText = "";
    private float cachedSummaryHeight;
    private string cachedTilesHeader = "";
    private float cachedTilesHeaderHeight;
    private string cachedNoTilesText = "";
    private float cachedNoTilesHeight;
    private string cachedLeftMapsHeader = "";
    private float cachedLeftMapsHeaderHeight;
    private string cachedNoMapsText = "";
    private float cachedNoMapsHeight;

    public override Vector2 RequestedTabSize => new Vector2(640f, 520f);

    public override void DoWindowContents(Rect inRect)
    {
        PlanetRestoration ledger = Find.World?.GetComponent<PlanetRestoration>();
        if (ledger == null)
        {
            Widgets.Label(inRect, "PoluxKeeper_CleanupMissing".Translate());
            return;
        }

        float width = inRect.width - 16f;
        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.UpperLeft;

        EnsureCache(ledger, width);

        Rect view = new Rect(0f, 0f, width, cachedContentHeight);
        Widgets.BeginScrollView(inRect, ref scroll, view);

        listing.Begin(view);
        float visTop = scroll.y;
        float visBottom = scroll.y + inRect.height;

        DrawCachedLabel(cachedSummaryText, cachedSummaryHeight, visTop, visBottom);

        listing.GapLine(12f);
        DrawCachedLabel(cachedTilesHeader, cachedTilesHeaderHeight, visTop, visBottom);
        if (cachedTileRows.Count == 0)
        {
            DrawCachedLabel(cachedNoTilesText, cachedNoTilesHeight, visTop, visBottom);
        }
        else
        {
            float textWidth = Mathf.Max(listing.ColumnWidth - TileTextPadding * 2f, 1f);
            for (int i = 0; i < cachedTileRows.Count; i++)
                DrawTileLine(cachedTileRows[i], textWidth, visTop, visBottom);
        }

        listing.GapLine(12f);
        DrawCachedLabel(cachedLeftMapsHeader, cachedLeftMapsHeaderHeight, visTop, visBottom);
        if (cachedLeftMapRows.Count == 0)
        {
            DrawCachedLabel(cachedNoMapsText, cachedNoMapsHeight, visTop, visBottom);
        }
        else
        {
            for (int i = 0; i < cachedLeftMapRows.Count; i++)
            {
                CachedLeftMapRow row = cachedLeftMapRows[i];
                DrawCachedLabel(row.Title, row.TitleHeight, visTop, visBottom);
                DrawCachedLabel(row.Pollution, row.PollutionHeight, visTop, visBottom);
                DrawCachedLabel(row.Generation, row.GenerationHeight, visTop, visBottom);
                listing.Gap(6f);
            }
        }

        listing.End();
        Widgets.EndScrollView();
    }

    private void EnsureCache(PlanetRestoration ledger, float width)
    {
        World world = Find.World;
        if (!ReferenceEquals(world, cachedWorld))
        {
            cachedWorld = world;
            placeCache.Clear();
            cachedLedger = null;
        }

        int nowTick = Find.TickManager?.TicksGame ?? 0;
        Map currentMap = Find.CurrentMap;
        int mapCount = Find.Maps?.Count ?? 0;

        bool valid = ReferenceEquals(ledger, cachedLedger)
            && ledger.Version == cachedLedgerVersion
            && Mathf.Abs(width - cachedWidth) <= 0.5f
            && ReferenceEquals(currentMap, cachedCurrentMap)
            && mapCount == cachedMapCount
            && nowTick >= cachedRefreshTick
            && (nowTick - cachedRefreshTick) < LivePollutionRefreshTicks;

        if (valid)
            return;

        cachedLedger = ledger;
        cachedLedgerVersion = ledger.Version;
        cachedWidth = width;
        cachedCurrentMap = currentMap;
        cachedMapCount = mapCount;
        cachedRefreshTick = nowTick;

        ledger.CopyTiles(tiles);
        ledger.CopyLeftMaps(leftMaps);
        tiles.Sort((a, b) => b.removed.CompareTo(a.removed));

        float removed = 0f;
        int cleared = 0;
        for (int i = 0; i < tiles.Count; i++)
        {
            removed += tiles[i].removed;
            if (tiles[i].cleared)
                cleared++;
        }

        float spacing = listing.verticalSpacing;
        cachedSummaryText = "PoluxKeeper_CleanupSummary".Translate(
            tiles.Count,
            cleared,
            removed.ToString("0.0"));
        cachedSummaryHeight = LineHeight(cachedSummaryText, width);

        cachedTilesHeader = "PoluxKeeper_CleanupTiles".Translate();
        cachedTilesHeaderHeight = LineHeight(cachedTilesHeader, width);

        cachedNoTilesText = "PoluxKeeper_CleanupNoTiles".Translate();
        cachedNoTilesHeight = LineHeight(cachedNoTilesText, width);

        cachedLeftMapsHeader = "PoluxKeeper_LeftMaps".Translate();
        cachedLeftMapsHeaderHeight = LineHeight(cachedLeftMapsHeader, width);

        cachedNoMapsText = "PoluxKeeper_CleanupNoMaps".Translate();
        cachedNoMapsHeight = LineHeight(cachedNoMapsText, width);

        float height = cachedSummaryHeight + spacing;
        height += 12f;
        height += cachedTilesHeaderHeight + spacing;

        cachedTileRows.Clear();
        if (tiles.Count == 0)
        {
            height += cachedNoTilesHeight + spacing;
        }
        else
        {
            float tileTextWidth = Mathf.Max(width - TileTextPadding * 2f, 1f);
            for (int i = 0; i < tiles.Count; i++)
            {
                RestoredTile tile = tiles[i];
                string text = TileLine(tile);
                float rowHeight = LineHeight(text, tileTextWidth);
                cachedTileRows.Add(new CachedTileRow
                {
                    Text = text,
                    Height = rowHeight,
                    State = GetColonyState(tile)
                });
                height += rowHeight + spacing;
            }
        }

        height += 12f;
        height += cachedLeftMapsHeaderHeight + spacing;

        cachedLeftMapRows.Clear();
        if (leftMaps.Count == 0)
        {
            height += cachedNoMapsHeight + spacing;
        }
        else
        {
            for (int i = 0; i < leftMaps.Count; i++)
            {
                AbandonedMapStats stats = leftMaps[i];
                string title = MapTitle(stats);
                float titleH = LineHeight(title, width);
                string pollution = MapPollution(stats);
                float pollutionH = LineHeight(pollution, width);
                string generation = MapGeneration(stats);
                float generationH = LineHeight(generation, width);

                cachedLeftMapRows.Add(new CachedLeftMapRow
                {
                    Title = title,
                    TitleHeight = titleH,
                    Pollution = pollution,
                    PollutionHeight = pollutionH,
                    Generation = generation,
                    GenerationHeight = generationH
                });

                height += titleH + spacing;
                height += pollutionH + spacing;
                height += generationH + spacing;
                height += 6f;
            }
        }

        cachedContentHeight = Mathf.Max(height + 8f, 1f);
    }

    private void DrawCachedLabel(string text, float height, float visTop, float visBottom)
    {
        float y = listing.CurHeight;
        if (y + height < visTop || y > visBottom)
        {
            listing.Gap(height + listing.verticalSpacing);
            return;
        }

        Rect rect = listing.GetRect(height);
        Widgets.Label(rect, text);
        listing.Gap(listing.verticalSpacing);
    }

    private void DrawTileLine(CachedTileRow row, float textWidth, float visTop, float visBottom)
    {
        float y = listing.CurHeight;
        if (y + row.Height < visTop || y > visBottom)
        {
            listing.Gap(row.Height + listing.verticalSpacing);
            return;
        }

        Rect rect = listing.GetRect(row.Height);
        TileColonyState state = row.State;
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
            Widgets.Label(labelRect, row.Text);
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

    private string TileLine(RestoredTile tile)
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

    private string MapTitle(AbandonedMapStats stats)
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
    private string Place(int tileId, int layerId, out float now, out bool haveNow)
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

            long key = ((long)layerId << 32) | (uint)tileId;
            if (placeCache.TryGetValue(key, out string cachedPlace))
                return cachedPlace;

            Vector2 longLat = Find.WorldGrid.LongLatOf(tile);
            string north = longLat.y >= 0f ? "N" : "S";
            string east = longLat.x >= 0f ? "E" : "W";
            string coords = Mathf.Abs(longLat.y).ToString("0.0") + "°" + north
                + ", " + Mathf.Abs(longLat.x).ToString("0.0") + "°" + east;
            string result = layerId == 0
                ? coords
                : coords + ", " + "PoluxKeeper_CleanupLayer".Translate(layerId);
            placeCache[key] = result;
            return result;
        }
        catch (Exception)
        {
            now = 0f;
            haveNow = false;
            return null;
        }
    }
}
