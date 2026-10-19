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

The mod reads `Plant.Growth`; it does not store a separate growth value or change
growth speed, pollution absorption, spawning, or any other tree behavior. It uses
vanilla components and an XML patch instead of Harmony patches.

## Seed harvest

Stock Polux trees are not a seed crop. Harvesting one cuts it down for wood, and
growers never walk over to do that on their own: automatic harvest only scans
growing zones, and Polux trees are planted outside those zones. A separate mod can
change the tree so a mature harvest drops Polux seeds and leaves the tree standing.

When that is the case, colonists with the Growing work enabled harvest mature trees
the same way they harvest crops. One grower will gather a few nearby trees in a
single trip. Trees marked for cutting or uprooting are left alone, and forbidding
a tree skips it. The inspect pane says **Ready for seed harvest** while a tree is
waiting. Turn the behavior off in the mod settings. With no seed-harvest mod
installed, growers keep ignoring Polux trees.

Polux seeds stay on trader stock lists, including the orbital exotic trader, but
the colony cannot sell or gift them.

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

Part of the [Better Rimworlds](https://github.com/BetterRimworlds) collection.
