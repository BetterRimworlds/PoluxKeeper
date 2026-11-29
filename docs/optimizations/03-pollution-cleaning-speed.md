# Optimization 03: Pollution Cleaning Speed Patch

## Key Source Files

- `Source/PollutionCleanSpeed.cs` (`PollutionCleanSpeedUtility`, `JobDriverClearPollutionSpeedPatch`)

---

## 1. Original Behavior

`JobDriverClearPollutionSpeedPatch` wraps `toil.tickIntervalAction` on `JobDriver_ClearPollution` so colonists clean pollution using the custom `PoluxKeeper_PollutionClearSpeed` stat instead of vanilla `GeneralLaborSpeed`.

On **every work tick** for every pawn actively cleaning pollution, `Tick(...)` performed:

1. **Duplicate `GeneralLaborSpeed` stat evaluation:**
   `PollutionCleanSpeedUtility.GetEffectiveCleanSpeed(pawn)` evaluated `pawn.GetStatValue(StatDefOf.GeneralLaborSpeed)` and `pawn.GetStatValue(PollutionClearSpeedDef)`, and then `Tick` immediately called `pawn.GetStatValue(StatDefOf.GeneralLaborSpeed)` a **second time** on the very next line.
2. **Repeated hediff string-scanning:**
   Evaluating `PoluxKeeper_PollutionClearSpeed` invoked `StatPart_DetoxifierBionic.TransformValue`, which iterated `pawn.health.hediffSet.hediffs` and called `PollutionCleanSpeedRules.MatchesDetoxifierToken` (up to 3 case-insensitive `IndexOf("Detoxifier")` string scans per implant/added-part) on every tick.
3. **Per-tick reflection & float boxing:**
   Updating `JobDriver_ClearPollution.workDone` used `WorkDoneField.GetValue(driver)` and `WorkDoneField.SetValue(driver, workDone + adjustment)`, boxing two `float` values and executing reflection on every work tick per cleaner.

---

## 2. Optimization

1. **Direct Field Access (`AccessTools.FieldRefAccess`):**
   - Replaced `WorkDoneField.GetValue`/`SetValue` with `AccessTools.FieldRef<JobDriver_ClearPollution, float>` (`WorkDoneRef(driver) += adjustment`), eliminating reflection and both per-tick `float` boxings.
2. **Per-Toil 60-Tick Stat Cache & Single `GeneralLaborSpeed` Lookup:**
   - Added an internal overload `GetEffectiveCleanSpeed(Pawn pawn, float vanillaSpeed)` so `GeneralLaborSpeed` is computed once rather than twice.
   - Inside `Wrap(...)`, the toil closure caches `(cachedVanillaSpeed, cachedEffectiveSpeed)` and refreshes them every `SpeedCacheIntervalTicks = 60` ticks (1 second at 1×), cutting stat evaluations by 60× during active cleaning.
3. **Static `HediffDef` Detoxifier Cache (`DetoxifierDefCache`):**
   - `PollutionCleanSpeedUtility.IsDetoxifierBionic` now memoizes `MatchesDetoxifierToken` results in `Dictionary<HediffDef, bool> DetoxifierDefCache`. Because `HediffDef` names/labels are immutable at runtime, each implant/added-part def is string-scanned at most once per game session.

---

## 3. Impact

- **Allocations:** Eliminates per-tick boxed `float` allocations for every active pollution cleaner.
- **CPU:** Cuts stat evaluation frequency by 60× (and 120× for `GeneralLaborSpeed`) while cleaning, and replaces repeated case-insensitive string scans with O(1) dictionary lookups.
- **Behavioral parity:** Stat changes (e.g., mood/buff/health shifts mid-job) are still picked up within 1 second; info-card explanations and fallback speed calculations are unchanged.
