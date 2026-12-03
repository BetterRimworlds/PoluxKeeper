# Task 07: Extract Pure Scheduling Rules and Add Unit Tests

## Goal
Follow the repository's `*Rules.cs` pattern (pure C# with no RimWorld/Unity dependencies, compiled directly into `Tests/AttractorFlow.Tests.csproj`) by extracting the pure coordinated-cleaning phase and scheduling math into `Source/PoluxCleaningRules.cs`, wiring `Source/PoluxCleaningCoordinator.cs` to call it, and adding unit tests in `Tests/PoluxCleaningRulesTests.cs`.

## Target Files
- `Source/PoluxCleaningRules.cs` (NEW)
- `Source/PoluxCleaningCoordinator.cs` (MODIFY)
- `Tests/AttractorFlow.Tests.csproj` (MODIFY)
- `Tests/PoluxCleaningRulesTests.cs` (NEW)
- `Tests/Program.cs` (MODIFY)

## Required Changes

### 1. Create `Source/PoluxCleaningRules.cs`
Use namespace `BetterRimworlds.PoluxKeeper;` and **zero** `RimWorld`/`Verse`/`UnityEngine` imports (only `System` and `System.Collections.Generic`).

Include these pure constants and static methods:
- Constants:
  - `public const int TicksPerHour = 2500;`
  - `public const int PrimeTicks = 300;`
  - `public const int PhaseCount = 9;`
  - `public const int CooldownTicks = PhaseCount * TicksPerHour; // 22,500`
- `public static int PhaseForGridCell(int x, int z, int stepX, int stepZ)`:
  - When `stepX > 0 && stepZ > 0`:
    - `col = PositiveMod(FloorDiv(x, stepX), 3)`
    - `row = PositiveMod(FloorDiv(z, stepZ), 3)`
    - Return `StaggeredPhase3x3[row, col]` where:
      ```csharp
      private static readonly int[,] StaggeredPhase3x3 =
      {
          { 0, 6, 1 },
          { 4, 2, 7 },
          { 3, 8, 5 }
      };
      ```
  - Otherwise: deterministic position-based fallback hash modulo `PhaseCount` (`0..8`), stable for negative or positive coordinates.
- `public static (int stepX, int stepZ) DetectDominantGridSteps(IReadOnlyList<(int x, int z)> positions, int maxStep)`:
  - `O(N log N)` or `O(N)` dominant step detector for X and Z axes (tie-break by smallest step; returns `0` for an axis with no neighbor within `1..maxStep`).
- `public static int PrimeReadyTick(int nextAllowedCleanTick)`:
  - Returns `nextAllowedCleanTick > PrimeTicks ? nextAllowedCleanTick - PrimeTicks : 0`.
- `public static bool IsPrimedAt(bool primingPath, int nextAllowedCleanTick, int now)`:
  - Returns `primingPath && now >= PrimeReadyTick(nextAllowedCleanTick)`.
- `public static int NextRegularTurnAtOrAfter(int phase, int subOffset, int earliestTick)`:
  - Exact 9-hour cycle phase slot calculation (`slot = phase * TicksPerHour + subOffset`).
- `public static int ComputeDueTick(bool primingPath, int nextAllowedCleanTick, int phase, int subOffset, int now)`:
  - `minAllowed = Math.Max(now + PrimeTicks, nextAllowedCleanTick)`
  - If `IsPrimedAt(primingPath, nextAllowedCleanTick, now)` return `minAllowed`;
  - Else return `NextRegularTurnAtOrAfter(phase, subOffset, minAllowed)`.
- `public static int ComputeSubOffset(int x, int z)`:
  - Deterministic integer hash of `(x, z)` modulo `TicksPerHour` (`0..2499`).
- `public static int FloorDiv(int a, int b)` and `public static int PositiveMod(int value, int modulus)`.

### 2. Wire `Source/PoluxCleaningCoordinator.cs` to call `PoluxCleaningRules`
Replace the duplicate local implementations of `StaggeredPhase3x3`, `DetectDominantGridSteps`, `ComputePhaseForPosition`, `ComputeSubOffset`, `NextRegularTurnAtOrAfter`, `FloorDiv`, `PositiveMod`, and due-tick calculation in `PoluxCleaningCoordinator` with calls to `PoluxCleaningRules.*` so the game and unit tests run the exact same code.

