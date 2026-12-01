# Polux fertilizer pipeline

Select a player-owned **Polux Terraformer**, then **Build output terminal**.
Place the terminal where packs should arrive. This creates its blueprint and
the connecting pipe blueprints in one action:

- Output terminal: **30 steel**, 500 construction work.
- Pipe: **1 steel per cell**, 35 construction work.
- No components, research, or separate power connection.
- The terminal is available only through this action, not the Architect menu
  or Build copy. The action disappears while a completed or planned connection
  to a terminal exists. The opt-out that hides it from the Architect menu also
  hides it from ideoligions' buildable list, so a small compatibility patch lets
  ideoligion members construct it normally.

Pipes join along their four edges. To join another terraformer to an existing
grid, select it and choose **Connect to fertilizer pipeline**; that plans a
route to the nearest completed terminal without building a second one. You can
also build additional **fertilizer pipes** from Biotech by hand. Branches,
intersections, and loops form one shared network. Terraformers and terminals
are themselves network nodes: no separate intake building is needed.

When several player-owned terraformers on the same map are selected together,
their pipeline actions collapse into one gizmo. **Build output terminal** plans
one shared terminal and routes from every selected terraformer that still needs
an output; **Connect to fertilizer pipeline** joins each unconnected selected
terraformer to the nearest completed network. The same multi-select rule applies
to the waste-automation toggle: one click sets the chosen state for every
selected terraformer.

Placement chooses a cardinal route around unbuildable cells, favoring existing
and planned pipe segments. It does not clear mountains or route through fog.
If no route exists, nothing is placed. Cancelling the terminal removes its
connection and restores the source's action; pipe blueprints remain, since
other terraformers can share them. Cancel unwanted pipe plans normally.

## Output and failure behavior

The terraformer continues enriching its surrounding land first. Fertilizer
that it would otherwise eject is immediately sent through a **completed**
connection, one production event at a time. There is no 75-pack waiting period.
Already scattered packs are not collected.

The terminal fills compatible stacks in its eight neighboring cells before
using an empty neighbor. It never places packs in its own cell, where the box
would hide them. Place a stockpile next to it if you want normal hauling and
storage behavior. Packs retain their normal deterioration/dissolution behavior
after delivery. The terminal does not provide refrigeration.

If a shared network has multiple terminals, it tries them in stable creation
order, using the next if the earlier one is full. If all outlets are blocked,
or construction/destruction leaves no completed route, the remaining packs
are ejected beside the source as before. Repairing a pipe restores delivery.
Networks are reconstructed from buildings and plans after loading a save.

## Performance

There are no pipe or terminal ticks, moving cargo entities, pawn pathfinding,
or periodic map scans. A production event checks cached connected components
and a fixed nine-cell output area per candidate terminal.

Topology is rebuilt lazily when vanilla's building/blueprint/frame revision
counters change (or a connector changes faction). Rebuilds enumerate only the
three relevant building definitions and their plans; graph traversal is linear
in network size. Unrelated construction can invalidate the cache, but normal
pawn movement and item spawning do not.

Route planning uses weighted shortest paths only when the player places a
terminal, with at most one buildability check per map cell. Reused cells cost
1 and new pipe cells cost 5, encouraging shared trunks without unlimited detours.

`dotnet run --project Tests/AttractorFlow.Tests.csproj` includes topology,
break/repair, map-edge, shared-route, blocked-route, randomized shortest-path,
and bounded full-map planner regression checks.
