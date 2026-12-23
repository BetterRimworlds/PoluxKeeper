/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

use std::collections::{HashMap, HashSet};

use roxmltree::Node;

use crate::compressed::{inflate, BitGrid, UShortGrid};
use crate::terrain::{self, Greening, TerrainMix};
use crate::world::{self, PlanetTiles, Vec3};

#[derive(Clone)]
pub struct PoluxTree {
    pub x: i32,
    pub z: i32,
    pub growth: f64,
    pub spawned_tick: i32,
    pub pumps: i32,
}

pub struct AdjacentPollution {
    pub tile: i32,
    pub direction: String,
    pub heading: f64,
    pub latitude: f64,
    pub longitude: f64,
    pub current_percent: f64,
    pub worldgen_percent: f64,
}

pub struct MapStats {
    pub map_index: i32,
    pub unique_id: i32,
    pub size_x: i32,
    pub size_z: i32,
    pub generation_tick: i32,
    pub parent: String,
    pub tile: i32,
    pub biome: String,
    pub original_biome: Option<String>,

    pub polluted_cells: i32,
    pub pollution_at_gen: f64,

    pub cumulative_removed: Option<f64>,
    pub adjacent_removed: Option<f64>,

    pub world_tile_percent: f64,
    pub worldgen_percent: f64,
    pub world_tile_rank: i32,
    pub world_polluted_tiles: i32,

    pub adjacent_tiles: i32,
    pub adjacent: Vec<AdjacentPollution>,

    pub trees: Vec<PoluxTree>,

    pub greening: Option<Greening>,

    pub reachable_cells: i32,
    pub unreachable_cells: i32,

    pub wastepacks: i32,
    pub wastepack_stacks: i32,
    pub atomizers: i32,
    pub pollution_pumps: i32,

    pub now_abs_tick: i64,
}

impl MapStats {
    pub fn generation_biome(&self) -> &str {
        self.original_biome
            .as_deref()
            .filter(|biome| !biome.is_empty())
            .unwrap_or(&self.biome)
    }

    pub fn total_cells(&self) -> i32 {
        self.size_x * self.size_z
    }

    pub fn ground_percent(&self) -> f64 {
        if self.total_cells() > 0 {
            100.0 * self.polluted_cells as f64 / self.total_cells() as f64
        } else {
            0.0
        }
    }

    pub fn at_gen_percent(&self) -> f64 {
        if self.total_cells() > 0 && self.pollution_at_gen >= 0.0 {
            100.0 * self.pollution_at_gen / self.total_cells() as f64
        } else {
            -1.0
        }
    }

    pub fn net_removed(&self) -> i32 {
        if self.pollution_at_gen >= 0.0 {
            self.pollution_at_gen.round_ties_even() as i32 - self.polluted_cells
        } else {
            0
        }
    }

    pub fn tree_count(&self) -> i32 {
        self.trees.len() as i32
    }

    pub fn mature_trees(&self) -> i32 {
        self.trees.iter().filter(|t| t.growth >= 0.99).count() as i32
    }

    pub fn growing_trees(&self) -> i32 {
        self.tree_count() - self.mature_trees()
    }

    pub fn pumped_trees(&self) -> i32 {
        self.trees.iter().filter(|t| t.pumps > 0).count() as i32
    }

    pub fn cells_cleaned(&self) -> i64 {
        self.trees.iter().map(|t| t.pumps as i64).sum()
    }

    pub fn max_tree_pumps(&self) -> i32 {
        self.trees.iter().map(|t| t.pumps).max().unwrap_or(0)
    }

    pub fn parked_pack_cells(&self) -> i32 {
        self.wastepacks * 6
    }

    pub fn theoretical_cells_per_day(&self) -> f64 {
        self.mature_trees() as f64 * ticks_per_pump_rate()
    }

    pub fn historical_cells_per_day(&self) -> f64 {
        if self.grove_age_days() > 0.0 {
            self.cells_cleaned() as f64 / self.grove_age_days()
        } else {
            0.0
        }
    }

    pub fn grove_age_days(&self) -> f64 {
        let oldest = self
            .trees
            .iter()
            .filter(|t| t.spawned_tick > 0)
            .map(|t| t.spawned_tick)
            .min()
            .unwrap_or(0);
        if oldest > 0 {
            (self.now_abs_tick - oldest as i64) as f64 / 60000.0
        } else {
            self.map_age_days()
        }
    }

    pub fn map_age_days(&self) -> f64 {
        (self.now_abs_tick - self.generation_tick as i64) as f64 / 60000.0
    }

    pub fn eta_reachable_days(&self) -> f64 {
        if self.theoretical_cells_per_day() > 0.0 {
            self.reachable_cells as f64 / self.theoretical_cells_per_day()
        } else {
            -1.0
        }
    }
}

fn ticks_per_pump_rate() -> f64 {
    60000.0 / 25000.0 * 1.0 // 1 cell / 25,000 ticks => 2.4/day
}

// The mod records these in MapRemoved, while the map's grids still exist. The
// map itself is not saved after abandonment, so this is the only terrain and
// pollution record left in the save.
pub struct AbandonedMap {
    pub unique_id: i32,
    pub tile: i32,
    pub layer_id: i32,
    pub size_x: i32,
    pub size_z: i32,
    pub biome: String,
    pub original_biome: Option<String>,
    pub hilliness: String,
    pub generation_tick: i32,
    pub removed_tick: i32,
    pub pollution_at_gen: f64,
    pub pollution_now: i32,
    pub cumulative_removed: Option<f64>,
    pub greening: Option<AbandonedGreening>,
}

pub struct AbandonedGreening {
    pub at_gen: TerrainMix,
    pub now: TerrainMix,
    pub growable_gained: i32,
    pub rich_gained: i32,
    pub soil_gained: i32,
    pub natural_cells: i32,
    pub natural_matched: i32,
}

impl AbandonedMap {
    pub fn total_cells(&self) -> i32 {
        self.size_x * self.size_z
    }

    pub fn ground_percent(&self) -> f64 {
        if self.total_cells() > 0 {
            100.0 * self.pollution_now as f64 / self.total_cells() as f64
        } else {
            0.0
        }
    }

    pub fn at_gen_percent(&self) -> f64 {
        if self.total_cells() > 0 && self.pollution_at_gen >= 0.0 {
            100.0 * self.pollution_at_gen / self.total_cells() as f64
        } else {
            -1.0
        }
    }

    pub fn net_removed(&self) -> i32 {
        if self.pollution_at_gen >= 0.0 {
            self.pollution_at_gen.round_ties_even() as i32 - self.pollution_now
        } else {
            0
        }
    }

    pub fn settled_days(&self) -> Option<f64> {
        if self.generation_tick >= 0 && self.removed_tick >= self.generation_tick {
            Some((self.removed_tick - self.generation_tick) as f64 / 60000.0)
        } else {
            None
        }
    }
}

pub struct RestoredTile {
    pub tile: i32,
    pub layer_id: i32,
    pub removed: f64,
    pub cleared: bool,
    pub latitude: Option<f64>,
    pub longitude: Option<f64>,
    pub current_percent: Option<f64>,
}

