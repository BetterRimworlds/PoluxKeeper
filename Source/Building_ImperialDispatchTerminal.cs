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
using Verse.AI;

namespace BetterRimworlds.PoluxKeeper;

// Commissioned Imperial Waste Dispatch Terminal.
// Assigned Faction.OfPlayer with imperialCommissioned = true so colonists can
// automatically haul wastepacks and the player can configure routes/thresholds
// without triggering Empire theft or hostility mechanics. Zero salvage on dismantle.
public sealed class Building_ImperialDispatchTerminal : Building, IThingHolder
{
    private ThingOwner<Thing> wasteBuffer;
    private int destinationSettlementId = -1;
    private int launchThreshold = ImperialLogisticsConstants.DefaultShipmentThreshold;
    private bool paused;
    private bool imperialCommissioned = true;
    private ImperialTerminalState state = ImperialTerminalState.Commissioned;
    private string blockedReason = string.Empty;

    public int DestinationSettlementId => destinationSettlementId;
    public int LaunchThreshold => ImperialShipmentRules.ClampThreshold(launchThreshold);
    public bool Paused => paused;
    public bool ImperialCommissioned => imperialCommissioned;
    public ImperialTerminalState State => state;
    public string BlockedReason => blockedReason;

    public int BufferedWastepackCount
    {
        get
        {
            ThingDef wp = PoluxWasteUtility.WastepackDef;
            if (wp == null || wasteBuffer == null)
                return 0;
            return wasteBuffer.TotalStackCountOfDef(wp);
        }
    }

    public int RemainingBufferCapacity =>
        Mathf.Max(0, ImperialLogisticsConstants.MaxTerminalBufferPacks - BufferedWastepackCount);

    public bool CanAcceptWastepackLoading
    {
        get
        {
            if (Destroyed || !Spawned || Map == null || paused)
                return false;
            if (ImperialLogisticsUtility.CheckOperationalServiceStatus() != EligibilityRejectionReason.None)
                return false;
            if (RemainingBufferCapacity <= 0)
                return false;
            return HasValidDestination();
        }
    }

    public Building_ImperialDispatchTerminal()
    {
        wasteBuffer = new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
    }

    public ThingOwner GetDirectlyHeldThings() => wasteBuffer;

    public void GetChildHolders(List<IThingHolder> outChildren)
    {
        ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
    }

    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        Settlement origin = ImperialLogisticsUtility.SettlementForMap(map);
        if (origin != null)
        {
            ImperialLogisticsUtility.WorldLogistics?.RegisterFacility(
                origin.ID, map.uniqueID, ImperialFacilityRole.Dispatch);
        }
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        Map prevMap = Map;
        IntVec3 pos = Position;

        // Never destroy buffered wastepacks on terminal destruction/removal;
        // drop them physically on the map so waste is strictly conserved.
        if (mode != DestroyMode.Vanish && prevMap != null && wasteBuffer != null && wasteBuffer.Count > 0)
            wasteBuffer.TryDropAll(pos, prevMap, ThingPlaceMode.Near);

        Settlement origin = ImperialLogisticsUtility.SettlementForMap(prevMap);
        if (origin != null && mode != DestroyMode.Vanish)
        {
            ImperialLogisticsUtility.WorldLogistics?.UnregisterFacility(
                origin.ID, ImperialFacilityRole.Dispatch);
        }

