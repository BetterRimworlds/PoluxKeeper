# Implementation Plan: Colonist Pollution Cleaning Speed (Movement + Intellect + Detoxifier Bionics)

## 1. Goal and Player Problem

In vanilla Biotech, manual ground-pollution cleanup (`JobDriver_ClearPollution`) is a flat, unrewarding slog (`5,600` work ticks driven solely by `GeneralLaborSpeed`, i.e., `Manipulation` + `Sight`), granting zero skill experience and ignoring both a colonist's mobility, their intellectual grasp of hazardous-waste handling, and whether they have specialized **Detoxifier** bionics installed.

**Goal:** "Teach" colonists to clean pollution far more effectively:
1. Scale pollution-cleaning speed with **Movement + Intellect**.
2. Multiply pollution-cleaning speed by **1.5x** when a pawn has **any Detoxifier bionic** installed—with toxins neutralized internally, they can work aggressively without holding back for health concerns.
3. Expose the resulting speed as a first-class RimWorld stat in the pawn's **Info Card -> Stats -> Work** tab with a full interactive tooltip breakdown.

---

## 2. Verified RimWorld 1.6 & 1.7 Mechanics

### 2.1 How `JobDriver_ClearPollution` Computes Work Progress
In both RimWorld 1.6 (`net48`) and RimWorld 1.7 (`net10.0`), `RimWorld.JobDriver_ClearPollution` has identical structure:
- Private field: `private float workDone;` (persisted in `ExposeData()` as `"workDone"`).
- Constant threshold: `private const float WorkAmount = 5600f;` (~93.3 seconds at `100%` speed).
- Work toil (`MakeNewToils()`, second toil):
  ```csharp
  toil.tickIntervalAction = (int delta) =>
  {
      workDone += pawn.GetStatValue(StatDefOf.GeneralLaborSpeed) * (float)delta;
      if (workDone >= 5600f)
      {
          ClearPollutionAt(TargetLocA, pawn.Map);
          IntVec3 intVec = CellFinder.FindNoWipeSpawnLocNear(TargetLocA, pawn.Map, ThingDefOf.Wastepack, Rot4.North);
          GenSpawn.Spawn(ThingDefOf.Wastepack, intVec.IsValid ? intVec : TargetLocA, pawn.Map);
          ReadyForNextToil();
      }
  };
  ```
- Progress bar reads `() => workDone / 5600f`.
- Zero `pawn.skills.Learn(...)` calls exist in vanilla.

### 2.2 Official & Modded Detoxifier Bionics
Searching RimWorld 1.6 and 1.7 `Data/` XML reveals three official `AddedBodyPartBase` bionics with `Detoxifier` in their `HediffDef.defName` / `ThingDef.defName`:
1. **`DetoxifierLung`** (Biotech — `Data/Biotech/Defs/HediffDefs/Hediffs_BodyParts_Detoxifier.xml`, label: *"detoxifier lung"*)
2. **`DetoxifierKidney`** (Biotech — `Data/Biotech/Defs/HediffDefs/Hediffs_BodyParts_Detoxifier.xml`, label: *"detoxifier kidney"*)
3. **`DetoxifierStomach`** (Royalty — `Data/Royalty/Defs/HediffDefs/Hediffs_BodyParts_Bionic_Empire.xml`, internal `defName`: `DetoxifierStomach`, UI label: *"sterilizing stomach"*)

In addition, popular bionics mods (e.g., Vanilla Bionics Expansion, EPOE, Integrated Implants) define bionics/implants whose `defName` or `label` includes `"Detoxifier"` (such as detoxifier livers, hearts, or archotech variants).

### 2.3 Non-Skill & Disabled-Skill Pawns (`StatWorker` & `SkillRecord`)
- **`Mech_Cleansweeper` mechanoids**: Have `Cleaning` enabled (`pawn.skills == null`) and run `JobDriver_ClearPollution`. In `StatWorker`, `pawn.skills == null` uses `stat.noSkillFactor` (`1.0f`) and still applies `<capacityFactors>` (`Moving = 100%`), keeping cleansweepers completely functional.
- **Colonists incapable of Intellectual**: In RimWorld's `SkillRecord.GetLevel()`, `TotallyDisabled` returns `0`. Setting `<neverDisabled>true</neverDisabled>` on the `StatDef` and `<required>false</required>` on `SkillNeed_BaseBonus` ensures colonists incapable of Intellectual can still clean pollution (at Level 0 speed) without triggering `StatWorker` DevMode disabled-stat errors.