pub struct SaveStats {
    pub path: String,
    pub game_version: String,
    pub starting_year: i32,
    pub now_abs_tick: i64,
    pub date_string: String,

    pub world_tile_count: i32,
    pub world_polluted_tiles: i32,
    pub world_pollution_units: f64,
    pub world_pollution_setting: f32,
    pub worldgen_known: bool,
    pub worldgen_pollution_units: f64,
    pub worldgen_polluted_tiles: i32,
    pub world_tiles_cleared: i32,
    pub world_tiles_appeared: i32,
    pub world_tiles_increased: i32,
    pub world_tiles_decreased: i32,
    pub world_pollution_gained: f64,
    pub world_pollution_lost: f64,

    // Player ledger. One entry per world tile this colony has taken pollution
    // off, summed across years. Missing on saves made before the ledger.
    pub restored_tiles: i32,
    pub restored_cleared: i32,
    pub restored_units: f64,
    pub restoration: Vec<RestoredTile>,

    pub maps: Vec<MapStats>,
    pub abandoned_maps: Vec<AbandonedMap>,
    pub warnings: Vec<String>,
}

impl SaveStats {
    fn new(path: String) -> Self {
        Self {
            path,
            game_version: String::new(),
            starting_year: 5500,
            now_abs_tick: 0,
            date_string: String::new(),
            world_tile_count: 0,
            world_polluted_tiles: 0,
            world_pollution_units: 0.0,
            world_pollution_setting: f32::NAN,
            worldgen_known: false,
            worldgen_pollution_units: 0.0,
            worldgen_polluted_tiles: 0,
            world_tiles_cleared: 0,
            world_tiles_appeared: 0,
            world_tiles_increased: 0,
            world_tiles_decreased: 0,
            world_pollution_gained: 0.0,
            world_pollution_lost: 0.0,
            restored_tiles: 0,
            restored_cleared: 0,
            restored_units: 0.0,
            restoration: Vec::new(),
            maps: Vec::new(),
            abandoned_maps: Vec::new(),
            warnings: Vec::new(),
        }
    }
}

