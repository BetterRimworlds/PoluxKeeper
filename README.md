# PoluxKeeper

A small RimWorld 1.6 and 1.7 quality-of-life mod for inspecting and locating Polux trees.
Requires Biotech. Harmony is not required.

Select a Polux tree to see its existing vanilla growth percentage.
While it is growing, the inspect pane also estimates the growing time remaining at
the current rate. This estimate excludes resting time and cannot predict changes
in light, temperature, or other growing conditions.

The **Find other Polux trees** gizmo selects the next Polux tree on the current map
and centers the camera on it. Repeated clicks cycle through the trees and wrap
back to the beginning.

At far zoom, persistent markers show where Polux trees are and their growth
percentage. Markers scale with zoom and disappear at normal close zoom.
You can turn them off in the mod settings. Markers and cycling include all Polux
trees on the map, including trees under fog.

The mod reads `Plant.Growth` and patches the tree's growth time and harvest
behavior. Pollution absorption, spawning, and the rest of the tree's vanilla
behavior are unchanged. It uses vanilla components and an XML patch instead of
Harmony patches.

## Harvesting

A Polux tree takes 70 growing days to mature. Until it reaches 100% growth the
vanilla **Harvest** order is refused, and the inspect pane says so. Once it is
fully grown, harvest it normally anywhere on the map - no growing zone is needed.
Growers with Growing enabled will also collect mature trees on their own, using the
same vanilla Harvest job. Turn that off in the mod settings. Harvesting destroys
the tree and leaves the usual stump.

Each tree drops 0 to 3 seeds:

| Seeds | Chance |
|---|---:|
| 0 | 10% |
| 1 | 25% |
| 2 | 50% |
| 3 | 15% |

The colony cannot sell or gift Polux seeds, but traders, including the orbital
exotic trader, still stock them.

## Toxic rain

Toxic rain is a weather event and incident. Each visit rolls one percentage from
1% to 20%. That number is both the amount of pollution pulled off every polluted
world tile bordering the colony and the length of the rain, so a heavier roll
lasts longer. Most rolls land in the 5% to 10% band. The rolled amount is taken
as percentage points, not as a fraction of what remains: a 5% roll removes five
points from each bordering tile, and a tile with less than five points left is
cleaned to zero. The same pollution lands on the map as nearly broken toxic
wastepacks.

| Rolled pollution | Chance | Rain lasts | Pollution pulled per neighboring tile |
|----:|----:|----------:|---:|
|  1% |  2% |  1.0 days |  1% |
|  2% |  3% |  1.9 days |  2% |
|  3% |  3% |  2.4 days |  3% |
|  4% |  4% |  2.7 days |  4% |
|  5% |  9% |  3.0 days |  5% |
|  6% | 10% |  4.2 days |  6% |
|  7% | 11% |  5.1 days |  7% |
|  8% | 11% |  6.0 days |  8% |
|  9% | 10% |  7.2 days |  9% |
| 10% |  9% |  8.2 days | 10% |
| 11% |  6% |  9.1 days | 11% |
| 12% |  5% | 10.0 days | 12% |
| 13% |  4% | 10.8 days | 13% |
| 14% |  3% | 11.5 days | 14% |
| 15% |  3% | 12.2 days | 15% |
| 16% |  2% | 12.8 days | 16% |
| 17% |  2% | 13.4 days | 17% |
| 18% |  1% | 14.0 days | 18% |
| 19% |  1% | 14.5 days | 19% |
| 20% |  1% | 15.0 days | 20% |

Rain lengths are rounded to one decimal place. The chance column is the
probability of each roll, and the pollution column applies to every bordering
world tile that still has pollution. One point is one percentage point of a
tile's full pollution capacity, not one percent of the pollution remaining on
it.

## Toxic rain attractor

This building is added only when Royalty is enabled. Without that DLC the rest
of the mod is unchanged. The attractor is a player-built weather controller. It
uses the weather controller artwork and forces toxic rain while it is running.
One map holds one attractor. It requires the wastepack atomizer research.

The intensity control uses the table above. Choosing 1% pulls 1 percentage
point off every polluted world tile within 25 tiles and the rain lasts 1 day.
Choosing 20% pulls 20 points and the rain lasts 15 days. Packs land through
the storm, not all at once, and only packs that fit on open ground are taken
off the world tiles.

Charging draws 2,000 kW until the capacitor holds the selected intensity.
The 20% intensity needs 10,000 kW-days, which is five days at the charge
draw. Starting the rain spends that charge. For the whole run the grid must
keep supplying the intensity: 500 kW at 1%, and 10,000 kW at 20%. A shortfall
pauses the rain. Shutting the machine down spends the capacitor; pollution
already on the map stays.

## Translations

These languages are fully translated:

- Arabic
- Chinese (Simplified)
- Chinese (Traditional)
- French
- Hindi
- Portuguese (European)
- Portuguese (Brazilian)
- Spanish (Castilian)
- Spanish (Latin American)

These languages still need a full translation:

- Catalan
- Czech
- Danish
- Dutch
- Estonian
- Finnish
- German
- Greek
- Hungarian
- Italian
- Japanese
- Korean
- Norwegian
- Polish
- Romanian
- Russian
- Slovak
- Swedish
- Turkish
- Ukrainian
- Vietnamese

## Build and install

The C# project remains in `Source/`. The 1.6 configuration targets .NET Framework
4.8; the 1.7 configuration targets .NET 10. Building requires a .NET SDK, the
managed assemblies from a RimWorld 1.6 installation, and the RimWorld 1.7
installation at `/rimworld/1.7-steam`. Run `./build.sh` from this repository's
root. The default game installation is `/rimworld/1.6`.

```sh
./build.sh
# Use a different RimWorld installation:
RimWorldInstall=/path/to/RimWorld ./build.sh
# Build and copy the mod into that installation's Mods directory:
./build.sh /path/to/RimWorld
# Package the built mod:
./release.sh /tmp/PoluxKeeper-1.0.0.zip
```

These paths assume the Linux game layout. RimWorld 1.6 uses
`RimWorldLinux_Data/Managed`; RimWorld 1.7 keeps its assemblies in the install
root.

`./build.sh` writes `PoluxKeeper.dll` to
`/rimworld/1.6/Mods/PoluxKeeper/1.6/Assemblies/` and
`/rimworld/1.6/Mods/PoluxKeeper/1.7/Assemblies/`, then copies that installed pack
to `/rimworld/1.7-steam/Mods/PoluxKeeper`. The assembly is not stored in this
repository. Enable the mod after Biotech, and restart RimWorld after building or
updating the assembly.

## In-game verification

1. Load a Biotech map with several Polux trees at different growth percentages.
2. Select each tree and compare the inspect percentage with its vanilla growth
   value in developer tools.
3. Repeatedly click **Find other Polux trees**. Confirm one tree is selected at a
   time, the camera follows it, and the cycle wraps. Repeat with a single tree.
4. Zoom out and back in. Confirm distant markers remain readable, show the right
   percentages, and disappear at close zoom.
5. Save and reload, switch maps, and remove or plant a tree. Confirm the markers
   and cycling reflect the current map's trees.
6. Try the Harvest order on an immature tree and confirm it is refused. On a fully
   grown tree, confirm Harvest is available outside any growing zone, destroys the
   tree, leaves a stump, and drops 0 to 3 seeds.

Part of the [Better Rimworlds](https://github.com/BetterRimworlds) collection.
