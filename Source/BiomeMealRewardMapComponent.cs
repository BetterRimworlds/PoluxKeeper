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
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public sealed class BiomeMealRewardMapComponent : MapComponent
{
    private const int CheckIntervalTicks = 250;

    private static WeatherDef toxicRainWeatherDef;
    private static bool lookedUpToxicRainWeather;
    private static WeatherDef saturationStormWeatherDef;
    private static bool lookedUpSaturationStormWeather;
    private static ThingDef lavishMealDef;
    private static bool lookedUpLavishMealDef;

    private readonly BiomeMealRewardQueue queue = new BiomeMealRewardQueue();
    private readonly List<GameCondition> activeConditionsBuffer = new List<GameCondition>();

    public BiomeMealRewardMapComponent(Map map) : base(map)
    {
    }

    public int SurvivalMealsRemaining => queue.SurvivalMealsRemaining;
    public int LavishMealsRemaining => queue.LavishMealsRemaining;
    public int NextSurvivalDropTick => queue.NextSurvivalDropTick;
    public int NextLavishDropTick => queue.NextLavishDropTick;
    public bool HasPendingDrops => queue.HasPendingDrops;

    public bool IsWeatherBlocked() => IsToxicRainActive();

    public bool TryGetBlockingWeatherInfo(out string weatherLabel, out int ticksRemaining)
    {
        weatherLabel = null;
        ticksRemaining = -1;

        WeatherDef curWeather = map.weatherManager?.curWeather;
        WeatherDef rainWeather = ToxicRainWeatherDef;
        WeatherDef stormWeather = SaturationStormWeatherDef;

        GameConditionManager conditionManager = map.gameConditionManager;
        if (conditionManager != null)
        {
            GameConditionDef incidentDef = PoluxKeeperDefOf.ToxicRain;
            GameConditionDef weatherDef = PoluxKeeperDefOf.ToxicRainWeather;
            GameConditionDef saturationDef = PoluxKeeperDefOf.SaturationStorm;

            activeConditionsBuffer.Clear();
            try
            {
                conditionManager.GetAllGameConditionsAffectingMap(map, activeConditionsBuffer);
                for (int i = 0; i < activeConditionsBuffer.Count; i++)
                {
                    GameCondition cond = activeConditionsBuffer[i];
                    GameConditionDef def = cond?.def;
                    if (def == null)
                        continue;

                    if ((incidentDef != null && def == incidentDef)
                        || (weatherDef != null && def == weatherDef)
                        || (saturationDef != null && def == saturationDef))
                    {
                        weatherLabel = def.LabelCap.ToString();
                        if (!cond.Permanent && cond.TicksLeft > 0)
                            ticksRemaining = cond.TicksLeft;
                        return true;
                    }
                }
            }
            finally
            {
                activeConditionsBuffer.Clear();
            }
        }

        if (rainWeather != null && curWeather == rainWeather)
        {
            weatherLabel = rainWeather.LabelCap.ToString();
            return true;
        }

        if (stormWeather != null && curWeather == stormWeather)
        {
            weatherLabel = stormWeather.LabelCap.ToString();
            return true;
        }

        return false;
    }

    public void EnqueueReward(BiomeMealReward reward)
    {
        if (reward.TotalMeals <= 0)
            return;

        int now = Find.TickManager?.TicksGame ?? 0;
        queue.Enqueue(reward, now);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        int survivalRemaining = queue.SurvivalMealsRemaining;
        int lavishRemaining = queue.LavishMealsRemaining;
        int nextSurvivalTick = queue.NextSurvivalDropTick;
        int nextLavishTick = queue.NextLavishDropTick;

        Scribe_Values.Look(ref survivalRemaining, "poluxBiomeMealSurvivalRemaining", 0);
        Scribe_Values.Look(ref lavishRemaining, "poluxBiomeMealLavishRemaining", 0);
        Scribe_Values.Look(ref nextSurvivalTick, "poluxBiomeMealNextSurvivalTick", -1);
        Scribe_Values.Look(ref nextLavishTick, "poluxBiomeMealNextLavishTick", -1);

        if (Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.PostLoadInit)
            queue.LoadState(survivalRemaining, lavishRemaining, nextSurvivalTick, nextLavishTick);
    }

    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (!queue.HasPendingDrops || !map.IsHashIntervalTick(CheckIntervalTicks))
            return;

        ProcessDueDrops();
    }

    internal void ForwardPendingMeals()
    {
        if (!HasPendingDrops)
            return;

        Map youngest = null;
        foreach (Map candidate in Find.Maps)
        {
            if (candidate != map && candidate.IsPlayerHome &&
                (youngest == null || candidate.generationTick > youngest.generationTick))
                youngest = candidate;
        }

        var recipient = youngest?.GetComponent<BiomeMealRewardMapComponent>();
        if (recipient == null)
            return;

        IntVec3 dropSpot = recipient.FindDropSpot();
        if (!dropSpot.IsValid || !dropSpot.InBounds(recipient.map))
            return;

        Faction empire = ImperialLogisticsUtility.GetEmpireFaction();
        recipient.DeliverMeals(ThingDefOf.MealSurvivalPack, SurvivalMealsRemaining, 0, empire, dropSpot);
        recipient.DeliverMeals(LavishMealDef ?? ThingDefOf.MealSurvivalPack, LavishMealsRemaining, 0, empire, dropSpot);
        queue.LoadState(0, 0, -1, -1);
    }

    private void ProcessDueDrops()
    {
        Settings settings = PoluxKeeper.Settings;
        if (settings == null || !settings.enableBiomeMealRewards)
            return;

        if (map == null || !map.IsPlayerHome)
            return;

        Faction empire = ImperialLogisticsUtility.GetEmpireFaction();
        if (empire != null && empire.HostileTo(Faction.OfPlayer))
            return;

        if (IsToxicRainActive())
            return;

        IntVec3 dropSpot = FindDropSpot();
        if (!dropSpot.IsValid || !dropSpot.InBounds(map))
            return;

        int now = Find.TickManager?.TicksGame ?? 0;

        int survivalDrop = queue.TryTakeDueSurvivalDrop(
            now,
            settings.biomeSurvivalMealBatch,
            settings.biomeSurvivalMealCadenceDays,
            weatherBlocked: false);
        if (survivalDrop > 0)
            DeliverMeals(ThingDefOf.MealSurvivalPack, survivalDrop, queue.SurvivalMealsRemaining, empire, dropSpot);

        int lavishDrop = queue.TryTakeDueLavishDrop(
            now,
            settings.biomeLavishMealBatch,
            settings.biomeLavishMealCadenceDays,
            weatherBlocked: false);
        if (lavishDrop > 0)
        {
            ThingDef lavishDef = LavishMealDef ?? ThingDefOf.MealSurvivalPack;
            DeliverMeals(lavishDef, lavishDrop, queue.LavishMealsRemaining, empire, dropSpot);
        }
    }

    private void DeliverMeals(
        ThingDef mealDef,
        int count,
        int remainingAfterDrop,
        Faction empire,
        IntVec3 dropSpot)
    {
        if (mealDef == null || count <= 0 || map == null)
            return;

        var things = new List<Thing>();
        int remaining = count;
        int stackLimit = mealDef.stackLimit > 0 ? mealDef.stackLimit : 10;
        while (remaining > 0)
        {
            int stack = Math.Min(remaining, stackLimit);
            Thing meal = ThingMaker.MakeThing(mealDef);
            meal.stackCount = stack;
            things.Add(meal);
            remaining -= stack;
        }

        DropPodUtility.DropThingsNear(
            dropSpot,
            map,
            things,
            openDelay: 110,
            canInstaDropDuringInit: false,
            leaveSlag: false,
            canRoofPunch: false,
            forbid: false,
            allowFogged: false,
            faction: empire);

        map.GetComponent<EcoQuestMapComponent>()
            ?.NoteBiomeMealsDelivered(isLavish: mealDef != ThingDefOf.MealSurvivalPack, count);

        string body = remainingAfterDrop > 0
            ? "PoluxKeeper_BiomeMealDropWithRemaining".Translate(count, mealDef.label, remainingAfterDrop)
            : "PoluxKeeper_BiomeMealDropFinal".Translate(count, mealDef.label);

        Find.LetterStack?.ReceiveLetter(
            "PoluxKeeper_BiomeMealDropLetterLabel".Translate(),
            body,
            LetterDefOf.PositiveEvent,
            new LookTargets(dropSpot, map));
    }

    private IntVec3 FindDropSpot()
    {
        // Prefer dropping near a commissioned Imperial facility on this map if present.
        IntVec3 anchor = IntVec3.Invalid;
        if (map.listerBuildings != null)
        {
            List<Building> buildings = map.listerBuildings.allBuildingsColonist;
            for (int i = 0; i < buildings.Count; i++)
            {
                Building b = buildings[i];
                if (b == null || b.Destroyed)
                    continue;
                if (b is Building_ImperialReceivingBeacon || b is Building_ImperialDispatchTerminal)
                {
                    anchor = b.Position;
                    break;
                }
            }
        }

        if (anchor.IsValid && DropCellFinder.TryFindDropSpotNear(
                anchor,
                map,
                out IntVec3 nearSpot,
                allowFogged: false,
                canRoofPunch: false,
                allowIndoors: false))
        {
            return nearSpot;
        }

        return DropCellFinder.TradeDropSpot(map);
    }

    private bool IsToxicRainActive()
    {
        WeatherDef curWeather = map.weatherManager?.curWeather;
        WeatherDef rainWeather = ToxicRainWeatherDef;
        if (rainWeather != null && curWeather == rainWeather)
            return true;
        WeatherDef stormWeather = SaturationStormWeatherDef;
        if (stormWeather != null && curWeather == stormWeather)
            return true;

        GameConditionManager conditionManager = map.gameConditionManager;
        if (conditionManager == null)
            return false;

        GameConditionDef incidentDef = PoluxKeeperDefOf.ToxicRain;
        GameConditionDef weatherDef = PoluxKeeperDefOf.ToxicRainWeather;
        GameConditionDef saturationDef = PoluxKeeperDefOf.SaturationStorm;

        activeConditionsBuffer.Clear();
        try
        {
            conditionManager.GetAllGameConditionsAffectingMap(map, activeConditionsBuffer);
            for (int i = 0; i < activeConditionsBuffer.Count; i++)
            {
                GameConditionDef def = activeConditionsBuffer[i]?.def;
                if (def == null)
                    continue;
                if ((incidentDef != null && def == incidentDef)
                    || (weatherDef != null && def == weatherDef)
                    || (saturationDef != null && def == saturationDef))
                {
                    return true;
                }
            }
        }
        finally
        {
            activeConditionsBuffer.Clear();
        }

        return false;
    }

    private static WeatherDef ToxicRainWeatherDef
    {
        get
        {
            if (!lookedUpToxicRainWeather)
            {
                lookedUpToxicRainWeather = true;
                toxicRainWeatherDef = DefDatabase<WeatherDef>.GetNamedSilentFail("ToxicRain");
            }
            return toxicRainWeatherDef;
        }
    }

    private static WeatherDef SaturationStormWeatherDef
    {
        get
        {
            if (!lookedUpSaturationStormWeather)
            {
                lookedUpSaturationStormWeather = true;
                saturationStormWeatherDef = DefDatabase<WeatherDef>.GetNamedSilentFail("SaturationStorm");
            }
            return saturationStormWeatherDef;
        }
    }

    private static ThingDef LavishMealDef
    {
        get
        {
            if (!lookedUpLavishMealDef)
            {
                lookedUpLavishMealDef = true;
                lavishMealDef = DefDatabase<ThingDef>.GetNamedSilentFail("MealLavish");
            }
            return lavishMealDef;
        }
    }
}
