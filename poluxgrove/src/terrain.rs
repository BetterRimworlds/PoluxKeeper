/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

//! Rebuild the natural terrain a colony map was generated with, then compare
//! it to the terrain grid in the save.
//!
//! RimWorld 1.7 seeds a map with `Gen.HashCombineInt(worldSeed, tile.GetHashCode())`,
//! where `worldSeed` is `GenText.StableStringHash(seedString)` and a surface
//! tile's hash is `tileId * 397`. `GenStep_ElevationFertility` (seed part
//! 826504671) rolls the elevation and fertility noise. `GenStep_Terrain`
//! (seed part 262606459) paints soft-sand patches, gravel, rock, and the
//! biome's fertility table. The save keeps only the current grid, so cells
//! a terraformer has since replaced are the difference between those two.

use std::collections::{HashMap, VecDeque};

use crate::world::{Perlin, Quality};

const ELEVATION_SEED_PART: i32 = 826504671;
const TERRAIN_SEED_PART: i32 = 262606459;
const ROCK_ELEVATION: f32 = 0.7;

#[derive(Clone, Copy, PartialEq, Eq)]
enum Surface {
    Sand,
    SoftSand,
    Gravel,
    Rock,
    Soil,
    RichSoil,
    /// Lichen-covered soil. Vanilla desert does not generate it.
    Mossy,
    Mud,
    Marshy,
    Other,
}

impl Surface {
    fn growable(self) -> bool {
        matches!(self, Surface::Soil | Surface::RichSoil | Surface::Mossy)
    }

    fn natural_ground(self) -> bool {
        matches!(
            self,
            Surface::Sand | Surface::SoftSand | Surface::Gravel | Surface::Rock
        )
    }
}

#[derive(Clone, Copy)]
struct Band {
    min: f32,
    max: f32,
    surface: Surface,
}

struct Patch {
    frequency: f64,
    min_fertility: f32,
    max_fertility: f32,
    noise_min: f32,
    noise_max: f32,
    min_size: i32,
}

struct BiomeTerrain {
    bands: &'static [Band],
    patch: Option<Patch>,
}

#[derive(Clone, Copy)]
pub struct TerrainMix {
    pub sand: i32,
    pub soft_sand: i32,
    pub gravel: i32,
    pub rock: i32,
    pub soil: i32,
    pub rich_soil: i32,
    pub mossy: i32,
    pub mud: i32,
    pub marshy: i32,
    pub other: i32,
}

impl TerrainMix {
    fn new() -> Self {
        Self {
            sand: 0,
            soft_sand: 0,
            gravel: 0,
            rock: 0,
            soil: 0,
            rich_soil: 0,
            mossy: 0,
            mud: 0,
            marshy: 0,
            other: 0,
        }
    }

    fn add(&mut self, surface: Surface) {
        match surface {
            Surface::Sand => self.sand += 1,
            Surface::SoftSand => self.soft_sand += 1,
            Surface::Gravel => self.gravel += 1,
            Surface::Rock => self.rock += 1,
            Surface::Soil => self.soil += 1,
            Surface::RichSoil => self.rich_soil += 1,
            Surface::Mossy => self.mossy += 1,
            Surface::Mud => self.mud += 1,
            Surface::Marshy => self.marshy += 1,
            Surface::Other => self.other += 1,
        }
    }

    pub fn percent(&self, count: i32, total: i32) -> f64 {
        if total <= 0 {
            0.0
        } else {
            100.0 * count as f64 / total as f64
        }
    }
}

pub struct Greening {
    pub hilliness: &'static str,
    pub at_gen: TerrainMix,
    pub now: TerrainMix,
    /// Cells that are soil, rich soil, or lichen now and were not growable
    /// ground when the map was generated.
    pub growable_gained: i32,
    /// Cells that are rich soil now and were not rich soil at generation.
    pub rich_gained: i32,
    /// Cells that are ordinary soil now and were sand, soft sand, gravel, or rock.
    pub soil_gained: i32,
    /// Sand, soft sand, gravel, and rock cells still on the map.
    pub natural_cells: i32,
    /// How many of those still match the terrain the seed generates.
    pub natural_matched: i32,
}

