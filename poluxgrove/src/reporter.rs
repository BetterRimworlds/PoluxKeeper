/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

use std::io::IsTerminal;

use serde_json::{Map, Value};

use crate::options::Options;
use crate::save::{AbandonedMap, AdjacentPollution, MapStats, PoluxTree, SaveStats};
use crate::terrain::TerrainMix;

fn color(options: &Options) -> bool {
    !options.no_color && !options.json && std::io::stdout().is_terminal()
}

fn paint(text: &str, code: &str, use_color: bool) -> String {
    if use_color {
        format!("\u{1b}[{code}m{text}\u{1b}[0m")
    } else {
        text.to_string()
    }
}

pub fn write_text(saves: &[SaveStats], options: &Options) {
    let use_color = color(options);
    let mut first = true;
    for save in saves {
        if !first {
            println!();
        }
        first = false;

        println!(
            "{}",
            paint(&format!("Save: {}", save.path), "1;36", use_color)
        );
        println!(
            "  RimWorld {}    date {}    tick {}",
            save.game_version,
            save.date_string,
            format_n(save.now_abs_tick as f64, 0)
        );
        write_world(save);

        let maps: Vec<&MapStats> = save
            .maps
            .iter()
            .filter(|m| options.only_map.is_none() || Some(m.map_index) == options.only_map)
            .filter(|m| m.ground_percent() >= options.min_pollution)
            .collect();

        if maps.is_empty() {
            println!("  (no maps matched the filter)");
        }

        for map in maps {
            write_map(map, options, use_color);
        }

        if options.only_map.is_none() {
            for map in &save.abandoned_maps {
                if map.ground_percent() >= options.min_pollution {
                    write_abandoned(map, use_color);
                }
            }
        }

        for warning in &save.warnings {
            println!(
                "{}",
                paint(&("  ! ".to_string() + warning), "33", use_color)
            );
        }
    }
}

fn write_world(save: &SaveStats) {
    if save.world_tile_count <= 0 {
        return;
    }

    println!(
        "  {}",
        world_line(
            "world pollution",
            save.world_pollution_units,
            save.world_polluted_tiles,
            save.world_tile_count
        )
    );
    if !save.worldgen_known {
        write_restoration(save);
        return;
    }

    let setting = if save.world_pollution_setting.is_nan() {
        String::new()
    } else {
        format!(
            "  ({}% setting)",
            format_0_hash((save.world_pollution_setting * 100.0) as f64)
        )
    };
    println!(
        "  {}{}",
        world_line(
            "at worldgen",
            save.worldgen_pollution_units,
            save.worldgen_polluted_tiles,
            save.world_tile_count
        ),
        setting
    );

    let delta = save.world_pollution_units - save.worldgen_pollution_units;
    let of_paint = if save.worldgen_pollution_units > 0.0 {
        format!(
            " ({}% of the paint)",
            format_signed1(100.0 * delta / save.worldgen_pollution_units)
        )
    } else {
        String::new()
    };
    println!(
        "  {:<16}{} tile-units{}",
        "since worldgen",
        format_signed_grouped1(delta),
        of_paint
    );
    println!(
        "  {:<16}{} painted tiles now clean, {} newly polluted",
        "",
        format_n(save.world_tiles_cleared as f64, 0),
        format_n(save.world_tiles_appeared as f64, 0)
    );
    println!(
        "  {:<16}{} tiles lost {} tile-units, {} gained {}",
        "",
        format_n(save.world_tiles_decreased as f64, 0),
        format_n(save.world_pollution_lost, 1),
        format_n(save.world_tiles_increased as f64, 0),
        format_n(save.world_pollution_gained, 1)
    );
    write_restoration(save);
}

fn write_restoration(save: &SaveStats) {
    println!(
        "  {:<16}{} tiles, {} brought to zero, {} tile-units",
        "cleaned by us",
        format_n(save.restored_tiles as f64, 0),
        format_n(save.restored_cleared as f64, 0),
        format_n(save.restored_units, 1)
    );
}

