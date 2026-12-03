# Task 04: Require `PollutionGridSetPollutedPatch.IsReady` in `HooksReady`

## Goal
`PoluxKeeper` currently sets `PoluxCleaningCoordinator.HooksReady` without checking whether `PollutionGridSetPollutedPatch.MapRef` resolved successfully. If `PollutionGrid`'s private `map` field is ever renamed (e.g., in a future game update), `PollutionGridSetPollutedPatch.Prefix` would silently return early and never enqueue pollution changes while `CompPollutionPump.CompTick` remains bypassed.

## Target Files
- `Source/PoluxCleaningCoordinator.cs`
- `Source/PoluxKeeper.cs`

## Required Changes

### 1. Expose `IsReady` on `PollutionGridSetPollutedPatch` in `Source/PoluxCleaningCoordinator.cs`
Inside `internal static class PollutionGridSetPollutedPatch` (around line 1302), add:
```csharp
internal static bool IsReady => MapRef != null;
```

### 2. Check `PollutionGridSetPollutedPatch.IsReady` in `Source/PoluxKeeper.cs`
Update `PoluxCleaningCoordinator.HooksReady` in `Source/PoluxKeeper.cs` (around lines 48–51):
```csharp
PoluxCleaningCoordinator.HooksReady =
    pumpTickPatched &&
    gridSetPatched &&
    PollutionGridSetPollutedPatch.IsReady &&
    PoluxCleaningCoordinator.TicksUntilPumpRef != null;
```

## Guardrails
- Do NOT edit any files other than `Source/PoluxCleaningCoordinator.cs` and `Source/PoluxKeeper.cs`.
- Do NOT touch `CHANGELOG.md`.

## Verification
Run from `/code/Rimworld/PoluxKeeper`:
```bash
./build.sh
```
Both RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) builds must succeed with zero errors.

## Done Checklist
- [ ] `PollutionGridSetPollutedPatch.IsReady` checks `MapRef != null`.
- [ ] `PoluxCleaningCoordinator.HooksReady` requires `PollutionGridSetPollutedPatch.IsReady`.
- [ ] `./build.sh` succeeds for both 1.6 and 1.7.