        base.DeSpawn(mode);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Deep.Look(ref wasteBuffer, "wasteBuffer", this);
        Scribe_Values.Look(ref destinationSettlementId, "destinationSettlementId", -1);
        Scribe_Values.Look(ref launchThreshold, "launchThreshold", ImperialLogisticsConstants.DefaultShipmentThreshold);
        Scribe_Values.Look(ref paused, "paused", false);
        Scribe_Values.Look(ref imperialCommissioned, "imperialCommissioned", true);
        Scribe_Values.Look(ref state, "state", ImperialTerminalState.Commissioned);
        Scribe_Values.Look(ref blockedReason, "blockedReason", string.Empty);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            wasteBuffer ??= new ThingOwner<Thing>(this, oneStackOnly: false, LookMode.Deep);
            launchThreshold = ImperialShipmentRules.ClampThreshold(launchThreshold);
        }
    }

    // Strict wastepack-only intake API. Rejects all non-wastepack items.
    public int TryAcceptWastepack(Thing thing, int count)
    {
        if (!ImperialLogisticsUtility.IsWastepack(thing) || count <= 0)
            return 0;

        int space = RemainingBufferCapacity;
        if (space <= 0)
            return 0;

        int take = Mathf.Min(count, Mathf.Min(thing.stackCount, space));
        if (take <= 0)
            return 0;

        return wasteBuffer.TryAddOrTransfer(thing, take, canMergeWithExistingStacks: true);
    }

    // Atomically consumes exactly `count` wastepacks from the terminal buffer.
    // Returns false without modifying the buffer if fewer than `count` exist.
    public bool TryConsumeExactWastepacks(int count)
    {
        if (count <= 0 || BufferedWastepackCount < count)
            return false;

        int remaining = count;
        for (int i = wasteBuffer.Count - 1; i >= 0 && remaining > 0; i--)
        {
            Thing t = wasteBuffer[i];
            if (!ImperialLogisticsUtility.IsWastepack(t))
                continue;

            if (t.stackCount <= remaining)
            {
                remaining -= t.stackCount;
                wasteBuffer.Remove(t);
                t.Destroy(DestroyMode.Vanish);
            }
            else
            {
                t.stackCount -= remaining;
                remaining = 0;
            }
        }

        return remaining == 0;
    }

    public int UnloadAllWastepacks()
    {
        if (wasteBuffer == null || wasteBuffer.Count == 0 || !Spawned || Map == null)
            return 0;

        int count = BufferedWastepackCount;
        wasteBuffer.TryDropAll(Position, Map, ThingPlaceMode.Near);
        UpdateStateAndAutoLaunch();
        return count;
    }

    public void PlayDepartureEffect()
    {
        if (Map == null || !Spawned)
            return;

        FleckMaker.ThrowSmoke(DrawPos, Map, 2.5f);
        FleckMaker.ThrowMicroSparks(DrawPos, Map);
        ThingDef leavingDef = DefDatabase<ThingDef>.GetNamedSilentFail("PoluxKeeper_ImperialDropPodLeaving");
        if (leavingDef != null && Position.InBounds(Map))
            SkyfallerMaker.SpawnSkyfaller(leavingDef, Position, Map);
    }

    private const int DestinationCacheTicks = 60;
    private int cachedDestCheckTick = -1;
    private int cachedDestSettlementId = -2;
    private bool cachedDestValid;

    public bool HasValidDestination()
    {
        int now = Find.TickManager?.TicksGame ?? -1;
        if (now >= 0 &&
            cachedDestCheckTick >= 0 &&
            now >= cachedDestCheckTick &&
            now - cachedDestCheckTick < DestinationCacheTicks &&
            cachedDestSettlementId == destinationSettlementId)
        {
            return cachedDestValid;
        }

        Settlement origin = ImperialLogisticsUtility.SettlementForMap(Map);
        Settlement dest = ImperialLogisticsUtility.FindSettlementById(destinationSettlementId);
        bool valid = origin != null && dest != null &&
            (ImperialLogisticsUtility.WorldLogistics?.IsValidReceivingDestination(origin.ID, dest) ?? false);

        cachedDestCheckTick = now;
        cachedDestSettlementId = destinationSettlementId;
        cachedDestValid = valid;
        return valid;
    }

    public override void TickRare()
    {
        base.TickRare();
        if (!Spawned || Destroyed || Map == null)
            return;

        cachedDestCheckTick = -1;
        UpdateStateAndAutoLaunch();
    }

    private void UpdateStateAndAutoLaunch()
    {
        blockedReason = string.Empty;

        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
        {
            state = ImperialTerminalState.Suspended;
            blockedReason = ImperialLogisticsUtility.RejectionReasonText(serviceStatus, Map);
            return;
        }

        if (paused)
        {
            state = ImperialTerminalState.Paused;
            return;
        }

        if (!HasValidDestination())
        {
            state = ImperialTerminalState.Blocked;
            blockedReason = "PoluxKeeper_ImperialBlock_NoDestination".Translate();
            return;
        }

        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        Settlement origin = ImperialLogisticsUtility.SettlementForMap(Map);
        int buffered = BufferedWastepackCount;

        if (buffered >= LaunchThreshold && logistics != null)
        {
            if (logistics.TryLaunchShipment(this, manualLaunch: false, out string reason))
            {
                state = ImperialTerminalState.InTransit;
                return;
            }

            state = ImperialTerminalState.Blocked;
            blockedReason = reason;
            return;
        }

        if (origin != null && logistics != null && logistics.Ledger.CountActiveFrom(origin.ID) > 0)
        {
            state = ImperialTerminalState.InTransit;
        }
        else if (buffered >= ImperialLogisticsConstants.MinShipmentPacks)
        {
            state = ImperialTerminalState.Ready;
        }
        else if (buffered > 0)
        {
            state = ImperialTerminalState.Loading;
        }
        else
        {
            state = ImperialTerminalState.Commissioned;
        }
    }

    public override string GetInspectString()
    {
        var sb = new StringBuilder();
        string baseStr = base.GetInspectString();
        if (!string.IsNullOrEmpty(baseStr))
            sb.AppendLine(baseStr);

        sb.AppendLine("PoluxKeeper_ImperialTerminal_State".Translate(state.ToString()));
        sb.AppendLine("PoluxKeeper_ImperialTerminal_Buffer".Translate(
            BufferedWastepackCount,
            LaunchThreshold,
            ImperialLogisticsConstants.MaxTerminalBufferPacks));

        Settlement dest = ImperialLogisticsUtility.FindSettlementById(destinationSettlementId);
        string destName = HasValidDestination() && dest != null
            ? dest.LabelCap.ToString()
            : "PoluxKeeper_ImperialTerminal_NoDest".Translate().ToString();
        sb.AppendLine("PoluxKeeper_ImperialTerminal_Dest".Translate(destName));

        Settlement origin = ImperialLogisticsUtility.SettlementForMap(Map);
        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;
        if (origin != null && logistics != null)
        {
            int active = logistics.Ledger.CountActiveFrom(origin.ID);
            if (active > 0)
                sb.AppendLine("PoluxKeeper_ImperialTerminal_ActiveShipments".Translate(active));

            ImperialCivicProgressRecord civic = logistics.GetCivicProgress(origin.ID);
            int shipped = civic != null ? civic.cumulativeShippedPacks : 0;
            CivicTier unlockedTier = ImperialCivicRules.ComputeUnlockedTier(shipped, Map.Area);
            CivicTier nextTier = ImperialCivicRules.GetNextTier(unlockedTier);
            if (nextTier == CivicTier.None)
            {
                sb.AppendLine("PoluxKeeper_ImperialCivic_InspectAllTiersAwarded".Translate());
            }
            else
            {
                int threshold = ImperialLogisticsWorldComponent.GetCivicThresholdForMap(Map, nextTier);
                sb.AppendLine("PoluxKeeper_ImperialCivic_InspectTierProgress".Translate(
                    (int)nextTier,
                    ImperialCivicConstructionUtility.TierLabel(nextTier),
                    shipped.ToString("N0"),
                    threshold.ToString("N0")));
            }
        }

        if (!string.IsNullOrEmpty(blockedReason))
            sb.AppendLine("PoluxKeeper_ImperialTerminal_Blocked".Translate(blockedReason));

        return sb.ToString().TrimEnd();
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        foreach (Gizmo g in base.GetGizmos())
            yield return g;

        Settlement origin = ImperialLogisticsUtility.SettlementForMap(Map);
        ImperialLogisticsWorldComponent logistics = ImperialLogisticsUtility.WorldLogistics;

        // 1. Select receiving settlement on world map
        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_SelectDest".Translate(),
            defaultDesc = "PoluxKeeper_ImperialGizmo_SelectDestDesc".Translate(),
            icon = TexCommand.Attack,
            action = () => BeginDestinationTargeting(origin, logistics)
        };

        // 2. Configure launch threshold in [250, 500]
        yield return new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_Threshold".Translate(LaunchThreshold),
            defaultDesc = "PoluxKeeper_ImperialGizmo_ThresholdDesc".Translate(
                ImperialLogisticsConstants.MinShipmentPacks,
                ImperialLogisticsConstants.MaxShipmentPacks),
            icon = TexCommand.ForbidOff,
            action = () =>
            {
                var options = new List<FloatMenuOption>();
                int[] presets = { 250, 300, 350, 400, 450, 500 };
                for (int i = 0; i < presets.Length; i++)
                {
                    int val = presets[i];
                    options.Add(new FloatMenuOption(
                        "PoluxKeeper_ImperialGizmo_ThresholdOption".Translate(val),
                        () => launchThreshold = ImperialShipmentRules.ClampThreshold(val)));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
        };

        // 3. Pause / Resume shipping
        yield return new Command_Toggle
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_PauseShipping".Translate(),
            defaultDesc = "PoluxKeeper_ImperialGizmo_PauseShippingDesc".Translate(),
            icon = TexCommand.PauseCaravan,
            isActive = () => paused,
            toggleAction = () =>
            {
                paused = !paused;
                UpdateStateAndAutoLaunch();
            }
        };

        // 4. Manual early launch (enforces 100 minimum & receiver capacity)
        var launchCmd = new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_LaunchNow".Translate(),
            defaultDesc = "PoluxKeeper_ImperialGizmo_LaunchNowDesc".Translate(
                ImperialLogisticsConstants.MinEarlyShipmentPacks,
                ImperialLogisticsConstants.MaxShipmentPacks),
            icon = CompLaunchable.LaunchCommandTex,
            action = () =>
            {
                if (logistics != null && !logistics.TryLaunchShipment(this, manualLaunch: true, out string reason))
                {
                    Messages.Message(reason, this, MessageTypeDefOf.RejectInput, historical: false);
                }
            }
        };

        EligibilityRejectionReason serviceStatus = ImperialLogisticsUtility.CheckOperationalServiceStatus();
        if (serviceStatus != EligibilityRejectionReason.None)
            launchCmd.Disable(ImperialLogisticsUtility.RejectionReasonText(serviceStatus, Map));
        else if (!HasValidDestination())
            launchCmd.Disable("PoluxKeeper_ImperialBlock_NoDestination".Translate());
        else if (BufferedWastepackCount < ImperialLogisticsConstants.MinEarlyShipmentPacks)
            launchCmd.Disable("PoluxKeeper_ImperialBlock_BelowMin".Translate(
                BufferedWastepackCount, ImperialLogisticsConstants.MinEarlyShipmentPacks));

        yield return launchCmd;

        // 5. Unload all buffered wastepacks onto the ground near the terminal
        var unloadCmd = new Command_Action
        {
            defaultLabel = "PoluxKeeper_ImperialGizmo_UnloadAll".Translate(),
            defaultDesc = "PoluxKeeper_ImperialGizmo_UnloadAllDesc".Translate(),
            icon = ContentFinder<Texture2D>.Get("UI/Commands/PodEject", reportFailure: false) ?? TexCommand.ClearPrioritizedWork,
            action = () => UnloadAllWastepacks()
        };
        if (BufferedWastepackCount <= 0)
            unloadCmd.Disable("PoluxKeeper_ImperialGizmo_UnloadAllEmpty".Translate());
        yield return unloadCmd;

        // 6. Manage any Holding shipments originating from this settlement
        if (origin != null && logistics != null)
        {
            List<ImperialShipmentEntry> holding = logistics.GetHoldingShipmentsForOrigin(origin.ID);
            if (holding.Count > 0)
            {
                yield return new Command_Action
                {
                    defaultLabel = "PoluxKeeper_ImperialGizmo_ManageHolding".Translate(holding.Count),
                    defaultDesc = "PoluxKeeper_ImperialGizmo_ManageHoldingDesc".Translate(),
                    icon = TexCommand.RearmTrap,
                    action = () =>
                    {
                        var options = new List<FloatMenuOption>();
                        for (int i = 0; i < holding.Count; i++)
                        {
                            ImperialShipmentEntry entry = holding[i];
                            options.Add(new FloatMenuOption(
                                "PoluxKeeper_ImperialGizmo_RetryEntry".Translate(entry.ShipmentId, entry.PackCount),
                                () => logistics.TryDeliverShipment(entry)));
                            options.Add(new FloatMenuOption(
                                "PoluxKeeper_ImperialGizmo_RerouteEntry".Translate(entry.ShipmentId, entry.PackCount),
                                () => WorldObject_ImperialWasteFreight.BeginRerouteTargeting(entry)));
                        }
                        Find.WindowStack.Add(new FloatMenu(options));
                    }
                };
            }
        }
    }

    private void BeginDestinationTargeting(Settlement origin, ImperialLogisticsWorldComponent logistics)
    {
        if (origin == null || logistics == null)
            return;

        CameraJumper.TryJump(CameraJumper.GetWorldTarget(this));
        Find.WorldTargeter.BeginTargeting(
            target =>
            {
                Settlement dest = target.WorldObject as Settlement;
                if (!logistics.IsValidReceivingDestination(origin.ID, dest))
                {
                    Messages.Message(
                        "PoluxKeeper_ImperialDest_Invalid".Translate(),
                        MessageTypeDefOf.RejectInput,
                        historical: false);
                    return false;
                }

                destinationSettlementId = dest.ID;
                UpdateStateAndAutoLaunch();
                Messages.Message(
                    "PoluxKeeper_ImperialMsg_DestAssigned".Translate(dest.LabelCap),
                    new GlobalTargetInfo(dest),
                    MessageTypeDefOf.NeutralEvent,
                    historical: false);
                return true;
            },
            canTargetTiles: false,
            mouseAttachment: null,
            closeWorldTabWhenFinished: true,
            onUpdate: null,
            extraLabelGetter: target =>
            {
                Settlement dest = target.WorldObject as Settlement;
                if (dest == null)
                    return null;
                return logistics.IsValidReceivingDestination(origin.ID, dest)
                    ? "PoluxKeeper_ImperialDest_ValidLabel".Translate(dest.LabelCap)
                    : "PoluxKeeper_ImperialDest_InvalidLabel".Translate();
            },
            canSelectTarget: target =>
                target.WorldObject is Settlement s &&
                logistics.IsValidReceivingDestination(origin.ID, s));
    }
}

