# Optimization 07: Wastepack Delivery Hot Paths

## Key Source Files

- `Source/PoluxWasteUtility.cs` (`PoluxWasteUtility`)
- `Source/PoluxWasteCoordinator.cs` (`PoluxWasteCoordinator`)
- `Source/WorkGiver_DeliverWastepack.cs` (`WorkGiver_DeliverWastepack`)

---

## 1. Original Behavior

`WorkGiver_DeliverWastepack` and `PoluxWasteCoordinator` run whenever haulers scan opted-in Polux Terraformers for automated wastepack delivery. Several avoidable costs accumulated across every hauler × terraformer scan:

1. **Repeated `map.GetComponent<PoluxTreeMapComponent>()` scans:**
   `PoluxWasteUtility.CoordinatorFor(map)` scanned `map.components` on every call from `ShouldSkip`, `HasJobOnThing`, and `JobOnThing`.
2. **5 separate `thingGrid` scans per candidate drop cell:**
   `PoluxWasteUtility.IsCellClearForDrop(map, cell)` sequentially called `GetFirstItem`, `GetFirstBuilding`, `GetFirstThing<Fire>`, `GetFirstThing<Blueprint>`, and `GetFirstThing<Frame>`, walking `map.thingGrid.ThingsListAtFast(cell)` five times per candidate cell around every terraformer.
3. **Closure allocation on every `TryFindDropCell` sort:**
   `dropCells.Sort((a, b) => ...)` captured `approach`, `origin`, and `preferFarFromApproach`, allocating a closure object and delegate on every drop-cell search.
4. **Redundant `TryGetComp<CompDissolution>()` on spawned ground wastepacks & `physicalInteractionReservationManager` mismatch:**
   `IsCheapValidSource` and `HasAnyWastepack` called `TryGetComp<CompDissolution>()` on every spawned wastepack even though spawned ground items can never be inside a `CompWastePackAtomizer`. In addition, `IsCheapValidSource` did not filter packs physically reserved by another pawn, which could only be caught later in `JobDriver_DeliverWastepack`.
5. **Per-claim `PumpProps` dictionary lookups & `Math.Sqrt` in `HasOverlappingClaim`:**
   For every terraformer tested, `HasOverlappingClaim` looked up `PoluxWasteUtility.PumpProps(other)` in a dictionary and called `DistanceTo` (`Math.Sqrt`) against every active claim.
6. **1-tick `HasAnyWastepack()` cache, unguarded claim iteration, and late batch short-circuit:**
   `HasAnyWastepack()` expired after a single tick (`anyWastepackTick == now`), `IsPackClaimed`/`IsCellClaimed`/`HasOverlappingClaim` iterated `claims.Values` even when `claims.Count == 0`, and `WorkGiver_DeliverWastepack.ShouldSkip` only checked `HasEnabledTree()` — scanning every terraformer on the map even when no wastepacks or dispatchable batch existed.

---

## 2. Optimization

1. **Cached `PoluxWasteUtility.CoordinatorFor(Map)` & Single-Entry `PumpProps` Fast Cache:**
   - Added a 1-entry `(lastCoordinatorMap, lastCoordinator)` reference cache for `CoordinatorFor`.
   - Added a 1-entry `(lastPumpDef, lastPumpProps)` reference cache in `PumpProps(Plant)` ahead of dictionary lookup.
2. **Single-Pass `IsCellClearForDrop`:**
   - Replaced the 5 separate `GetFirst*` calls with one `for` loop over `map.thingGrid.ThingsListAtFast(cell)` checking `t.def.category == ThingCategory.Item || t is Building || t is Fire || t is Blueprint || t is Frame`.
3. **Zero-Allocation `DropCellComparer`:**
   - Replaced the sorting lambda in `TryFindDropCell` with a reusable `DropCellComparer : IComparer<IntVec3>` instance field on `PoluxWasteCoordinator`.
4. **Spawned Fast Path & Full Source Validation:**
   - Skipped `TryGetComp<CompDissolution>()` in `IsCheapValidSource` and `HasAnyWastepack` when `thing.Spawned` is true (only unspawned/contained packs can be `InAtomizer`).
   - Kept full `IsValidSource` validation in `FindBestFromCandidates` (since `GenClosest.ClosestThingReachable` with `ThingRequest.ForDef` and `lookInHaulSources: true` searches regionwise/haul-sources beyond `customGlobalSearchSet`) and added the `physicalInteractionReservationManager` check to `IsCheapValidSource` so selected packs always match `JobDriver_DeliverWastepack`.
5. **Cached `PumpRadius` & `DistanceToSquared` in `HasOverlappingClaim`:**
   - Stored `PumpRadius` on `PoluxWasteClaim` and compared squared distances against `(r1 + r2)^2` with a `claims.Count == 0` fast exit.
6. **`CanDispatchFor` Short-Circuit in `ShouldSkip` & 15-Tick `HasAnyWastepack()` TTL:**
   - Added `PoluxWasteCoordinator.CanDispatchFor(Pawn)` (checking `HasEnabledTree`, `MaxCarryFor`, `HasAnyWastepack`, and the per-tick cached `ShouldDispatchFor`) and called it from `WorkGiver_DeliverWastepack.ShouldSkip`, skipping all terraformers when no batch can be dispatched.
   - Added `claims.Count == 0` fast exits to `IsPackClaimed` and `IsCellClaimed`, and extended `HasAnyWastepack()` cache TTL to `AnyWastepackCacheTicks = 15`.

---

## 3. Impact

- **CPU:** Cuts `IsCellClearForDrop` thing-grid passes by 5×, eliminates spawned-pack `TryGetComp<CompDissolution>()` lookups, eliminates `PumpProps` dictionary lookups and `Math.Sqrt` inside `HasOverlappingClaim`, skips scanning all terraformers in `WorkGiver_DeliverWastepack` when no dispatchable batch exists, and reduces staggered `HasAnyWastepack` scans by up to 15×.
- **Allocations:** Eliminates per-call closure/delegate allocations in `TryFindDropCell`.