// One tile-unit is one tile at 100%. The first percent is that sum over every
// tile; the second is how many tiles store any pollution at all.
fn world_line(label: &str, units: f64, polluted_tiles: i32, tile_count: i32) -> String {
    let capacity = 100.0 * units / tile_count as f64;
    let tile_pct = 100.0 * polluted_tiles as f64 / tile_count as f64;
    let average = if polluted_tiles > 0 {
        format!(
            ", averaging {}%",
            format_n(100.0 * units / polluted_tiles as f64, 1)
        )
    } else {
        String::new()
    };
    format!(
        "{label:<16}{} tile-units ({}% of a full planet)   {} tiles ({}% of {}){}",
        format_n(units, 1),
        format_fixed(capacity, 2),
        format_n(polluted_tiles as f64, 0),
        format_n(tile_pct, 1),
        format_n(tile_count as f64, 0),
        average
    )
}

fn write_greening(greening: &crate::terrain::Greening, total: i32) {
    write_greening_parts(
        greening.hilliness,
        &greening.at_gen,
        &greening.now,
        greening.growable_gained,
        greening.soil_gained,
        greening.natural_cells,
        greening.natural_matched,
        total,
    );
}

#[allow(clippy::too_many_arguments)]
fn write_greening_parts(
    hilliness: &str,
    gen: &TerrainMix,
    now: &TerrainMix,
    growable_gained: i32,
    soil_gained: i32,
    natural_cells: i32,
    natural_matched: i32,
    total: i32,
) {
    println!("  Terrain at gen    {}", mix_line(gen, total));
    println!("  Terrain now       {}", mix_line(now, total));
    println!(
        "  Greened           {} cells ({}) are soil, rich soil, or lichen the seed did not paint",
        format_n(growable_gained as f64, 0),
        percent(gen.percent(growable_gained, total))
    );
    println!(
        "                    rich soil now {} (seed paints {}); {} ordinary soil replaced sand, gravel, or rock",
        format_n(now.rich_soil as f64, 0),
        format_n(gen.rich_soil as f64, 0),
        format_n(soil_gained as f64, 0)
    );
    if natural_cells > 0 {
        let agreement = 100.0 * natural_matched as f64 / natural_cells as f64;
        println!(
            "  Seed agreement    {} of {} sand, gravel, and rock cells still match ({}, {})",
            format_n(natural_matched as f64, 0),
            format_n(natural_cells as f64, 0),
            percent(agreement),
            hilliness
        );
    }
}

fn write_abandoned(map: &AbandonedMap, use_color: bool) {
    let mut title = format!(
        "Abandoned map · uniqueID {} · {}×{}",
        map.unique_id, map.size_x, map.size_z
    );
    if !map.biome.is_empty() {
        title.push_str(" · ");
        title.push_str(&map.biome);
    }
    if map.tile >= 0 {
        title.push_str(&format!(" · tile {}", map.tile));
    }

    println!();
    println!("{}", paint(&title, "1;33", use_color));

    let total = map.total_cells();
    println!(
        "  Ground pollution  {}%  ({} / {} cells)",
        format_n(map.ground_percent(), 1),
        format_n(map.pollution_now as f64, 0),
        format_n(total as f64, 0)
    );
    let at_gen = if map.at_gen_percent() >= 0.0 {
        format!(
            "{}%  ({} cells)",
            format_n(map.at_gen_percent(), 1),
            format_n(map.pollution_at_gen, 0)
        )
    } else {
        "n/a".to_string()
    };
    println!(
        "  At generation     {}    net removed {}",
        at_gen,
        format_n(map.net_removed() as f64, 0)
    );

    if let Some(greening) = &map.greening {
        write_greening_parts(
            &map.hilliness,
            &greening.at_gen,
            &greening.now,
            greening.growable_gained,
            greening.soil_gained,
            greening.natural_cells,
            greening.natural_matched,
            total,
        );
    } else {
        println!("  Terrain           not recorded for this map");
    }
}

