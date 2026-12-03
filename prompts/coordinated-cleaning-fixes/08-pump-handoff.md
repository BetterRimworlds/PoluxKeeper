# Task 08: Restored Pollution Cleanup After Fitting a Terraformer Ring

Run this after Tasks 01–07. Implement the pump handoff requirements in
`05-reinstall-cooldown.md` in `Source/PoluxCleaningCoordinator.cs`.

## Bug

Fitted Polux trees can stop absorbing pollution and show a frozen countdown.
`AttachTreeToRing` registers the tree in `ringsByTreeId`, and `IsEnrolled(Plant)`
treats registration as enough to bypass vanilla `CompPollutionPump.CompTick`.
But `InitializeOnMapReady` and `NotifyTreeSpawned` only call `IndexFootprint`
when `IsPairActive` is already true. That predicate requires `Indexed`, which
`IndexFootprint` sets. An attached but unindexed tree therefore has neither
a ticking vanilla pump nor a scheduled coordinated clean.

## Required Changes

1. In `InitializeOnMapReady` and `NotifyTreeSpawned`, use a live ring, a live
   tree, and a valid pump as the prerequisites for initial footprint indexing.
   Apply this in all load paths: restoring coordinated state, migrating a
   vanilla cooldown, and attaching a pair with no saved entry on a map that
   has coordinated state. Keep `IsPairActive` as the post-indexing check for
   claim restoration and scheduling.
2. Make `IsEnrolled(Plant)` require an initialized coordinator and an active,
   indexed pair. An attached but unindexed tree must still run its vanilla
   pump and use its vanilla inspect line.
3. Keep `NotifyTerraformerSpawned` working when a ring is placed over an
   existing tree. Preserve saved cooldowns and valid saved claims, the
   clamped vanilla cooldown on migration or ring installation, and the
   ring's existing cooldown on replant. Preserve the existing priming and
   staggered phase rules.

## Verification

- Run `./build.sh` from the repository root and
  `dotnet run --project Tests/AttractorFlow.Tests.csproj`.
- With eligible, unclaimed pollution in range, verify that a fitted tree
  claims a tile, shows a countdown that advances with game time, and clears
  the tile when due. Check a legacy save, a coordinated save (including
  restoration of a valid claim), a tree planted under an existing ring,
  and a ring installed over an existing tree.
- Verify that bare trees and attached but unindexed trees retain vanilla
  ticking and inspection. Report any in-game checks you could not run.

Follow the shared guardrails in `00-INDEX.md`. Keep the fix scoped to the
handoff and leave `CHANGELOG.md` alone.
