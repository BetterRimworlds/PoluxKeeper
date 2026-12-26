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

using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public sealed class QuestNode_PersistentEcoQuest : QuestNode
{
    protected override bool TestRunInt(Slate slate) => true;

    protected override void RunInt()
    {
        // All parts are added programmatically by PersistentEcoQuestFactory.
    }
}

public sealed class QuestPart_PersistentEcoStatus : QuestPart
{
    public int mapUniqueId = -1;
    public int tileId = -1;
    public int layerId = 0;
    public string mapLabel = string.Empty;
    public string frozenDescription = string.Empty;

    public override string DescriptionPart
    {
        get
        {
            Map liveMap = FindLiveMap();
            if (liveMap != null)
            {
                EcoQuestMapComponent comp = liveMap.GetComponent<EcoQuestMapComponent>();
                if (comp != null)
                    return comp.BuildLiveReportDescription(isFinalSnapshot: false);
            }

            return frozenDescription;
        }
    }

    public override IEnumerable<GlobalTargetInfo> QuestLookTargets
    {
        get
        {
            Map liveMap = FindLiveMap();
            if (liveMap == null)
                yield break;

            if (liveMap.Parent != null)
                yield return new GlobalTargetInfo(liveMap.Parent);

            Thing civicSite = FirstSpawnedOf(liveMap, ImperialLogisticsUtility.CivicSiteDef);
            if (civicSite != null)
                yield return new GlobalTargetInfo(civicSite);

            Thing charter = FirstSpawnedOf(liveMap, ImperialLogisticsUtility.CivicCharterDef);
            if (charter != null)
                yield return new GlobalTargetInfo(charter);

            Thing terminal = FirstSpawnedOf(liveMap, ImperialLogisticsUtility.DispatchTerminalDef);
            if (terminal != null)
                yield return new GlobalTargetInfo(terminal);

            Thing beacon = FirstSpawnedOf(liveMap, ImperialLogisticsUtility.ReceivingBeaconDef);
            if (beacon != null)
                yield return new GlobalTargetInfo(beacon);

            Thing enricher = FirstSpawnedOf(liveMap, PoluxTerraformerUtility.BuildingDef);
            if (enricher != null)
                yield return new GlobalTargetInfo(enricher);
            else
            {
                Thing tree = FirstSpawnedOf(liveMap, PoluxWasteUtility.TreeDef);
                if (tree != null)
                    yield return new GlobalTargetInfo(tree);
            }
        }
    }

    public Map FindLiveMap()
    {
        if (mapUniqueId < 0 || Find.Maps == null)
            return null;

        List<Map> maps = Find.Maps;
        for (int i = 0; i < maps.Count; i++)
        {
            Map m = maps[i];
            if (m != null && m.uniqueID == mapUniqueId)
                return m;
        }

        return null;
    }

    private static Thing FirstSpawnedOf(Map map, ThingDef def)
    {
        if (map == null || def == null)
            return null;

        List<Thing> list = map.listerThings?.ThingsOfDef(def);
        if (list == null || list.Count == 0)
            return null;

        for (int i = 0; i < list.Count; i++)
        {
            Thing t = list[i];
            if (t != null && t.Spawned)
                return t;
        }

        return null;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref mapUniqueId, "mapUniqueId", -1);
        Scribe_Values.Look(ref tileId, "tileId", -1);
        Scribe_Values.Look(ref layerId, "layerId", 0);
        Scribe_Values.Look(ref mapLabel, "mapLabel", string.Empty);
        Scribe_Values.Look(ref frozenDescription, "frozenDescription", string.Empty);
    }
}

public static class PersistentEcoQuestFactory
{
    public const string QuestDefName = "PoluxKeeper_PersistentEcoQuest";

    public static string MapDisplayName(Map map)
    {
        if (map == null)
            return "Colony";

        if (map.Parent != null && !map.Parent.LabelCap.NullOrEmpty())
            return map.Parent.LabelCap.ToString();

        if (map.Biome != null && !map.Biome.LabelCap.NullOrEmpty())
            return map.Biome.LabelCap.ToString();

        return "Colony";
    }