fn mix_line(mix: &TerrainMix, total: i32) -> String {
    format!(
        "sand {}  soft {}  gravel {}  rock {}  soil {}  rich {}",
        percent(mix.percent(mix.sand, total)),
        percent(mix.percent(mix.soft_sand, total)),
        percent(mix.percent(mix.gravel, total)),
        percent(mix.percent(mix.rock, total)),
        percent(mix.percent(mix.soil, total)),
        percent(mix.percent(mix.rich_soil, total))
    )
}

fn write_map(map: &MapStats, options: &Options, use_color: bool) {
    let mut title = format!(
        "Map {} · uniqueID {} · {}×{}",
        map.map_index, map.unique_id, map.size_x, map.size_z
    );
    if !map.biome.is_empty() {
        title.push_str(" · ");
        title.push_str(&map.biome);
    }
    if map.tile >= 0 {
        title.push_str(&format!(" · tile {}", map.tile));
    }
    println!();
    println!("{}", paint(&title, "1;32", use_color));
    println!(
        "  Parent            {}",
        if map.parent.is_empty() {
            "(none)"
        } else {
            &map.parent
        }
    );
    println!(
        "  Age               {} days{}",
        format_n(map.map_age_days(), 1),
        if map.generation_tick > 0 {
            format!(
                " (founded tick {})",
                format_n(map.generation_tick as f64, 0)
            )
        } else {
            String::new()
        }
    );

    let at_gen = if map.at_gen_percent() >= 0.0 {
        format!(
            "{}%  ({} cells)",
            format_n(map.at_gen_percent(), 1),
            format_n(map.pollution_at_gen, 0)
        )
    } else {
        "n/a".to_string()
    };
    println!(
        "  Ground pollution  {}%  ({} / {} cells)",
        format_n(map.ground_percent(), 1),
        format_n(map.polluted_cells as f64, 0),
        format_n(map.total_cells() as f64, 0)
    );
    println!(
        "  At generation     {}    net removed {}",
        at_gen,
        format_n(map.net_removed() as f64, 0)
    );

    if map.world_tile_percent >= 0.0 {
        let rank = if map.world_tile_rank > 0 {
            format!(
                "  (#{} of {} polluted tiles, most first)",
                format_n(map.world_tile_rank as f64, 0),
                format_n(map.world_polluted_tiles as f64, 0)
            )
        } else {
            String::new()
        };
        let mut worldgen = String::new();
        if map.worldgen_percent >= 0.0 {
            let delta = map.world_tile_percent - map.worldgen_percent;
            worldgen = if delta.abs() < 0.05 {
                "    at worldgen ".to_string() + &percent(map.worldgen_percent)
            } else {
                format!(
                    "    at worldgen {} ({}%)",
                    percent(map.worldgen_percent),
                    format_signed1(delta)
                )
            };
        }
        println!(
            "  World tile        {}%{}{}",
            format_n(map.world_tile_percent, 1),
            worldgen,
            rank
        );
    }

    if let Some(greening) = &map.greening {
        write_greening(greening, map.total_cells());
    }

    if map.adjacent_tiles > 0 {
        println!(
            "  Adjacent tiles    {} polluted of {}",
            format_n(map.adjacent.len() as f64, 0),
            format_n(map.adjacent_tiles as f64, 0)
        );
        for neighbor in &map.adjacent {
            let place = format!(
                "{} {}",
                format_lat(neighbor.latitude),
                format_lon(neighbor.longitude)
            );
            let level = percent(neighbor.current_percent);
            let mut origin = String::new();
            if neighbor.worldgen_percent >= 0.0 {
                let delta = neighbor.current_percent - neighbor.worldgen_percent;
                origin = if delta.abs() < 0.05 {
                    "    at worldgen ".to_string() + &percent(neighbor.worldgen_percent)
                } else {
                    format!(
                        "    at worldgen {} ({}%)",
                        percent(neighbor.worldgen_percent),
                        format_signed1(delta)
                    )
                };
            }
            println!(
                "    {:<2}  tile {:>6}  {:<20}{:>8}{}",
                neighbor.direction, neighbor.tile, place, level, origin
            );
        }
    }

    println!();
    println!(
        "  Polux grove       {} trees  ({} mature, {} growing)",
        format_n(map.tree_count() as f64, 0),
        format_n(map.mature_trees() as f64, 0),
        format_n(map.growing_trees() as f64, 0)
    );
    println!(
        "    pumping         {} trees have cleaned {} cells{}",
        format_n(map.pumped_trees() as f64, 0),
        format_n(map.cells_cleaned() as f64, 0),
        if map.max_tree_pumps() > 0 {
            format!("  (busiest {})", format_n(map.max_tree_pumps() as f64, 0))
        } else {
            String::new()
        }
    );
    let reach_pct = if map.polluted_cells > 0 {
        100.0 * map.reachable_cells as f64 / map.polluted_cells as f64
    } else {
        0.0
    };
    let reach_pct_text = if reach_pct > 0.0 && reach_pct < 0.1 {
        "<0.1%".to_string()
    } else {
        format_n(reach_pct, 1) + "%"
    };
    println!(
        "    reach           {} of {} polluted cells are inside a {} reach ({})",
        format_n(map.reachable_cells as f64, 0),
        format_n(map.polluted_cells as f64, 0),
        format_0_hash(options.radius),
        reach_pct_text
    );
    println!(
        "    out of reach    {} cells beyond every tree's roots",
        format_n(map.unreachable_cells as f64, 0)
    );
    println!(
        "    rate            theoretical {} cells/day; grove actual {} cells/day over {} days",
        format_n(map.theoretical_cells_per_day(), 1),
        format_n(map.historical_cells_per_day(), 1),
        format_n(map.grove_age_days(), 0)
    );
    if map.eta_reachable_days() >= 0.0 {
        println!(
            "    ETA (reachable) {} days at the theoretical rate",
            if map.eta_reachable_days() < 1.0 {
                "<1".to_string()
            } else {
                format_n(map.eta_reachable_days(), 0)
            }
        );
    }

    println!();
    println!(
        "  Wastepacks        {} stacks / {} packs (~{} cells parked)",
        format_n(map.wastepack_stacks as f64, 0),
        format_n(map.wastepacks as f64, 0),
        format_n(map.parked_pack_cells() as f64, 0)
    );
    println!(
        "  Atomizers         {}        pollution pumps {}",
        format_n(map.atomizers as f64, 0),
        format_n(map.pollution_pumps as f64, 0)
    );

    if options.show_trees && !map.trees.is_empty() {
        println!();
        println!("  trees (x, z, growth, age days, cells cleaned):");
        let mut trees: Vec<&PoluxTree> = map.trees.iter().collect();
        trees.sort_by(|a, b| {
            b.pumps.cmp(&a.pumps).then_with(|| {
                b.growth
                    .partial_cmp(&a.growth)
                    .unwrap_or(std::cmp::Ordering::Equal)
            })
        });
        for tree in trees {
            let age_days = if map.now_abs_tick > tree.spawned_tick as i64 && tree.spawned_tick > 0 {
                (map.now_abs_tick - tree.spawned_tick as i64) as f64 / 60000.0
            } else {
                0.0
            };
            println!(
                "    ({:>3},{:>3})  {:>5}%  {:>6}d  {:>5}",
                tree.x,
                tree.z,
                format_n(tree.growth * 100.0, 0),
                format_n(age_days, 1),
                format_n(tree.pumps as f64, 0)
            );
        }
    }
}