pub fn load(path: &str, radius: f64) -> Result<SaveStats, String> {
    let text = std::fs::read_to_string(path).map_err(|e| e.to_string())?;
    let doc = roxmltree::Document::parse(&text).map_err(|e| e.to_string())?;
    let root = doc.root_element();
    let mut stats = SaveStats::new(path.to_string());

    let tick_manager = descendants(root, "tickManager").next();
    let ticks_game = read_int(tick_manager, "ticksGame", 0);
    let start_abs = read_int(tick_manager, "gameStartAbsTick", 0);
    stats.starting_year = read_int(tick_manager, "startingYear", 5500);
    stats.now_abs_tick = ticks_game as i64 + start_abs as i64;
    stats.date_string = format_date(stats.now_abs_tick, stats.starting_year);
    let (restored_tiles, restored_cleared, restored_units) = read_restoration(root);
    stats.restored_tiles = restored_tiles;
    stats.restored_cleared = restored_cleared;
    stats.restored_units = restored_units;
    stats.restoration = read_restored_tiles(root);
    stats.abandoned_maps = read_abandoned_maps(root);
    for map in &mut stats.abandoned_maps {
        if map.tile >= 0 {
            map.cumulative_removed = stats
                .restoration
                .iter()
                .find(|entry| entry.tile == map.tile && entry.layer_id == map.layer_id)
                .map(|entry| entry.removed);
        }
    }

    let meta = child(root, "meta").or_else(|| descendants(root, "meta").next());
    stats.game_version = meta
        .and_then(|node| child(node, "gameVersion"))
        .map(value)
        .unwrap_or_default();

    let world = descendants(root, "world").next();
    let world_info = world.and_then(|node| child(node, "info"));
    let world_seed = world_info
        .and_then(|node| child(node, "seedString"))
        .map(value)
        .unwrap_or_default();
    let surface = descendants(root, "li")
        .find(|li| {
            attr(*li, "Class") == Some("SurfaceLayer")
                && child(*li, "isRootSurface")
                    .map(value)
                    .map(|value| value.eq_ignore_ascii_case("True"))
                    .unwrap_or(false)
        })
        .or_else(|| descendants(root, "li").find(|li| attr(*li, "Class") == Some("SurfaceLayer")));

    // ---- world tile pollution ------------------------------------------
    let mut world_pollution: Option<UShortGrid> = None;
    let tile_pollution = surface
        .and_then(|node| child(node, "tilePollutionDeflate"))
        .or_else(|| descendants(root, "tilePollutionDeflate").next());
    if let Some(tile_pollution) = tile_pollution {
        let raw = inflate(&value(tile_pollution))?;
        let grid = UShortGrid::new(&raw);
        stats.world_tile_count = grid.len() as i32;

        let mut sum = 0.0;
        let mut polluted = 0;
        for i in 0..grid.len() {
            let value = grid.get(i);
            if value > 0 {
                polluted += 1;
            }
            sum += value as f64 / 65535.0;
        }

        stats.world_pollution_units = sum;
        stats.world_polluted_tiles = polluted;
        world_pollution = Some(grid);
    }

    // Only the selected surface grid is known here; never use it for another layer.
    let surface_id = read_int(surface, "layerID", 0);
    for tile in &mut stats.restoration {
        if tile.layer_id == surface_id && tile.tile >= 0 {
            if let Some(grid) = &world_pollution {
                if (tile.tile as usize) < grid.len() {
                    tile.current_percent = Some(100.0 * grid.get(tile.tile as usize) as f64 / 65535.0);
                }
            }
        }
    }

    // world object id -> tile
    let mut world_object_tiles: HashMap<String, i32> = HashMap::new();
    for li in descendants(root, "li") {
        if let (Some(id), Some(tile)) = (child(li, "ID"), child(li, "tile")) {
            world_object_tiles.insert(value(id), parse_tile(&value(tile)));
        }
    }

    // Current biome lookup: start from recorded tales as a fallback (e.g.
    // modded biomes whose hash is not in BIOME_NAMES), then let the world
    // biome grid overwrite with each tile's authoritative current biome.
    let mut tile_biomes = collect_tile_biomes(root);
    let hilliness = surface.and_then(|node| child(node, "tileHillinessDeflate"));
    let hilliness = match hilliness {
        Some(node) => inflate(&value(node)).unwrap_or_default(),
        None => Vec::new(),
    };
    if let Some(biomes) = surface.and_then(|node| child(node, "tileBiomeDeflate")) {
        if let Ok(raw) = inflate(&value(biomes)) {
            let grid = UShortGrid::new(&raw);
            for index in 0..grid.len() {
                let tile = index as i32;
                if let Some(name) = terrain::biome_from_hash(grid.get(index)) {
                    tile_biomes.insert(tile, name.to_string());
                }
            }
        }
    }

    // ---- maps ----------------------------------------------------------
    let maps = descendants(root, "maps").next();
    let mut index = 0;
    if let Some(maps) = maps {
        for map_element in maps.children().filter(|node| node.has_tag_name("li")) {
            index += 1;
            let mut map = MapStats {
                map_index: index,
                unique_id: parse_int(&child_value(map_element, "uniqueID"), 0),
                size_x: 0,
                size_z: 0,
                generation_tick: parse_int(&child_value(map_element, "generationTick"), 0),
                parent: String::new(),
                tile: -1,
                biome: String::new(),
                original_biome: None,
                polluted_cells: 0,
                pollution_at_gen: -1.0,
                cumulative_removed: None,
                adjacent_removed: None,
                world_tile_percent: -1.0,
                worldgen_percent: -1.0,
                world_tile_rank: -1,
                world_polluted_tiles: -1,
                adjacent_tiles: 0,
                adjacent: Vec::new(),
                trees: Vec::new(),
                greening: None,
                reachable_cells: 0,
                unreachable_cells: 0,
                wastepacks: 0,
                wastepack_stacks: 0,
                atomizers: 0,
                pollution_pumps: 0,
                now_abs_tick: stats.now_abs_tick,
            };

            let map_info = child(map_element, "mapInfo");
            let size = map_info.and_then(|node| child(node, "size"));
            let (size_x, size_z) = parse_size(&size.map(value).unwrap_or_default());
            map.size_x = size_x;
            map.size_z = size_z;
            if map.size_x == 0 {
                map.size_x = 250;
                map.size_z = 250;
            }

            if let Some(parent) = map_info.and_then(|node| child(node, "parent")) {
                map.parent = value(parent);
                if let Some(id) = trailing_number(&map.parent) {
                    if let Some(&tile) = world_object_tiles.get(&id) {
                        map.tile = tile;
                    }
                }
            }

            map.cumulative_removed = stats.restoration.iter()
                .find(|entry| entry.tile == map.tile && entry.layer_id == 0)
                .map(|entry| entry.removed);
            map.adjacent_removed = read_adjacent_removed(map_element);

            if map.tile >= 0 {
                if let Some(biome) = tile_biomes.get(&map.tile) {
                    map.biome = biome.clone();
                }
            }

            if let Some(original) = read_original_biome(map_element) {
                if original != map.biome {
                    map.original_biome = Some(original);
                }
            }

            if let Some(grid) =
                child(map_element, "terrainGrid").and_then(|node| child(node, "topGridDeflate"))
            {
                match inflate(&value(grid)) {
                    Ok(raw) => {
                        let cells = UShortGrid::new(&raw);
                        let hill = if map.tile >= 0 {
                            hilliness.get(map.tile as usize).copied()
                        } else {
                            None
                        };
                        let gen_biome = map.generation_biome().to_string();
                        match hill {
                            Some(hill) if !world_seed.is_empty() && !gen_biome.is_empty() => {
                                match terrain::analyze(
                                    &world_seed,
                                    map.tile,
                                    map.size_x,
                                    map.size_z,
                                    hill,
                                    &gen_biome,
                                    &cells.copy(),
                                ) {
                                    Ok(greening) => {
                                        map.greening = Some(greening);
                                    }
                                    Err(error) => {
                                        stats.warnings.push(format!(
                                            "map {}: terrain was not rebuilt ({error}).",
                                            map.map_index
                                        ));
                                    }
                                }
                            }
                            _ => {}
                        }
                    }
                    Err(error) => {
                        stats.warnings.push(format!(
                            "map {}: could not read the terrain grid ({error}).",
                            map.map_index
                        ));
                    }
                }
            }

            // pollution grid
            let grid = child(map_element, "pollutionGrid").and_then(|node| child(node, "grid"));
            let grid_x = read_int(grid, "mapSizeX", map.size_x);
            let grid_z = read_int(grid, "mapSizeZ", map.size_z);
            let arr = grid.and_then(|node| child(node, "arrDeflate"));
            if let Some(arr) = arr {
                let bits = BitGrid::new(inflate(&value(arr))?, grid_x, grid_z);
                map.polluted_cells = read_int(grid, "trueCount", bits.count_set());
                analyze_trees(map_element, &mut map, &bits, radius);
            } else {
                map.polluted_cells = 0;
            }

            // pollution at generation
            let pollution_info = descendants(map_element, "li")
                .find(|li| attr(*li, "Class") == Some("PollutionInfo"));
            if let Some(pollution_info) = pollution_info {
                map.pollution_at_gen = parse_double(&child_value(pollution_info, "pollutionAtGen"));
            }

            if map.tile >= 0 {
                if let Some(ref pollution) = world_pollution {
                    if (map.tile as usize) < pollution.len() {
                        map.world_tile_percent =
                            100.0 * pollution.get(map.tile as usize) as f64 / 65535.0;
                    }
                }
            }
            map.world_polluted_tiles = stats.world_polluted_tiles;

            stats.maps.push(map);
        }
    }

    // world-tile rank (among polluted tiles)
    if let Some(ref pollution) = world_pollution {
        let mut order: Vec<usize> = (0..pollution.len())
            .filter(|&i| pollution.get(i) > 0)
            .collect();
        order.sort_by_key(|&a| std::cmp::Reverse(pollution.get(a)));
        let mut rank_of: HashMap<usize, i32> = HashMap::new();
        for (i, &tile) in order.iter().enumerate() {
            rank_of.insert(tile, i as i32 + 1);
        }
        for map in &mut stats.maps {
            if map.tile >= 0 {
                if let Some(&rank) = rank_of.get(&(map.tile as usize)) {
                    map.world_tile_rank = rank;
                }
            }
        }
    }

    attach_adjacent(&mut stats, world_pollution.as_ref(), surface, world_info);

    // optional light checks
    for map in &stats.maps {
        if map.polluted_cells > 0 && !map.trees.is_empty() && map.reachable_cells == 0 {
            stats.warnings.push(format!(
                "map {}: no tree can reach any of the {} polluted cells.",
                map.map_index,
                group_int(map.polluted_cells as i64)
            ));
        }
        if map.wastepacks > 0 {
            stats.warnings.push(format!(
                "map {}: {} wastepacks still parked (~{} cells of pollution in transit).",
                map.map_index,
                group_int(map.wastepacks as i64),
                group_int(map.parked_pack_cells() as i64)
            ));
        }
    }

    Ok(stats)
}

