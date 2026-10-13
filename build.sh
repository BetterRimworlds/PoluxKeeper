#!/usr/bin/env bash
# Build the 1.6 assembly into the local game installs.
#
#   ./build.sh
#   RimWorldInstall=/path/to/RimWorld ./build.sh
#   ./build.sh /path/to/RimWorld
#
# A path argument compiles against that install and also copies the pack there.
# The default reference install is /rimworld/1.6-steam. The solution only defines
# Release. One build is installed into both local 1.6 game trees.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$root"

mod="$(basename "$root")"
if [[ ! -f "Source/${mod}.sln" ]]; then
    shopt -s nullglob
    solutions=(Source/*.sln)
    if [[ ${#solutions[@]} -eq 0 ]]; then
        echo "No solution file under Source/" >&2
        exit 1
    fi
    mod="$(basename "${solutions[0]}" .sln)"
fi

solution="Source/${mod}.sln"
install="${RimWorldInstall:-/rimworld/1.6-steam}"
extra_install=""

if [[ $# -gt 1 ]]; then
    echo "Usage: ./build.sh [RimWorldInstall]" >&2
    exit 1
fi

if [[ $# -eq 1 ]]; then
    install="$1"
    extra_install="$1"
fi

managed="${install}/RimWorldLinux_Data/Managed"
if [[ ! -f "${managed}/Assembly-CSharp.dll" ]]; then
    echo "RimWorld managed assemblies not found: ${managed}/Assembly-CSharp.dll" >&2
    exit 1
fi

primary="/rimworld/1.6"
if [[ ! -d "${primary}/Mods" ]]; then
    echo "Mods directory not found: ${primary}/Mods" >&2
    exit 1
fi

rm -rf "${primary}/Mods/${mod}"
dotnet restore "$solution"
dotnet build --no-restore "$solution" --configuration Release \
    -p:RimWorldInstall="$install" \
    -p:ModOutputRoot="${primary}/Mods/${mod}"

dll="${primary}/Mods/${mod}/1.6/Assemblies/${mod}.dll"
if [[ ! -f "$dll" ]]; then
    echo "Build finished without ${dll}" >&2
    exit 1
fi

# Mod content stays in the repository. The assembly stays in the game install.
rsync -a --exclude '1.6' --exclude '*.dll' "${mod}/" "${primary}/Mods/${mod}/"
if [[ -f README.md ]]; then
    cp README.md "${primary}/Mods/${mod}/README.md"
    if command -v unix2dos >/dev/null 2>&1; then
        unix2dos "${primary}/Mods/${mod}/README.md"
    fi
fi

install_copy() {
    local game_root="$1"
    if [[ ! -d "${game_root}/Mods" ]]; then
        echo "Mods directory not found: ${game_root}/Mods" >&2
        return 1
    fi
    rm -rf "${game_root}/Mods/${mod}"
    cp -a "${primary}/Mods/${mod}" "${game_root}/Mods/"
    echo "Installed ${mod} to ${game_root}/Mods/${mod}"
}

install_copy /rimworld/1.6-steam
if [[ -n "$extra_install" && "$extra_install" != "/rimworld/1.6" && "$extra_install" != "/rimworld/1.6-steam" ]]; then
    install_copy "$extra_install"
fi

# Build the poluxgrove developer CLI (Tools/PoluxGroveStats). It is a
# save-analysis tool, not part of the mod, so it is not synced into the game.
if [[ -x "Tools/PoluxGroveStats/build.sh" ]]; then
    echo
    echo "Building poluxgrove CLI"
    ./Tools/PoluxGroveStats/build.sh

    ln -s Tools/PoluxGroveStats/bin/Release/net10.0/poluxgrove poluxgrove-stats
fi

echo "Built ${dll}"