fn world_json(save: &SaveStats) -> Value {
    let mut world = Map::new();
    world.insert("tiles".into(), Value::from(save.world_tile_count));
    world.insert(
        "pollutedTiles".into(),
        Value::from(save.world_polluted_tiles),
    );
    world.insert(
        "pollutionUnits".into(),
        rounded(save.world_pollution_units, 2),
    );
    if save.world_tile_count > 0 {
        world.insert(
            "capacityPercent".into(),
            rounded(
                100.0 * save.world_pollution_units / save.world_tile_count as f64,
                2,
            ),
        );
    }
    if save.world_polluted_tiles > 0 {
        world.insert(
            "averagePercent".into(),
            rounded(
                100.0 * save.world_pollution_units / save.world_polluted_tiles as f64,
                2,
            ),
        );
    }
    if !save.world_pollution_setting.is_nan() {
        world.insert(
            "settingPercent".into(),
            rounded(save.world_pollution_setting as f64 * 100.0, 2),
        );
    }
    if save.worldgen_known {
        world.insert("worldgen".into(), worldgen_json(save));
    }
    let mut restoration = Map::new();
    restoration.insert("tiles".into(), Value::from(save.restored_tiles));
    restoration.insert("clearedTiles".into(), Value::from(save.restored_cleared));
    restoration.insert("tileUnitsRemoved".into(), rounded(save.restored_units, 2));
    world.insert("restoration".into(), Value::Object(restoration));
    Value::Object(world)
}