impl Greening {
    pub fn natural_agreement(&self) -> f64 {
        if self.natural_cells <= 0 {
            -1.0
        } else {
            100.0 * self.natural_matched as f64 / self.natural_cells as f64
        }
    }
}

pub fn stable_string_hash(value: &str) -> i32 {
    let mut num: i32 = 23;
    for unit in value.encode_utf16() {
        num = num.wrapping_mul(31).wrapping_add(unit as i32);
    }
    num
}

/// `Gen.HashCombineInt`. The addition is unsigned because the golden-ratio
/// constant is a uint, and each following term is promoted to uint.
pub fn hash_combine_int(seed: i32, value: i32) -> i32 {
    let mut sum = (value as u32).wrapping_add(2_654_435_769);
    sum = sum.wrapping_add((seed << 6) as u32);
    sum = sum.wrapping_add((seed >> 2) as u32);
    ((seed as u32) ^ sum) as i32
}

fn short_hash(name: &str) -> u16 {
    let hash = stable_string_hash(name);
    let rem = hash.wrapping_rem(65535);
    rem as u16
}

pub fn biome_from_hash(hash: u16) -> Option<&'static str> {
    for name in BIOME_NAMES {
        if short_hash(name) == hash {
            return Some(name);
        }
    }
    None
}

const BIOME_NAMES: &[&str] = &[
    "Desert",
    "ExtremeDesert",
    "AridShrubland",
    "TemperateForest",
    "TemperateSwamp",
    "TropicalRainforest",
    "TropicalSwamp",
    "BorealForest",
    "Tundra",
    "IceSheet",
    "SeaIce",
    "ColdBog",
    "Grasslands",
    "GlacialPlain",
    "LavaField",
];

pub fn hilliness_name(byte: u8) -> Option<&'static str> {
    match byte {
        1 => Some("Flat"),
        2 => Some("SmallHills"),
        3 => Some("LargeHills"),
        4 => Some("Mountainous"),
        5 => Some("Impassable"),
        _ => None,
    }
}

fn elevation_factor(byte: u8) -> Option<f32> {
    match byte {
        1 => Some(0.8),
        2 => Some(0.9),
        3 => Some(1.0),
        4 => Some(1.1),
        5 => Some(1.2),
        _ => None,
    }
}

/// Surface-layer `PlanetTile.GetHashCode` for a root surface tile.
fn tile_hash(tile: i32) -> i32 {
    tile.wrapping_mul(397)
}

pub fn analyze(
    world_seed: &str,
    tile: i32,
    size_x: i32,
    size_z: i32,
    hilliness: u8,
    biome: &str,
    top: &[u16],
) -> Result<Greening, String> {
    let cells = (size_x as usize)
        .checked_mul(size_z as usize)
        .ok_or_else(|| "map size overflow".to_string())?;
    if size_x <= 0 || size_z <= 0 || top.len() != cells {
        return Err("terrain grid does not match the map size".to_string());
    }
    let rules = biome_rules(biome)
        .ok_or_else(|| format!("terrain rebuild is implemented for desert biomes, not {biome}"))?;
    let factor = elevation_factor(hilliness)
        .ok_or_else(|| format!("tile {tile} has no hilliness in the save"))?;
    let hill_name = hilliness_name(hilliness).unwrap_or("Flat");

    let map_seed = hash_combine_int(stable_string_hash(world_seed), tile_hash(tile));
    let (elevation, fertility) = elevation_and_fertility(map_seed, size_x, size_z, factor);
    let generated = paint_terrain(map_seed, size_x, size_z, &elevation, &fertility, &rules);
    let current_of = current_surfaces();

    let mut at_gen = TerrainMix::new();
    let mut now = TerrainMix::new();
    let mut growable_gained = 0;
    let mut rich_gained = 0;
    let mut soil_gained = 0;
    let mut natural_cells = 0;
    let mut natural_matched = 0;

    for index in 0..cells {
        let gen = generated[index];
        let cur = current_of
            .get(&top[index])
            .copied()
            .unwrap_or(Surface::Other);
        at_gen.add(gen);
        now.add(cur);
        if cur == Surface::RichSoil && gen != Surface::RichSoil {
            rich_gained += 1;
        }
        if cur == Surface::Soil && gen.natural_ground() {
            soil_gained += 1;
        }
        if cur.growable() && !gen.growable() {
            growable_gained += 1;
        }
        if cur.natural_ground() {
            natural_cells += 1;
            if cur == gen {
                natural_matched += 1;
            }
        }
    }

    Ok(Greening {
        hilliness: hill_name,
        at_gen,
        now,
        growable_gained,
        rich_gained,
        soil_gained,
        natural_cells,
        natural_matched,
    })
}