fn attach_adjacent(
    stats: &mut SaveStats,
    world_pollution: Option<&UShortGrid>,
    surface: Option<Node>,
    world_info: Option<Node>,
) {
    let (world_pollution, surface) = match (world_pollution, surface) {
        (Some(pollution), Some(surface)) => (pollution, surface),
        _ => return,
    };

    let subdivisions = read_int(Some(surface), "subdivisions", 10);
    let radius = read_float(Some(surface), "radius", 100.0);
    let view_angle = read_float(Some(surface), "viewAngle", 180.0);
    let view_center = parse_vec3(
        &surface
            .children()
            .find(|node| node.has_tag_name("viewCenter"))
            .map(value)
            .unwrap_or_default(),
        Vec3::new(0.0, 0.0, -1.0),
    );

    let planet = match PlanetTiles::build(subdivisions, radius, view_center, view_angle) {
        Ok(planet) => planet,
        Err(error) => {
            stats
                .warnings
                .push("could not rebuild the planet mesh (".to_string() + &error + ").");
            return;
        }
    };

    if planet.count() != world_pollution.len() {
        stats.warnings.push(format!(
            "could not list neighboring tiles: the rebuilt planet has {} tiles and the save has {}.",
            group_int(planet.count() as i64),
            group_int(world_pollution.len() as i64)
        ));
        return;
    }

    let seed = world_info
        .and_then(|node| child(node, "seedString"))
        .map(value)
        .unwrap_or_default();
    let surface_id = read_int(Some(surface), "layerID", 0);
    for tile in &mut stats.restoration {
        if tile.layer_id == surface_id && tile.tile >= 0 && (tile.tile as usize) < planet.count() {
            let (longitude, latitude) = lon_lat(&planet, tile.tile as usize);
            tile.latitude = Some(latitude);
            tile.longitude = Some(longitude);
        }
    }
    let setting = world_info
        .and_then(|node| child(node, "pollution"))
        .map(value)
        .and_then(|value| value.parse::<f32>().ok());
    stats.world_pollution_setting = setting.unwrap_or(f32::NAN);

    let current = world_pollution.copy();
    let mut worldgen: Option<Vec<u16>> = None;
    if let Some(setting) = setting {
        match world::worldgen_pollution(&planet, setting, &seed, &current) {
            Ok(levels) => {
                record_worldgen(stats, &current, &levels);
                worldgen = Some(levels);
            }
            Err(failure) => {
                stats.warnings.push(
                    "neighbor pollution is the current value; world-generation levels could not be reconstructed ("
                        .to_string()
                        + &failure
                        + ").",
                );
            }
        }
    }

    let mut neighbors = Vec::new();
    for map in &mut stats.maps {
        if map.tile < 0 || map.tile as usize >= planet.count() {
            continue;
        }
        let map_tile = map.tile as usize;

        if let Some(ref levels) = worldgen {
            map.worldgen_percent = 100.0 * levels[map_tile] as f64 / 65535.0;
        }

        planet.copy_neighbors(map_tile, &mut neighbors);
        let mut seen = HashSet::new();
        let mut unique = Vec::new();
        for &tile in &neighbors {
            if tile != map_tile && seen.insert(tile) {
                unique.push(tile);
            }
        }
        map.adjacent_tiles = unique.len() as i32;

        for &tile in &unique {
            if world_pollution.get(tile) == 0 {
                continue;
            }

            let (longitude, latitude) = lon_lat(&planet, tile);
            let heading = heading(&planet, map_tile, tile);
            map.adjacent.push(AdjacentPollution {
                tile: tile as i32,
                direction: compass(heading).to_string(),
                heading,
                latitude,
                longitude,
                current_percent: 100.0 * world_pollution.get(tile) as f64 / 65535.0,
                worldgen_percent: worldgen
                    .as_ref()
                    .map(|levels| 100.0 * levels[tile] as f64 / 65535.0)
                    .unwrap_or(-1.0),
            });
        }

        map.adjacent.sort_by(|a, b| {
            a.heading
                .partial_cmp(&b.heading)
                .unwrap_or(std::cmp::Ordering::Equal)
                .then_with(|| a.tile.cmp(&b.tile))
        });
    }
}

// One tile-unit is one tile at 100%. Cleared tiles are also counted in the decrease.
fn record_worldgen(stats: &mut SaveStats, current: &[u16], worldgen: &[u16]) {
    let mut gen_sum = 0.0;
    let mut gen_tiles = 0;
    let mut cleared = 0;
    let mut appeared = 0;
    let mut increased = 0;
    let mut decreased = 0;
    let mut gained = 0.0;
    let mut lost = 0.0;
    for i in 0..current.len() {
        let generated = worldgen[i];
        let now = current[i];
        gen_sum += generated as f64 / 65535.0;
        if generated > 0 {
            gen_tiles += 1;
        }
        if generated > 0 && now == 0 {
            cleared += 1;
        }
        if generated == 0 && now > 0 {
            appeared += 1;
        }
        if now > generated {
            increased += 1;
            gained += (now - generated) as f64 / 65535.0;
        } else if now < generated {
            decreased += 1;
            lost += (generated - now) as f64 / 65535.0;
        }
    }

    stats.worldgen_known = true;
    stats.worldgen_pollution_units = gen_sum;
    stats.worldgen_polluted_tiles = gen_tiles;
    stats.world_tiles_cleared = cleared;
    stats.world_tiles_appeared = appeared;
    stats.world_tiles_increased = increased;
    stats.world_tiles_decreased = decreased;
    stats.world_pollution_gained = gained;
    stats.world_pollution_lost = lost;
}

fn lon_lat(planet: &PlanetTiles, tile: usize) -> (f64, f64) {
    let center = planet.centers[tile];
    let longitude = center.x.atan2(-center.z) * 57.29578;
    let mut y = center.y / planet.radius;
    y = y.clamp(-1.0, 1.0);
    let latitude = y.asin() * 57.29578;
    (longitude as f64, latitude as f64)
}

fn heading(planet: &PlanetTiles, from: usize, to: usize) -> f64 {
    let (lon1, lat1) = lon_lat(planet, from);
    let (lon2, lat2) = lon_lat(planet, to);
    let lat1r = lat1 * std::f64::consts::PI / 180.0;
    let lat2r = lat2 * std::f64::consts::PI / 180.0;
    let d_lon = (lon2 - lon1) * std::f64::consts::PI / 180.0;
    let y = d_lon.sin() * lat2r.cos();
    let x = lat1r.cos() * lat2r.sin() - lat1r.sin() * lat2r.cos() * d_lon.cos();
    let mut degrees = y.atan2(x) * 180.0 / std::f64::consts::PI;
    if degrees < 0.0 {
        degrees += 360.0;
    }
    degrees
}

fn compass(heading: f64) -> &'static str {
    if !(22.5..337.5).contains(&heading) {
        "N"
    } else if heading < 67.5 {
        "NE"
    } else if heading < 112.5 {
        "E"
    } else if heading < 157.5 {
        "SE"
    } else if heading < 202.5 {
        "S"
    } else if heading < 247.5 {
        "SW"
    } else if heading < 292.5 {
        "W"
    } else {
        "NW"
    }
}