    public static QuestPart_PersistentEcoStatus FindStatusPart(Quest quest)
    {
        if (quest?.PartsListForReading == null)
            return null;

        List<QuestPart> parts = quest.PartsListForReading;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i] is QuestPart_PersistentEcoStatus status)
                return status;
        }

        return null;
    }

    public static Quest FindExistingMapQuest(Map map, bool includeHistorical = false)
    {
        if (map == null || Find.QuestManager == null)
            return null;

        List<Quest> existing = Find.QuestManager.QuestsListForReading;
        for (int i = 0; i < existing.Count; i++)
        {
            Quest q = existing[i];
            if (q == null || (!includeHistorical && q.Historical) || q.root?.defName != QuestDefName)
                continue;

            QuestPart_PersistentEcoStatus part = FindStatusPart(q);
            if (part != null && part.mapUniqueId == map.uniqueID)
                return q;
        }

        return null;
    }

    public static void SyncQuestTitle(Quest quest, Map map)
    {
        if (quest == null || map == null || quest.Historical)
            return;

        string label = MapDisplayName(map);
        QuestPart_PersistentEcoStatus part = FindStatusPart(quest);
        if (part != null && part.mapLabel == label)
            return;

        quest.name = "PoluxKeeper_EcoQuest_Title".Translate(label);
        quest.description = "PoluxKeeper_EcoQuest_Intro".Translate(label);
        if (part != null)
            part.mapLabel = label;
    }

    public static Quest MakeOrRecoverMapQuest(Map map, out bool createdNew)
    {
        createdNew = false;
        if (map == null || Find.QuestManager == null)
            return null;

        Quest existingQuest = FindExistingMapQuest(map);
        if (existingQuest != null)
            return existingQuest;

        string label = MapDisplayName(map);
        Quest quest = Quest.MakeRaw();
        quest.name = "PoluxKeeper_EcoQuest_Title".Translate(label);
        quest.description = "PoluxKeeper_EcoQuest_Intro".Translate(label);
        quest.root = DefDatabase<QuestScriptDef>.GetNamedSilentFail(QuestDefName);
        quest.challengeRating = 1;

        var statusPart = new QuestPart_PersistentEcoStatus
        {
            mapUniqueId = map.uniqueID,
            tileId = map.Tile.Valid ? map.Tile.tileId : -1,
            layerId = map.Tile.Valid && map.Tile.Layer != null ? map.Tile.Layer.LayerID : 0,
            mapLabel = label
        };
        quest.AddPart(statusPart);

        Find.QuestManager.Add(quest);
        quest.Accept(null);
        createdNew = true;
        return quest;
    }

    public static void SendActivationLetter(Map map, Quest quest, double terraformingPercent, string liveSummary)
    {
        if (map == null || Find.LetterStack == null)
            return;

        string label = MapDisplayName(map);
        string pctText = terraformingPercent.ToString("0.0");
        LookTargets targets = map.Parent != null ? new LookTargets(map.Parent) : LookTargets.Invalid;

        ChoiceLetter letter = LetterMaker.MakeLetter(
            "PoluxKeeper_EcoQuest_LetterLabel".Translate(label, pctText),
            "PoluxKeeper_EcoQuest_LetterBody".Translate(label, pctText, liveSummary),
            LetterDefOf.PositiveEvent,
            targets,
            relatedFaction: ImperialLogisticsUtility.GetEmpireFaction(),
            quest: quest);

        Find.LetterStack.ReceiveLetter(letter);
    }

    public static void SendCompletionPopup(Map map, Quest quest, string completionSummary)
    {
        if (map == null)
            return;

        string label = MapDisplayName(map);
        string title = "PoluxKeeper_EcoQuest_CompletedLetterLabel".Translate(label).ToString();
        string body = "PoluxKeeper_EcoQuest_CompletedLetterBody".Translate(label, completionSummary).ToString();

        if (Find.LetterStack != null)
        {
            LookTargets targets = map.Parent != null ? new LookTargets(map.Parent) : LookTargets.Invalid;
            ChoiceLetter letter = LetterMaker.MakeLetter(
                title,
                body,
                LetterDefOf.PositiveEvent,
                targets,
                relatedFaction: ImperialLogisticsUtility.GetEmpireFaction(),
                quest: quest);
            Find.LetterStack.ReceiveLetter(letter);
        }

        if (Find.WindowStack != null)
        {
            Find.WindowStack.Add(new Dialog_MessageBox(body, title: title));
        }
    }

    public static void FinalizeQuest(
        Quest quest,
        QuestPart_PersistentEcoStatus part,
        string mapLabel,
        string finalSummary,
        bool completed)
    {
        if (part != null)
        {
            part.frozenDescription = "PoluxKeeper_EcoQuest_ArchivedIntro".Translate(mapLabel)
                + "\n\n" + finalSummary;
        }

        if (quest != null && !quest.Historical)
            quest.End(completed ? QuestEndOutcome.Success : QuestEndOutcome.Fail, sendLetter: false);
    }

    public static string FormatGameTickDate(int targetTicksGame, PlanetTile tile)
    {
        if (Find.TickManager == null || Find.WorldGrid == null)
            return string.Empty;

        int nowGame = Find.TickManager.TicksGame;
        int absTick = Find.TickManager.TicksAbs + (targetTicksGame - nowGame);
        Vector2 longLat = tile.Valid ? Find.WorldGrid.LongLatOf(tile) : Vector2.zero;
        return GenDate.DateReadoutStringAt(absTick, longLat);
    }
}
