/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

mod compressed;
mod options;
mod random_table;
mod reporter;
mod save;
mod terrain;
mod world;

use options::Options;

fn main() {
    std::process::exit(run());
}

fn run() -> i32 {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let options = match Options::parse(&args) {
        Ok(options) => options,
        Err(error) => {
            eprintln!("poluxgrove-stats: {error}");
            Options::print_usage();
            return 2;
        }
    };

    if options.help || options.files.is_empty() {
        Options::print_usage();
        return if options.help { 0 } else { 2 };
    }

    let mut saves = Vec::new();
    let mut failed = false;
    for file in &options.files {
        match save::load(file, options.radius) {
            Ok(stats) => saves.push(stats),
            Err(error) => {
                eprintln!("poluxgrove-stats: {file}: {error}");
                failed = true;
            }
        }
    }

    if saves.is_empty() {
        return 1;
    }

    if options.json {
        reporter::write_json(&saves, &options);
    } else {
        reporter::write_text(&saves, &options);
    }

    if failed {
        1
    } else {
        0
    }
}
