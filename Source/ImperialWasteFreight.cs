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
using System.Text;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Persistent world-map representation of an in-transit or holding Imperial
// wastepack freight flight. Supports planet-wide routes without vanilla's
// 70-tile shuttle range cap and keeps cargo visible and recoverable when held.
public sealed class WorldObject_ImperialWasteFreight : WorldObject
{
    private int shipmentId = -1;
    private PlanetTile originTile = PlanetTile.Invalid;
    private PlanetTile destinationTile = PlanetTile.Invalid;

    public int ShipmentId => shipmentId;

    public void Initialize(int id, PlanetTile fromTile, PlanetTile toTile)
    {
        shipmentId = id;
        originTile = fromTile;
        destinationTile = toTile;
    }

    public void ConfigureFlight(PlanetTile fromTile, PlanetTile toTile)
    {
        originTile = fromTile;
        destinationTile = toTile;
    }

    private ImperialShipmentEntry cachedEntry;

    private ImperialShipmentEntry GetEntry()
    {
        if (cachedEntry != null && cachedEntry.ShipmentId == shipmentId)
            return cachedEntry;
        cachedEntry = ImperialLogisticsUtility.WorldLogistics?.Ledger.Find(shipmentId);
        return cachedEntry;
    }

    public override Vector3 DrawPos
    {
        get
        {
            ImperialShipmentEntry entry = GetEntry();
            if (entry == null || entry.State != ImperialShipmentState.InTransit ||
                !originTile.Valid || !destinationTile.Valid)
            {
                return base.DrawPos;
            }

            int duration = entry.ArrivalTick - entry.DepartureTick;
            if (duration <= 0)
                return Find.WorldGrid.GetTileCenter(destinationTile);

            float pct = Mathf.Clamp01(
                (float)(Find.TickManager.TicksGame - entry.DepartureTick) / duration);
            Vector3 start = Find.WorldGrid.GetTileCenter(originTile);
            Vector3 end = Find.WorldGrid.GetTileCenter(destinationTile);
            return Vector3.Slerp(start, end, pct);
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref shipmentId, "shipmentId", -1);
        Scribe_Values.Look(ref originTile, "originTile", PlanetTile.Invalid);
        Scribe_Values.Look(ref destinationTile, "destinationTile", PlanetTile.Invalid);
    }

    public override string GetInspectString()
    {
        var sb = new StringBuilder();
        ImperialShipmentEntry entry = ImperialLogisticsUtility.WorldLogistics?.Ledger.Find(shipmentId);
        if (entry == null)
            return base.GetInspectString();

        Settlement origin = ImperialLogisticsUtility.FindSettlementById(entry.OriginSettlementId);
        Settlement dest = ImperialLogisticsUtility.FindSettlementById(entry.DestinationSettlementId);
        string originName = origin != null ? origin.LabelCap : "?";
        string destName = dest != null ? dest.LabelCap : "?";

        sb.AppendLine("PoluxKeeper_ImperialFreight_Cargo".Translate(entry.PackCount, entry.ShipmentId));
        sb.AppendLine("PoluxKeeper_ImperialFreight_Route".Translate(originName, destName));

        if (entry.State == ImperialShipmentState.InTransit)
        {
            int ticksLeft = Mathf.Max(0, entry.ArrivalTick - Find.TickManager.TicksGame);
            sb.Append("PoluxKeeper_ImperialFreight_ETA".Translate(ticksLeft.ToStringTicksToPeriod()));
        }
        else if (entry.State == ImperialShipmentState.Holding)
        {
            sb.Append("PoluxKeeper_ImperialFreight_Holding".Translate(
                ImperialLogisticsUtility.HoldReasonText(entry.HoldReason)));
        }

        return sb.ToString().TrimEnd();
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo g in base.GetGizmos())
            yield return g;

        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        ImperialShipmentEntry entry = logistics?.Ledger.Find(shipmentId);
        if (entry == null || entry.State != ImperialShipmentState.Holding)
            yield break;

        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_RetryDelivery".Translate(),
            defaultDesc = "PoluxKeeper_ImperialGizmo_RetryDeliveryDesc".Translate(),
            icon = TexCommand.DesirePower,
            action = () =>
            {
                if (!logistics.TryDeliverShipment(entry))
                {
                    Messages.Message(
                        "PoluxKeeper_ImperialFreight_Holding".Translate(
                            ImperialLogisticsUtility.HoldReasonText(entry.HoldReason)),
                        this,
                        MessageTypeDefOf.RejectInput,
                        historical: false);
                }
            }
        };

        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_Reroute".Translate(),
            defaultDesc = "PoluxKeeper_ImperialGizmo_RerouteDesc".Translate(),
            icon = TexCommand.Attack,
            action = () => BeginRerouteTargeting(entry)
        };
    }

    public static void BeginRerouteTargeting(ImperialShipmentEntry entry)
    {
        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        if (entry == null || logistics == null)
            return;

        CameraJumper.TryJump(CameraJumper.GetWorldTarget(
            ImperialLogisticsUtility.FindSettlementById(entry.DestinationSettlementId)
            ?? ImperialLogisticsUtility.FindSettlementById(entry.OriginSettlementId)));

        Find.WorldTargeter.BeginTargeting(
            target =>
            {
                Settlement dest = target.WorldObject as Settlement;
                if (!logistics.IsValidReceivingDestination(entry.OriginSettlementId, dest))
                {
                    Messages.Message(
                        "PoluxKeeper_ImperialDest_Invalid".Translate(),
                        MessageTypeDefOf.RejectInput,
                        historical: false);
                    return false;
                }
                return logistics.TryRerouteHoldingShipment(entry.ShipmentId, dest);
            },
            canTargetTiles: false,
            mouseAttachment: null,
            closeWorldTabWhenFinished: false,
            onUpdate: null,
            extraLabelGetter: target =>
            {
                Settlement dest = target.WorldObject as Settlement;
                if (dest == null)
                    return null;
                return logistics.IsValidReceivingDestination(entry.OriginSettlementId, dest)
                    ? "PoluxKeeper_ImperialDest_ValidLabel".Translate(dest.LabelCap)
                    : "PoluxKeeper_ImperialDest_InvalidLabel".Translate();
            },
            canSelectTarget: target =>
                target.WorldObject is Settlement s &&
                logistics.IsValidReceivingDestination(entry.OriginSettlementId, s));
    }
}