fn analyze_trees(map_element: Node, map: &mut MapStats, bits: &BitGrid, radius: f64) {
    let things = match child(map_element, "things") {
        Some(things) => things,
        None => return,
    };

    for thing in things.children().filter(|node| node.has_tag_name("thing")) {
        let def = child(thing, "def").map(value).unwrap_or_default();
        let (x, z) = parse_pos(&child_value(thing, "pos"));

        match def.as_str() {
            "Plant_TreePolux" => {
                if x < 0 {
                    continue;
                }
                map.trees.push(PoluxTree {
                    x,
                    z,
                    growth: parse_double(&child_value(thing, "growth")),
                    spawned_tick: parse_int(&child_value(thing, "spawnedTick"), 0),
                    pumps: parse_int(&child_value(thing, "currentIntervalPumps"), 0),
                });
            }
            "Wastepack" => {
                map.wastepacks += std::cmp::max(1, parse_int(&child_value(thing, "stackCount"), 0));
                map.wastepack_stacks += 1;
            }
            "WastepackAtomizer" => map.atomizers += 1,
            "PollutionPump" => map.pollution_pumps += 1,
            _ => {}
        }
    }

    // which polluted cells sit inside some tree's reach?
    let mut covered = vec![false; bits.cell_count()];
    let r = radius.ceil() as i32;
    let r2 = radius * radius;
    for tree in &map.trees {
        for dz in -r..=r {
            for dx in -r..=r {
                if (dx * dx + dz * dz) as f64 > r2 {
                    continue;
                }
                let x = tree.x + dx;
                let z = tree.z + dz;
                if x < 0 || z < 0 || x >= bits.size_x || z >= bits.size_z {
                    continue;
                }
                covered[(z as usize) * (bits.size_x as usize) + (x as usize)] = true;
            }
        }
    }

    for z in 0..bits.size_z {
        for x in 0..bits.size_x {
            if !bits.is_set(x, z) {
                continue;
            }
            if covered[(z as usize) * (bits.size_x as usize) + (x as usize)] {
                map.reachable_cells += 1;
            } else {
                map.unreachable_cells += 1;
            }
        }
    }
}

fn collect_tile_biomes(root: Node) -> HashMap<i32, String> {
    let mut result = HashMap::new();
    for surroundings in descendants(root, "surroundings") {
        if let (Some(tile), Some(biome)) =
            (child(surroundings, "tile"), child(surroundings, "biome"))
        {
            result.insert(parse_tile(&value(tile)), value(biome));
        }
    }
    result
}

pub fn format_date(abs_tick: i64, starting_year: i32) -> String {
    let year = starting_year as i64 + abs_tick / 3_600_000;
    let day_of_year = (abs_tick % 3_600_000) / 60_000;
    let quadrum = (day_of_year / 15) as usize;
    let day = day_of_year % 15 + 1;
    let quadrum_names = ["Aprimay", "Jugust", "Septober", "Decembary"];
    format!(
        "{} of {}, {}",
        ordinal(day as i32),
        quadrum_names[quadrum],
        year
    )
}

fn ordinal(n: i32) -> String {
    let mod100 = n % 100;
    if (11..=13).contains(&mod100) {
        return format!("{n}th");
    }
    match n % 10 {
        1 => format!("{n}st"),
        2 => format!("{n}nd"),
        3 => format!("{n}rd"),
        _ => format!("{n}th"),
    }
}

fn parse_size(raw: &str) -> (i32, i32) {
    if raw.trim().is_empty() {
        return (0, 0);
    }
    let inner = raw.trim().trim_matches(|c| c == '(' || c == ')');
    let parts: Vec<&str> = inner.split(',').collect();
    if parts.len() >= 3 {
        if let (Ok(x), Ok(z)) = (
            parts[0].trim().parse::<i32>(),
            parts[2].trim().parse::<i32>(),
        ) {
            return (x, z);
        }
    }
    (0, 0)
}

fn parse_pos(raw: &str) -> (i32, i32) {
    if raw.trim().is_empty() {
        return (-1, -1);
    }
    let inner = raw.trim().trim_matches(|c| c == '(' || c == ')');
    let parts: Vec<&str> = inner.split(',').collect();
    if parts.len() >= 3 {
        if let (Ok(x), Ok(z)) = (
            parts[0].trim().parse::<i32>(),
            parts[2].trim().parse::<i32>(),
        ) {
            return (x, z);
        }
    }
    (-1, -1)
}

fn parse_tile(raw: &str) -> i32 {
    if raw.trim().is_empty() {
        return -1;
    }
    let head = raw.split(',').next().unwrap_or_default();
    head.trim().parse::<i32>().unwrap_or(-1)
}

fn trailing_number(value: &str) -> Option<String> {
    if value.is_empty() {
        return None;
    }
    let bytes = value.as_bytes();
    let mut i = bytes.len();
    while i > 0 && bytes[i - 1].is_ascii_digit() {
        i -= 1;
    }
    if i < bytes.len() {
        Some(value[i..].to_string())
    } else {
        None
    }
}

fn read_int(element: Option<Node>, name: &str, fallback: i32) -> i32 {
    match element {
        Some(element) => parse_int(&child_value(element, name), fallback),
        None => fallback,
    }
}

fn read_float(element: Option<Node>, name: &str, fallback: f32) -> f32 {
    match element {
        Some(element) => element
            .children()
            .find(|node| node.has_tag_name(name))
            .map(value)
            .and_then(|value| value.parse::<f32>().ok())
            .unwrap_or(fallback),
        None => fallback,
    }
}

fn parse_vec3(raw: &str, fallback: Vec3) -> Vec3 {
    if raw.trim().is_empty() {
        return fallback;
    }
    let inner = raw.trim().trim_matches(|c| c == '(' || c == ')');
    let parts: Vec<&str> = inner.split(',').collect();
    if parts.len() >= 3 {
        if let (Ok(x), Ok(y), Ok(z)) = (
            parts[0].trim().parse::<f32>(),
            parts[1].trim().parse::<f32>(),
            parts[2].trim().parse::<f32>(),
        ) {
            return Vec3::new(x, y, z);
        }
    }
    fallback
}

// PlanetRestoration is a world component. Each `<li>` under `<tiles>` is one
// world tile. `removed` is cumulative pollution fraction (1.0 = one full tile).
// `cleared` stays true once a write of ours left the tile at zero.
fn read_original_biome(map: Node) -> Option<String> {
    let component = descendants(map, "li").find(|li| {
        attr(*li, "Class").is_some_and(|class| class.ends_with("BiomeTransitionMapComponent"))
    })?;
    let original = child_value(component, "poluxBiomeOriginal");
    if original.is_empty() {
        None
    } else {
        Some(original)
    }
}

fn read_adjacent_removed(map: Node) -> Option<f64> {
    let component = descendants(map, "li").find(|li| {
        attr(*li, "Class").is_some_and(|class| class.ends_with("RestorationMapComponent"))
    })?;
    // Older saves may have the component but predate per-map neighbor tracking.
    let tiles = child(component, "adjacentTiles")?;
    Some(tiles.children().filter(|node| node.has_tag_name("li"))
        .map(|tile| parse_double(&child_value(tile, "removed")))
        .filter(|amount| *amount > 0.0).sum())
}

fn read_restoration(root: Node) -> (i32, i32, f64) {
    let tiles = read_restored_tiles(root);
    (tiles.len() as i32, tiles.iter().filter(|tile| tile.cleared).count() as i32,
        tiles.iter().map(|tile| tile.removed).sum())
}

