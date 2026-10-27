/*
 * This file is part of poluxgrove-stats, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *
 * This file is licensed under the MIT License.
 */

pub struct Options {
    pub files: Vec<String>,
    pub json: bool,
    pub show_trees: bool,
    pub help: bool,
    pub no_color: bool,
    pub radius: f64,
    pub min_pollution: f64,
    pub only_map: Option<i32>,
}

impl Default for Options {
    fn default() -> Self {
        Self {
            files: Vec::new(),
            json: false,
            show_trees: false,
            help: false,
            no_color: false,
            radius: 7.9,
            min_pollution: 0.0,
            only_map: None,
        }
    }
}

impl Options {
    pub fn parse(args: &[String]) -> Result<Self, String> {
        let mut options = Self::default();
        let mut i = 0;
        while i < args.len() {
            let arg = &args[i];
            match arg.as_str() {
                "-h" | "--help" => options.help = true,
                "--json" => options.json = true,
                "--trees" => options.show_trees = true,
                "--no-color" => options.no_color = true,
                "--radius" => {
                    i += 1;
                    options.radius = value_arg(args, i, "--radius")?
                        .parse()
                        .map_err(|_| "invalid value for --radius".to_string())?;
                }
                "--min-pollution" => {
                    i += 1;
                    options.min_pollution = value_arg(args, i, "--min-pollution")?
                        .parse()
                        .map_err(|_| "invalid value for --min-pollution".to_string())?;
                }
                "--map" => {
                    i += 1;
                    options.only_map = Some(
                        value_arg(args, i, "--map")?
                            .parse()
                            .map_err(|_| "invalid value for --map".to_string())?,
                    );
                }
                _ => {
                    if arg.starts_with('-') {
                        return Err(format!("unknown option: {arg}"));
                    }
                    options.files.push(arg.clone());
                }
            }
            i += 1;
        }
        Ok(options)
    }

    pub fn print_usage() {
        println!("poluxgrove-stats - per-map polux grove and pollution stats from a RimWorld save");
        println!();
        println!("Usage: poluxgrove-stats <save.rws> [more.rws ...] [options]");
        println!();
        println!("Options:");
        println!(
            "  --trees                 list every polux tree (position, growth, cells cleaned)"
        );
        println!("  --map <n>               only report map number <n> (1-based)");
        println!("  --radius <cells>        polux pump reach radius (default 7.9)");
        println!("  --min-pollution <pct>   hide maps whose ground pollution is below <pct>%");
        println!("  --json                  emit JSON instead of a text report");
        println!("  --no-color              disable ANSI colour");
        println!("  -h, --help              show this help");
    }
}

fn value_arg<'a>(args: &'a [String], index: usize, option: &str) -> Result<&'a str, String> {
    args.get(index)
        .map(|value| value.as_str())
        .ok_or_else(|| format!("missing value for {option}"))
}