---

## 3. Stat Formula & Progression Design

### 3.1 New RimWorld StatDef: `PoluxKeeper_PollutionClearSpeed`
Defined in `PoluxKeeper/Defs/StatDefs/Stats_Pawns_Pollution.xml` (Biotech-guarded) under `<category>PawnWork</category>`:

$$\text{PollutionClearSpeed} = \text{Base}(1.0) \times F_{\text{Intellect}} \times F_{\text{Moving}} \times F_{\text{Detoxifier}} \times F_{\text{WorkSpeedGlobal}}$$

Clamped to `minValue = 0.10` (`10%`), displayed as `PercentZero` in the **Work** category of every colonist's Info Card.

### 3.2 Component Breakdown

1. **Intellect Scaling (`SkillDefOf.Intellectual` via `SkillNeed_BaseBonus`, `required = false`)**
   - Proposed curve: **`baseValue = 0.60`, `bonusPerLevel = 0.06`**
     - **Level 0 (or Intellectual disabled):** `60%` — early-game low-Intellect cleaners remain viable rather than stalling for an entire day per wastepack.
     - **Level 6–7:** `96%–102%` — matches vanilla `100%` baseline for an average colonist.
     - **Level 10:** `120%`
     - **Level 15:** `150%`
     - **Level 20:** `180%`
   - *(Optional tuning dial if a steeper curve is preferred: vanilla `DrugSynthesisSpeed` uses `baseValue = 0.30, bonusPerLevel = 0.0875` → `30%` at Level 0, `100%` at Level 8, `205%` at Level 20.)*

2. **Movement Scaling (`PawnCapacityDefOf.Moving` via `capacityFactors`)**
   - `<capacity>Moving</capacity>`, `<weight>1</weight>`, **no `<max>` cap**:
     - `70%` Moving (leg injury) → `×0.70`
     - `100%` Moving (healthy baseline) → `×1.00`
     - `125%` Moving (pair of Bionic Legs) → `×1.25`
     - `150%` Moving (pair of Archotech Legs) → `×1.50`
   - Using `PawnCapacityDefOf.Moving` follows RimWorld's standard `<capacityFactors>` architecture (shows cleanly under *"Health -> Moving"* in the Stat Report and avoids `MoveSpeed`'s 20% darkness penalty from `StatPart_Glow`).
   - *(Design note: if trait/gene flat speed offsets like `Jogger` `+0.4 c/s` should also boost scrubbing speed in addition to walking faster between tiles, we can optionally swap or supplement this with a `StatPart` normalizing `MoveSpeed` against human baseline `4.6 c/s`.)*

3. **Detoxifier Bionic Bonus (`1.5x` via custom `StatPart_DetoxifierBionic`)**
   - **Presence rule (non-stacking `1.5x`):** If the pawn has **at least one** installed Detoxifier bionic/implant, multiply speed by **`1.5f`** (`×150%`). Having multiple detoxifier organs (e.g., two `DetoxifierLung`s + two `DetoxifierKidney`s) keeps the clean `1.5x` multiplier rather than compounding to `1.5^4 = 5.06x`.
   - **Matching rule (`IsDetoxifierBionic`):** Checks `pawn.health?.hediffSet?.hediffs` for any artificial part or implant (`hediff is Hediff_AddedPart || hediff is Hediff_Implant || hediff.def.addedPartProps != null || hediff.def.countsAsAddedPartOrImplant`) where any of:
     - `hediff.def.defName` contains `"Detoxifier"` (case-insensitive) — matches `DetoxifierLung`, `DetoxifierKidney`, `DetoxifierStomach`, and modded `*Detoxifier*` defs;
     - `hediff.def.spawnThingOnRemoved?.defName` contains `"Detoxifier"` (case-insensitive);
     - `hediff.def.label` contains `"detoxifier"` (case-insensitive).
   - **Info Card UI:** `ExplanationPart` outputs the matched bionic name(s) (`"Detoxifier bionic (detoxifier lung): x150%"`) and `GetInfoCardHyperlinks` links directly to the installed `HediffDef`.