fn worldgen_json(save: &SaveStats) -> Value {
    let delta = save.world_pollution_units - save.worldgen_pollution_units;
    let mut worldgen = Map::new();
    worldgen.insert(
        "pollutedTiles".into(),
        Value::from(save.worldgen_polluted_tiles),
    );
    worldgen.insert(
        "pollutionUnits".into(),
        rounded(save.worldgen_pollution_units, 2),
    );
    if save.world_tile_count > 0 {
        worldgen.insert(
            "capacityPercent".into(),
            rounded(
                100.0 * save.worldgen_pollution_units / save.world_tile_count as f64,
                2,
            ),
        );
    }
    if save.worldgen_polluted_tiles > 0 {
        worldgen.insert(
            "averagePercent".into(),
            rounded(
                100.0 * save.worldgen_pollution_units / save.worldgen_polluted_tiles as f64,
                2,
            ),
        );
    }
    worldgen.insert("deltaUnits".into(), rounded(delta, 2));
    if save.worldgen_pollution_units > 0.0 {
        worldgen.insert(
            "deltaPercentOfPaint".into(),
            rounded(100.0 * delta / save.worldgen_pollution_units, 2),
        );
    }
    worldgen.insert("tilesCleared".into(), Value::from(save.world_tiles_cleared));
    worldgen.insert(
        "tilesAppeared".into(),
        Value::from(save.world_tiles_appeared),
    );
    worldgen.insert(
        "tilesIncreased".into(),
        Value::from(save.world_tiles_increased),
    );
    worldgen.insert(
        "tilesDecreased".into(),
        Value::from(save.world_tiles_decreased),
    );
    worldgen.insert(
        "unitsGained".into(),
        rounded(save.world_pollution_gained, 2),
    );
    worldgen.insert("unitsLost".into(), rounded(save.world_pollution_lost, 2));
    Value::Object(worldgen)
}

fn percent(value: f64) -> String {
    if value > 0.0 && value < 0.05 {
        return "<0.1%".to_string();
    }
    format_n(value, 1) + "%"
}

fn format_lat(degrees: f64) -> String {
    format!(
        "{}°{}",
        format_fixed(degrees.abs(), 2),
        if degrees >= 0.0 { "N" } else { "S" }
    )
}

fn format_lon(degrees: f64) -> String {
    format!(
        "{}°{}",
        format_fixed(degrees.abs(), 2),
        if degrees >= 0.0 { "E" } else { "W" }
    )
}

