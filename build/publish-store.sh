#!/usr/bin/env bash
# Builds the MDownPad Microsoft Store edition (-p:StoreBuild=true) for win-x64 and win-arm64 and lays out one MSIX
# package folder per architecture. Packing and bundling need the Windows SDK: run build/publish-store.ps1 on Windows.
# If a `makemsix` with pack support is on PATH, each layout is also packed into an .msix.
#
# Usage: bash build/publish-store.sh [version]     (default: <Version> in Directory.Build.props)
# Output: artifacts/store/layout-<rid>/ (mdownpad.exe, AppxManifest.xml, Assets/)
# Fails if a publish fails (trim warnings are errors), an executable is over 60 MB, or a layout is incomplete.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"

version="${1:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -n 1)}"
package_version="$version.0"
if ! [[ "$package_version" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.0$ ]]; then
    echo "error: version '$version' must be MAJOR.MINOR.PATCH (the Store needs a 4-part version ending in .0)" >&2
    exit 1
fi
max_bytes=$((60 * 1024 * 1024))

if [[ -n "${DOTNET:-}" ]]; then
    dotnet="$DOTNET"
elif [[ -x "$HOME/.dotnet/dotnet" ]]; then
    dotnet="$HOME/.dotnet/dotnet"
else
    dotnet="dotnet"
fi

identity_value() {
    python3 -c 'import json, sys; print(json.load(open(sys.argv[1]))[sys.argv[2]])' build/store/identity.json "$1"
}
identity_name="$(identity_value IdentityName)"
publisher="$(identity_value Publisher)"
publisher_display_name="$(identity_value PublisherDisplayName)"

# Fills the manifest template; values are XML-escaped.
fill_manifest() {
    python3 - "$@" <<'PY'
import sys
from xml.sax.saxutils import escape
template, target, name, publisher, display, version, arch = sys.argv[1:]
text = open(template, encoding="utf-8").read()
for token, value in {"IdentityName": name, "Publisher": publisher, "PublisherDisplayName": display,
                     "Version": version, "Architecture": arch}.items():
    text = text.replace("{{" + token + "}}", escape(value, {'"': "&quot;"}))
open(target, "w", encoding="utf-8", newline="\n").write(text)
PY
}

# Checks a layout: well-formed manifest, no token left, every referenced logo present.
check_layout() {
    python3 - "$1" <<'PY'
import sys, xml.etree.ElementTree as ET
from pathlib import Path
layout = Path(sys.argv[1])
text = (layout / "AppxManifest.xml").read_text(encoding="utf-8")
errors = []
if "{{" in text:
    errors.append("a placeholder token is left in AppxManifest.xml")
root = ET.fromstring(text)
logos = [v for e in root.iter() for k, v in e.attrib.items() if k.endswith("Logo")]
logos += [e.text for e in root.iter() if e.tag.endswith("}Logo") and e.text]
for logo in logos:
    if not (layout / logo.replace("\\", "/")).is_file():
        errors.append(f"missing logo {logo}")
if not (layout / "mdownpad.exe").is_file():
    errors.append("missing mdownpad.exe")
for error in errors:
    print(f"error: {layout}: {error}", file=sys.stderr)
sys.exit(1 if errors else 0)
PY
}

rm -rf artifacts/store
mkdir -p artifacts/store
summary=()
for rid in win-x64 win-arm64; do
    arch="${rid#win-}"
    publish_dir="artifacts/store/publish-$rid"
    layout="artifacts/store/layout-$rid"
    echo "==> Publishing the Store edition for $rid"
    "$dotnet" publish src/MDownPad.App -c Release -r "$rid" --self-contained \
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true \
        -p:StoreBuild=true -p:Version="$version" -o "$publish_dir"

    exe="$publish_dir/mdownpad.exe"
    size=$(wc -c <"$exe" | tr -d ' ')
    if ((size > max_bytes)); then
        echo "error: $exe is $size bytes, above the 60 MB limit" >&2
        exit 1
    fi

    mkdir -p "$layout"
    cp "$exe" "$layout/mdownpad.exe"
    cp -r build/store/Assets "$layout/Assets"
    fill_manifest build/store/AppxManifest.xml "$layout/AppxManifest.xml" \
        "$identity_name" "$publisher" "$publisher_display_name" "$package_version" "$arch"
    check_layout "$layout"
    rm -rf "$publish_dir"

    line="$(LC_ALL=C awk -v r="$rid" -v s="$size" -v f="$layout" 'BEGIN { printf "%-10s %6.1f MB  %s", r, s / 1048576, f }')"
    if command -v makemsix >/dev/null 2>&1; then
        msix="artifacts/store/MDownPad-$package_version-$arch.msix"
        makemsix pack -d "$layout" -p "$msix"
        line+="  ->  $msix"
    fi
    summary+=("$line")
done

echo
echo "Store edition $package_version layouts:"
printf '  %s\n' "${summary[@]}"
if [[ "$identity_name" == "MDownPad.Dev" ]]; then
    echo
    echo "warning: build/store/identity.json has the placeholder identity (MDownPad.Dev). Packages made from it can be" >&2
    echo "         installed for testing but not uploaded: copy the values from Partner Center first." >&2
fi
echo
echo "Next: on Windows, run 'pwsh build/publish-store.ps1' to pack and bundle (add -TestSign to install locally)."
