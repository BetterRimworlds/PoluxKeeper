#!/usr/bin/env bash
# Build the poluxgrove-stats CLI.
#
#   ./build.sh                 build and publish into Tools/PoluxGroveStats/bin/publish
#   ./build.sh /some/outdir    publish elsewhere
#
# Output binary: <outdir>/poluxgrove-stats
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$root"

out="${1:-bin/publish}"

dotnet publish PoluxGroveStats.csproj \
    --configuration Release \
    --nologo \
    --output "$out"

echo "Built $(cd "$out" && pwd)/poluxgrove-stats"