fn biome_rules(biome: &str) -> Option<BiomeTerrain> {
    match biome {
        "Desert" => Some(BiomeTerrain {
            bands: &[
                Band {
                    min: -999.0,
                    max: 0.80,
                    surface: Surface::Sand,
                },
                Band {
                    min: 0.80,
                    max: 999.0,
                    surface: Surface::Soil,
                },
            ],
            patch: Some(Patch {
                frequency: 0.05,
                min_fertility: -999.0,
                max_fertility: 0.8,
                noise_min: 0.65,
                noise_max: 999.0,
                min_size: 13,
            }),
        }),
        "ExtremeDesert" => Some(BiomeTerrain {
            bands: &[Band {
                min: -999.0,
                max: 999.0,
                surface: Surface::Sand,
            }],
            patch: Some(Patch {
                frequency: 0.05,
                min_fertility: -999.0,
                max_fertility: 999.0,
                noise_min: 0.65,
                noise_max: 999.0,
                min_size: 13,
            }),
        }),
        "AridShrubland" => Some(BiomeTerrain {
            bands: &[
                Band {
                    min: -999.0,
                    max: 0.45,
                    surface: Surface::Sand,
                },
                Band {
                    min: 0.45,
                    max: 0.90,
                    surface: Surface::Soil,
                },
                Band {
                    min: 0.90,
                    max: 999.0,
                    surface: Surface::RichSoil,
                },
            ],
            patch: None,
        }),
        _ => None,
    }
}

fn paint_terrain(
    map_seed: i32,
    size_x: i32,
    size_z: i32,
    elevation: &[f32],
    fertility: &[f32],
    rules: &BiomeTerrain,
) -> Vec<Surface> {
    let cells = elevation.len();
    let mut soft = vec![false; cells];
    if let Some(patch) = &rules.patch {
        let mut rand = Rand::new(hash_combine_int(map_seed, TERRAIN_SEED_PART));
        let noise_seed = rand.range_int(0, i32::MAX);
        let noise = Perlin::new(patch.frequency, 2.0, 0.5, 6, noise_seed, Quality::Medium);
        let mut member = vec![false; cells];
        for z in 0..size_z {
            for x in 0..size_x {
                let index = index_of(x, z, size_x);
                let value = noise.get_value(x as f64, 0.0, z as f64) as f32;
                member[index] = patch.noise_min <= value && value <= patch.noise_max;
            }
        }
        let big = large_patches(&member, size_x, size_z, patch.min_size);
        for index in 0..cells {
            let fert = fertility[index];
            soft[index] = big[index]
                && fert >= patch.min_fertility
                && fert <= patch.max_fertility
                && member[index];
        }
    }

    let mut painted = Vec::with_capacity(cells);
    for index in 0..cells {
        let elev = elevation[index];
        let surface = if soft[index] {
            Surface::SoftSand
        } else if elev > 0.55 && elev < 0.61 {
            Surface::Gravel
        } else if elev >= 0.61 {
            Surface::Rock
        } else {
            fertility_surface(rules.bands, fertility[index])
        };
        // A full rock wall is placed wherever elevation is above 0.7, and
        // that forces the natural terrain to rock when the terrain supports it.
        let surface = if elev > ROCK_ELEVATION && surface != Surface::Other {
            Surface::Rock
        } else {
            surface
        };
        painted.push(surface);
    }
    painted
}

fn fertility_surface(bands: &[Band], fertility: f32) -> Surface {
    for band in bands {
        if band.min <= fertility && fertility <= band.max {
            return band.surface;
        }
    }
    Surface::Sand
}

