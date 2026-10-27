/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

use crate::random_table;

/// RimWorld 1.6 builds the planet in PlanetLayer.InitializeLayer: an icosahedron
/// subdivided `subdivisions + 1` times (the last pass emits hexes and pentagons).
/// Tile order is the order those faces are accepted, which is what the save's
/// tile-pollution grid is indexed by. Neighbors share an edge of that mesh.
pub struct PlanetTiles {
    pub centers: Vec<Vec3>,
    pub radius: f32,
    neighbor_offsets: Vec<usize>,
    neighbor_values: Vec<usize>,
}

impl PlanetTiles {
    pub fn count(&self) -> usize {
        self.centers.len()
    }

    pub fn copy_neighbors(&self, tile: usize, into: &mut Vec<usize>) {
        into.clear();
        if tile >= self.count() {
            return;
        }
        let start = self.neighbor_offsets[tile];
        let end = self.neighbor_offsets[tile + 1];
        into.extend_from_slice(&self.neighbor_values[start..end]);
    }

    pub fn build(
        subdivisions: i32,
        radius: f32,
        view_center: Vec3,
        view_angle: f32,
    ) -> Result<Self, String> {
        let subdivisions = subdivisions.max(0);
        let radius = if radius <= 0.0 { 100.0 } else { radius };

        let mut verts = Vec::with_capacity(4096);
        let mut tris = Vec::with_capacity(4096);
        generate_icosahedron(&mut verts, &mut tris, radius, view_center, view_angle);

        let mut generated_verts = Vec::with_capacity(1 << 16);
        let mut generated_offsets = Vec::with_capacity(1 << 16);
        let mut vert_to_tile_offsets = Vec::new();
        let mut vert_to_tile_values = Vec::new();
        let mut tile_to_vert_offsets = Vec::new();
        let mut tile_to_vert_values = Vec::new();

        for pass in 0..=subdivisions {
            subdivide(
                &mut verts,
                &mut tris,
                pass == subdivisions,
                radius,
                view_center,
                view_angle,
                &mut generated_verts,
                &mut generated_offsets,
                &mut vert_to_tile_offsets,
                &mut vert_to_tile_values,
                &mut tile_to_vert_offsets,
                &mut tile_to_vert_values,
            );
        }

        let mut centers = vec![Vec3::default(); generated_offsets.len()];
        for (tile, &start) in generated_offsets.iter().enumerate() {
            let end = if tile + 1 < generated_offsets.len() {
                generated_offsets[tile + 1]
            } else {
                generated_verts.len()
            };
            let mut sum = Vec3::default();
            let mut n = 0;
            for &vert in &generated_verts[start..end] {
                sum += vert;
                n += 1;
            }
            centers[tile] = if n > 0 {
                sum / n as f32
            } else {
                Vec3::default()
            };
        }

        let (neighbor_offsets, neighbor_values) = build_neighbors(
            &tile_to_vert_offsets,
            &tile_to_vert_values,
            &vert_to_tile_offsets,
            &vert_to_tile_values,
        );

        Ok(Self {
            centers,
            radius,
            neighbor_offsets,
            neighbor_values,
        })
    }
}

fn generate_icosahedron(
    verts: &mut Vec<Vec3>,
    tris: &mut Vec<Tri>,
    radius: f32,
    view_center: Vec3,
    view_angle: f32,
) {
    let phi = (1.0 + 5.0_f32.sqrt()) / 2.0;
    verts.push(Vec3::new(-1.0, phi, 0.0).normalized() * radius);
    verts.push(Vec3::new(1.0, phi, 0.0).normalized() * radius);
    verts.push(Vec3::new(-1.0, -phi, 0.0).normalized() * radius);
    verts.push(Vec3::new(1.0, -phi, 0.0).normalized() * radius);
    verts.push(Vec3::new(0.0, -1.0, phi).normalized() * radius);
    verts.push(Vec3::new(0.0, 1.0, phi).normalized() * radius);
    verts.push(Vec3::new(0.0, -1.0, -phi).normalized() * radius);
    verts.push(Vec3::new(0.0, 1.0, -phi).normalized() * radius);
    verts.push(Vec3::new(phi, 0.0, -1.0).normalized() * radius);
    verts.push(Vec3::new(phi, 0.0, 1.0).normalized() * radius);
    verts.push(Vec3::new(-phi, 0.0, -1.0).normalized() * radius);
    verts.push(Vec3::new(-phi, 0.0, 1.0).normalized() * radius);

    let faces = [
        Tri::new(0, 11, 5),
        Tri::new(0, 5, 1),
        Tri::new(0, 1, 7),
        Tri::new(0, 7, 10),
        Tri::new(0, 10, 11),
        Tri::new(1, 5, 9),
        Tri::new(5, 11, 4),
        Tri::new(11, 10, 2),
        Tri::new(10, 7, 6),
        Tri::new(7, 1, 8),
        Tri::new(3, 9, 4),
        Tri::new(3, 4, 2),
        Tri::new(3, 2, 6),
        Tri::new(3, 6, 8),
        Tri::new(3, 8, 9),
        Tri::new(4, 9, 5),
        Tri::new(2, 4, 11),
        Tri::new(6, 2, 10),
        Tri::new(8, 6, 7),
        Tri::new(9, 8, 1),
    ];
    let face_angle = view_angle + 18.0;
    for face in faces {
        if visible(verts[face.v1], radius, view_center, face_angle)
            || visible(verts[face.v2], radius, view_center, face_angle)
            || visible(verts[face.v3], radius, view_center, face_angle)
        {
            tris.push(face);
        }
    }
    remove_unused_vertices(verts, tris);
}

