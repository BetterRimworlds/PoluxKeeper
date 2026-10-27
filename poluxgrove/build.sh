#!/usr/bin/env bash
# Build the poluxgrove-stats CLI.
#
#   ./build.sh                 build into target/release
#   ./build.sh /some/outdir    build and copy the binary elsewhere
#
# Output binary: <outdir>/poluxgrove-stats
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$root"

out="${1:-}"

cargo build --release --manifest-path Cargo.toml

if [[ -n "$out" ]]; then
    mkdir -p "$out"
    cp target/release/poluxgrove-stats "$out/poluxgrove-stats"
    echo "Built $(cd "$out" && pwd)/poluxgrove-stats"
else
    echo "Built $(pwd)/target/release/poluxgrove-stats"
fi