fn read_restored_tiles(root: Node) -> Vec<RestoredTile> {
    let mut result = read_planet_restoration_tiles(root);
    merge_attractor_deposits(root, &mut result);
    result.sort_by(|a, b| b.removed.total_cmp(&a.removed));
    result
}

fn read_planet_restoration_tiles(root: Node) -> Vec<RestoredTile> {
    let component = descendants(root, "li")
        .find(|li| attr(*li, "Class").is_some_and(|class| class.ends_with("PlanetRestoration")));
    let Some(component) = component else {
        return Vec::new();
    };
    let Some(tiles) = child(component, "tiles") else {
        return Vec::new();
    };

    let mut result = Vec::new();
    for tile in tiles.children().filter(|node| node.has_tag_name("li")) {
        let amount = parse_double(&child_value(tile, "removed"));
        if amount <= 0.0 {
            continue;
        }
        result.push(RestoredTile {
            tile: read_int(Some(tile), "tileId", -1),
            layer_id: read_i32(tile, "layerId"),
            removed: amount,
            cleared: child_value(tile, "cleared").eq_ignore_ascii_case("true"),
            latitude: None,
            longitude: None,
            current_percent: None,
        });
    }
    result
}

// AttractorPollution keeps its own per-tile attribution. A negative amount is
// pollution the attractor took off that tile; a positive amount is pollution it
// moved onto the tile, which is not cleanup. Older saves have attractor work
// only here, while newer saves also write the net reduction into
// PlanetRestoration, so merge per tile by taking the larger value.
fn merge_attractor_deposits(root: Node, result: &mut Vec<RestoredTile>) {
    let Some(component) = descendants(root, "li")
        .find(|li| attr(*li, "Class").is_some_and(|class| class.ends_with("AttractorPollution")))
    else {
        return;
    };
    let Some(deposits) = child(component, "attractorDeposits") else {
        return;
    };

    for deposit in deposits.children().filter(|node| node.has_tag_name("li")) {
        let amount = parse_double(&child_value(deposit, "amount"));
        // Below 0.01% of a tile the conservation bookkeeping is only rounding
        // noise; listing it would add a pile of "0.0% removed" entries.
        const MIN_REMOVAL: f64 = 0.0001;
        if -amount < MIN_REMOVAL {
            continue;
        }

        let tile = read_int(Some(deposit), "tileId", -1);
        if tile < 0 {
            continue;
        }
        let layer_id = read_i32(deposit, "layerId");
        let removed = -amount;
        let observed = parse_double(&child_value(deposit, "observed"));
        let cleared = observed <= 0.000001;

        if let Some(existing) = result
            .iter_mut()
            .find(|existing| existing.tile == tile && existing.layer_id == layer_id)
        {
            existing.removed = existing.removed.max(removed);
            existing.cleared |= cleared;
            continue;
        }

        result.push(RestoredTile {
            tile,
            layer_id,
            removed,
            cleared,
            latitude: None,
            longitude: None,
            current_percent: None,
        });
    }
}

// Left maps live in the same world component as the cleaned-tile ledger. Each
// entry is one map that was removed while the mod could still read its terrain
// and pollution grids. That includes camps and quest maps, not only home colonies.
//
// The mod also keeps a rolling `mapSnapshots` list for maps that still exist,
// so a map removed without the removal callback still has numbers. A snapshot
// is only reported as abandoned when no live map carries its uniqueId.
fn read_abandoned_maps(root: Node) -> Vec<AbandonedMap> {
    let component = descendants(root, "li")
        .find(|li| attr(*li, "Class").is_some_and(|class| class.ends_with("PlanetRestoration")));
    let Some(component) = component else {
        return Vec::new();
    };

    let live = live_map_ids(root);
    let mut result = Vec::new();
    let mut seen = HashSet::new();

    if let Some(maps) = child(component, "abandonedMaps") {
        for entry in maps.children().filter(|node| node.has_tag_name("li")) {
            let map = read_abandoned_entry(entry);
            if seen.insert(map.unique_id) {
                result.push(map);
            }
        }
    }

    if let Some(snapshots) = child(component, "mapSnapshots") {
        for entry in snapshots.children().filter(|node| node.has_tag_name("li")) {
            let map = read_abandoned_entry(entry);
            if !live.contains(&map.unique_id) && seen.insert(map.unique_id) {
                result.push(map);
            }
        }
    }

    result
}

fn live_map_ids(root: Node) -> HashSet<i32> {
    let mut ids = HashSet::new();
    let Some(maps) = descendants(root, "maps").next() else {
        return ids;
    };
    for map in maps.children().filter(|node| node.has_tag_name("li")) {
        let id = read_i32(map, "uniqueID");
        if id != 0 {
            ids.insert(id);
        }
    }
    ids
}

fn read_abandoned_entry(entry: Node) -> AbandonedMap {
    let terrain_known = child_value(entry, "terrainKnown").eq_ignore_ascii_case("true");
    let greening = if terrain_known {
        match (child(entry, "terrainAtGen"), child(entry, "terrainNow")) {
            (Some(at_gen), Some(now)) => Some(AbandonedGreening {
                at_gen: read_terrain_mix(at_gen),
                now: read_terrain_mix(now),
                growable_gained: read_i32(entry, "growableGained"),
                rich_gained: read_i32(entry, "richGained"),
                soil_gained: read_i32(entry, "soilGained"),
                natural_cells: read_i32(entry, "naturalCells"),
                natural_matched: read_i32(entry, "naturalMatched"),
            }),
            _ => None,
        }
    } else {
        None
    };

    let biome = child_value(entry, "biome");
    let original = child_value(entry, "originalBiome");
    let original_biome = if !original.is_empty() && original != biome {
        Some(original)
    } else {
        None
    };

    let generation_tick = child(entry, "generationTick")
        .map(|node| parse_int(&value(node), -1))
        .unwrap_or(-1);
    let removed_tick = child(entry, "removedTick")
        .map(|node| parse_int(&value(node), -1))
        .unwrap_or(-1);

    AbandonedMap {
        unique_id: read_i32(entry, "uniqueId"),
        tile: read_i32(entry, "tileId"),
        layer_id: read_i32(entry, "layerId"),
        size_x: read_i32(entry, "sizeX"),
        size_z: read_i32(entry, "sizeZ"),
        biome,
        original_biome,
        hilliness: child_value(entry, "hilliness"),
        generation_tick,
        removed_tick,
        pollution_at_gen: child(entry, "pollutionAtGen")
            .map(|node| parse_double(&value(node)))
            .unwrap_or(-1.0),
        pollution_now: read_i32(entry, "pollutionNow"),
        cumulative_removed: None,
        greening,
    }
}

fn read_terrain_mix(node: Node) -> TerrainMix {
    TerrainMix {
        sand: read_i32(node, "sand"),
        soft_sand: read_i32(node, "softSand"),
        gravel: read_i32(node, "gravel"),
        rock: read_i32(node, "rock"),
        soil: read_i32(node, "soil"),
        rich_soil: read_i32(node, "richSoil"),
        mossy: read_i32(node, "mossy"),
        mud: read_i32(node, "mud"),
        marshy: read_i32(node, "marshy"),
        other: read_i32(node, "other"),
    }
}

