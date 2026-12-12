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
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Adds a "Select all colonists" checkbox to the top bar of the Pawns tab when
// loading an Imperial passenger shuttle via Dialog_LoadTransporters.
[HarmonyPatch(typeof(Dialog_LoadTransporters), nameof(Dialog_LoadTransporters.DoWindowContents))]
internal static class ImperialShuttleSelectAllColonistsPatch
{
    private const float WindowContentMargin = 17f;
    private const float TabsOffsetY = 67f;
    private const float CaravanInfoHeight = 52f;
    private const float TopBarHeight = 27f;
    private const float SearcherRight = 530f;
    private const float ScrollbarWidth = 16f;
    private const float AdjustColumnWidth = 240f;
    private const float CheckboxSize = 24f;
    private const float CheckboxOffsetInAdjust = 75f; // (AdjustColumnWidth / 2f) - 45f

    private static readonly FieldInfo TabField =
        AccessTools.Field(typeof(Dialog_LoadTransporters), "tab");

    private static readonly AccessTools.FieldRef<Dialog_LoadTransporters, List<CompTransporter>> TransportersRef =
        CreateFieldRef<List<CompTransporter>>("transporters");

    private static readonly AccessTools.FieldRef<Dialog_LoadTransporters, List<TransferableOneWay>> TransferablesRef =
        CreateFieldRef<List<TransferableOneWay>>("transferables");

    private static readonly Action<Dialog_LoadTransporters> NotifyCountToTransferChanged =
        CreateCountChangedDelegate();

    private static AccessTools.FieldRef<Dialog_LoadTransporters, T> CreateFieldRef<T>(string fieldName)
    {
        FieldInfo field = AccessTools.Field(typeof(Dialog_LoadTransporters), fieldName);
        return field == null ? null : AccessTools.FieldRefAccess<Dialog_LoadTransporters, T>(field);
    }

    private static Action<Dialog_LoadTransporters> CreateCountChangedDelegate()
    {
        MethodInfo method = AccessTools.Method(typeof(Dialog_LoadTransporters), "CountToTransferChanged");
        return method == null ? null : AccessTools.MethodDelegate<Action<Dialog_LoadTransporters>>(method);
    }

    private static void Postfix(Dialog_LoadTransporters __instance)
    {
        if (__instance == null || TabField == null || TransportersRef == null || TransferablesRef == null)
            return;

        // Tab.Pawns == 0
        if (Convert.ToInt32(TabField.GetValue(__instance)) != 0)
            return;

        List<CompTransporter> transporters = TransportersRef(__instance);
        if (!IsImperialPassengerShuttleDialog(transporters))
            return;

        List<TransferableOneWay> colonists = CollectInteractiveColonists(TransferablesRef(__instance));
        if (colonists.Count == 0)
            return;

        bool allSelected = AreAllSelected(colonists);
        bool newSelected = allSelected;

        // Dialog_LoadTransporters overrides Margin => 0f and mutates its inRect parameter
        // internally, so derive the unmutated dialog bounds from windowRect.AtZero().
        Rect dialogRect = __instance.windowRect.AtZero();
        if (!TryDrawCheckbox(transporters[0], dialogRect, ref newSelected))
            return;

        if (newSelected != allSelected)
        {
            ApplySelection(colonists, newSelected);
            NotifyCountToTransferChanged?.Invoke(__instance);
        }
    }

    private static bool IsImperialPassengerShuttleDialog(List<CompTransporter> transporters) =>
        transporters != null && transporters.Any(t =>
            t is CompImperialPassengerTransporter ||
            t?.parent?.GetComp<CompImperialPassengerShuttle>() != null);

    private static List<TransferableOneWay> CollectInteractiveColonists(List<TransferableOneWay> transferables)
    {
        var colonists = new List<TransferableOneWay>();
        if (transferables == null)
            return colonists;

        for (int i = 0; i < transferables.Count; i++)
        {
            TransferableOneWay trad = transferables[i];
            if (trad != null && trad.Interactive && trad.HasAnyThing &&
                trad.AnyThing is Pawn pawn && pawn.IsFreeNonSlaveColonist)
            {
                colonists.Add(trad);
            }
        }
        return colonists;
    }

    private static bool AreAllSelected(List<TransferableOneWay> colonists)
    {
        for (int i = 0; i < colonists.Count; i++)
        {
            if (colonists[i].CountToTransfer < colonists[i].GetMaximumToTransfer())
                return false;
        }
        return true;
    }

    private static void ApplySelection(List<TransferableOneWay> colonists, bool selectAll)
    {
        for (int i = 0; i < colonists.Count; i++)
        {
            TransferableOneWay trad = colonists[i];
            int target = selectAll ? trad.GetMaximumToTransfer() : trad.GetMinimumToTransfer();
            if (trad.CountToTransfer != target && trad.CanAdjustTo(target).Accepted)
                trad.AdjustTo(target);
        }
    }

    private static bool TryDrawCheckbox(
        CompTransporter firstTransporter, Rect inRect, ref bool checkOn)
    {
        float yOffset = TabsOffsetY;
        if (firstTransporter.Props.showOverallStats &&
            firstTransporter.Map != null && firstTransporter.Map.Tile.Valid)
        {
            yOffset += CaravanInfoHeight;
        }

        float contentLeft = inRect.x + WindowContentMargin;
        float contentTop = inRect.y + yOffset + WindowContentMargin;
        float contentWidth = inRect.width - WindowContentMargin * 2f;

        // Align the checkbox directly above each pawn row's checkbox column.
        float checkboxLeft = contentLeft + (contentWidth - ScrollbarWidth) - AdjustColumnWidth + CheckboxOffsetInAdjust;
        float checkboxRight = checkboxLeft + CheckboxSize;
        float minLeft = contentLeft + SearcherRight + 12f;

        string label = "PoluxKeeper_Shuttle_SelectAllColonists".Translate();
        GameFont prevFont = Text.Font;
        TextAnchor prevAnchor = Text.Anchor;
        try
        {
            Text.Font = GameFont.Small;
            float labelWidth = Text.CalcSize(label).x + 4f;
            float controlWidth = Mathf.Min(checkboxRight - minLeft, labelWidth + 8f + CheckboxSize);
            if (controlWidth <= CheckboxSize)
                return false;

            var controlRect = new Rect(checkboxRight - controlWidth, contentTop, controlWidth, TopBarHeight);
            Widgets.DrawHighlightIfMouseover(controlRect);
            TooltipHandler.TipRegion(controlRect, "PoluxKeeper_Shuttle_SelectAllColonistsDesc".Translate());
            Widgets.CheckboxLabeled(controlRect, label, ref checkOn);
            return true;
        }
        finally
        {
            Text.Font = prevFont;
            Text.Anchor = prevAnchor;
        }
    }
}