fn large_patches(member: &[bool], size_x: i32, size_z: i32, min_size: i32) -> Vec<bool> {
    let mut seen = vec![false; member.len()];
    let mut keep = vec![false; member.len()];
    if min_size <= 1 {
        return member.to_vec();
    }
    let mut queue = VecDeque::new();
    let mut component = Vec::new();
    for start in 0..member.len() {
        if seen[start] || !member[start] {
            continue;
        }
        component.clear();
        queue.clear();
        seen[start] = true;
        queue.push_back(start);
        while let Some(index) = queue.pop_front() {
            component.push(index);
            let x = (index as i32) % size_x;
            let z = (index as i32) / size_x;
            let neighbors = [(x - 1, z), (x + 1, z), (x, z - 1), (x, z + 1)];
            for (nx, nz) in neighbors {
                if nx < 0 || nz < 0 || nx >= size_x || nz >= size_z {
                    continue;
                }
                let next = index_of(nx, nz, size_x);
                if !seen[next] && member[next] {
                    seen[next] = true;
                    queue.push_back(next);
                }
            }
        }
        if component.len() >= min_size as usize {
            for index in &component {
                keep[*index] = true;
            }
        }
    }
    keep
}

fn index_of(x: i32, z: i32, size_x: i32) -> usize {
    (z as usize) * (size_x as usize) + (x as usize)
}

fn elevation_and_fertility(
    map_seed: i32,
    size_x: i32,
    size_z: i32,
    hill_factor: f32,
) -> (Vec<f32>, Vec<f32>) {
    let mut rand = Rand::new(hash_combine_int(map_seed, ELEVATION_SEED_PART));
    let freq = rand.range_f32(0.015, 0.0225) as f64;
    let elev_seed = rand.range_int(0, i32::MAX);
    let detail_freq = rand.range_f32(0.03, 0.06);
    let detail_strength = rand.range_f32(5.0, 10.0);
    let detail_octaves = rand.range_inclusive(4, 5);
    let detail_seed = rand.int();
    let pre_stretch = rand.range_f32(1.0, 1.15) as f64;
    let rot1 = rand.range_f32(0.0, 180.0) as f64;
    let warp_freq = rand.range_f32(0.01, 0.02);
    let warp_strength = rand.range_f32(0.0, 15.0);
    let warp_octaves = rand.range_inclusive(3, 4);
    let warp_seed = rand.int();
    let post_stretch = rand.range_f32(1.0, 1.15) as f64;
    let rot2 = rand.range_f32(0.0, 180.0) as f64;
    let fertility_seed = rand.range_int(0, i32::MAX);

    let elevation_noise = elevation_module(
        freq,
        elev_seed,
        detail_freq,
        detail_strength,
        detail_octaves,
        detail_seed,
        pre_stretch,
        rot1,
        warp_freq,
        warp_strength,
        warp_octaves,
        warp_seed,
        post_stretch,
        rot2,
        hill_factor as f64,
    );
    let fertility_noise = Node::ScaleBias {
        scale: 0.5,
        bias: 0.5,
        inner: Box::new(Node::Perlin(Perlin::new(
            0.021f32 as f64,
            2.0,
            0.5,
            6,
            fertility_seed,
            Quality::High,
        ))),
    };

    let cells = (size_x as usize) * (size_z as usize);
    let mut elevation = Vec::with_capacity(cells);
    let mut fertility = Vec::with_capacity(cells);
    for z in 0..size_z {
        for x in 0..size_x {
            elevation.push(elevation_noise.get(x as f64, 0.0, z as f64) as f32);
            fertility.push(fertility_noise.get(x as f64, 0.0, z as f64) as f32);
        }
    }
    (elevation, fertility)
}

fn elevation_module(
    freq: f64,
    elev_seed: i32,
    detail_freq: f32,
    detail_strength: f32,
    detail_octaves: i32,
    detail_seed: i32,
    pre_stretch: f64,
    rot1: f64,
    warp_freq: f32,
    warp_strength: f32,
    warp_octaves: i32,
    warp_seed: i32,
    post_stretch: f64,
    rot2: f64,
    hill_factor: f64,
) -> Node {
    let base = Node::Perlin(Perlin::new(freq, 2.0, 0.5, 3, elev_seed, Quality::High));
    let detailed = displace(
        base,
        detail_freq,
        detail_strength,
        detail_octaves,
        detail_seed,
    );
    let stretched = Node::Scale {
        x: pre_stretch,
        y: 1.0,
        z: 1.0,
        inner: Box::new(detailed),
    };
    let rotated = Node::Rotate {
        matrix: rotate_y(rot1),
        inner: Box::new(stretched),
    };
    let warped = displace(rotated, warp_freq, warp_strength, warp_octaves, warp_seed);
    let stretched_again = Node::Scale {
        x: post_stretch,
        y: 1.0,
        z: 1.0,
        inner: Box::new(warped),
    };
    let rotated_again = Node::Rotate {
        matrix: rotate_y(rot2),
        inner: Box::new(stretched_again),
    };
    let biased = Node::ScaleBias {
        scale: 0.5,
        bias: 0.5,
        inner: Box::new(rotated_again),
    };
    Node::MulConst {
        value: hill_factor,
        inner: Box::new(biased),
    }
}