fn read_i32(node: Node, name: &str) -> i32 {
    parse_int(&child_value(node, name), 0)
}

fn child_value(node: Node, name: &str) -> String {
    child(node, name).map(value).unwrap_or_default()
}

fn parse_int(raw: &str, fallback: i32) -> i32 {
    raw.trim().parse::<i32>().unwrap_or(fallback)
}

fn parse_double(raw: &str) -> f64 {
    raw.trim().parse::<f64>().unwrap_or(0.0)
}

fn child<'a, 'input>(node: Node<'a, 'input>, name: &str) -> Option<Node<'a, 'input>> {
    node.children()
        .find(|child| child.is_element() && child.has_tag_name(name))
}

fn descendants<'a, 'input>(
    node: Node<'a, 'input>,
    name: &'a str,
) -> impl Iterator<Item = Node<'a, 'input>> + 'a {
    node.descendants()
        .filter(move |child| child.is_element() && child.has_tag_name(name))
}

fn value(node: Node) -> String {
    let mut text = String::new();
    for descendant in node.descendants() {
        if descendant.is_text() {
            if let Some(part) = descendant.text() {
                text.push_str(part);
            }
        }
    }
    text.trim().to_string()
}

fn attr<'a>(node: Node<'a, '_>, name: &str) -> Option<&'a str> {
    node.attribute(name)
}

fn group_int(value: i64) -> String {
    let negative = value < 0;
    let digits = value.unsigned_abs().to_string();
    let mut grouped = String::new();
    for (i, ch) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i) % 3 == 0 {
            grouped.push(',');
        }
        grouped.push(ch);
    }
    if negative {
        format!("-{grouped}")
    } else {
        grouped
    }
}

#[cfg(test)]
mod restoration_tests {
    #[test]
    fn reads_original_biome_from_biome_transition_component() {
        for (xml, expected) in [
            ("<map/>", None),
            (
                "<map><li Class='BetterRimworlds.PoluxKeeper.BiomeTransitionMapComponent'/></map>",
                None,
            ),
            (
                "<map><li Class='BetterRimworlds.PoluxKeeper.BiomeTransitionMapComponent'><poluxBiomeOriginal>Desert</poluxBiomeOriginal></li></map>",
                Some("Desert".to_string()),
            ),
        ] {
            let doc = roxmltree::Document::parse(xml).unwrap();
            assert_eq!(super::read_original_biome(doc.root_element()), expected);
        }
    }

    #[test]
    fn reads_original_biome_on_abandoned_map_entries() {
        let xml = r#"
            <save>
              <world>
                <components>
                  <li Class="BetterRimworlds.PoluxKeeper.PlanetRestoration">
                    <abandonedMaps>
                      <li>
                        <uniqueId>1</uniqueId>
                        <tileId>26607</tileId>
                        <sizeX>250</sizeX>
                        <sizeZ>250</sizeZ>
                        <biome>TemperateForest</biome>
                        <originalBiome>Desert</originalBiome>
                      </li>
                      <li>
                        <uniqueId>2</uniqueId>
                        <tileId>26608</tileId>
                        <sizeX>250</sizeX>
                        <sizeZ>250</sizeZ>
                        <biome>Desert</biome>
                        <originalBiome>Desert</originalBiome>
                      </li>
                    </abandonedMaps>
                  </li>
                </components>
              </world>
            </save>
        "#;
        let doc = roxmltree::Document::parse(xml).unwrap();
        let maps = read_abandoned_maps(doc.root_element());
        assert_eq!(maps.len(), 2);
        assert_eq!(maps[0].biome, "TemperateForest");
        assert_eq!(maps[0].original_biome.as_deref(), Some("Desert"));
        assert_eq!(maps[1].biome, "Desert");
        assert_eq!(maps[1].original_biome, None);
    }

    #[test]
    fn adjacent_effort_distinguishes_missing_empty_and_repeated_cleanup() {
        for (xml, expected) in [
            ("<map/>", None),
            ("<map><li Class='BetterRimworlds.PoluxKeeper.RestorationMapComponent'/></map>", None),
            ("<map><li Class='BetterRimworlds.PoluxKeeper.RestorationMapComponent'><adjacentTiles/></li></map>", Some(0.0)),
            ("<map><li Class='BetterRimworlds.PoluxKeeper.RestorationMapComponent'><adjacentTiles><li><removed>3.3</removed></li><li><removed>0.5</removed></li></adjacentTiles></li></map>", Some(3.8)),
        ] {
            let doc = roxmltree::Document::parse(xml).unwrap();
            assert_eq!(super::read_adjacent_removed(doc.root_element()), expected);
        }
    }

    use super::{read_abandoned_maps, read_restoration};

    #[test]
    fn sums_tiles_toxic_rain_has_drawn_down() {
        let xml = r#"
            <save>
              <world>
                <components>
                  <li Class="BetterRimworlds.PoluxKeeper.PlanetRestoration">
                    <tiles>
                      <li>
                        <tileId>10</tileId>
                        <layerId>0</layerId>
                        <removed>0.15</removed>
                        <cleared>True</cleared>
                      </li>
                      <li>
                        <tileId>11</tileId>
                        <layerId>0</layerId>
                        <removed>0.05</removed>
                        <cleared>False</cleared>
                      </li>
                      <li>
                        <tileId>12</tileId>
                        <removed>0</removed>
                        <cleared>False</cleared>
                      </li>
                    </tiles>
                  </li>
                </components>
              </world>
            </save>
        "#;
        let doc = roxmltree::Document::parse(xml).unwrap();
        let (tiles, cleared, units) = read_restoration(doc.root_element());
        assert_eq!(tiles, 2);
        assert_eq!(cleared, 1);
        assert!((units - 0.20).abs() < 1e-9);
        let detail = super::read_restored_tiles(doc.root_element());
        assert_eq!(detail.len(), 2);
        assert_eq!(detail[0].tile, 10);
        assert_eq!(detail[0].layer_id, 0);
        assert!(detail[0].cleared);
        assert_eq!(detail[1].tile, 11);
        assert!(detail[0].current_percent.is_none());
    }

    #[test]
    fn merges_attractor_deposits_without_double_counting() {
        let xml = r#"
            <save>
              <world>
                <components>
                  <li Class="BetterRimworlds.PoluxKeeper.PlanetRestoration">
                    <tiles>
                      <li>
                        <tileId>10</tileId>
                        <layerId>0</layerId>
                        <removed>0.15</removed>
                        <cleared>True</cleared>
                      </li>
                    </tiles>
                  </li>
                  <li Class="BetterRimworlds.PoluxKeeper.AttractorPollution">
                    <attractorDeposits>
                      <li>
                        <tileId>10</tileId>
                        <amount>-0.30</amount>
                        <observed>0</observed>
                      </li>
                      <li>
                        <tileId>20</tileId>
                        <amount>-0.50</amount>
                        <observed>0</observed>
                      </li>
                      <li>
                        <tileId>21</tileId>
                        <amount>0.40</amount>
                        <observed>0.40</observed>
                      </li>
                      <li>
                        <tileId>22</tileId>
                        <amount>-0.00000001</amount>
                      </li>
                    </attractorDeposits>
                  </li>
                </components>
              </world>
            </save>
        "#;
        let doc = roxmltree::Document::parse(xml).unwrap();
        let (tiles, cleared, units) = read_restoration(doc.root_element());
        assert_eq!(tiles, 2);
        assert_eq!(cleared, 2);
        assert!((units - 0.80).abs() < 1e-9);
        let detail = super::read_restored_tiles(doc.root_element());
        assert_eq!(detail.len(), 2);
        assert_eq!(detail[0].tile, 20);
        assert!(detail[0].cleared);
        assert_eq!(detail[1].tile, 10);
        assert!((detail[1].removed - 0.30).abs() < 1e-9);
    }

