# Involuntary Imperial Shuttle Boarding

## Goal

By default, selected passengers who cannot walk or reliably follow boarding
instructions must be carried into the Imperial Shuttle, using the same physical
pickup-and-load approach as prisoners. This includes babies, downed or otherwise
immobile pawns, pawns having mental breaks, and pawns with Dementia—even when
they are mobile and not currently having a mental break.

Selecting a passenger authorizes assisted boarding. No separate toggle or manual
arrest should be required. Carrying must not change faction, prisoner status,
health conditions, or mental state.

## Current implementation

- `Source/ImperialPassengerShuttle.cs` uses `CompShuttle` and `CompTransporter`
  for the manifest and vanilla boarding/loading jobs.
- `CompImperialPassengerShuttle.IsPassenger` controls passenger eligibility;
  confirm that babies pass this predicate in each applicable game version.
- The custom automatic walking job currently handles mobile animals only and
  explicitly excludes downed animals and animals in mental states.
- `Source/ImperialShuttleSelectAllColonistsPatch.cs` selects only interactive
  colonist entries. Making a pawn carryable will not help if vanilla omits or
  disables their manifest entry.
- Transporter contents and `leftToLoad` already have save-reconciliation logic.
  Assisted boarding must use the normal loading notifications to keep these
  synchronized.

## Intended behavior

| Passenger state | Boarding behavior |
| --- | --- |
| Healthy, mobile, able to follow instructions | Existing voluntary boarding |
| Downed, unconscious, anesthetized, or incapable of walking | Carried aboard |
| Active mental state, including violent breaks | Carried aboard without requiring recovery or arrest |
| Dementia, including between confusion episodes | Carried aboard |
| Baby | Carried aboard |
| Other cognitive condition preventing reliable boarding | Carried aboard using explicit, documented game predicates |
| Eligible owned animal unable to walk or in a mental state | Carried aboard |

Minor reductions in movement or consciousness alone should not classify every
injured pawn as incapable. Define the actual incapacity checks during the API
audit, and document which additional cognitive conditions qualify. Dementia and
babies are explicit categories regardless of those capacity thresholds.

“Like prisoners” describes the carrying workflow, not a change to passenger
eligibility or social status. Retain existing ownership and quest-lodger rules.
Only passengers selected on this shuttle's manifest may be collected.

## Implementation plan

### 1. Audit supported vanilla loading paths

- Inspect the actual referenced RimWorld assemblies for supported versions
  1.2–1.6: manifest construction, transferability, prisoner/downed-pawn loading,
  carrier work selection, pickup, and transporter insertion.
- Identify every guard that excludes mental-state pawns, mobile Dementia
  patients, or babies. Verify that both job selection and execution can handle
  them; removing only a selection filter is insufficient.
- Check baby developmental-stage APIs and Dementia definitions by version/DLC.
  Use version guards and optional definition lookups where necessary.
- Prefer reusing vanilla loading infrastructure with narrowly scoped patches.
  If it assumes that every mobile carried pawn is a prisoner, use a dedicated
  assisted-boarding job instead of changing pawn status.

### 2. Centralize assisted-boarding eligibility

- Add a shared predicate for an otherwise eligible passenger who needs carrying.
  Cover physical incapacity, active mental states, Dementia, and babies.
- Keep passenger eligibility separate from the decision to carry.
- Recheck live state when choosing a job, reserving, picking up, and loading.
- Scope all behavior to this mod's passenger shuttle, including existing legacy
  facility manifests where those still support boarding.

### 3. Make the manifest inclusive

- Ensure qualifying pawns appear as selectable entries even when vanilla would
  exclude or disable them because they cannot board independently.
- Make “Select all colonists” include eligible babies and assisted passengers.
- Preserve individual selection, deselection, and normal manifest counts.
- Do not bypass unrelated restrictions on cargo or passenger ownership.

### 4. Implement prisoner-style collection and loading

- Have an available, capable colonist reserve the passenger and destination,
  walk to the passenger, pick them up, carry them to the shuttle, and insert
  them using the normal transporter loading/notification path.
- Support collection from beds and other valid resting locations.
- Allow collection during mental breaks, including aggressive ones, without
  ending the break or requiring the target to cooperate. Audit job cancellation,
  hostility, reservation, and carry checks specifically for this case.
- Preserve health, mental state, faction, guest status, and relationships.
  Do not simulate arrest, sedation, or damage.
- Prevent duplicate assignments and competition between walking and carrying
  jobs for the same passenger.
- Keep enough capable loaders outside until all assisted passengers are loaded,
  including when “Select all colonists” selected the loaders themselves.
- Allow normal work assignment and a manual prioritized loading action.
  Report a meaningful blocked reason when there is no capable carrier or no
  reachable route; do not teleport passengers.

### 5. Handle interruptions and persistence

- Handle deselection, cancellation, shuttle destruction or dismissal, service
  loss, passenger death, and changes in eligibility without losing a pawn.
- If the passenger recovers before pickup, allow voluntary boarding where
  appropriate. Recovery after pickup may finish the existing carry operation.
- Release reservations and safely place carried passengers when a job must end.
- Use normal container ownership and loading notifications exactly once.
- Verify save/load while approaching, carrying, and already loaded, including
  legacy manifests and existing container reconciliation.
- Preserve launch blocking until every selected passenger is actually aboard.

### 6. Integrate with repository conventions

- Register any Harmony patches per type through the existing isolated
  `ApplyPatch` mechanism in `Source/PoluxKeeper.cs`.
- Add job/work definitions under `PoluxKeeper/Defs/` if a custom job is needed,
  with English keyed strings for new commands or blocked reasons.
- Keep the `net48` project and version-specific configurations under `Source/`.
- Build from the repository root using `build.sh`; do not commit binaries.

## Verification

Build all supported game versions, then run focused in-game scenarios:

1. Select all with healthy adults, a downed adult, a baby, and a mobile colonist
   with Dementia. Everyone appears on the manifest and reaches the container.
2. Repeat with nonviolent and violent mental breaks. Confirm physical carrying
   succeeds and boarding does not cure the break or change prisoner status.
3. Test an unconscious/anesthetized passenger, an immobile but conscious
   passenger, and eligible animals needing assistance.
4. Select every capable loader as a passenger. Confirm they load dependents
   before boarding themselves, including with only one available loader.
5. Test a passenger in bed, an unreachable passenger, no available carrier,
   competing reservations, and multiple shuttles.
6. Deselect or cancel during collection and carrying; destroy the shuttle or
   interrupt service. Confirm safe placement and clean reservations.
7. Save and reload during carrying and after insertion. Confirm no duplicates,
   missing passengers, stale manifest counts, or blocked launches after loading.
8. Launch and arrive. Confirm every passenger survives transfer with identity,
   health conditions, faction, and social status intact.
9. Verify ordinary transporters and unrelated shuttles retain their behavior.
10. Test baby-specific behavior with the applicable DLC and verify startup and
    loading without it on each supported version.

## Acceptance criteria

- Assisted boarding is enabled by default for selected qualifying passengers.
- Babies, Dementia patients, and mental-state pawns are selectable and carried,
  alongside physically incapacitated passengers.
- No arrest, forced recovery, or manual workaround is required.
- Selecting all colonists does not strand dependents after loaders board.
- Cancellation, save/load, and travel preserve passengers and manifest integrity.
- Supported builds pass and unrelated transporter behavior is unaffected.
