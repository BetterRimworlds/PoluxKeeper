/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

use std::io::Read;

use base64::Engine;
use flate2::read::DeflateDecoder;

/// RimWorld writes every grid in a save as a base64 string wrapping a raw
/// DEFLATE stream. A few grids (pollution, roofs, terrain) are bit-packed bool
/// arrays; others are little-endian ushort arrays. These helpers decode both.
pub fn inflate(base64: &str) -> Result<Vec<u8>, String> {
    let stripped: String = base64.chars().filter(|c| !c.is_whitespace()).collect();
    let raw = base64::engine::general_purpose::STANDARD
        .decode(stripped.as_bytes())
        .map_err(|e| format!("invalid base64: {e}"))?;

    let mut output = Vec::new();
    DeflateDecoder::new(raw.as_slice())
        .read_to_end(&mut output)
        .map_err(|e| format!("could not inflate grid: {e}"))?;
    Ok(output)
}

/// A BoolGrid: one bit per cell, LSB-first inside each byte, indexed
/// z * size_x + x (the game's CellIndicesUtility.CellToIndex).
pub struct BitGrid {
    bits: Vec<u8>,
    pub size_x: i32,
    pub size_z: i32,
}

impl BitGrid {
    pub fn new(bits: Vec<u8>, size_x: i32, size_z: i32) -> Self {
        Self {
            bits,
            size_x,
            size_z,
        }
    }

    pub fn cell_count(&self) -> usize {
        (self.size_x as usize) * (self.size_z as usize)
    }

    pub fn is_set(&self, x: i32, z: i32) -> bool {
        let index = (z as usize) * (self.size_x as usize) + (x as usize);
        match self.bits.get(index >> 3) {
            Some(byte) => (byte & (1 << (index & 7))) != 0,
            None => false,
        }
    }

    pub fn count_set(&self) -> i32 {
        self.bits.iter().map(|b| b.count_ones()).sum::<u32>() as i32
    }
}

/// A ushort grid addressed by flat index.
pub struct UShortGrid {
    values: Vec<u16>,
}

impl UShortGrid {
    pub fn new(raw: &[u8]) -> Self {
        let values = raw
            .chunks_exact(2)
            .map(|pair| u16::from_le_bytes([pair[0], pair[1]]))
            .collect();
        Self { values }
    }

    pub fn len(&self) -> usize {
        self.values.len()
    }

    pub fn get(&self, index: usize) -> u16 {
        self.values[index]
    }

    pub fn copy(&self) -> Vec<u16> {
        self.values.clone()
    }
}
