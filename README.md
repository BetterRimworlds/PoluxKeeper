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