#[allow(clippy::too_many_arguments)]
fn subdivide(
    verts: &mut Vec<Vec3>,
    tris: &mut Vec<Tri>,
    last_pass: bool,
    radius: f32,
    view_center: Vec3,
    view_angle: f32,
    generated_verts: &mut Vec<Vec3>,
    generated_offsets: &mut Vec<usize>,
    vert_to_tile_offsets: &mut Vec<usize>,
    vert_to_tile_values: &mut Vec<i32>,
    tile_to_vert_offsets: &mut Vec<usize>,
    tile_to_vert_values: &mut Vec<usize>,
) {
    let (vert_to_tris_offsets, vert_to_tris_values) = generate_vert_to_tris(verts, tris);
    let old_count = verts.len();
    for tri in tris.iter() {
        let average = (verts[tri.v1] + verts[tri.v2] + verts[tri.v3]) / 3.0;
        verts.push(average.normalized() * radius);
    }

    let mut generated_tris = Vec::with_capacity(if last_pass { 0 } else { tris.len() * 3 });
    if last_pass {
        vert_to_tile_offsets.clear();
        vert_to_tile_values.clear();
        tile_to_vert_offsets.clear();
        tile_to_vert_values.clear();
        for j in 0..verts.len() {
            vert_to_tile_offsets.push(vert_to_tile_values.len());
            if j >= old_count {
                for _ in 0..6 {
                    vert_to_tile_values.push(-1);
                }
            }
        }
    }

    let mut adjacent = Vec::with_capacity(8);
    let mut tile_corners = Vec::with_capacity(6);
    for vert in 0..old_count {
        get_packed_usize(
            &vert_to_tris_offsets,
            &vert_to_tris_values,
            vert,
            &mut adjacent,
        );
        let degree = adjacent.len();
        if !last_pass {
            for m in 0..degree {
                let tri_index = adjacent[m];
                let centroid = old_count + tri_index;
                let next_vertex = tris[tri_index].next_from(vert);
                let mut other_tri: Option<usize> = None;
                for n in 0..degree {
                    if m == n {
                        continue;
                    }
                    let candidate = tris[adjacent[n]];
                    if candidate.v1 == next_vertex
                        || candidate.v2 == next_vertex
                        || candidate.v3 == next_vertex
                    {
                        other_tri = Some(adjacent[n]);
                        break;
                    }
                }
                if let Some(other_tri) = other_tri {
                    generated_tris.push(Tri::new(vert, old_count + other_tri, centroid));
                }
            }
        } else if degree == 5 || degree == 6 {
            let mut walk = 0;
            let mut current_vertex = tris[adjacent[walk]].next_from(vert);
            tile_corners.clear();
            for _ in 0..degree {
                tile_corners.push(old_count + adjacent[walk]);
                let next_tri = next_adjacent(tris, &adjacent, walk, current_vertex);
                current_vertex = tris[adjacent[next_tri]].next_from(vert);
                walk = next_tri;
            }
            accept_tile(
                verts,
                &tile_corners,
                radius,
                view_center,
                view_angle,
                generated_verts,
                generated_offsets,
                vert_to_tile_offsets,
                vert_to_tile_values,
                tile_to_vert_offsets,
                tile_to_vert_values,
            );
        }
    }

    tris.clear();
    tris.extend(generated_tris);
}

