# Task 03: Patch `CompPollutionPump.CompInspectStringExtra` for Fitted Polux Trees

## Goal
Currently, `Building_PoluxRootEnricher.GetInspectString()` displays the coordinated cleanup status, but selecting the **fitted Polux tree itself** still runs vanilla `CompPollutionPump.CompInspectStringExtra()`. Because `CompPollutionPump.CompTick` is bypassed for enrolled trees, the vanilla inspect line displays a frozen, stale countdown instead of the coordinated prime/cooldown/scheduled status required by `PLAN-CoordinatedCleaning.md` (item 6).

## Target Files
- `Source/PoluxCleaningCoordinator.cs`
- `Source/PoluxKeeper.cs`

## Required Changes

### 1. Add a tree-based inspect helper in `Source/PoluxCleaningCoordinator.cs`
In `PoluxCleaningCoordinator` (next to `GetInspectLine(Building_PoluxRootEnricher terraformer)` around line 650):
- Extract the formatting logic into a private helper `private string FormatInspectLine(RingEntry entry, int now)`.
- Have `public string GetInspectLine(Building_PoluxRootEnricher terraformer)` call `FormatInspectLine(entry, now)`.
- Add a public overload for trees:
  ```csharp
  public string GetInspectLine(Plant tree)
  {
      if (!initialized || tree == null)
          return null;
      if (!ringsByTreeId.TryGetValue(tree.thingIDNumber, out RingEntry entry) || !entry.IsPairActive)
          return null;

      int now = Find.TickManager?.TicksGame ?? 0;
      return FormatInspectLine(entry, now);
  }
  ```
- Add a static lookup helper for the Harmony patch (next to `ShouldBypassVanillaPump`):
  ```csharp
  internal static bool TryGetInspectLineForPump(CompPollutionPump pump, out string line)
  {
      line = null;
      if (!HooksReady || pump?.parent is not Plant plant)
          return false;
      if (plant.def != PoluxWasteUtility.TreeDef)
          return false;

      Map map = plant.Map;
      if (map == null)
          return false;

      PoluxCleaningCoordinator coordinator = TryGetForMap(map);
      if (coordinator == null || !coordinator.initialized)
          return false;

      line = coordinator.GetInspectLine(plant);
      return !string.IsNullOrEmpty(line);
  }
  ```

### 2. Add the Harmony patch class in `Source/PoluxCleaningCoordinator.cs`
Right after `CompPollutionPumpTickPatch`:
```csharp
[HarmonyPatch(typeof(CompPollutionPump), nameof(CompPollutionPump.CompInspectStringExtra))]
internal static class CompPollutionPumpInspectPatch
{
    private static bool Prefix(CompPollutionPump __instance, ref string __result)
    {
        if (PoluxCleaningCoordinator.TryGetInspectLineForPump(__instance, out string line))
        {
            __result = line;
            return false;
        }
        return true;
    }
}
```

### 3. Register the patch in `Source/PoluxKeeper.cs`
In `PoluxKeeper` constructor (around line 46), apply `CompPollutionPumpInspectPatch` individually via `ApplyPatch`:
```csharp
ApplyPatch(harmony, typeof(CompPollutionPumpInspectPatch));
```
Note: Do **not** fail `HooksReady` if the inspect patch fails—only core tick/grid/field hooks should gate `HooksReady` (inspect text is non-fatal).

## Guardrails
- Do NOT use `harmony.PatchAll`.
- Do NOT alter bare-tree inspect strings (when `TryGetInspectLineForPump` returns `false`, vanilla `CompInspectStringExtra` must run unchanged).
- Do NOT edit any files other than `Source/PoluxCleaningCoordinator.cs` and `Source/PoluxKeeper.cs`.
- Do NOT touch `CHANGELOG.md`.

## Verification
Run from `/code/Rimworld/PoluxKeeper`:
```bash
./build.sh
```
Both RimWorld 1.6 (`net48`) and 1.7 (`net10.0`) builds must succeed with zero errors.

## Done Checklist
- [ ] `GetInspectLine(Plant)` and `GetInspectLine(Building_PoluxRootEnricher)` share `FormatInspectLine(RingEntry, int)`.
- [ ] `CompPollutionPumpInspectPatch` prefixes `CompPollutionPump.CompInspectStringExtra` and overrides `__result` only for enrolled fitted Polux trees.
- [ ] `PoluxKeeper` registers `CompPollutionPumpInspectPatch` via `ApplyPatch`.
- [ ] `./build.sh` succeeds for both 1.6 and 1.7.