    #[test]
    fn old_save_without_ledger_is_empty() {
        let xml = "<save><world><components></components></world></save>";
        let doc = roxmltree::Document::parse(xml).unwrap();
        assert_eq!(read_restoration(doc.root_element()), (0, 0, 0.0));
        assert!(read_abandoned_maps(doc.root_element()).is_empty());
    }

    #[test]
    fn reads_abandoned_map_snapshots() {
        let xml = r#"
            <save>
              <world>
                <components>
                  <li Class="BetterRimworlds.PoluxKeeper.PlanetRestoration">
                    <abandonedMaps>
                      <li>
                        <uniqueId>7</uniqueId>
                        <tileId>26607</tileId>
                        <layerId>0</layerId>
                        <sizeX>250</sizeX>
                        <sizeZ>250</sizeZ>
                        <biome>Desert</biome>
                        <hilliness>Flat</hilliness>
                        <pollutionAtGen>49212</pollutionAtGen>
                        <pollutionNow>224</pollutionNow>
                        <terrainKnown>True</terrainKnown>
                        <terrainAtGen>
                          <sand>41134</sand>
                          <softSand>3069</softSand>
                          <gravel>4787</gravel>
                          <rock>8955</rock>
                          <soil>4555</soil>
                          <richSoil>0</richSoil>
                          <mossy>0</mossy>
                          <other>0</other>
                        </terrainAtGen>
                        <terrainNow>
                          <sand>34744</sand>
                          <softSand>2040</softSand>
                          <gravel>3841</gravel>
                          <rock>7404</rock>
                          <soil>6793</soil>
                          <richSoil>6162</richSoil>
                          <mossy>149</mossy>
                          <other>1367</other>
                        </terrainNow>
                        <growableGained>8563</growableGained>
                        <richGained>6162</richGained>
                        <soilGained>3147</soilGained>
                        <naturalCells>48029</naturalCells>
                        <naturalMatched>47804</naturalMatched>
                      </li>
                      <li>
                        <uniqueId>9</uniqueId>
                        <tileId>70347</tileId>
                        <sizeX>250</sizeX>
                        <sizeZ>250</sizeZ>
                        <biome>TemperateForest</biome>
                        <pollutionAtGen>-1</pollutionAtGen>
                        <pollutionNow>0</pollutionNow>
                        <terrainKnown>False</terrainKnown>
                      </li>
                    </abandonedMaps>
                  </li>
                </components>
              </world>
            </save>
        "#;
        let doc = roxmltree::Document::parse(xml).unwrap();
        let maps = read_abandoned_maps(doc.root_element());
        assert_eq!(maps.len(), 2);

        let first = &maps[0];
        assert_eq!(first.unique_id, 7);
        assert_eq!(first.tile, 26607);
        assert_eq!(first.total_cells(), 62_500);
        assert_eq!(first.net_removed(), 48_988);
        let greening = first.greening.as_ref().unwrap();
        assert_eq!(greening.at_gen.sand, 41134);
        assert_eq!(greening.now.rich_soil, 6162);
        assert_eq!(greening.growable_gained, 8563);
        assert_eq!(greening.natural_matched, 47804);

        let second = &maps[1];
        assert_eq!(second.unique_id, 9);
        assert!(second.greening.is_none());
        assert_eq!(second.at_gen_percent(), -1.0);
    }

    #[test]
    fn rolling_snapshots_are_only_reported_once_the_map_is_gone() {
        let xml = r#"
            <save>
              <world>
                <components>
                  <li Class="BetterRimworlds.PoluxKeeper.PlanetRestoration">
                    <abandonedMaps>
                      <li>
                        <uniqueId>7</uniqueId>
                        <tileId>26607</tileId>
                        <pollutionNow>224</pollutionNow>
                      </li>
                    </abandonedMaps>
                    <mapSnapshots>
                      <li>
                        <uniqueId>7</uniqueId>
                        <tileId>26607</tileId>
                      </li>
                      <li>
                        <uniqueId>9</uniqueId>
                        <tileId>70347</tileId>
                        <pollutionNow>0</pollutionNow>
                      </li>
                      <li>
                        <uniqueId>11</uniqueId>
                        <tileId>12345</tileId>
                        <pollutionNow>9</pollutionNow>
                      </li>
                    </mapSnapshots>
                  </li>
                </components>
              </world>
              <maps>
                <li>
                  <uniqueID>1</uniqueID>
                  <mapInfo><parent>WorldObject_1</parent></mapInfo>
                </li>
                <li>
                  <uniqueID>9</uniqueID>
                  <mapInfo><parent>WorldObject_2</parent></mapInfo>
                </li>
              </maps>
            </save>
        "#;
        let doc = roxmltree::Document::parse(xml).unwrap();
        let maps = read_abandoned_maps(doc.root_element());

        // 7 was removed and is final; 9 is still live; 11 has a rolling
        // snapshot but no live map, so it is the last known state.
        let ids: Vec<i32> = maps.iter().map(|map| map.unique_id).collect();
        assert_eq!(ids, vec![7, 11]);
        assert_eq!(maps[0].pollution_now, 224);
        assert_eq!(maps[1].pollution_now, 9);
    }

    #[test]
    fn reads_abandoned_map_settled_ticks() {
        let xml = r#"
            <save>
              <world>
                <components>
                  <li Class="BetterRimworlds.PoluxKeeper.PlanetRestoration">
                    <abandonedMaps>
                      <li>
                        <uniqueId>3</uniqueId>
                        <tileId>26607</tileId>
                        <layerId>1</layerId>
                        <generationTick>120000</generationTick>
                        <removedTick>720000</removedTick>
                      </li>
                      <li>
                        <uniqueId>4</uniqueId>
                        <tileId>26608</tileId>
                      </li>
                    </abandonedMaps>
                  </li>
                </components>
              </world>
            </save>
        "#;
        let doc = roxmltree::Document::parse(xml).unwrap();
        let maps = read_abandoned_maps(doc.root_element());

        assert_eq!(maps.len(), 2);
        assert_eq!(maps[0].layer_id, 1);
        assert_eq!(maps[0].settled_days(), Some(10.0));
        assert_eq!(maps[1].settled_days(), None);
    }
}