fn displace(inner: Node, frequency: f32, strength: f32, octaves: i32, seed: i32) -> Node {
    let frequency = frequency as f64;
    let strength = strength as f64;
    let x = Node::MulConst {
        value: strength,
        inner: Box::new(Node::Perlin(Perlin::new(
            frequency,
            2.0,
            0.5,
            octaves,
            seed,
            Quality::Medium,
        ))),
    };
    let z = Node::MulConst {
        value: strength,
        inner: Box::new(Node::Perlin(Perlin::new(
            frequency,
            2.0,
            0.5,
            octaves,
            seed.wrapping_add(1),
            Quality::Medium,
        ))),
    };
    Node::Displace {
        inner: Box::new(inner),
        x: Box::new(x),
        y: Box::new(Node::Const(0.0)),
        z: Box::new(z),
    }
}

fn rotate_y(degrees: f64) -> [f64; 9] {
    let x = 0.0;
    let y = degrees;
    let z = 0.0;
    let cos_x = (x * std::f64::consts::PI / 180.0).cos();
    let cos_y = (y * std::f64::consts::PI / 180.0).cos();
    let cos_z = (z * std::f64::consts::PI / 180.0).cos();
    let sin_x = (x * std::f64::consts::PI / 180.0).sin();
    let sin_y = (y * std::f64::consts::PI / 180.0).sin();
    let sin_z = (z * std::f64::consts::PI / 180.0).sin();
    [
        sin_y * sin_x * sin_z + cos_y * cos_z,
        cos_x * sin_z,
        sin_y * cos_z - cos_y * sin_x * sin_z,
        sin_y * sin_x * cos_z - cos_y * sin_z,
        cos_x * cos_z,
        -cos_y * sin_x * cos_z - sin_y * sin_z,
        -sin_y * cos_x,
        sin_x,
        cos_y * cos_x,
    ]
}

enum Node {
    Perlin(Perlin),
    Scale {
        x: f64,
        y: f64,
        z: f64,
        inner: Box<Node>,
    },
    ScaleBias {
        scale: f64,
        bias: f64,
        inner: Box<Node>,
    },
    Rotate {
        matrix: [f64; 9],
        inner: Box<Node>,
    },
    Displace {
        inner: Box<Node>,
        x: Box<Node>,
        y: Box<Node>,
        z: Box<Node>,
    },
    MulConst {
        value: f64,
        inner: Box<Node>,
    },
    Const(f64),
}

impl Node {
    fn get(&self, x: f64, y: f64, z: f64) -> f64 {
        match self {
            Node::Perlin(perlin) => perlin.get_value(x, y, z),
            Node::Scale {
                x: sx,
                y: sy,
                z: sz,
                inner,
            } => inner.get(x * sx, y * sy, z * sz),
            Node::ScaleBias { scale, bias, inner } => inner.get(x, y, z) * scale + bias,
            Node::Rotate { matrix, inner } => {
                let xr = matrix[0] * x + matrix[1] * y + matrix[2] * z;
                let yr = matrix[3] * x + matrix[4] * y + matrix[5] * z;
                let zr = matrix[6] * x + matrix[7] * y + matrix[8] * z;
                inner.get(xr, yr, zr)
            }
            Node::Displace {
                inner,
                x: dx,
                y: dy,
                z: dz,
            } => inner.get(
                x + dx.get(x, y, z),
                y + dy.get(x, y, z),
                z + dz.get(x, y, z),
            ),
            Node::MulConst { value, inner } => inner.get(x, y, z) * value,
            Node::Const(value) => *value,
        }
    }
}

struct Rand {
    seed: u32,
    iterations: u32,
}

