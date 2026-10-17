#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PACK_ROOT="${ModOutputRoot:-/rimworld/1.6/Mods/PoluxKeeper}"
VERSION="${MOD_VERSION:-1.0.0}"
OUTPUT="$(realpath -m "${1:-$ROOT_DIR/PoluxKeeper-$VERSION.zip}")"

if [[ ! -f "$PACK_ROOT/1.6/Assemblies/PoluxKeeper.dll" ]]; then
    echo "Build the local 1.6 pack first: PoluxKeeper.dll is missing" >&2
    exit 1
fi

mkdir -p "$(dirname "$OUTPUT")"
PACK_PARENT="$(dirname "$PACK_ROOT")"
PACK_NAME="$(basename "$PACK_ROOT")"
(cd "$PACK_PARENT" && zip -qr "$OUTPUT" "$PACK_NAME")
echo "Created $OUTPUT"
