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
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

public sealed class ImperialCivicReclamationMapComponent : MapComponent
{
    private bool hasCompound;
    private IntVec3 compoundOrigin = IntVec3.Invalid;
    private Rot4 compoundRotation = Rot4.North;
    private int compoundColonistCount;
    private int highestBuiltTier;
    private CivicReclamationStatus reclamationStatus = CivicReclamationStatus.None;

    public bool HasCompound => hasCompound;
    public IntVec3 CompoundOrigin => compoundOrigin;
    public Rot4 CompoundRotation => compoundRotation;
    public int CompoundColonistCount => compoundColonistCount;
    public int HighestBuiltTier => highestBuiltTier;
    public CivicReclamationStatus ReclamationStatus => reclamationStatus;

    public ImperialCivicReclamationMapComponent(Map map) : base(map) { }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref hasCompound, "hasCompound", false);
        Scribe_Values.Look(ref compoundOrigin, "compoundOrigin", IntVec3.Invalid);
        Scribe_Values.Look(ref compoundRotation, "compoundRotation", Rot4.North);
        Scribe_Values.Look(ref compoundColonistCount, "compoundColonistCount", 0);
        Scribe_Values.Look(ref highestBuiltTier, "highestBuiltTier", 0);
        Scribe_Values.Look(ref reclamationStatus, "reclamationStatus", CivicReclamationStatus.None);
    }

    public void RecordCompound(IntVec3 origin, Rot4 rotation, int colonistCount, int builtTier)
    {
        hasCompound = true;
        compoundOrigin = origin;
        compoundRotation = rotation;
        compoundColonistCount = colonistCount;
        if (builtTier > highestBuiltTier)
            highestBuiltTier = builtTier;
        if (reclamationStatus == CivicReclamationStatus.Disassembled)
            reclamationStatus = CivicReclamationStatus.None;
    }

    public void ClearCompoundRecord()
    {
        hasCompound = false;
        compoundOrigin = IntVec3.Invalid;
        compoundRotation = Rot4.North;
        compoundColonistCount = 0;
        highestBuiltTier = 0;
        reclamationStatus = CivicReclamationStatus.None;
    }

    public void MarkDisassemblyComplete()
    {
        reclamationStatus = CivicReclamationStatus.Disassembled;
        hasCompound = false;
    }

    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (!ImperialLogisticsUtility.FeatureAvailable || map == null)
            return;

        int now = Find.TickManager?.TicksGame ?? 0;
        if (now % ImperialCivicConstants.ReclamationCheckIntervalTicks != 0)
            return;

        SyncFromExistingSiteIfNeeded();

        if (reclamationStatus == CivicReclamationStatus.OfferPending)
        {
            if (Find.WindowStack != null && !IsReclamationDialogOpen())
            {
                PresentReclamationOffer();
            }
            return;
        }

        if (!hasCompound)
            return;

        bool serviceOperational =
            ImperialLogisticsUtility.CheckOperationalServiceStatus() == EligibilityRejectionReason.None;
        bool isPlayerSettlement = ImperialLogisticsUtility.IsPlayerSettlementMap(map);
        int pollutedCells = map.pollutionGrid?.TotalPollution ?? -1;

        if (!ImperialCivicRules.ShouldTriggerCivicReclamation(
                ImperialLogisticsUtility.FeatureAvailable,
                serviceOperational,
                isPlayerSettlement,
                hasCivicCompound: HasAnyBuiltCivicContent(),
                reclamationStatus,
                pollutedCells))
        {
            return;
        }

        reclamationStatus = CivicReclamationStatus.OfferPending;
        PresentReclamationOffer();
    }

    private void SyncFromExistingSiteIfNeeded()
    {
        if (hasCompound || map == null)
            return;

        Building_ImperialCivicSite site = FindCivicSiteOnMap();
        if (site == null ||
            site.State == ImperialConstructionState.Cancelled ||
            site.State == ImperialConstructionState.Disassembling)
        {
            return;
        }

        int tier = Math.Max(site.BuiltUpToTier, site.HasConstructionStarted ? site.ActiveTargetTier : 0);
        RecordCompound(site.Position, site.OriginRotation, site.ColonistCount, tier);
    }

    private bool HasAnyBuiltCivicContent()
    {
        if (highestBuiltTier > 0)
            return true;

        Building_ImperialCivicSite site = FindCivicSiteOnMap();
        return site != null && (site.BuiltUpToTier > 0 || site.HasConstructionStarted);
    }

    private Building_ImperialCivicSite FindCivicSiteOnMap()
    {
        ThingDef siteDef = ImperialLogisticsUtility.CivicSiteDef;
        if (map == null || siteDef == null)
            return null;

        List<Thing> sites = map.listerThings.ThingsOfDef(siteDef);
        for (int i = 0; i < sites.Count; i++)
        {
            if (sites[i] is Building_ImperialCivicSite site && !site.Destroyed && site.Spawned)
                return site;
        }
        return null;
    }

    private bool IsReclamationDialogOpen()
    {
        if (Find.WindowStack == null)
            return false;
        IList<Window> windows = Find.WindowStack.Windows;
        for (int i = 0; i < windows.Count; i++)
        {
            if (windows[i] is Dialog_ImperialCivicReclamation dlg && dlg.Component == this)
                return true;
        }
        return false;
    }

    private void PresentReclamationOffer()
    {
        Find.TickManager?.Pause();
        if (Find.WindowStack == null)
            return;
        Find.WindowStack.Add(new Dialog_ImperialCivicReclamation(this));
    }

    public static float GetGoldMarketValue()
    {
        float value = ThingDefOf.Gold != null ? ThingDefOf.Gold.BaseMarketValue : 0f;
        return value > 0f ? value : ImperialCivicConstants.DefaultGoldMarketValue;
    }

    public int CountAvailableCurrency(ThingDef def)
    {
        if (map == null || def == null)
            return 0;

        int total = 0;
        List<Thing> things = map.listerThings.ThingsOfDef(def);
        for (int i = 0; i < things.Count; i++)
        {
            Thing t = things[i];
            if (t == null || t.Destroyed || !t.Spawned || t.Position.Fogged(map))
                continue;
            total += t.stackCount;
        }
        return total;
    }

    private bool TryConsumeCurrency(ThingDef def, int amount)
    {
        if (amount <= 0)
            return true;
        if (map == null || def == null || CountAvailableCurrency(def) < amount)
            return false;

        int remaining = amount;
        List<Thing> things = new List<Thing>(map.listerThings.ThingsOfDef(def));
        for (int i = 0; i < things.Count && remaining > 0; i++)
        {
            Thing t = things[i];
            if (t == null || t.Destroyed || !t.Spawned || t.Position.Fogged(map))
                continue;

            int take = Math.Min(remaining, t.stackCount);
            Thing taken = t.SplitOff(take);
            taken.Destroy(DestroyMode.Vanish);
            remaining -= take;
        }

        return remaining == 0;
    }

    public bool TryPaySilverBuyout()
    {
        int silverCost = ImperialCivicConstants.BuyoutSilverCost;
        if (!TryConsumeCurrency(ThingDefOf.Silver, silverCost))
            return false;

        CompleteBuyout(
            "PoluxKeeper_ImperialCivic_BuyoutPaidSilver".Translate(silverCost.ToString("N0")));
        return true;
    }

    public bool TryPayGoldBuyout()
    {
        int goldCost = ImperialCivicRules.ComputeGoldBuyoutCount(
            ImperialCivicConstants.BuyoutSilverCost, GetGoldMarketValue());
        if (!TryConsumeCurrency(ThingDefOf.Gold, goldCost))
            return false;

        CompleteBuyout(
            "PoluxKeeper_ImperialCivic_BuyoutPaidGold".Translate(goldCost.ToString("N0")));
        return true;
    }

    public bool TryPayCombinedBuyout()
    {
        int availSilver = CountAvailableCurrency(ThingDefOf.Silver);
        int availGold = CountAvailableCurrency(ThingDefOf.Gold);
        if (!ImperialCivicRules.TryComputeCombinedBuyout(
                availSilver,
                availGold,
                out int silverToPay,
                out int goldToPay,
                ImperialCivicConstants.BuyoutSilverCost,
                GetGoldMarketValue()))
        {
            return false;
        }

        if (silverToPay > availSilver || goldToPay > availGold)
            return false;

        if (!TryConsumeCurrency(ThingDefOf.Silver, silverToPay))
            return false;
        if (!TryConsumeCurrency(ThingDefOf.Gold, goldToPay))
            return false;

        CompleteBuyout(
            "PoluxKeeper_ImperialCivic_BuyoutPaidCombined".Translate(
                silverToPay.ToString("N0"),
                goldToPay.ToString("N0")));
        return true;
    }

    private void CompleteBuyout(TaggedString paymentSummary)
    {
        reclamationStatus = CivicReclamationStatus.PaidToKeep;

        LookTargets look = compoundOrigin.IsValid && compoundOrigin.InBounds(map)
            ? new LookTargets(compoundOrigin, map)
            : LookTargets.Invalid;

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_ImperialCivic_LetterBuyoutTitle".Translate(),
            "PoluxKeeper_ImperialCivic_LetterBuyoutBody".Translate(paymentSummary),
            LetterDefOf.PositiveEvent,
            look);
    }

    public void AcceptDisassembly()
    {
        reclamationStatus = CivicReclamationStatus.Disassembling;

        Building_ImperialCivicSite site = FindCivicSiteOnMap();
        int maxTierInt = Math.Max(highestBuiltTier, 1);

        if (site != null)
        {
            maxTierInt = Math.Max(maxTierInt, Math.Max(site.BuiltUpToTier, site.ActiveTargetTier));
        }
        else
        {
            ThingDef siteDef = ImperialLogisticsUtility.CivicSiteDef;
            if (siteDef != null && compoundOrigin.IsValid && compoundOrigin.InBounds(map))
            {
                site = (Building_ImperialCivicSite)ThingMaker.MakeThing(siteDef);
                site.SetFaction(Faction.OfPlayer);
                GenSpawn.Spawn(site, compoundOrigin, map, compoundRotation, WipeMode.Vanish);
            }
        }

        if (site == null)
        {
            MarkDisassemblyComplete();
            return;
        }

        CivicTier maxTier = (CivicTier)Mathf.Clamp(maxTierInt, (int)CivicTier.MessHall, ImperialCivicConstants.MaxTier);
        site.BeginDisassembly(compoundColonistCount, compoundRotation, maxTier);

        Find.LetterStack.ReceiveLetter(
            "PoluxKeeper_ImperialCivic_LetterReclaimStartTitle".Translate(),
            "PoluxKeeper_ImperialCivic_LetterReclaimStartBody".Translate(),
            LetterDefOf.NeutralEvent,
            new LookTargets(site.Position, map));
    }
}