fn next_adjacent(tris: &[Tri], adjacent: &[usize], current: usize, current_vertex: usize) -> usize {
    for i in 0..adjacent.len() {
        if i == current {
            continue;
        }
        let tri = tris[adjacent[i]];
        if tri.v1 == current_vertex || tri.v2 == current_vertex || tri.v3 == current_vertex {
            return i;
        }
    }
    current
}

#[allow(clippy::too_many_arguments)]
fn accept_tile(
    verts: &[Vec3],
    corners: &[usize],
    radius: f32,
    view_center: Vec3,
    view_angle: f32,
    generated_verts: &mut Vec<Vec3>,
    generated_offsets: &mut Vec<usize>,
    vert_to_tile_offsets: &[usize],
    vert_to_tile_values: &mut [i32],
    tile_to_vert_offsets: &mut Vec<usize>,
    tile_to_vert_values: &mut Vec<usize>,
) {
    if corners.len() != 5 && corners.len() != 6 {
        return;
    }

    let mut sum = Vec3::default();
    for &corner in corners {
        sum += verts[corner];
    }
    if !visible_for_worldgen(sum / corners.len() as f32, radius, view_center, view_angle) {
        return;
    }

    let tile_id = generated_offsets.len() as i32;
    generated_offsets.push(generated_verts.len());
    for &corner in corners {
        generated_verts.push(verts[corner]);
        let start = vert_to_tile_offsets[corner];
        let slot = vert_to_tile_values[start..]
            .iter()
            .position(|&value| value == -1)
            .map(|offset| start + offset)
            .expect("tile slot");
        vert_to_tile_values[slot] = tile_id;
    }
    tile_to_vert_offsets.push(tile_to_vert_values.len());
    tile_to_vert_values.extend_from_slice(corners);
}

fn build_neighbors(
    tile_to_vert_offsets: &[usize],
    tile_to_vert_values: &[usize],
    vert_to_tile_offsets: &[usize],
    vert_to_tile_values: &[i32],
) -> (Vec<usize>, Vec<usize>) {
    let tiles = tile_to_vert_offsets.len();
    let mut offsets = vec![0usize; tiles + 1];
    let mut values = Vec::with_capacity(tiles * 6);
    let mut edge_verts = Vec::with_capacity(6);
    let mut tiles_here = Vec::with_capacity(6);
    let mut tiles_next = Vec::with_capacity(6);
    let mut add = Vec::with_capacity(6);
    for (tile, offset) in offsets.iter_mut().take(tiles).enumerate() {
        *offset = values.len();
        get_packed_usize(
            tile_to_vert_offsets,
            tile_to_vert_values,
            tile,
            &mut edge_verts,
        );
        add.clear();
        for j in 0..edge_verts.len() {
            get_packed_i32(
                vert_to_tile_offsets,
                vert_to_tile_values,
                edge_verts[j],
                &mut tiles_here,
            );
            get_packed_i32(
                vert_to_tile_offsets,
                vert_to_tile_values,
                edge_verts[(j + 1) % edge_verts.len()],
                &mut tiles_next,
            );
            for &other in &tiles_here {
                if other != -1 && other as usize != tile && tiles_next.contains(&other) {
                    add.push(other as usize);
                }
            }
        }
        values.extend_from_slice(&add);
    }
    offsets[tiles] = values.len();
    (offsets, values)
}

fn generate_vert_to_tris(verts: &[Vec3], tris: &[Tri]) -> (Vec<usize>, Vec<usize>) {
    let mut counts = vec![0usize; verts.len()];
    for tri in tris {
        counts[tri.v1] += 1;
        counts[tri.v2] += 1;
        counts[tri.v3] += 1;
    }
    let mut offsets = vec![0usize; verts.len()];
    let mut cursor = 0;
    for i in 0..verts.len() {
        offsets[i] = cursor;
        cursor += counts[i];
        counts[i] = 0;
    }
    let mut values = vec![0usize; cursor];
    for (i, tri) in tris.iter().enumerate() {
        values[offsets[tri.v1] + counts[tri.v1]] = i;
        counts[tri.v1] += 1;
        values[offsets[tri.v2] + counts[tri.v2]] = i;
        counts[tri.v2] += 1;
        values[offsets[tri.v3] + counts[tri.v3]] = i;
        counts[tri.v3] += 1;
    }
    (offsets, values)
}