4. **Combined Example Table (at `100%` Global Work Speed)**

   | Colonist Profile | Intellect Factor | Moving Factor | Detoxifier Factor | Effective Speed | Time per 6 Tiles |
   |---|---:|---:|---:|---:|---:|
   | Rookie cleaner (Int 2, 100% Moving, no bionics) | `0.72×` | `1.00×` | `1.00×` | **72%** | ~129s |
   | Average colonist (Int 7, 100% Moving, no bionics) | `1.02×` | `1.00×` | `1.00×` | **102%** | ~91s |
   | Researcher + Detoxifier Lung (Int 14, 100% Moving) | `1.44×` | `1.00×` | `1.50×` | **216%** | ~43s |
   | Bionic Specialist (Int 16, 125% Moving, Detoxifier Kidney) | `1.56×` | `1.25×` | `1.50×` | **293%** | ~32s |
   | Endgame Archotech Cleaner (Int 20, 150% Moving, Detoxifier Lung) | `1.80×` | `1.50×` | `1.50×` | **405%** | ~23s |

---

## 4. Proposed Architecture and Files

### 4.1 Pure Testable Math & Matching Rules — `Source/PollutionCleanSpeedRules.cs`
Dependency-free C# class linked into `Tests/AttractorFlow.Tests.csproj`:
- Constants: `IntellectBase = 0.60f`, `IntellectPerLevel = 0.06f`, `DetoxifierMultiplier = 1.5f`, `MinSpeed = 0.10f`.
- `IntellectFactor(int clampedSkillLevel)`
- `DetoxifierFactor(bool hasDetoxifierBionic)`
- `ComputeSpeed(float baseValue, int? intellectLevel, float movingCapacity, bool hasDetoxifierBionic, float globalWorkSpeed = 1f)`
- `MatchesDetoxifierToken(string defName, string spawnedThingDefName, string label)`: pure case-insensitive substring matcher for unit-testing official and modded bionic names.
- `ComputeWorkDeltaAdjustment(float effectiveSpeed, float vanillaGeneralLaborSpeed, int delta)`: exact pre-tick delta offset for `workDone`.

### 4.2 RimWorld StatPart & Harmony Integration — `Source/PollutionCleanSpeed.cs`
1. **`StatPart_DetoxifierBionic : StatPart`**
   - Wired into `PoluxKeeper_PollutionClearSpeed` `<parts>`.
   - Inspects `req.Thing as Pawn`, applies `×1.5f` when any Detoxifier bionic is present, formats the localized tooltip line, and yields `Dialog_InfoCard.Hyperlink` entries.
2. **`PollutionCleanSpeedUtility`**
   - Caches `StatDef` lookup (`PoluxKeeper_PollutionClearSpeed`) with a safe fallback to `PollutionCleanSpeedRules.ComputeSpeed(...)` if another mod alters defs or Biotech is absent.
   - `GetEffectiveCleanSpeed(Pawn pawn)`: returns vanilla `GeneralLaborSpeed` if `!ModsConfig.BiotechActive` or `!PoluxKeeper.Settings.scalePollutionCleaningSpeed`; otherwise returns `pawn.GetStatValue(PollutionClearSpeedDef)`.
3. **`JobDriverClearPollutionSpeedPatch`** (registered via `ApplyPatch(harmony, typeof(JobDriverClearPollutionSpeedPatch))` in `PoluxKeeper.cs`)
   - Target: `[HarmonyPatch(typeof(JobDriver_ClearPollution), "MakeNewToils")]`
   - Uses a cached `FieldInfo` for `JobDriver_ClearPollution.workDone` (`AccessTools.Field(typeof(JobDriver_ClearPollution), "workDone")`).
   - **Why wrap `toil.tickIntervalAction` in `MakeNewToils` instead of transpiling compiler-generated closures:**
     - `MakeNewToils` is an iterator (`IEnumerable<Toil>`) containing a nested closure (`<>c__DisplayClass*`), whose generated type/method names can differ between Mono (`net48`, 1.6) and Roslyn/.NET 10 (`net10.0`, 1.7).
     - Wrapping `Action<int> baseTickInterval = toil.tickIntervalAction` on the final work toil is 100% compiler-agnostic across 1.6 and 1.7:
       1. Reads `effectiveSpeed = PollutionCleanSpeedUtility.GetEffectiveCleanSpeed(pawn)` and `vanillaSpeed = pawn.GetStatValue(StatDefOf.GeneralLaborSpeed)`.
       2. Pre-adjusts `workDone += (effectiveSpeed - vanillaSpeed) * delta`.
       3. Invokes `baseTickInterval(delta)`, which adds `vanillaSpeed * delta` (bringing total gain to `effectiveSpeed * delta`) and runs vanilla completion (`ClearPollutionAt`, `Wastepack` spawn, `ReadyForNextToil`) untouched!