pub fn write_json(saves: &[SaveStats], options: &Options) {
    let payload: Vec<Value> = saves
        .iter()
        .map(|save| {
            let mut item = Map::new();
            item.insert("path".into(), Value::String(save.path.clone()));
            item.insert(
                "gameVersion".into(),
                Value::String(save.game_version.clone()),
            );
            item.insert("date".into(), Value::String(save.date_string.clone()));
            item.insert("tick".into(), Value::from(save.now_abs_tick));
            item.insert("world".into(), world_json(save));

            let maps: Vec<Value> = save
                .maps
                .iter()
                .filter(|m| options.only_map.is_none() || Some(m.map_index) == options.only_map)
                .filter(|m| m.ground_percent() >= options.min_pollution)
                .map(|m| map_json(m, options))
                .collect();
            item.insert("maps".into(), Value::Array(maps));

            let abandoned: Vec<Value> = if options.only_map.is_none() {
                save.abandoned_maps
                    .iter()
                    .filter(|m| m.ground_percent() >= options.min_pollution)
                    .map(abandoned_json)
                    .collect()
            } else {
                Vec::new()
            };
            item.insert("abandonedMaps".into(), Value::Array(abandoned));

            let warnings: Vec<Value> = save
                .warnings
                .iter()
                .map(|warning| Value::String(warning.clone()))
                .collect();
            item.insert("warnings".into(), Value::Array(warnings));
            Value::Object(item)
        })
        .collect();

    let text = serde_json::to_string_pretty(&Value::Array(payload)).unwrap();
    println!("{text}");
}

fn mix_json(mix: &TerrainMix, total: i32) -> Value {
    let mut item = Map::new();
    let put = |item: &mut Map<String, Value>, name: &str, count: i32| {
        item.insert(name.into(), Value::from(count));
        item.insert(
            (name.to_string() + "Percent").into(),
            rounded(mix.percent(count, total), 2),
        );
    };
    put(&mut item, "sand", mix.sand);
    put(&mut item, "softSand", mix.soft_sand);
    put(&mut item, "gravel", mix.gravel);
    put(&mut item, "rock", mix.rock);
    put(&mut item, "soil", mix.soil);
    put(&mut item, "richSoil", mix.rich_soil);
    put(&mut item, "mossy", mix.mossy);
    put(&mut item, "other", mix.other);
    Value::Object(item)
}

fn greening_json(greening: &crate::terrain::Greening, total: i32) -> Value {
    greening_parts_json(
        greening.hilliness,
        &greening.at_gen,
        &greening.now,
        greening.growable_gained,
        greening.rich_gained,
        greening.soil_gained,
        greening.natural_cells,
        greening.natural_matched,
        total,
    )
}

#[allow(clippy::too_many_arguments)]
fn greening_parts_json(
    hilliness: &str,
    at_gen: &TerrainMix,
    now: &TerrainMix,
    growable_gained: i32,
    rich_gained: i32,
    soil_gained: i32,
    natural_cells: i32,
    natural_matched: i32,
    total: i32,
) -> Value {
    let mut item = Map::new();
    item.insert("hilliness".into(), Value::String(hilliness.to_string()));
    item.insert("atGeneration".into(), mix_json(at_gen, total));
    item.insert("now".into(), mix_json(now, total));
    item.insert("growableGained".into(), Value::from(growable_gained));
    item.insert(
        "growableGainedPercent".into(),
        rounded(at_gen.percent(growable_gained, total), 2),
    );
    item.insert("richGained".into(), Value::from(rich_gained));
    item.insert("soilGained".into(), Value::from(soil_gained));
    item.insert("naturalCells".into(), Value::from(natural_cells));
    item.insert("naturalMatched".into(), Value::from(natural_matched));
    if natural_cells > 0 {
        item.insert(
            "naturalAgreementPercent".into(),
            rounded(100.0 * natural_matched as f64 / natural_cells as f64, 2),
        );
    }
    Value::Object(item)
}