fn get_packed_usize(offsets: &[usize], values: &[usize], index: usize, into: &mut Vec<usize>) {
    into.clear();
    if index >= offsets.len() {
        return;
    }
    let start = offsets[index];
    let end = if index + 1 < offsets.len() {
        offsets[index + 1]
    } else {
        values.len()
    };
    into.extend_from_slice(&values[start..end]);
}

fn get_packed_i32(offsets: &[usize], values: &[i32], index: usize, into: &mut Vec<i32>) {
    into.clear();
    if index >= offsets.len() {
        return;
    }
    let start = offsets[index];
    let end = if index + 1 < offsets.len() {
        offsets[index + 1]
    } else {
        values.len()
    };
    into.extend_from_slice(&values[start..end]);
}

fn remove_unused_vertices(verts: &mut Vec<Vec3>, tris: &mut [Tri]) {
    let mut used = vec![false; verts.len()];
    for tri in tris.iter() {
        used[tri.v1] = true;
        used[tri.v2] = true;
        used[tri.v3] = true;
    }
    let mut shift = vec![0usize; verts.len()];
    let mut dropped = 0;
    for i in 0..verts.len() {
        if !used[i] {
            dropped += 1;
        }
        shift[i] = dropped;
    }
    if dropped == 0 {
        return;
    }
    for tri in tris.iter_mut() {
        *tri = Tri::new(
            tri.v1 - shift[tri.v1],
            tri.v2 - shift[tri.v2],
            tri.v3 - shift[tri.v3],
        );
    }
    let mut kept = Vec::with_capacity(verts.len() - dropped);
    for (i, vert) in verts.iter().enumerate() {
        if used[i] {
            kept.push(*vert);
        }
    }
    *verts = kept;
}

fn visible(point: Vec3, radius: f32, view_center: Vec3, view_angle: f32) -> bool {
    if view_angle >= 180.0 {
        return true;
    }
    Vec3::angle(view_center * radius, point) <= view_angle
}

fn visible_for_worldgen(point: Vec3, radius: f32, view_center: Vec3, view_angle: f32) -> bool {
    if view_angle >= 180.0 {
        return true;
    }
    Vec3::angle(view_center * radius, point) - 1.0e-5 <= view_angle
}

/// The pollution paint applied when the planet is generated. Returned as the
/// same 0..65535 quantization the save uses, or an error when the regenerated
/// planet does not agree with the pollution already in the save.
pub fn worldgen_pollution(
    planet: &PlanetTiles,
    world_pollution: f32,
    seed: &str,
    current: &[u16],
) -> Result<Vec<u16>, String> {
    if planet.count() != current.len() {
        return Err("planet mesh tile count does not match the save".to_string());
    }

    let mut raw = vec![0.0f32; planet.count()];
    if world_pollution > 0.0 {
        let perlin = Perlin::new(0.1, 2.0, 0.5, 6, mono_string_hash(seed), Quality::Medium);
        let mut noise = vec![0.0f32; planet.count()];
        let mut order: Vec<usize> = (0..planet.count()).collect();
        for (i, center) in planet.centers.iter().enumerate() {
            noise[i] = perlin.get_value(center.x as f64, center.y as f64, center.z as f64) as f32;
        }
        order.sort_by(|&a, &b| {
            noise[b]
                .partial_cmp(&noise[a])
                .unwrap_or(std::cmp::Ordering::Equal)
                .then_with(|| a.cmp(&b))
        });
        let mut painted = round_to_int(planet.count() as f32 * world_pollution);
        if painted > planet.count() as i32 {
            painted = planet.count() as i32;
        }
        if painted < 0 {
            painted = 0;
        }
        for &tile in order.iter().take(painted as usize) {
            let mut value = 0.25 + (1.0 - 0.25) * noise[tile];
            value = value.clamp(0.0, 1.0);
            raw[tile] = value;
        }
    }

    let mut quantized = vec![0u16; planet.count()];
    let mut high = 0;
    let mut still_high = 0;
    for i in 0..planet.count() {
        quantized[i] = quantize(raw[i]);
        if raw[i] < 0.5 {
            continue;
        }
        high += 1;
        if current[i] as f32 / 65535.0 >= 0.2 {
            still_high += 1;
        }
    }

    // A tile painted at 50% or more stays visibly polluted unless something
    // is wrong with the seed, the mesh, or the noise. Decay and toxic rain
    // nibble at it; they do not wipe the whole set.
    if world_pollution > 0.0 && high >= 20 && (still_high as f64) < high as f64 * 0.8 {
        return Err("regenerated world-generation pollution does not match the save".to_string());
    }
    Ok(quantized)
}

