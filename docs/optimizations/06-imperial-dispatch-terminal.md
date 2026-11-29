# Optimization 06: Imperial Dispatch Terminal Loading & Destination Checks

## Key Source Files

- `Source/Building_ImperialDispatchTerminal.cs` (`Building_ImperialDispatchTerminal`, `WorkGiver_LoadImperialDispatchTerminal`, `JobDriver_LoadImperialDispatchTerminal`)

---

## 1. Original Behavior

### Per-Tick World Settlement Scans During Terminal Loading
`JobDriver_LoadImperialDispatchTerminal.MakeNewToils()` registered a job-level fail condition:

```csharp
this.FailOn(() => Terminal == null || !Terminal.CanAcceptWastepackLoading);
```

RimWorld evaluates `FailOn` predicates **every tick (60 Hz)** for every pawn currently hauling wastepacks to a dispatch terminal. `CanAcceptWastepackLoading` was also called from `WorkGiver_LoadImperialDispatchTerminal.ShouldSkip`, `HasJobOnThing`, and `JobOnThing`.

On every call, `CanAcceptWastepackLoading` invoked `HasValidDestination()`, which performed:
1. `ImperialLogisticsUtility.SettlementForMap(Map)`
2. `ImperialLogisticsUtility.FindSettlementById(destinationSettlementId)` — linear scan over `Find.WorldObjects.Settlements`
3. `ImperialLogisticsUtility.WorldLogistics` — `Find.World.GetComponent<ImperialLogisticsWorldComponent>()`
4. `IsValidReceivingDestination(origin.ID, dest)` — which called `HasCommissionedFacility` twice, doing additional settlement and building scans.

### Duplicate `GenClosest.ClosestThingReachable` Calls in `WorkGiver_LoadImperialDispatchTerminal`
When a hauler evaluated a dispatch terminal, `HasJobOnThing` called `FindBestWastepack(pawn, terminal)` (`GenClosest.ClosestThingReachable` across all wastepacks on the map), and then `JobOnThing` immediately ran the exact same `FindBestWastepack(pawn, terminal)` search a **second time** on the same tick.

---

## 2. Optimization

1. **60-Tick Destination Validity Cache (`DestinationCacheTicks = 60`):**
   - `Building_ImperialDispatchTerminal.HasValidDestination()` now caches `(cachedDestCheckTick, cachedDestSettlementId, cachedDestValid)` for 60 ticks (1 second at 1×).
   - Cheap local guards in `CanAcceptWastepackLoading` (`Destroyed`, `Spawned`, `Map`, `paused`, `RemainingBufferCapacity <= 0`) still evaluate immediately on every call.
   - Changing `destinationSettlementId` immediately misses the cache, and `TickRare()` explicitly invalidates `cachedDestCheckTick = -1`.
2. **Same-Tick Wastepack Search Reuse in `WorkGiver_LoadImperialDispatchTerminal`:**
   - `HasJobOnThing` stores `(lastPackQueryTick, lastPackQueryPawn, lastPackQueryTerminal, lastPackQueryResult)`.
   - `JobOnThing` reuses `lastPackQueryResult` when called on the same tick for the same `(pawn, terminal)` pair (verifying `!Destroyed && Spawned`), avoiding the duplicate `GenClosest.ClosestThingReachable` scan.

---

## 3. Impact

- **CPU:** Cuts world-settlement and world-component scans during active dispatch-terminal loading by 60×, and cuts wastepack reachability searches in `WorkGiver_LoadImperialDispatchTerminal` in half.
- **Behavioral parity:** Destination changes, terminal pausing, buffer filling, or destruction still cancel loading immediately.
