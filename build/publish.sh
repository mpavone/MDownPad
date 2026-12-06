#!/usr/bin/env bash
# Publishes MDownPad as a self-contained, trimmed single-file executable for every v1 runtime identifier.
#
# Usage: bash build/publish.sh [version]      (default version: 0.2.0)
# Output: artifacts/<rid>/mdownpad-<version>-<rid>[.exe]; Linux builds also artifacts/mdownpad-<version>-<rid>.tar.gz.
# Fails if a publish fails (trim warnings are errors) or if an executable is larger than 60 MB.
set -euo pipefail

version="${1:-0.2.0}"
rids=(win-x64 win-arm64 linux-x64 linux-arm64)
max_bytes=$((60 * 1024 * 1024))

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

if [[ -n "${DOTNET:-}" ]]; then
    dotnet="$DOTNET"
elif [[ -x "$HOME/.dotnet/dotnet" ]]; then
    dotnet="$HOME/.dotnet/dotnet"
else
    dotnet="dotnet"
fi

summary=()
for rid in "${rids[@]}"; do
    out="artifacts/$rid"
    rm -rf "$out"
    echo "==> Publishing $rid"
    "$dotnet" publish src/MDownPad.App -c Release -r "$rid" --self-contained \
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true \
        -p:Version="$version" -o "$out"

    # Debug symbols (including the native Skia/HarfBuzz ones on Windows) are not shipped.
    rm -f "$out"/*.pdb

    ext=""
    [[ "$rid" == win-* ]] && ext=".exe"
    exe="$out/mdownpad-$version-$rid$ext"
    mv "$out/mdownpad$ext" "$exe"

    if [[ "$rid" == linux-* ]]; then
        tar -czf "artifacts/mdownpad-$version-$rid.tar.gz" -C "$out" "$(basename "$exe")"
    fi

    size=$(wc -c <"$exe" | tr -d ' ')
    summary+=("$(LC_ALL=C awk -v r="$rid" -v s="$size" -v f="$exe" 'BEGIN { printf "%-12s %6.1f MB  %s", r, s / 1048576, f }')")
    if ((size > max_bytes)); then
        echo "error: $exe is $size bytes, above the 60 MB limit" >&2
        exit 1
    fi
done

echo
echo "Executables:"
printf '  %s\n' "${summary[@]}"
