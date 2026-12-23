#!/usr/bin/env python3
"""
Generate a Markdown meteorological & Toxic Rain report from one or more
RimWorld (.rws) savegames using PoluxKeeper's saved restoration, archive,
and Imperial logistics data.

Usage:
    scripts/toxic-rain-report.py SAVE1.rws [SAVE2.rws ...] [-o REPORT.md] [--map FILTER ...]
"""

from __future__ import annotations

import argparse
import os
import re
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from typing import Dict, List, Optional, Set, Tuple

TICKS_PER_DAY = 60_000.0
DAYS_PER_YEAR = 60.0
DAYS_PER_QUADRUM = 15.0
CELLS_PER_WASTEPACK = 6.0


@dataclass
class AdjacentTileRecord:
    tile_id: str
    removed: float
    cleared: bool


@dataclass
class ToxicRainEvent:
    start_tick: int
    map_uid: Optional[str]
    settlement_name: str
    label: str
    pct_points: float
    duration_days: float

    @property
    def start_day(self) -> float:
        return self.start_tick / TICKS_PER_DAY

    @property
    def end_day(self) -> float:
        return self.start_day + self.duration_days

    @property
    def rate_per_day(self) -> float:
        return self.pct_points / self.duration_days if self.duration_days > 0 else 0.0


@dataclass
class BiomeEvent:
    tick: int
    world_object: Optional[str]
    label: str
    text: str

    @property
    def day(self) -> float:
        return self.tick / TICKS_PER_DAY


@dataclass
class ShipmentRecord:
    shipment_id: int
    origin_id: str
    dest_id: str
    packs: int
    departure_tick: int
    arrival_tick: int
    state: str


@dataclass
class MapSnapshot:
    map_index: int
    unique_id: str
    parent_wo: str
    settlement_id: str
    settlement_name: str
    tile_id: str
    layer_id: int
    size_x: int
    size_z: int
    created_tick: int
    attractors: int
    terraformers: int
    imperial_buildings: List[str]
    original_biome: Optional[str]
    current_biome: Optional[str]
    biome_transitions: int
    pollution_at_gen: int
    pollution_now: int
    ground_cleaned_total_frac: float
    rich_gained: int
    growable_gained: int
    adjacent_tiles: List[AdjacentTileRecord]
    active_conditions: List[Tuple[str, float, float]]
    last_toxic_rain_tick: Optional[int]

    @property
    def area(self) -> int:
        return self.size_x * self.size_z

    @property
    def total_adjacent_removed(self) -> float:
        return sum(a.removed for a in self.adjacent_tiles)


@dataclass
class SaveData:
    path: str
    filename: str
    ticks_game: int
    maps: Dict[str, MapSnapshot] = field(default_factory=dict)  # keyed by unique_id
    toxic_events: List[ToxicRainEvent] = field(default_factory=list)
    biome_events: List[BiomeEvent] = field(default_factory=list)
    shipments: List[ShipmentRecord] = field(default_factory=list)
    archive_min_tick: Optional[int] = None
    archive_max_tick: Optional[int] = None

    @property
    def day(self) -> float:
        return self.ticks_game / TICKS_PER_DAY


def parse_tile_and_layer(raw: Optional[str]) -> Tuple[str, int]:
    if not raw:
        return ("?", 0)
    parts = [p.strip() for p in raw.split(",")]
    tile_id = parts[0] or "?"
    layer_id = 0
    if len(parts) > 1 and parts[1]:
        try:
            layer_id = int(parts[1])
        except ValueError:
            layer_id = 0
    return (tile_id, layer_id)


def storm_map_key(ev: ToxicRainEvent) -> str:
    return f"uid:{ev.map_uid}" if ev.map_uid else f"name:{ev.settlement_name.lower()}"


def clipped_duration(ev: ToxicRainEvent, window_start: float, window_end: float) -> float:
    return max(0.0, min(window_end, ev.end_day) - max(window_start, ev.start_day))


def union_clipped_duration(
    events: List[ToxicRainEvent], window_start: float, window_end: float
) -> float:
    intervals = sorted(
        (max(window_start, ev.start_day), min(window_end, ev.end_day))
        for ev in events
        if min(window_end, ev.end_day) > max(window_start, ev.start_day)
    )
    if not intervals:
        return 0.0
    total = 0.0
    cur_s, cur_e = intervals[0]
    for s, e in intervals[1:]:
        if s <= cur_e:
            cur_e = max(cur_e, e)
        else:
            total += cur_e - cur_s
            cur_s, cur_e = s, e
    return total + (cur_e - cur_s)


