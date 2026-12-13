#!/usr/bin/env bash
# Build the 1.6 and 1.7 assemblies into the local game installs.
#
#   ./build.sh
#   RimWorldInstall=/path/to/RimWorld ./build.sh
#   ./build.sh /path/to/RimWorld
#
# A path argument compiles against that install and also copies the pack there.
# The default reference install is /rimworld/1.6. A 1.6 install builds both
# Release (1.6, net48) and Release v1.7 (net10.0). A 1.7 install only builds 1.7.
# The built pack is assembled in the local 1.6 game tree and copied to 1.7.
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
install="${RimWorldInstall:-/rimworld/1.6}"
extra_install=""


# RimWorld 1.7 keeps the game assemblies in the install root. Older versions
# use the Unity managed folder.
install_is_17=0
if [[ -f "${install}/RimWorldLinux_Data/Managed/Assembly-CSharp.dll" ]]; then
    :
elif [[ -f "${install}/Assembly-CSharp.dll" ]]; then
    install_is_17=1
else
    echo "RimWorld assemblies not found under: ${install}" >&2
    exit 1
fi

primary="/rimworld/1.6"
if [[ ! -d "${primary}/Mods" ]]; then
    echo "Mods directory not found: ${primary}/Mods" >&2
    exit 1
fi

# These tests compile Source/AttractorFlow.cs on their own. Run them before
# anything under the game install is removed or replaced.
echo "Running regression tests"
dotnet run --project Tests/AttractorFlow.Tests.csproj

rm -rf "${primary}/Mods/${mod}"
dotnet restore "$solution"

if [[ $install_is_17 -eq 1 ]]; then
    # 1.7 is net10.0, so it restores its own target framework.
    dotnet build "$solution" --configuration "Release v1.7" \
        -p:RimWorldInstall="$install" \
        -p:ModOutputRoot="${primary}/Mods/${mod}"
else
    dotnet build --no-restore "$solution" --configuration Release \
        -p:RimWorldInstall="$install" \
        -p:ModOutputRoot="${primary}/Mods/${mod}"

    dll="${primary}/Mods/${mod}/1.6/Assemblies/${mod}.dll"
    if [[ ! -f "$dll" ]]; then
        echo "Build finished without ${dll}" >&2
        exit 1
    fi

    # 1.7 is net10.0, so it needs its own restore. A shared assets file cannot
    # hold both target frameworks.
    dotnet build "$solution" --configuration "Release v1.7" \
        -p:ModOutputRoot="${primary}/Mods/${mod}"
fi

dll="${primary}/Mods/${mod}/1.7/Assemblies/${mod}.dll"
if [[ ! -f "$dll" ]]; then
    echo "Build finished without ${dll}" >&2
    exit 1
fi

# Mod content stays in the repository. The assembly stays in the game install.
rsync -a --exclude '1.6' --exclude '1.7' --exclude '*.dll' "${mod}/" "${primary}/Mods/${mod}/"
if [[ -f README.md ]]; then
    cp README.md "${primary}/Mods/${mod}/README.md"
    if command -v unix2dos >/dev/null 2>&1; then
        unix2dos "${primary}/Mods/${mod}/README.md"
    fi
fi

install_copy() {
    local game_root="$1"
    if [[ ! -d "${game_root}/Mods" ]]; then
        echo "Skipping ${game_root}: Mods directory not found" >&2
        return 0
    fi
    rm -rf "${game_root}/Mods/${mod}"
    cp -a "${primary}/Mods/${mod}" "${game_root}/Mods/"
    echo "Installed ${mod} to ${game_root}/Mods/${mod}"
}

install_copy /rimworld/1.7-steam
if [[ -n "$extra_install" && "$extra_install" != "/rimworld/1.6" && "$extra_install" != "/rimworld/1.7-steam" ]]; then
    install_copy "$extra_install"
fi

# Build the poluxgrove-stats developer CLI (poluxgrove/). It is a
# save-analysis tool, not part of the mod, so it is not synced into the game.
if [[ -x "poluxgrove/build.sh" ]]; then
    echo
    echo "Building poluxgrove-stats CLI"
    ./poluxgrove/build.sh

    ln -sf poluxgrove/target/release/poluxgrove-stats poluxgrove-stats
fi

echo "Built ${dll}"