pub fn quantize(pollution: f32) -> u16 {
    let rounded = round_to_int(pollution * 65535.0);
    if rounded < 0 {
        return 0;
    }
    if rounded > 65535 {
        return 65535;
    }
    rounded as u16
}

pub fn round_to_int(value: f32) -> i32 {
    (value as f64).round_ties_even() as i32
}

/// Unity Mono's String.GetHashCode. WorldGenStep_Pollution seeds Perlin with it.
pub fn mono_string_hash(value: &str) -> i32 {
    if value.is_empty() {
        return 5381i32.wrapping_add(5381i32.wrapping_mul(1566083941));
    }

    let units: Vec<u16> = value.encode_utf16().collect();
    let mut hash1 = 5381i32;
    let mut hash2 = 5381i32;
    let mut i = 0;
    while i < units.len() {
        hash1 = hash1.wrapping_shl(5).wrapping_add(hash1) ^ units[i] as i32;
        if i + 1 >= units.len() {
            break;
        }
        hash2 = hash2.wrapping_shl(5).wrapping_add(hash2) ^ units[i + 1] as i32;
        i += 2;
    }
    hash1.wrapping_add(hash2.wrapping_mul(1566083941))
}

#[derive(Clone, Copy, PartialEq, Eq)]
#[allow(dead_code)]
pub enum Quality {
    Low,
    Medium,
    High,
}

/// Verse.Noise.Perlin, the libnoise gradient noise RimWorld uses for world
/// pollution. Only the evaluation path is kept.
pub struct Perlin {
    frequency: f64,
    lacunarity: f64,
    persistence: f64,
    octave_count: i32,
    seed: i32,
    quality: Quality,
}

impl Perlin {
    pub fn new(
        frequency: f64,
        lacunarity: f64,
        persistence: f64,
        octaves: i32,
        seed: i32,
        quality: Quality,
    ) -> Self {
        Self {
            frequency,
            lacunarity,
            persistence,
            octave_count: octaves,
            seed,
            quality,
        }
    }

    pub fn get_value(&self, mut x: f64, mut y: f64, mut z: f64) -> f64 {
        let mut sum = 0.0;
        let mut amplitude = 1.0;
        x *= self.frequency;
        y *= self.frequency;
        z *= self.frequency;
        for i in 0..self.octave_count {
            let octave_seed = self.seed.wrapping_add(i) as u32 as i64;
            sum += gradient_coherent_noise_3d(
                make_int32_range(x),
                make_int32_range(y),
                make_int32_range(z),
                octave_seed,
                self.quality,
            ) * amplitude;
            x *= self.lacunarity;
            y *= self.lacunarity;
            z *= self.lacunarity;
            amplitude *= self.persistence;
        }
        sum
    }
}

fn gradient_coherent_noise_3d(x: f64, y: f64, z: f64, seed: i64, quality: Quality) -> f64 {
    let x0 = if x > 0.0 { x as i32 } else { x as i32 - 1 };
    let y0 = if y > 0.0 { y as i32 } else { y as i32 - 1 };
    let z0 = if z > 0.0 { z as i32 } else { z as i32 - 1 };
    let x1 = x0 + 1;
    let y1 = y0 + 1;
    let z1 = z0 + 1;
    let (u, v, w) = match quality {
        Quality::High => (
            quintic(x - x0 as f64),
            quintic(y - y0 as f64),
            quintic(z - z0 as f64),
        ),
        Quality::Low => (x - x0 as f64, y - y0 as f64, z - z0 as f64),
        Quality::Medium => (
            cubic(x - x0 as f64),
            cubic(y - y0 as f64),
            cubic(z - z0 as f64),
        ),
    };

    let xy0 = lerp(
        lerp(
            gradient(x, y, z, x0, y0, z0, seed),
            gradient(x, y, z, x1, y0, z0, seed),
            u,
        ),
        lerp(
            gradient(x, y, z, x0, y1, z0, seed),
            gradient(x, y, z, x1, y1, z0, seed),
            u,
        ),
        v,
    );
    let xy1 = lerp(
        lerp(
            gradient(x, y, z, x0, y0, z1, seed),
            gradient(x, y, z, x1, y0, z1, seed),
            u,
        ),
        lerp(
            gradient(x, y, z, x0, y1, z1, seed),
            gradient(x, y, z, x1, y1, z1, seed),
            u,
        ),
        v,
    );
    lerp(xy0, xy1, w)
}