fn abandoned_json(m: &AbandonedMap) -> Value {
    let mut item = Map::new();
    item.insert("uniqueId".into(), Value::from(m.unique_id));
    item.insert("tile".into(), Value::from(m.tile));

    let mut size = Map::new();
    size.insert("x".into(), Value::from(m.size_x));
    size.insert("z".into(), Value::from(m.size_z));
    item.insert("size".into(), Value::Object(size));
    item.insert("biome".into(), Value::String(m.biome.clone()));

    let total = m.total_cells();
    let mut pollution = Map::new();
    pollution.insert("cells".into(), Value::from(m.pollution_now));
    pollution.insert("totalCells".into(), Value::from(total));
    pollution.insert("groundPercent".into(), rounded(m.ground_percent(), 2));
    if m.pollution_at_gen >= 0.0 {
        pollution.insert("atGenerationCells".into(), rounded(m.pollution_at_gen, 0));
        pollution.insert("atGenerationPercent".into(), rounded(m.at_gen_percent(), 2));
    }
    pollution.insert("netRemoved".into(), Value::from(m.net_removed()));
    item.insert("pollution".into(), Value::Object(pollution));

    if let Some(greening) = &m.greening {
        item.insert(
            "greening".into(),
            greening_parts_json(
                &m.hilliness,
                &greening.at_gen,
                &greening.now,
                greening.growable_gained,
                greening.rich_gained,
                greening.soil_gained,
                greening.natural_cells,
                greening.natural_matched,
                total,
            ),
        );
    }

    Value::Object(item)
}

fn map_json(m: &MapStats, options: &Options) -> Value {
    let mut map = Map::new();
    map.insert("map".into(), Value::from(m.map_index));
    map.insert("uniqueId".into(), Value::from(m.unique_id));

    let mut size = Map::new();
    size.insert("x".into(), Value::from(m.size_x));
    size.insert("z".into(), Value::from(m.size_z));
    map.insert("size".into(), Value::Object(size));

    map.insert("tile".into(), Value::from(m.tile));
    map.insert("biome".into(), Value::String(m.biome.clone()));
    map.insert("ageDays".into(), rounded(m.map_age_days(), 2));

    let mut pollution = Map::new();
    pollution.insert("cells".into(), Value::from(m.polluted_cells));
    pollution.insert("totalCells".into(), Value::from(m.total_cells()));
    pollution.insert("groundPercent".into(), rounded(m.ground_percent(), 2));
    if m.pollution_at_gen >= 0.0 {
        pollution.insert("atGenerationCells".into(), rounded(m.pollution_at_gen, 0));
        pollution.insert("atGenerationPercent".into(), rounded(m.at_gen_percent(), 2));
    }
    pollution.insert("netRemoved".into(), Value::from(m.net_removed()));
    if m.world_tile_percent >= 0.0 {
        pollution.insert("worldTilePercent".into(), rounded(m.world_tile_percent, 2));
    }
    if m.worldgen_percent >= 0.0 {
        pollution.insert("worldgenPercent".into(), rounded(m.worldgen_percent, 2));
    }
    if m.world_tile_rank > 0 {
        pollution.insert("worldTileRank".into(), Value::from(m.world_tile_rank));
    }
    if m.adjacent_tiles > 0 {
        pollution.insert("adjacentCount".into(), Value::from(m.adjacent_tiles));
        let adjacent: Vec<Value> = m.adjacent.iter().map(adjacent_json).collect();
        pollution.insert("adjacentPolluted".into(), Value::Array(adjacent));
    }
    map.insert("pollution".into(), Value::Object(pollution));

    if let Some(greening) = &m.greening {
        map.insert("greening".into(), greening_json(greening, m.total_cells()));
    }

    let mut grove = Map::new();
    grove.insert("trees".into(), Value::from(m.tree_count()));
    grove.insert("mature".into(), Value::from(m.mature_trees()));
    grove.insert("growing".into(), Value::from(m.growing_trees()));
    grove.insert("pumping".into(), Value::from(m.pumped_trees()));
    grove.insert("cellsCleaned".into(), Value::from(m.cells_cleaned()));
    grove.insert("busiest".into(), Value::from(m.max_tree_pumps()));
    grove.insert("reachableCells".into(), Value::from(m.reachable_cells));
    grove.insert("unreachableCells".into(), Value::from(m.unreachable_cells));
    grove.insert(
        "theoreticalCellsPerDay".into(),
        rounded(m.theoretical_cells_per_day(), 1),
    );
    grove.insert(
        "historicalCellsPerDay".into(),
        rounded(m.historical_cells_per_day(), 1),
    );
    if m.eta_reachable_days() >= 0.0 {
        grove.insert(
            "etaReachableDays".into(),
            rounded(m.eta_reachable_days(), 0),
        );
    }
    if options.show_trees {
        let mut trees: Vec<&PoluxTree> = m.trees.iter().collect();
        trees.sort_by_key(|tree| std::cmp::Reverse(tree.pumps));
        let detail: Vec<Value> = trees
            .iter()
            .map(|tree| {
                let mut detail = Map::new();
                detail.insert("x".into(), Value::from(tree.x));
                detail.insert("z".into(), Value::from(tree.z));
                detail.insert("growth".into(), rounded(tree.growth, 3));
                detail.insert("spawnedTick".into(), Value::from(tree.spawned_tick));
                detail.insert("cellsCleaned".into(), Value::from(tree.pumps));
                Value::Object(detail)
            })
            .collect();
        grove.insert("trees_detail".into(), Value::Array(detail));
    }
    map.insert("grove".into(), Value::Object(grove));

    map.insert("wastepacks".into(), Value::from(m.wastepacks));
    map.insert("wastepackStacks".into(), Value::from(m.wastepack_stacks));
    map.insert("atomizers".into(), Value::from(m.atomizers));
    map.insert("pollutionPumps".into(), Value::from(m.pollution_pumps));
    Value::Object(map)
}

