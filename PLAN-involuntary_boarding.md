# Involuntary Imperial Shuttle Boarding

## Goal

By default, selected passengers who cannot walk or reliably follow boarding
instructions must be carried into the Imperial Shuttle, using the same physical
pickup-and-load approach as prisoners. This includes babies, downed or otherwise
immobile pawns, pawns having mental breaks, and pawns with Dementia—even when
they are mobile and not currently having a mental break.

Selecting a passenger authorizes assisted boarding. For a passenger who is
actively hostile or berserk, that authorization also permits the loaders to
engage them physically and subdue them before carrying—boarding never begins by
walking a carrier into an upright attacker. No separate toggle or manual arrest
should be required. Carrying must not change faction, prisoner status, health
conditions, or mental state.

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

## Implementation notes (1.6/1.7)

- `Source/ImperialPassengerAssistedBoarding.cs` contains the assisted-needs
  predicate, the carry job, the Hauling work giver, and the scoped Harmony
  patches for manifest inclusion, the loading-lord job givers, the vanilla haul
  filter, and autoload suppression.
- `CompImperialPassengerShuttle.CompTickRare` runs the hostile-passenger
  response and the recovered-passenger fallback.
- New defs: `PoluxKeeper_CarryPassengerToShuttle` and
  `PoluxKeeper_LoadImperialPassengers`.

## Intended behavior

| Passenger state | Boarding behavior |
| --- | --- |
| Healthy, mobile, able to follow instructions | Existing voluntary boarding |
| Downed, unconscious, anesthetized, or incapable of walking | Carried aboard |
| Nonviolent mental state (daze, wandering, confusion, etc.) | Carried aboard directly, without requiring recovery or arrest |
| Berserk mental state | Up to five highest-Melee colonists attack and down them first, then carried aboard; no arrest. Downing normally ends the break through vanilla `recoverFromDowned` |
| Other hostile mental state | Engaged and subdued as needed, then carried aboard; no arrest |
| Dementia, including between confusion episodes | Carried aboard |
| Baby | Carried aboard |
| Other cognitive condition preventing reliable boarding | Carried aboard using explicit, documented game predicates |
| Eligible owned animal unable to walk or in a mental state | Carried aboard |

Minor reductions in movement or consciousness alone should not classify every
injured pawn as incapable. Define the actual incapacity checks during the API
audit, and document which additional cognitive conditions qualify. Dementia and
babies are explicit categories regardless of those capacity thresholds.

“Like prisoners” describes the carrying workflow, not a change to passenger
eligibility or social status. Subduing a hostile passenger likewise changes no
status; it is ordinary combat that ends when the pawn is downed. Retain existing
ownership and quest-lodger rules. Only passengers selected on this shuttle's
manifest may be collected.

## Implementation plan

### 1. Audit supported vanilla loading paths

- Inspect the actual referenced RimWorld assemblies for supported versions
  1.6–1.7, plus the full 1.7 source tree at `/code/Rimworld/rimworld17full/`:
  manifest construction, transferability, prisoner/downed-pawn loading, carrier
  work selection, pickup, melee response, and transporter insertion.
- Identify every guard that excludes mental-state pawns, mobile Dementia
  patients, or babies. Verify that both job selection and execution can handle
  them; removing only a selection filter is insufficient.
- Inspect mental-state definitions and hostility handling to classify breaks
  that can be picked up directly versus breaks that must be subdued first, and
  audit the melee, downing, and rescue paths needed to subdue a hostile
  passenger safely.
- Use `MentalState_Berserk`, `MentalStateDefOf.Berserk`, and `JobGiver_Berserk`
  to confirm the berserk behavior: the pawn is force-hostile to everyone and
  attacks with `JobDefOf.AttackMelee`. Recovery is random, and
  `BerserkPermanent` never recovers, so subduing cannot be replaced by waiting.
- Check baby developmental-stage APIs and Dementia definitions by version/DLC.
  Use version guards and optional definition lookups where necessary.
- Prefer reusing vanilla loading infrastructure with narrowly scoped patches.
  If it assumes that every mobile carried pawn is a prisoner, use a dedicated
  assisted-boarding job instead of changing pawn status.

### 2. Centralize assisted-boarding eligibility

- Add a shared predicate for an otherwise eligible passenger who needs carrying.
  Cover physical incapacity, active mental states, Dementia, and babies.
- Within that predicate, distinguish passengers who can be picked up directly
  (downed, nonviolent break, Dementia, baby) from those who must be subdued
  first (actively hostile or berserk).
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
- Allow collection during nonviolent mental breaks without ending the break or
  requiring the target to cooperate. Audit job cancellation, reservation, and
  carry checks specifically for this case.