fn gradient(fx: f64, fy: f64, fz: f64, ix: i32, iy: i32, iz: i32, seed: i64) -> f64 {
    let prod = 1619i32
        .wrapping_mul(ix)
        .wrapping_add(31337i32.wrapping_mul(iy))
        .wrapping_add(6971i32.wrapping_mul(iz));
    let mut hash = (prod as i64 + 1013i64.wrapping_mul(seed)) & 0xFFFF_FFFF;
    hash ^= hash >> 8;
    hash &= 0xFF;
    let index = (hash << 2) as usize;
    let randoms = &random_table::VALUES;
    let dx = fx - ix as f64;
    let dy = fy - iy as f64;
    let dz = fz - iz as f64;
    (randoms[index] * dx + randoms[index + 1] * dy + randoms[index + 2] * dz) * 2.12
}

pub fn make_int32_range(value: f64) -> f64 {
    if value >= 1_073_741_824.0 {
        return 2.0 * ieee_remainder(value, 1_073_741_824.0) - 1_073_741_824.0;
    }
    if value <= -1_073_741_824.0 {
        return 2.0 * ieee_remainder(value, 1_073_741_824.0) + 1_073_741_824.0;
    }
    value
}

/// .NET Math.IEEERemainder.
fn ieee_remainder(x: f64, y: f64) -> f64 {
    x - y * (x / y).round_ties_even()
}

fn cubic(value: f64) -> f64 {
    value * value * (3.0 - 2.0 * value)
}

fn quintic(value: f64) -> f64 {
    let cube = value * value * value;
    let fourth = cube * value;
    let fifth = fourth * value;
    6.0 * fifth - 15.0 * fourth + 10.0 * cube
}

fn lerp(a: f64, b: f64, t: f64) -> f64 {
    (1.0 - t) * a + t * b
}

#[derive(Clone, Copy, Default, PartialEq)]
pub struct Vec3 {
    pub x: f32,
    pub y: f32,
    pub z: f32,
}

impl Vec3 {
    pub fn new(x: f32, y: f32, z: f32) -> Self {
        Self { x, y, z }
    }

    pub fn sqr(self) -> f32 {
        self.x * self.x + self.y * self.y + self.z * self.z
    }

    pub fn normalized(self) -> Self {
        let mag = self.sqr().sqrt();
        if mag > 1.0e-5 {
            Self::new(self.x / mag, self.y / mag, self.z / mag)
        } else {
            Self::default()
        }
    }

    pub fn angle(from: Vec3, to: Vec3) -> f32 {
        let denom = (from.sqr() * to.sqr()).sqrt();
        if denom < 1.0e-15 {
            return 0.0;
        }
        let mut cos = (from.x * to.x + from.y * to.y + from.z * to.z) / denom;
        cos = cos.clamp(-1.0, 1.0);
        cos.acos() * 57.29578
    }
}

impl std::ops::Add for Vec3 {
    type Output = Vec3;

    fn add(self, other: Vec3) -> Vec3 {
        Vec3::new(self.x + other.x, self.y + other.y, self.z + other.z)
    }
}

impl std::ops::AddAssign for Vec3 {
    fn add_assign(&mut self, other: Vec3) {
        self.x += other.x;
        self.y += other.y;
        self.z += other.z;
    }
}

impl std::ops::Mul<f32> for Vec3 {
    type Output = Vec3;

    fn mul(self, scale: f32) -> Vec3 {
        Vec3::new(self.x * scale, self.y * scale, self.z * scale)
    }
}

impl std::ops::Div<f32> for Vec3 {
    type Output = Vec3;

    fn div(self, scale: f32) -> Vec3 {
        Vec3::new(self.x / scale, self.y / scale, self.z / scale)
    }
}

#[derive(Clone, Copy)]
struct Tri {
    v1: usize,
    v2: usize,
    v3: usize,
}

impl Tri {
    fn new(v1: usize, v2: usize, v3: usize) -> Self {
        Self { v1, v2, v3 }
    }

    fn next_from(self, root: usize) -> usize {
        if self.v1 == root {
            return self.v2;
        }
        if self.v2 == root {
            return self.v3;
        }
        self.v1
    }
}