fn adjacent_json(a: &AdjacentPollution) -> Value {
    let mut item = Map::new();
    item.insert("tile".into(), Value::from(a.tile));
    item.insert("direction".into(), Value::String(a.direction.clone()));
    item.insert("latitude".into(), rounded(a.latitude, 2));
    item.insert("longitude".into(), rounded(a.longitude, 2));
    item.insert("pollutionPercent".into(), rounded(a.current_percent, 2));
    if a.worldgen_percent >= 0.0 {
        item.insert("worldgenPercent".into(), rounded(a.worldgen_percent, 2));
    }
    Value::Object(item)
}

fn rounded(value: f64, digits: i32) -> Value {
    let factor = 10f64.powi(digits);
    let value = (value * factor).round_ties_even() / factor;
    if value.is_finite() && value.fract() == 0.0 && value.abs() < 9.0e15 {
        Value::from(value as i64)
    } else {
        Value::from(value)
    }
}

fn format_n(value: f64, digits: usize) -> String {
    if !value.is_finite() {
        return value.to_string();
    }
    let negative = value.is_sign_negative() && value != 0.0;
    let raw = format!("{:.*}", digits, value.abs());
    let (integer, fraction) = match raw.split_once('.') {
        Some((integer, fraction)) => (integer, format!(".{fraction}")),
        None => (raw.as_str(), String::new()),
    };
    let grouped = group_digits(integer);
    if negative {
        format!("-{grouped}{fraction}")
    } else {
        format!("{grouped}{fraction}")
    }
}

fn format_signed_grouped1(value: f64) -> String {
    if value < 0.0 {
        format!("-{}", format_n(value.abs(), 1))
    } else {
        format!("+{}", format_n(value, 1))
    }
}

fn format_signed1(value: f64) -> String {
    if value < 0.0 {
        format!("-{:.1}", value.abs())
    } else {
        format!("+{:.1}", value)
    }
}

fn format_fixed(value: f64, digits: usize) -> String {
    format!("{:.*}", digits, value)
}

fn format_0_hash(value: f64) -> String {
    let formatted = format!("{:.1}", value);
    formatted
        .strip_suffix(".0")
        .map(|value| value.to_string())
        .unwrap_or(formatted)
}

fn group_digits(digits: &str) -> String {
    let mut grouped = String::new();
    for (i, ch) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i) % 3 == 0 {
            grouped.push(',');
        }
        grouped.push(ch);
    }
    grouped
}