public sealed class Dialog_ImperialCivicReclamation : Window
{
    private const float ButtonHeight = 38f;
    private const float ButtonGap = 8f;

    public ImperialCivicReclamationMapComponent Component { get; }

    public override Vector2 InitialSize => new Vector2(620f, 450f);

    public Dialog_ImperialCivicReclamation(ImperialCivicReclamationMapComponent component)
    {
        Component = component;
        forcePause = true;
        absorbInputAroundWindow = true;
        closeOnClickedOutside = false;
        closeOnCancel = false;
        closeOnAccept = false;
        doCloseX = false;
    }

    public override void DoWindowContents(Rect inRect)
    {
        int silverCost = ImperialCivicConstants.BuyoutSilverCost;
        float goldValue = ImperialCivicReclamationMapComponent.GetGoldMarketValue();
        int goldCost = ImperialCivicRules.ComputeGoldBuyoutCount(silverCost, goldValue);

        int availSilver = Component.CountAvailableCurrency(ThingDefOf.Silver);
        int availGold = Component.CountAvailableCurrency(ThingDefOf.Gold);

        bool canSilver = ImperialCivicRules.CanAffordSilverBuyout(availSilver, silverCost);
        bool canGold = ImperialCivicRules.CanAffordGoldBuyout(availGold, silverCost, goldValue);
        bool canCombined = ImperialCivicRules.TryComputeCombinedBuyout(
            availSilver, availGold, out int combSilver, out int combGold, silverCost, goldValue);
        bool showCombined = canCombined && combSilver > 0 && combGold > 0;

        float y = inRect.y;

        Text.Font = GameFont.Medium;
        Rect titleRect = new Rect(inRect.x, y, inRect.width, 36f);
        Widgets.Label(titleRect, "PoluxKeeper_ImperialCivic_ReclaimDialogTitle".Translate());
        y += 42f;

        Text.Font = GameFont.Small;
        string body = "PoluxKeeper_ImperialCivic_ReclaimDialogBody".Translate(
            silverCost.ToString("N0"),
            goldCost.ToString("N0"));

        int buttonCount = showCombined ? 4 : 3;
        float buttonsTotalHeight = buttonCount * ButtonHeight + (buttonCount - 1) * ButtonGap;
        float treasuryHeight = 28f;
        float bodyHeight = Math.Max(80f, inRect.height - (y - inRect.y) - treasuryHeight - buttonsTotalHeight - 20f);

        Rect bodyRect = new Rect(inRect.x, y, inRect.width, bodyHeight);
        Widgets.Label(bodyRect, body);
        y += bodyHeight + 6f;

        Rect treasuryRect = new Rect(inRect.x, y, inRect.width, treasuryHeight);
        Color prevColor = GUI.color;
        GUI.color = new Color(0.85f, 0.92f, 1f);
        Widgets.Label(
            treasuryRect,
            "PoluxKeeper_ImperialCivic_ReclaimTreasury".Translate(
                availSilver.ToString("N0"),
                availGold.ToString("N0")));
        GUI.color = prevColor;
        y += treasuryHeight + 8f;

        // 1. Pay Silver
        Rect silverBtn = new Rect(inRect.x, y, inRect.width, ButtonHeight);
        string silverLabel = canSilver
            ? "PoluxKeeper_ImperialCivic_ReclaimPaySilver".Translate(silverCost.ToString("N0")).ToString()
            : "PoluxKeeper_ImperialCivic_ReclaimPaySilverInsufficient".Translate(
                silverCost.ToString("N0"), availSilver.ToString("N0")).ToString();
        if (DrawActionButton(silverBtn, silverLabel, enabled: canSilver))
        {
            if (Component.TryPaySilverBuyout())
                Close();
        }
        y += ButtonHeight + ButtonGap;

        // 2. Pay Gold
        Rect goldBtn = new Rect(inRect.x, y, inRect.width, ButtonHeight);
        string goldLabel = canGold
            ? "PoluxKeeper_ImperialCivic_ReclaimPayGold".Translate(goldCost.ToString("N0")).ToString()
            : "PoluxKeeper_ImperialCivic_ReclaimPayGoldInsufficient".Translate(
                goldCost.ToString("N0"), availGold.ToString("N0")).ToString();
        if (DrawActionButton(goldBtn, goldLabel, enabled: canGold))
        {
            if (Component.TryPayGoldBuyout())
                Close();
        }
        y += ButtonHeight + ButtonGap;

        // 3. Combined Silver + Gold (when affordable as a mix)
        if (showCombined)
        {
            Rect combinedBtn = new Rect(inRect.x, y, inRect.width, ButtonHeight);
            string combinedLabel = "PoluxKeeper_ImperialCivic_ReclaimPayCombined".Translate(
                combSilver.ToString("N0"), combGold.ToString("N0")).ToString();
            if (DrawActionButton(combinedBtn, combinedLabel, enabled: true))
            {
                if (Component.TryPayCombinedBuyout())
                    Close();
            }
            y += ButtonHeight + ButtonGap;
        }

        // 4. Allow Imperial Disassembly
        Rect declineBtn = new Rect(inRect.x, y, inRect.width, ButtonHeight);
        GUI.color = new Color(1f, 0.72f, 0.72f);
        bool clickedDecline = Widgets.ButtonText(
            declineBtn,
            "PoluxKeeper_ImperialCivic_ReclaimDecline".Translate());
        GUI.color = prevColor;
        if (clickedDecline)
        {
            Component.AcceptDisassembly();
            Close();
        }
    }

    private static bool DrawActionButton(Rect rect, string label, bool enabled)
    {
        if (enabled)
            return Widgets.ButtonText(rect, label);

        Color prev = GUI.color;
        GUI.color = new Color(0.65f, 0.65f, 0.65f, 0.85f);
        Widgets.ButtonText(rect, label, drawBackground: true, doMouseoverSound: false, active: false);
        GUI.color = prev;
        return false;
    }
}