### 4.3 XML Defs, Settings & Localization
- `PoluxKeeper/Defs/StatDefs/Stats_Pawns_Pollution.xml`:
  - `StatDef` `PoluxKeeper_PollutionClearSpeed` (`MayRequire="Ludeon.RimWorld.Biotech"`), `<category>PawnWork</category>`, `<neverDisabled>true</neverDisabled>`, `<showOnPlayerMechanoids>true</showOnPlayerMechanoids>`, `<statFactors><li>WorkSpeedGlobal</li></statFactors>`, `SkillNeed_BaseBonus` (`Intellectual`, `baseValue = 0.60`, `bonusPerLevel = 0.06`, `required = false`), `capacityFactors` (`Moving`, `weight = 1`), and `<parts><li Class="BetterRimworlds.PoluxKeeper.StatPart_DetoxifierBionic" /></parts>`.
- `Source/Settings.cs`:
  - Add `public bool scalePollutionCleaningSpeed = true;` persisted as `"brw.BetterRimworlds.PoluxKeeper.scalePollutionCleaningSpeed"`.
- `PoluxKeeper/Languages/English/Keyed/English.xml`:
  - `PoluxKeeper_ScalePollutionCleaningSpeed`: *"Scale pollution cleaning speed with Movement, Intellectual, and Detoxifier bionics"*
  - `PoluxKeeper_StatsReport_DetoxifierBionic`: *"Detoxifier bionic ({0})"*

---

## 5. Open Design Dials for Review

Before implementation, three quick tuning choices are easy to adjust if you want them tweaked:
1. **Intellect curve steepness:** Keep gentle `0.60 + 0.06 × level` (`60%` → `180%`), or go steeper like `DrugSynthesisSpeed` (`0.30 + 0.0875 × level`, `30%` → `205%`)?
2. **`DetoxifierStomach` (Royalty's *"sterilizing stomach"*):** Include it (since its internal RimWorld `defName` is `DetoxifierStomach`), or restrict strictly to Biotech's `DetoxifierLung` / `DetoxifierKidney` + modded `"detoxifier"`-labeled bionics?
3. **Movement source:** Use Health `Moving` capacity (`100%` baseline, boosted by Bionic/Archotech legs and Go-Juice, unaffected by darkness), or normalize `MoveSpeed / 4.6f` so traits like `Jogger` also speed up the scrubbing action itself?

---

## 6. Verification & Test Plan

1. **Unit tests (`Tests/AttractorFlow.Tests.csproj`)**:
   - Link `Source/PollutionCleanSpeedRules.cs` and add tests in `Tests/Program.cs` covering:
     - Skill scaling across Intellectual `0`, `7`, `14`, `20`, and `null` (mechanoid).
     - Moving capacity scaling (`0.5`, `1.0`, `1.25`, `1.5`) and `0.10` floor clamping.
     - `1.5x` presence bonus for `DetoxifierLung`, `DetoxifierKidney`, `DetoxifierStomach`, and modded `ArchotechDetoxifierLiver`, plus non-matching negative tests (`BionicLung`, `BionicHeart`, natural organs) and non-stacking verification when multiple detoxifier bionics are present.
     - Exact equivalence of `workDone + (effective - vanilla) * delta + vanilla * delta == workDone + effective * delta` for both `effective > vanilla` and `effective < vanilla`.
2. **Build verification**:
   - Run `./build.sh` for both RimWorld 1.6 (`net48`) and RimWorld 1.7 (`net10.0`).
   - Run `dotnet run --project Tests/AttractorFlow.Tests.csproj`.
3. **In-game verification**:
   - Inspect a colonist's **Info Card -> Stats -> Work -> Pollution clearing speed** and verify the breakdown displays Base (`100%`), `Intellectual` skill, `Moving` capacity, and `Detoxifier bionic (×150%)` with working hyperlinks.
   - Time two colonists cleaning adjacent polluted patches (one low-Intellect baseline vs. one high-Intellect pawn with Bionic Legs + `DetoxifierLung`) and confirm progress-bar speed and completion time match the displayed stat ratio.
   - Install a second `DetoxifierLung` / `DetoxifierKidney` and confirm the Detoxifier multiplier remains `×150%` (non-stacking).
   - Test a colonist incapable of `Intellectual` and a `Mech_Cleansweeper` to confirm zero DevMode errors and clean fallback behavior.
   - Save and reload mid-clean (`workDone` ~50%) and confirm progress resumes seamlessly.