impl Rand {
    fn new(seed: i32) -> Self {
        Self {
            seed: seed as u32,
            iterations: 0,
        }
    }

    fn int(&mut self) -> i32 {
        let value = murmur(self.seed, self.iterations);
        self.iterations = self.iterations.wrapping_add(1);
        value
    }

    fn value(&mut self) -> f32 {
        let hashed = self.int() as f64;
        ((hashed - -2_147_483_648.0) / 4_294_967_295.0) as f32
    }

    fn range_int(&mut self, min: i32, max_exclusive: i32) -> i32 {
        if max_exclusive <= min {
            return min;
        }
        let span = max_exclusive.wrapping_sub(min);
        let rem = self.int().wrapping_rem(span);
        let abs = if rem == i32::MIN { i32::MIN } else { rem.abs() };
        min.wrapping_add(abs)
    }

    fn range_inclusive(&mut self, min: i32, max: i32) -> i32 {
        if max <= min {
            return min;
        }
        self.range_int(min, max.wrapping_add(1))
    }

    fn range_f32(&mut self, min: f32, max: f32) -> f32 {
        if max <= min {
            return min;
        }
        self.value() * (max - min) + min
    }
}

fn murmur(seed: u32, input: u32) -> i32 {
    let mut num = input.wrapping_mul(3_432_918_353);
    num = num.rotate_left(15);
    num = num.wrapping_mul(461_845_907);
    let mut mixed = seed ^ num;
    mixed = mixed.rotate_left(13);
    mixed = mixed.wrapping_mul(5).wrapping_add(3_864_292_196);
    mixed ^= 0xA8F3_B65A;
    mixed ^= mixed >> 16;
    mixed = mixed.wrapping_mul(2_246_822_507);
    mixed ^= mixed >> 13;
    mixed = mixed.wrapping_mul(3_266_489_909);
    (mixed ^ (mixed >> 16)) as i32
}

fn current_surfaces() -> HashMap<u16, Surface> {
    let mut map = HashMap::new();
    let named = [
        ("Sand", Surface::Sand),
        ("SoftSand", Surface::SoftSand),
        ("Gravel", Surface::Gravel),
        ("Soil", Surface::Soil),
        ("SoilRich", Surface::RichSoil),
        ("MossyTerrain", Surface::Mossy),
        ("Mud", Surface::Mud),
        ("MarshyTerrain", Surface::Marshy),
    ];
    for (name, surface) in named {
        map.insert(short_hash(name), surface);
    }
    let rocks = [
        "Sandstone",
        "Granite",
        "Limestone",
        "Slate",
        "Marble",
        "Vacstone",
        "Obsidian",
    ];
    for rock in rocks {
        for suffix in ["_Rough", "_RoughHewn", "_Smooth"] {
            let mut name = String::from(rock);
            name.push_str(suffix);
            map.insert(short_hash(&name), Surface::Rock);
        }
    }
    map
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sand_short_hash_matches_a_real_save_grid() {
        assert_eq!(short_hash("Sand"), 21158);
        assert_eq!(short_hash("Soil"), 34465);
        assert_eq!(short_hash("SoilRich"), 32883);
        assert_eq!(short_hash("Gravel"), 65097);
        assert_eq!(short_hash("SoftSand"), 1433);
        assert_eq!(short_hash("Sandstone_Rough"), 10040);
    }

    #[test]
    fn desert_biome_hash_matches_the_world_grid() {
        assert_eq!(short_hash("Desert"), 11658);
        assert_eq!(biome_from_hash(11658), Some("Desert"));
    }

    #[test]
    fn map_seed_for_the_sample_colony_is_stable() {
        let world = stable_string_hash("2026-08-31");
        let map = hash_combine_int(world, tile_hash(26607));
        assert_eq!(world, -1_513_301_233);
        assert_eq!(map, 1_582_201_552);
    }

    #[test]
    fn elevation_roll_consumes_rand_in_genstep_order() {
        let map = hash_combine_int(stable_string_hash("2026-08-31"), tile_hash(26607));
        let mut rand = Rand::new(hash_combine_int(map, ELEVATION_SEED_PART));
        let freq = rand.range_f32(0.015, 0.0225);
        assert_eq!(freq.to_bits(), 0x3C9C_6FA8);
    }
}