// Standard Hauling WorkGiver that automatically loads toxic wastepacks into
// a commissioned Imperial Waste Dispatch Terminal. Rejects all non-wastepack items.
public sealed class WorkGiver_LoadImperialDispatchTerminal : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override ThingRequest PotentialWorkThingRequest
    {
        get
        {
            ThingDef def = ImperialLogisticsUtility.DispatchTerminalDef;
            return def != null
                ? ThingRequest.ForDef(def)
                : ThingRequest.ForGroup(ThingRequestGroup.Undefined);
        }
    }

    public override bool ShouldSkip(Pawn pawn, bool forced = false)
    {
        if (pawn?.Map == null || !ImperialLogisticsUtility.FeatureAvailable)
            return true;
        Building_ImperialDispatchTerminal terminal =
            ImperialLogisticsUtility.FindDispatchTerminalOnMap(pawn.Map);
        return terminal == null || !terminal.CanAcceptWastepackLoading;
    }

    private int lastPackQueryTick = -1;
    private Pawn lastPackQueryPawn;
    private Building_ImperialDispatchTerminal lastPackQueryTerminal;
    private Thing lastPackQueryResult;

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (!(t is Building_ImperialDispatchTerminal terminal) || !terminal.CanAcceptWastepackLoading)
            return false;
        if (!pawn.CanReach(terminal, PathEndMode.Touch, Danger.Some))
            return false;
        Thing pack = FindBestWastepack(pawn, terminal);
        lastPackQueryTick = Find.TickManager?.TicksGame ?? -1;
        lastPackQueryPawn = pawn;
        lastPackQueryTerminal = terminal;
        lastPackQueryResult = pack;
        return pack != null;
    }

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (!(t is Building_ImperialDispatchTerminal terminal) || !terminal.CanAcceptWastepackLoading)
            return null;

        int now = Find.TickManager?.TicksGame ?? -1;
        Thing pack = null;
        if (now >= 0 &&
            now == lastPackQueryTick &&
            ReferenceEquals(pawn, lastPackQueryPawn) &&
            ReferenceEquals(terminal, lastPackQueryTerminal) &&
            lastPackQueryResult != null &&
            !lastPackQueryResult.Destroyed &&
            lastPackQueryResult.Spawned)
        {
            pack = lastPackQueryResult;
        }
        else
        {
            pack = FindBestWastepack(pawn, terminal);
        }
        JobDef jobDef = ImperialLogisticsUtility.LoadTerminalJobDef;
        if (pack == null || jobDef == null)
            return null;

        int maxCarry = pawn.carryTracker.AvailableStackSpace(pack.def);
        int count = Mathf.Min(pack.stackCount, Mathf.Min(maxCarry, terminal.RemainingBufferCapacity));
        if (count <= 0)
            return null;

        Job job = JobMaker.MakeJob(jobDef, pack, terminal);
        job.count = count;
        return job;
    }

    private static Thing FindBestWastepack(Pawn pawn, Building_ImperialDispatchTerminal terminal)
    {
        ThingDef wp = PoluxWasteUtility.WastepackDef;
        if (wp == null || pawn?.Map == null)
            return null;

        return GenClosest.ClosestThingReachable(
            pawn.Position,
            pawn.Map,
            ThingRequest.ForDef(wp),
            PathEndMode.ClosestTouch,
            TraverseParms.For(pawn),
            9999f,
            thing =>
                ImperialLogisticsUtility.IsWastepack(thing) &&
                !thing.IsForbidden(pawn) &&
                pawn.CanReserve(thing, 1, -1, null, false));
    }
}