- Never begin a carry against an upright hostile or berserk pawn. Subdue them
  physically first, as described below.
- Preserve health, mental state, faction, guest status, and relationships. Do
  not simulate arrest, sedation, or boarding-specific damage. Injuries caused
  by physically subduing a hostile passenger are ordinary combat results and
  must not be suppressed or healed by the boarding logic.
- Prevent duplicate assignments and competition between walking and carrying
  jobs for the same passenger.
- Keep enough capable loaders outside until all assisted passengers are loaded,
  including when “Select all colonists” selected the loaders themselves.
- Allow normal work assignment and a manual prioritized loading action.
  Report a meaningful blocked reason when there is no capable carrier or no
  reachable route; do not teleport passengers.

#### Subduing hostile passengers

- For a berserk passenger, mount a focused melee response: choose up to five
  capable colonists with the highest Melee skill (`SkillDefOf.Melee`) from the
  whole colony and order them to attack the berserker with
  `JobDefOf.AttackMelee`. Drafting is not required; the ordered job is enough.
  Sort by Melee level descending (pawns without a skills tracker count as 0),
  breaking ties by distance and current health.
- Use fewer than five when fewer are available, reachable, equipped, or not
  already committed; never delay boarding waiting for a full five. Exclude the
  berserker, downed or incapacitated pawns, babies, and pawns already in another
  mental state from the responder pool. Do not send an unarmed carrier to
  grapple an upright attacker.
- Drop the attack orders as soon as the berserker is downed or the break ends,
  and hand the downed pawn to the carry job. Responders who are also selected
  passengers board after the subduing is finished.
- Prefer the least lethal available melee option (blunt or unarmed where
  practical), but choose responders by Melee skill, not by weapon. Stop
  attacking as soon as the pawn is downed, and never execute or deliberately
  finish a subdued passenger.
- Hold the carry job, its reservations, and the walking job until the target is
  downed or the break ends. A carrier must not path toward an active attacker or
  compete with the responder for the same pawn.
- Treat subduing as boarding logistics, not an arrest. Use no wardening, no
  prisoner status, and no forced recovery. Downing normally ends the mental
  state through vanilla `recoverFromDowned`; boarding adds no additional cure.
  If a version or mod leaves the state active, it may resume when the pawn
  wakes.
- If the passenger gets back up or the break restarts before pickup or loading,
  re-engage and subdue them again before resuming the carry.
- If the passenger dies during the engagement, cancel that passenger's boarding
  cleanly, release reservations, reconcile the manifest, and do not block the
  launch on a dead pawn beyond normal manifest reconciliation.
- Handle the resulting injuries and downed state through normal game systems; a
  passenger downed by the engagement is then carried like any other downed
  passenger.

### 5. Handle interruptions and persistence

- Handle deselection, cancellation, shuttle destruction or dismissal, service
  loss, passenger death, and changes in eligibility without losing a pawn.
- If the passenger recovers before pickup, allow voluntary boarding where
  appropriate. If they come up hostile or the break restarts, subdue them before
  resuming. Recovery after pickup may finish the existing carry operation.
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
2. Repeat with nonviolent and violent mental breaks. For a nonviolent break,
   confirm direct carrying. For a berserk break, confirm that up to five of the
   highest-Melee capable colonists attack and down the passenger, that fewer are
   used when fewer qualify, that carrying starts only after the passenger is
   downed, and that boarding does not add a cure beyond the normal downing
   recovery or change prisoner status. Confirm no execution, that attack orders
   stop on downing, and that the pawn is carried normally after being subdued.
3. Test an unconscious/anesthetized passenger, an immobile but conscious
   passenger, and eligible animals needing assistance.
4. Select every capable loader as a passenger. Confirm they load dependents
   before boarding themselves, including with only one available loader.
5. Test a passenger in bed, an unreachable passenger, no available carrier, no
   capable responder for a hostile passenger, competing reservations, and
   multiple shuttles.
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
- Berserk passengers are met by up to five of the highest-Melee capable
  colonists, with fewer when fewer qualify, and are downed before carrying; the
  carry job never starts against an upright attacker. Downing may end the break
  through vanilla `recoverFromDowned`, but boarding adds no cure of its own.
- No arrest, forced recovery, or manual workaround is required.
- Selecting all colonists does not strand dependents after loaders board.
- Cancellation, save/load, and travel preserve passengers and manifest integrity.
- Supported builds pass and unrelated transporter behavior is unaffected.
