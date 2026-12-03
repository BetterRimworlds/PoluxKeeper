# Coordinated Polux Cleaning — Fix Prompts (Steps 1–7)

These prompts address the review findings on commit `4cb02b4a0751cecee` against
`PLAN-CoordinatedCleaning.md` and `PROMPT-CoordinatedCleaning.md`.

## How to Run

Run each prompt **in order**, one per fresh chat/session, because steps 1, 2, 4,
5, and 6 all edit `Source/PoluxCleaningCoordinator.cs`.

1. `01-staggered-phases.md` — Fix 3×3 staggered phase order and `O(N²)` grid-step detection.
2. `02-preserve-phase-on-steal.md` — Preserve regular 9-phase turns when a claimed tile is stolen during sustained cleanup.
3. `03-inspect-patch.md` — Patch `CompPollutionPump.CompInspectStringExtra` for enrolled Polux trees.
4. `04-hooks-ready-mapref.md` — Require `PollutionGridSetPollutedPatch.IsReady` in `HooksReady`.
5. `05-reinstall-cooldown.md` — Seed cooldown from vanilla `CompPollutionPump` when fitting a new ring onto an existing tree.
6. `06-blocked-and-hotpaths.md` — Clear stale `Blocked` state and use cached `TryGetForMap` on hot paths.
7. `07-rules-and-tests.md` — Extract `Source/PoluxCleaningRules.cs` and add unit tests in `Tests/`.

## Shared Guardrails (Apply to Every Step)

- **Do NOT touch `CHANGELOG.md`**, `Source/PoluxKeeper.csproj`, or unrelated files.
- **Do NOT use `harmony.PatchAll`** — apply Harmony patches per type via `ApplyPatch(harmony, typeof(...))`.
- **Verify after every step** by running `./build.sh` from the repository root (`/code/Rimworld/PoluxKeeper`), and for step 07 also run `dotnet run --project Tests/AttractorFlow.Tests.csproj`.
- **Language rule:** Never use "latch" (or its inflections) in comments, identifiers, or docs.

## Final Step (After 01–07 Pass)

Once all 7 prompts are complete and both `./build.sh` and `dotnet run --project Tests/AttractorFlow.Tests.csproj` pass, either amend `4cb02b4` or commit the fixes on top with a full past-tense subject + body explaining the coordinated cleaning scheduler and fixes.