public sealed class JobDriver_LoadImperialDispatchTerminal : JobDriver
{
    private const TargetIndex PackInd = TargetIndex.A;
    private const TargetIndex TerminalInd = TargetIndex.B;

    private Building_ImperialDispatchTerminal Terminal =>
        job.targetB.Thing as Building_ImperialDispatchTerminal;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDestroyedOrNull(PackInd);
        this.FailOnForbidden(PackInd);
        this.FailOnDestroyedOrNull(TerminalInd);
        this.FailOn(() => Terminal == null || !Terminal.CanAcceptWastepackLoading);

        yield return Toils_Goto.GotoThing(PackInd, PathEndMode.ClosestTouch)
            .FailOnSomeonePhysicallyInteracting(PackInd);
        yield return Toils_Haul.StartCarryThing(
            PackInd,
            putRemainderInQueue: false,
            subtractNumTakenFromJobCount: true);
        yield return Toils_Goto.GotoThing(TerminalInd, PathEndMode.Touch);

        Toil deposit = ToilMaker.MakeToil("DepositWastepackToTerminal");
        deposit.initAction = () =>
        {
            Thing carried = pawn.carryTracker.CarriedThing;
            if (carried != null && Terminal != null && ImperialLogisticsUtility.IsWastepack(carried))
            {
                Terminal.TryAcceptWastepack(carried, carried.stackCount);
            }
        };
        deposit.defaultCompleteMode = ToilCompleteMode.Instant;
        yield return deposit;
    }
}