### 3. Link `Source/PoluxCleaningRules.cs` in `Tests/AttractorFlow.Tests.csproj`
Add this line inside `<ItemGroup>` (right after `FertilizerPipelineRules.cs`):
```xml
<Compile Include="../Source/PoluxCleaningRules.cs" Link="PoluxCleaningRules.cs" />
```

### 4. Create `Tests/PoluxCleaningRulesTests.cs` and call it from `Tests/Program.cs`
Follow the exact style of `Tests/FertilizerPipelineTests.cs` (`static class PoluxCleaningRulesTests` with `public static void Run()` and `static void Check(bool condition, string message)`).

Add assertions covering all key scenarios from `PLAN-CoordinatedCleaning.md`:
1. **3×3 staggered phase order:** A 3×3 grid with step `(6, 6)` produces all 9 distinct phases `{0..8}` in the exact layout:
   - Row 0: `0, 6, 1`
   - Row 1: `4, 2, 7`
   - Row 2: `3, 8, 5`
   - And `DetectDominantGridSteps` detects `(6, 6)` on both a 3×3 block and a 30×30 (900-ring) farm.
2. **Negative & irregular coordinates:** `PhaseForGridCell` with `stepX = 0` or negative coordinates always returns a deterministic value in `0..8`.
3. **300-tick prime & 9-hour minimum:**
   - A clean ring that cleaned at `T = 1000` has `NextAllowedCleanTick = 23500` and `PrimeReadyTick = 23200`.
   - At `now = 23199` (not yet primed): `IsPrimedAt` is `false` and `ComputeDueTick` schedules a regular turn `>= 23500`.
   - At `now = 23200` (exact prime tick): `IsPrimedAt` is `true` and `ComputeDueTick` returns `23500` (`T + 9h`, never earlier).
   - At `now = 50000` (long idle): `IsPrimedAt` is `true` and `ComputeDueTick` returns `50300` (300 ticks).
4. **Two full 9-hour staggered cycles:**
   - Simulate 9 rings in a 3×3 block (`subOffset = 0`) bursting at `T = 0` and then running sustained cleanup for 2 full cycles:
   - Verify first regular turns occur at `+9h, +10h, ..., +17h` in order `T1→T3→T5→T4→T6→T2→T7→T8→T9`.
   - Verify second cycle turns occur exactly `22,500` ticks (9h) after each ring's first regular turn (`+18h .. +26h`), even with non-zero `subOffset`.
5. **Stolen claim during sustained cleanup preserves phase:**
   - Ring T7 (phase 6, `subOffset = 123`) cleaned at `T = 0` (`NextAllowedCleanTick = 22500`, `primingPath = false`).
   - At `now = 25000` (`+10h`, well past `PrimeReadyTick = 22200`), its claimed tile is cleaned by a pawn.
   - Verify `IsPrimedAt(false, 22500, 25000)` is `false` and `ComputeDueTick` returns its regular phase-6 turn (`15 * 2500 + 123 = 37623`), NOT `25300`.
6. **Clean footprint re-priming:**
   - When `primingPath` is restored to `true` after footprint becomes clean, at `now = 25000` `IsPrimedAt(true, 22500, 25000)` is `true` and `ComputeDueTick` returns `25300` (300-tick burst).

In `Tests/Program.cs`, add `PoluxCleaningRulesTests.Run();` right after `FertilizerPipelineTests.Run();` (line 1446).

## Guardrails
- `Source/PoluxCleaningRules.cs` must have NO `RimWorld`, `Verse`, or `UnityEngine` references.
- Do NOT touch `CHANGELOG.md`.

## Verification
Run both commands from `/code/Rimworld/PoluxKeeper`:
```bash
dotnet run --project Tests/AttractorFlow.Tests.csproj
./build.sh
```
All assertions must pass and both RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) builds must succeed with zero errors.

## Done Checklist
- [ ] `Source/PoluxCleaningRules.cs` compiles cleanly in both `PoluxKeeper.csproj` (1.6 & 1.7) and `Tests/AttractorFlow.Tests.csproj`.
- [ ] `PoluxCleaningCoordinator.cs` delegates phase/grid-step/due-tick math to `PoluxCleaningRules`.
- [ ] `dotnet run --project Tests/AttractorFlow.Tests.csproj` passes all existing tests plus all new `PoluxCleaningRulesTests` assertions.
- [ ] `./build.sh` succeeds for both 1.6 and 1.7.