def parse_size(raw: Optional[str]) -> Tuple[int, int]:
    if not raw:
        return (250, 250)
    m = re.match(r"\((\d+),\s*\d+,\s*(\d+)\)", raw.strip())
    if m:
        return (int(m.group(1)), int(m.group(2)))
    return (250, 250)


def format_age(days: float) -> str:
    years = int(days // DAYS_PER_YEAR)
    rem = days - years * DAYS_PER_YEAR
    quadrums = int(rem // DAYS_PER_QUADRUM)
    d = rem - quadrums * DAYS_PER_QUADRUM
    parts = []
    if years > 0:
        parts.append(f"{years}y")
    if quadrums > 0 or years > 0:
        parts.append(f"{quadrums}q")
    parts.append(f"{d:.1f}d")
    return " ".join(parts)


def parse_save(path: str) -> SaveData:
    tree = ET.parse(path)
    root = tree.getroot()
    game = root.find("game")
    if game is None:
        raise ValueError(f"Invalid RimWorld save (missing <game>): {path}")

    ticks_game = int(game.findtext("tickManager/ticksGame") or "0")
    data = SaveData(
        path=path,
        filename=os.path.basename(path),
        ticks_game=ticks_game,
    )

    # World objects (settlements)
    wo_info: Dict[str, Tuple[str, str, int, int]] = {}  # WorldObject_ID -> (name, tile, layerId, createdTick)
    for wo in game.findall("world/worldObjects/worldObjects/li"):
        wo_id = wo.findtext("ID")
        if not wo_id:
            continue
        name = wo.findtext("nameInt") or wo.findtext("name") or f"WorldObject_{wo_id}"
        tile, layer_id = parse_tile_and_layer(wo.findtext("tile"))
        created = int(wo.findtext("creationGameTicks") or "0")
        wo_info[f"WorldObject_{wo_id}"] = (name, tile, layer_id, created)

    # PlanetRestoration world component (snapshots + cumulative RestoredTile)
    pr_snapshots: Dict[str, Dict[str, str]] = {}
    pr_tiles: Dict[Tuple[str, int], float] = {}
    for wc in game.findall("world/components/li"):
        cls = wc.attrib.get("Class", "")
        if "PlanetRestoration" in cls:
            for snap in wc.findall("mapSnapshots/li"):
                uid = snap.findtext("uniqueId")
                if uid:
                    pr_snapshots[uid] = {
                        c.tag: (c.text or "") for c in snap if len(c) == 0
                    }
            for rt in wc.findall("tiles/li"):
                tid = rt.findtext("tileId")
                if tid:
                    lid = int(rt.findtext("layerId") or "0")
                    pr_tiles[(tid, lid)] = float(rt.findtext("removed") or "0")
        elif "ImperialLogistics" in cls:
            shipments_el = wc.find("shipments")
            if shipments_el is not None:
                for s in shipments_el:
                    data.shipments.append(
                        ShipmentRecord(
                            shipment_id=int(s.findtext("shipmentId") or "0"),
                            origin_id=s.findtext("originSettlementId") or "",
                            dest_id=s.findtext("destinationSettlementId") or "",
                            packs=int(s.findtext("packCount") or "0"),
                            departure_tick=int(s.findtext("departureTick") or "0"),
                            arrival_tick=int(s.findtext("arrivalTick") or "0"),
                            state=s.findtext("state") or "",
                        )
                    )

    # Maps
    maps_el = game.find("maps")
    if maps_el is not None:
        for idx, m in enumerate(maps_el.findall("li"), start=1):
            uid = m.findtext("uniqueID") or str(idx)
            parent = m.findtext("mapInfo/parent") or ""
            size_x, size_z = parse_size(m.findtext("mapInfo/size"))
            name, tile_id, layer_id, created_tick = wo_info.get(parent, (parent or f"Map {idx}", "?", 0, 0))
            settlement_id = parent.replace("WorldObject_", "") if parent.startswith("WorldObject_") else ""

            attractors = 0
            terraformers = 0
            imperial_buildings: List[str] = []
            for t in m.findall("things/thing"):
                tdef = t.findtext("def") or ""
                if "ToxicRainAttractor" in tdef or "Attractor" in tdef:
                    attractors += 1
                elif "PoluxTerraformer" in tdef:
                    terraformers += 1
                elif "ImperialDispatchTerminal" in tdef or "ImperialReceivingBeacon" in tdef:
                    imperial_buildings.append(tdef)

            pollution_at_gen = 0
            pollution_now: Optional[int] = None
            live_poll = m.findtext("pollutionGrid/grid/trueCount")
            if live_poll is not None:
                try:
                    val = int(live_poll)
                    if val >= 0:
                        pollution_now = val
                except ValueError:
                    pass
            original_biome = None
            biome_transitions = 0
            adjacent_tiles: List[AdjacentTileRecord] = []

            for c in m.findall("components/li"):
                cls = c.attrib.get("Class", "")
                if cls == "PollutionInfo" or cls.endswith(".PollutionInfo"):
                    pollution_at_gen = int(float(c.findtext("pollutionAtGen") or "0"))
                elif "BiomeTransitionMapComponent" in cls:
                    original_biome = c.findtext("poluxBiomeOriginal")
                    biome_transitions = int(c.findtext("poluxBiomeTransitions") or "0")
                elif "RestorationMapComponent" in cls:
                    baseline = c.findtext("baselineCells")
                    if pollution_now is None and baseline is not None:
                        bval = int(baseline)
                        if bval >= 0:
                            pollution_now = bval
                    at_gen = c.findtext("atGenCells")
                    if at_gen is not None and int(at_gen) >= 0:
                        pollution_at_gen = int(at_gen)
                    for at in c.findall("adjacentTiles/li"):
                        adjacent_tiles.append(
                            AdjacentTileRecord(
                                tile_id=at.findtext("tileId") or "?",
                                removed=float(at.findtext("removed") or "0"),
                                cleared=((at.findtext("cleared") or "").strip().lower() == "true"),
                            )
                        )

            snap = pr_snapshots.get(uid, {})
            if layer_id == 0 and snap.get("layerId"):
                try:
                    layer_id = int(snap["layerId"])
                except ValueError:
                    pass
            current_biome = snap.get("biome")
            if not original_biome:
                original_biome = snap.get("originalBiome")
            rich_gained = int(snap.get("richGained") or "0")
            growable_gained = int(snap.get("growableGained") or "0")
            if pollution_now is None and snap.get("pollutionNow"):
                sval = int(snap["pollutionNow"])
                if sval >= 0:
                    pollution_now = sval
            if pollution_now is None:
                pollution_now = 0

            active_conditions: List[Tuple[str, float, float]] = []
            for gc in m.findall("gameConditionManager/activeConditions/li"):
                gc_def = gc.findtext("def") or "?"
                st = int(gc.findtext("startTick") or "0") / TICKS_PER_DAY
                dur = int(gc.findtext("duration") or "0") / TICKS_PER_DAY
                active_conditions.append((gc_def, st, dur))

            last_toxic_tick: Optional[int] = None
            lft = m.find("storyState/lastFireTicks")
            if lft is not None:
                keys_el = lft.find("keys")
                vals_el = lft.find("values")
                if keys_el is not None and vals_el is not None:
                    for k_el, v_el in zip(keys_el, vals_el):
                        if k_el.text == "ToxicRain" and v_el.text:
                            last_toxic_tick = int(v_el.text)

            data.maps[uid] = MapSnapshot(
                map_index=idx,
                unique_id=uid,
                parent_wo=parent,
                settlement_id=settlement_id,
                settlement_name=name,
                tile_id=tile_id,
                layer_id=layer_id,
                size_x=size_x,
                size_z=size_z,
                created_tick=created_tick,
                attractors=attractors,
                terraformers=terraformers,
                imperial_buildings=imperial_buildings,
                original_biome=original_biome,
                current_biome=current_biome,
                biome_transitions=biome_transitions,
                pollution_at_gen=pollution_at_gen,
                pollution_now=pollution_now,
                ground_cleaned_total_frac=pr_tiles.get((tile_id, layer_id), 0.0),
                rich_gained=rich_gained,
                growable_gained=growable_gained,
                adjacent_tiles=sorted(adjacent_tiles, key=lambda a: -a.removed),
                active_conditions=active_conditions,
                last_toxic_rain_tick=last_toxic_tick,
            )

    # Archive events (Toxic Rain & Biome Transformed)
    arch_ticks: List[int] = []
    for a in game.findall("history/archive/archivables/li"):
        label = a.findtext("label") or ""
        text = a.findtext("text") or ""
        tick = int(a.findtext("arrivalTick") or a.findtext("startingTick") or "0")
        if tick > 0:
            arch_ticks.append(tick)

        targets = [lt.text or "" for lt in a.findall(".//lookTargets/targets/li")]
        if label.startswith("Toxic rain:"):
            settlement_name = label.split(":", 1)[1].strip()
            map_uid = None
            for t in targets:
                m_uid = re.search(r"Map_(\d+)", t)
                if m_uid:
                    map_uid = m_uid.group(1)
                    break
            m_pct = re.search(r"Up to ([0-9.]+) percentage points", text)
            m_days = re.search(r"over ([0-9.]+) days?", text)
            data.toxic_events.append(
                ToxicRainEvent(
                    start_tick=tick,
                    map_uid=map_uid,
                    settlement_name=settlement_name,
                    label=label,
                    pct_points=float(m_pct.group(1)) if m_pct else 0.0,
                    duration_days=float(m_days.group(1)) if m_days else 0.0,
                )
            )
        elif "biome transformed" in label.lower():
            wo_ref = None
            for t in targets:
                m_wo = re.search(r"(WorldObject_\d+)", t)
                if m_wo:
                    wo_ref = m_wo.group(1)
                    break
            data.biome_events.append(
                BiomeEvent(tick=tick, world_object=wo_ref, label=label, text=text.strip())
            )

    if arch_ticks:
        data.archive_min_tick = min(arch_ticks)
        data.archive_max_tick = max(arch_ticks)

    return data


def compute_exact_overlap(
    events: List[ToxicRainEvent], window_start: float, window_end: float
) -> Dict[int, float]:
    """Exact sweep-line calculation of simultaneous active maps across [window_start, window_end]."""
    boundaries: Set[float] = {window_start, window_end}
    clamped: List[Tuple[float, float, str]] = []
    for ev in events:
        s = max(window_start, ev.start_day)
        e = min(window_end, ev.end_day)
        if e > s:
            clamped.append((s, e, storm_map_key(ev)))
            boundaries.add(s)
            boundaries.add(e)

    pts = sorted(boundaries)
    durations: Dict[int, float] = {}
    for i in range(len(pts) - 1):
        a, b = pts[i], pts[i + 1]
        mid = 0.5 * (a + b)
        active = {mkey for s, e, mkey in clamped if s <= mid < e}
        k = len(active)
        durations[k] = durations.get(k, 0.0) + (b - a)
    return durations


def build_ascii_clusters(
    events: List[ToxicRainEvent], gap_threshold_days: float = 4.0, width: int = 64
) -> List[str]:
    """Group storms into contiguous clusters and render readable ASCII timelines."""
    if not events:
        return []

    ordered = sorted(events, key=lambda e: e.start_day)
    clusters: List[List[ToxicRainEvent]] = []
    cur: List[ToxicRainEvent] = [ordered[0]]
    cur_end = ordered[0].end_day

    for ev in ordered[1:]:
        if ev.start_day <= cur_end + gap_threshold_days:
            cur.append(ev)
            cur_end = max(cur_end, ev.end_day)
        else:
            clusters.append(cur)
            cur = [ev]
            cur_end = ev.end_day
    clusters.append(cur)

    blocks: List[str] = []
    for cl in clusters:
        if len(cl) < 2:
            continue
        c_start = min(e.start_day for e in cl)
        c_end = max(e.end_day for e in cl)
        span = max(c_end - c_start, 1.0)
        rows: Dict[str, List[ToxicRainEvent]] = {}
        for ev in cl:
            rows.setdefault(storm_map_key(ev), []).append(ev)
        labels = {
            mkey: max(evs, key=lambda e: e.start_day).settlement_name
            for mkey, evs in rows.items()
        }
        names = sorted(labels.values())
        pad = max(len(n) for n in names) + 2

        lines = [
            f"Cluster: Day {c_start:.1f} -> {c_end:.1f} ({span:.1f} days, {len(cl)} storms)"
        ]
        for mkey in sorted(rows, key=lambda k: (labels[k].lower(), k)):
            name = labels[mkey]
            row = [" "] * width
            for ev in rows[mkey]:
                i0 = max(0, min(width - 1, int((ev.start_day - c_start) / span * width)))
                i1 = max(i0 + 1, min(width, int((ev.end_day - c_start) / span * width + 0.5)))
                for j in range(i0, i1):
                    row[j] = "="
                row[i0] = "["
                row[i1 - 1] = "]"
            lines.append(f"{name:<{pad}}|{''.join(row)}|")
        blocks.append("\n".join(lines))
    return blocks


def matches_filter(ms: MapSnapshot, filters: List[str]) -> bool:
    if not filters:
        return True
    for f in filters:
        fl = f.lower()
        if fl in (
            ms.settlement_name.lower(),
            ms.unique_id.lower(),
            ms.tile_id.lower(),
            f"map {ms.map_index}",
            f"map{ms.map_index}",
            str(ms.map_index),
        ):
            return True
    return False


def generate_markdown(saves: List[SaveData], map_filters: List[str]) -> str:
    saves = sorted(saves, key=lambda s: s.ticks_game)
    latest = saves[-1]
    earliest = saves[0] if len(saves) > 1 else None

    # Merge unique Toxic Rain & Biome events across all saves
    merged_toxic: Dict[Tuple[int, str], ToxicRainEvent] = {}
    merged_biome: Dict[Tuple[int, str], BiomeEvent] = {}
    for s in saves:
        for ev in s.toxic_events:
            merged_toxic[(ev.start_tick, ev.map_uid or ev.label)] = ev
        for bev in s.biome_events:
            merged_biome[(bev.tick, bev.label)] = bev

    all_toxic = sorted(merged_toxic.values(), key=lambda e: (e.start_tick, e.settlement_name))
    all_biome = sorted(merged_biome.values(), key=lambda e: e.tick)

    # Determine storm analysis window
    if all_toxic:
        win_start = all_toxic[0].start_day
    else:
        win_start = latest.day
    win_end = latest.day
    win_span = max(win_end - win_start, 0.0)

    out: List[str] = []
    out.append("# Toxic Rain Meteorological Report")
    out.append("")
    out.append(
        f"Generated by `scripts/toxic-rain-report.py` from **{len(saves)}** savefile(s)."
    )
    out.append("")
    out.append("## 1. Savegame Timeline")
    out.append("")
    out.append("| Save File | Game Day | Ticks | Toxic Rain Letters in Archive |")
    out.append("| :--- | :---: | :---: | :---: |")
    for s in saves:
        out.append(
            f"| `{s.filename}` | Day `{s.day:,.2f}` | `{s.ticks_game:,}` | {len(s.toxic_events)} |"
        )
    if earliest is not None:
        delta_d = latest.day - earliest.day
        out.append("")
        out.append(
            f"* **Delta between saves:** `{delta_d:.2f}` days ({format_age(delta_d)}) "
            f"from `{earliest.filename}` → `{latest.filename}`."
        )
    if all_toxic:
        out.append(
            f"* **Merged Toxic Rain archive window:** Day `{win_start:,.2f}` → Day `{win_end:,.2f}` "
            f"(**`{win_span:.2f}` days** / `{win_span / DAYS_PER_YEAR:.2f}` years, **{len(all_toxic)}** unique storms)."
        )
    out.append("")

    # Section 2: Per-Map Breakdown
    out.append("## 2. Per-Map Meteorological & Pollution Breakdown")
    out.append("")

    ordered_maps = sorted(latest.maps.values(), key=lambda m: m.map_index)
    selected_maps = [m for m in ordered_maps if matches_filter(m, map_filters)]

    for ms in selected_maps:
        age_days = (latest.ticks_game - ms.created_tick) / TICKS_PER_DAY if ms.created_tick > 0 else 0.0
        poll_gen_pct = (ms.pollution_at_gen / ms.area * 100.0) if ms.area else 0.0
        poll_now_pct = (ms.pollution_now / ms.area * 100.0) if ms.area else 0.0
        adj_pct = ms.total_adjacent_removed * 100.0
        adj_cells = int(round(ms.total_adjacent_removed * ms.area))
        adj_packs = int(round(adj_cells / CELLS_PER_WASTEPACK))
        ground_cleaned_pct = ms.ground_cleaned_total_frac * 100.0
        ground_cleaned_packs = int(round(ms.ground_cleaned_total_frac * ms.area / CELLS_PER_WASTEPACK))

        prev_ms = earliest.maps.get(ms.unique_id) if earliest else None

        biome_str = (
            f"`{ms.original_biome}` → `{ms.current_biome}` ({ms.biome_transitions} transitions)"
            if ms.original_biome and ms.current_biome and ms.original_biome != ms.current_biome
            else f"`{ms.current_biome or ms.original_biome or 'Unknown'}`"
        )
        imp_str = ", ".join(ms.imperial_buildings) if ms.imperial_buildings else "None"

        out.append(
            f"### Map {ms.map_index}: `{ms.settlement_name}` "
            f"(Tile `{ms.tile_id}`, `uniqueID {ms.unique_id}`, `{ms.size_x}×{ms.size_z}`)"
        )
        out.append("")
        out.append(
            f"* **Age:** **{format_age(age_days)}** (`{age_days:.1f}` days, founded Day `{ms.created_tick / TICKS_PER_DAY:,.1f}`)"
        )
        out.append(
            f"* **Infrastructure:** `{ms.attractors}` Toxic Rain Attractor(s), "
            f"`{ms.terraformers}` Polux Terraformer(s), Imperial: `{imp_str}`"
        )
        out.append(
            f"* **Biome & Soil:** {biome_str} · Rich Soil gained: `{ms.rich_gained:,}` cells "
            f"(`{ms.rich_gained / ms.area * 100:.1f}%`)"
        )

        # Pollution line (with delta if multiple saves)
        if prev_ms is not None:
            prev_pct = prev_ms.pollution_now / prev_ms.area * 100.0
            delta_pct = poll_now_pct - prev_pct
            out.append(
                f"* **Ground Pollution:** Started `{poll_gen_pct:.1f}%` (`{ms.pollution_at_gen:,}` cells) → "
                f"`{prev_pct:.1f}%` (`{prev_ms.pollution_now:,}`) in `{earliest.filename}` → "
                f"**`{poll_now_pct:.1f}%`** (`{ms.pollution_now:,}`) in `{latest.filename}` "
                f"(net `{delta_pct:+.1f}%`)"
            )
        else:
            out.append(
                f"* **Ground Pollution:** Started `{poll_gen_pct:.1f}%` (`{ms.pollution_at_gen:,}` cells) → "
                f"Currently **`{poll_now_pct:.1f}%`** (`{ms.pollution_now:,}` cells)"
            )

        out.append(
            f"* **Lifetime Ground Cleaned (`PlanetRestoration`):** **`{ground_cleaned_pct:,.1f}%`** "
            f"(~`{ground_cleaned_packs:,}` wastepacks)"
        )

        # Neighbor rain burden
        if prev_ms is not None:
            prev_adj_pct = prev_ms.total_adjacent_removed * 100.0
            delta_adj = adj_pct - prev_adj_pct
            out.append(
                f"* **Lifetime Neighbor Rain Pulled (`adjacentTiles`):** **`{adj_pct:,.2f}%`** "
                f"(~`{adj_cells:,}` cells / ~`{adj_packs:,}` wastepacks; **`+{delta_adj:.2f}%`** since `{earliest.filename}`)"
            )
        else:
            out.append(
                f"* **Lifetime Neighbor Rain Pulled (`adjacentTiles`):** **`{adj_pct:,.2f}%`** "
                f"(~`{adj_cells:,}` cells / ~`{adj_packs:,}` wastepacks)"
            )

        if ms.last_toxic_rain_tick is not None:
            ago = (latest.ticks_game - ms.last_toxic_rain_tick) / TICKS_PER_DAY
            out.append(
                f"* **Last Toxic Rain Trigger:** Day `{ms.last_toxic_rain_tick / TICKS_PER_DAY:,.2f}` "
                f"(`{ago:.1f}` days ago)"
            )
        if ms.active_conditions:
            conds = ", ".join(
                f"`{c}` ({dur:.1f}d, ends Day `{st + dur:,.1f}`)"
                for c, st, dur in ms.active_conditions
            )
            out.append(f"* **Active Game Conditions:** {conds}")

        # Biome transformation letters for this map
        map_biomes = [b for b in all_biome if b.world_object == ms.parent_wo]
        for bev in map_biomes:
            b_age = (bev.tick - ms.created_tick) / TICKS_PER_DAY if ms.created_tick > 0 else 0.0
            out.append(
                f"* **Archive Biome Event:** Day `{bev.day:,.2f}` (map age `{format_age(b_age)}`) — *{bev.label}*"
            )

        # Neighbor breakdown table
        if ms.adjacent_tiles:
            out.append("")
            out.append("| Neighbor Tile | Pollution Washed Onto Map | Ever Cleared |")
            out.append("| :--- | :---: | :---: |")
            for at in ms.adjacent_tiles:
                status = "Yes" if at.cleared else "No"
                out.append(f"| `{at.tile_id}` | `{at.removed * 100:.2f}%` | {status} |")

        # Imperial shuttle throughput & treadmill ratio
        out_all = [s for s in latest.shipments if s.origin_id == ms.settlement_id]
        in_all = [s for s in latest.shipments if s.dest_id == ms.settlement_id]
        if out_all or in_all:
            out.append("")
            if out_all:
                out_deliv = [s for s in out_all if s.state == "Delivered"]
                out_pend = [s for s in out_all if s.state in ("InTransit", "Holding")]
                out_canc = [s for s in out_all if s.state == "Cancelled"]
                extras = []
                if out_pend:
                    extras.append(f"{len(out_pend)} pending, {sum(s.packs for s in out_pend):,} packs")
                if out_canc:
                    extras.append(f"{len(out_canc)} cancelled")
                extra_str = f" ({'; '.join(extras)})" if extras else ""
                if out_deliv:
                    tot_packs = sum(s.packs for s in out_deliv)
                    t0 = min(s.departure_tick for s in out_deliv) / TICKS_PER_DAY
                    t1 = max(s.departure_tick for s in out_deliv) / TICKS_PER_DAY
                    span_s = max(t1 - t0, 1.0)
                    rate_p = tot_packs / span_s
                    rate_pct = (rate_p * CELLS_PER_WASTEPACK / ms.area) * 100.0
                    out.append(
                        f"* **Imperial Shuttle Exports (delivered ledger):** `{len(out_deliv)}` delivered, "
                        f"`{tot_packs:,}` ledger packs over `{span_s:.1f}` days (**`{rate_p:.1f}` packs/day** = "
                        f"`-{rate_pct:.2f}%` map/day; ~`{tot_packs // 5:,}` survival meals at 5:1){extra_str}."
                    )
                else:
                    out.append(f"* **Imperial Shuttle Exports (ledger):** `0` delivered{extra_str}.")
            if in_all:
                in_deliv = [s for s in in_all if s.state == "Delivered"]
                in_pend = [s for s in in_all if s.state in ("InTransit", "Holding")]
                in_canc = [s for s in in_all if s.state == "Cancelled"]
                extras = []
                if in_pend:
                    extras.append(f"{len(in_pend)} pending, {sum(s.packs for s in in_pend):,} packs")
                if in_canc:
                    extras.append(f"{len(in_canc)} cancelled")
                extra_str = f" ({'; '.join(extras)})" if extras else ""
                if in_deliv:
                    tot_packs = sum(s.packs for s in in_deliv)
                    ticks = [s.arrival_tick if s.arrival_tick > 0 else s.departure_tick for s in in_deliv]
                    t0 = min(ticks) / TICKS_PER_DAY
                    t1 = max(ticks) / TICKS_PER_DAY
                    span_s = max(t1 - t0, 1.0)
                    out.append(
                        f"* **Imperial Shuttle Imports (delivered ledger):** `{len(in_deliv)}` delivered, "
                        f"`{tot_packs:,}` ledger packs over `{span_s:.1f}` days (**`{tot_packs / span_s:.1f}` packs/day**){extra_str}."
                    )
                else:
                    out.append(f"* **Imperial Shuttle Imports (ledger):** `0` delivered{extra_str}.")

        # Treadmill calculation between saves
        if prev_ms is not None:
            net_cleared_pct = (prev_ms.pollution_now - ms.pollution_now) / ms.area * 100.0
            rain_added_pct = (ms.total_adjacent_removed - prev_ms.total_adjacent_removed) * 100.0
            gross_cleared_pct = net_cleared_pct + rain_added_pct
            if gross_cleared_pct > 0.1 and rain_added_pct > 0.0:
                treadmill_share = rain_added_pct / gross_cleared_pct * 100.0
                out.append(
                    f"* **Treadmill Ratio (`{earliest.filename}` → `{latest.filename}`):** "
                    f"Cleared `{gross_cleared_pct:.1f}%` gross (`{net_cleared_pct:+.1f}%` net + `{rain_added_pct:.1f}%` fresh rain) — "
                    f"rain-to-cleanup ratio of **`{treadmill_share:.1f}%`** (fresh rain load divided by gross cleanup)."
                )

        # Per-map storm table from merged archive
        map_storms = [
            e for e in all_toxic
            if (e.map_uid == ms.unique_id)
            or (e.map_uid is None and e.settlement_name.lower() == ms.settlement_name.lower())
        ]
        if map_storms:
            tot_d = union_clipped_duration(map_storms, win_start, win_end)
            tot_p = sum(e.pct_points for e in map_storms)
            pct_time = (tot_d / win_span * 100.0) if win_span > 0 else 0.0
            out.append("")
            out.append(
                f"**Recorded Storms in Window (`{len(map_storms)}` storms, `{tot_d:.1f}` days raining = "
                f"`{pct_time:.1f}%` of calendar, up to `+{tot_p:.2f}%` budget / ~`{int(round(tot_p / 100.0 * ms.area / CELLS_PER_WASTEPACK)):,}` packs):**"
            )
            out.append("")
            out.append("| Start Day | End Day | Duration | Pollution Budget (Up To) | Max Rate | Dry Gap Before |")
            out.append("| :---: | :---: | :---: | :---: | :---: | :---: |")
            prev_end: Optional[float] = None
            for ev in map_storms:
                gap_str = f"`{ev.start_day - prev_end:.1f} d`" if prev_end is not None else "—"
                out.append(
                    f"| `{ev.start_day:,.2f}` | `{ev.end_day:,.2f}` | `{ev.duration_days:.0f} d` "
                    f"| `+{ev.pct_points:.2f}%` | `{ev.rate_per_day:.2f}%/d` | {gap_str} |"
                )
                prev_end = ev.end_day

        out.append("")

    # Section 3: Empire-Wide Multi-Map Overlap Analysis
    out.append("## 3. Empire-Wide Toxic Rain Overlap Analysis")
    out.append("")
    if not all_toxic or win_span <= 0:
        out.append(
            "_No matching English `Toxic rain:` archive letters found in the report window "
            "(localized/non-English archive letters are not currently parsed)._"
        )
        out.append("")
        return "\n".join(out)

    # Summary table per map (grouped by map identity, displayed by latest settlement name)
    storms_by_map: Dict[str, List[ToxicRainEvent]] = {}
    for ev in all_toxic:
        storms_by_map.setdefault(storm_map_key(ev), []).append(ev)

    def display_map_name(mkey: str, mevs: List[ToxicRainEvent]) -> str:
        uid = mevs[-1].map_uid
        if uid and uid in latest.maps:
            return latest.maps[uid].settlement_name
        return mevs[-1].settlement_name

    summary_entries = sorted(
        ((display_map_name(mkey, mevs), mkey, mevs) for mkey, mevs in storms_by_map.items()),
        key=lambda item: (item[0].lower(), item[1]),
    )
    out.append(f"Window: **Day `{win_start:,.2f}` → Day `{win_end:,.2f}` (`{win_span:.2f}` days)**")
    out.append("")
    out.append("| Settlement | Storms | Days Raining | % of Calendar Locked Down | Max Pollution Budget |")
    out.append("| :--- | :---: | :---: | :---: | :---: |")
    for name, _mkey, mevs in summary_entries:
        d_sum = union_clipped_duration(mevs, win_start, win_end)
        p_sum = sum(e.pct_points for e in mevs)
        out.append(
            f"| `{name}` | {len(mevs)} | `{d_sum:.1f} d` | **`{d_sum / win_span * 100:.1f}%`** | `+{p_sum:.2f}%` |"
        )
    out.append("")

    # Exact simultaneous overlap
    overlap = compute_exact_overlap(all_toxic, win_start, win_end)
    max_k = max(overlap.keys(), default=0)
    any_raining = sum(v for k, v in overlap.items() if k >= 1)

    out.append("### Simultaneous Multi-Map Lockdown Distribution")
    out.append("")
    out.append("| Maps Raining Simultaneously | Days | % of Calendar |")
    out.append("| :---: | :---: | :---: |")
    for k in range(0, max_k + 1):
        d_val = overlap.get(k, 0.0)
        out.append(f"| **{k}** | `{d_val:.1f} d` | `{d_val / win_span * 100:.1f}%` |")
    out.append(
        f"| **≥ 1 (Any map locked down)** | **`{any_raining:.1f} d`** | **`{any_raining / win_span * 100:.1f}%`** |"
    )
    out.append("")

    # ASCII overlap clusters
    clusters = build_ascii_clusters(all_toxic)
    if clusters:
        out.append("### Overlapping Storm Clusters (ASCII Timeline)")
        out.append("")
        out.append("```text")
        out.append("\n\n".join(clusters))
        out.append("```")
        out.append("")

    return "\n".join(out)


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Generate a Toxic Rain meteorological report from RimWorld savegame(s)."
    )
    parser.add_argument(
        "saves",
        nargs="+",
        help="Path(s) to one or more RimWorld .rws save files (chronologically merged).",
    )
    parser.add_argument(
        "-o",
        "--output",
        help="Write Markdown report to this file instead of stdout.",
    )
    parser.add_argument(
        "--map",
        action="append",
        default=[],
        help="Optional filter by settlement name, map number, uniqueID, or tile ID (repeatable).",
    )
    args = parser.parse_args()

    loaded: List[SaveData] = []
    for path in args.saves:
        if not os.path.isfile(path):
            print(f"Error: save file not found: {path}", file=sys.stderr)
            return 1
        loaded.append(parse_save(path))

    md = generate_markdown(loaded, args.map)
    if args.output:
        out_path = os.path.abspath(args.output)
        for save_path in args.saves:
            same = False
            if os.path.exists(out_path) and os.path.samefile(out_path, save_path):
                same = True
            elif os.path.realpath(out_path) == os.path.realpath(save_path):
                same = True
            if same:
                print(
                    f"Error: output path '{args.output}' resolves to input save '{save_path}'; refusing to overwrite.",
                    file=sys.stderr,
                )
                return 1
        os.makedirs(os.path.dirname(out_path), exist_ok=True)
        with open(out_path, "w", encoding="utf-8") as f:
            f.write(md)
        print(f"Wrote meteorological report to {args.output}")
    else:
        print(md)
    return 0


if __name__ == "__main__":
    sys.exit(main())
