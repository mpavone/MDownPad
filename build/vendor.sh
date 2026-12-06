#!/usr/bin/env bash
# Downloads the pinned Mermaid and KaTeX releases used by the HTML export, checks their SHA-256 values, inlines the
# KaTeX woff2 fonts into its CSS as data: URIs, and writes gzipped copies plus LICENSES.txt to
# src/MDownPad.Core/Export/Vendor/. The outputs are committed, so the build itself needs no network.
#
# Usage: bash build/vendor.sh
# Needs: curl, sha256sum (or shasum), gzip, perl.
# To update a library: change its version below, empty its pinned hashes, run the script (it prints the new values
# and stops), pin them, and run it again.
set -euo pipefail

mermaid_version="12.4.1"
katex_version="0.19.1"
cdn="https://cdn.jsdelivr.net/npm"

katex_fonts=(
    AMS-Regular Caligraphic-Bold Caligraphic-Regular Fraktur-Bold Fraktur-Regular
    Main-Bold Main-BoldItalic Main-Italic Main-Regular Math-BoldItalic Math-Italic
    SansSerif-Bold SansSerif-Italic SansSerif-Regular Script-Regular
    Size1-Regular Size2-Regular Size3-Regular Size4-Regular Typewriter-Regular
)

# Pinned SHA-256 values, keyed by the path under $cdn.
declare -A pins=(
    ["mermaid@$mermaid_version/dist/mermaid.min.js"]="9b5293fd4b93ee841010d1089147c585d2a29a7f9605070d2a0d8d3c32f90820"
    ["mermaid@$mermaid_version/LICENSE"]="ec9fb67dcb25eccc416ed56e1aab819222c805a2a4bfe4cb19e7556bf2ffde80"
    ["katex@$katex_version/dist/katex.min.js"]="fa140498b8cfc8302cbe5e7cb1bdbc1f952bc38b3fa258ede09e73edbf9a74bc"
    ["katex@$katex_version/dist/katex.min.css"]="00e0b094171b07f58422075f469b4feac2b2f7bce1aeec943c08da4d697f4dcf"
    ["katex@$katex_version/LICENSE"]="766ccc1f306c885aa45542a9846bbd0a505b27a0374f146778171c2254ce18e3"
    ["katex@$katex_version/dist/fonts/KaTeX_AMS-Regular.woff2"]="0cdd387c9590a1a9f9794560022dbb59654a7d86f187aa0c81495ad42d3a7308"
    ["katex@$katex_version/dist/fonts/KaTeX_Caligraphic-Bold.woff2"]="de7701e42cf1f4cf0b766c03fb27977207eee2f4fd5d76fa82188406da43ea4c"
    ["katex@$katex_version/dist/fonts/KaTeX_Caligraphic-Regular.woff2"]="5d53e70ad607c2352162dec9e0923fb54ecdafaccbf604cd8dcf7d00facb989b"
    ["katex@$katex_version/dist/fonts/KaTeX_Fraktur-Bold.woff2"]="74444efd593c005e3f4573b44524704c0af0a937fe911cca9e94068d0d140d3f"
    ["katex@$katex_version/dist/fonts/KaTeX_Fraktur-Regular.woff2"]="51814d270d06ff0255dba0799994fa4d8c84d11f09951d47595f4abb1f3602dc"
    ["katex@$katex_version/dist/fonts/KaTeX_Main-Bold.woff2"]="0f60d1b897938ec918c8ce073092411baf9438f6739465693ff18b0f9d20b021"
    ["katex@$katex_version/dist/fonts/KaTeX_Main-BoldItalic.woff2"]="99cd42a3c072d918f2f44984a807cf7aa16e13545fd0875fc07c6c65f99e715b"
    ["katex@$katex_version/dist/fonts/KaTeX_Main-Italic.woff2"]="97479ca6cce906abc961ecac96faa5f9ca2e61b8e7670d475826bcdee9a7c267"
    ["katex@$katex_version/dist/fonts/KaTeX_Main-Regular.woff2"]="c2342cd8b869e01752a9321dc17213fc40d4d04c79688c1d43f2cf316abd7866"
    ["katex@$katex_version/dist/fonts/KaTeX_Math-BoldItalic.woff2"]="dc47344dbb6cb5b655c8460d561f4df5f501b90c804ad3c6cec65fe322351ab1"
    ["katex@$katex_version/dist/fonts/KaTeX_Math-Italic.woff2"]="7af58c5ec8f132a2ddde9027c6d7814decce4d3b822a11192a42a20e2e973264"
    ["katex@$katex_version/dist/fonts/KaTeX_SansSerif-Bold.woff2"]="e99ae51144bf1232efcc1bfe5add36262c6866b0faab24fa75740e1b98577a62"
    ["katex@$katex_version/dist/fonts/KaTeX_SansSerif-Italic.woff2"]="00b26ac825e2095056396e0553b8ac26d3f8ad158c3826e28b4c45b385c4714a"
    ["katex@$katex_version/dist/fonts/KaTeX_SansSerif-Regular.woff2"]="68e8c73ef42afd3ccec58bf0fba302cce448938e7fc020a5e31f8a952eee1342"
    ["katex@$katex_version/dist/fonts/KaTeX_Script-Regular.woff2"]="036d4e95149b69ff9bcc0cd55771efeb25ffa3947293e69acd78d5ac328c684b"
    ["katex@$katex_version/dist/fonts/KaTeX_Size1-Regular.woff2"]="6b47c40166b6dbe21a5dfca7718413f2147fd2399be1ba605d8ad39cedf25dfe"
    ["katex@$katex_version/dist/fonts/KaTeX_Size2-Regular.woff2"]="d04c54219f9eaec6d4d4fd42dfb28785975a4794d6b2fc71e566b9cd6db842dd"
    ["katex@$katex_version/dist/fonts/KaTeX_Size3-Regular.woff2"]="73d591271b1604960cb10bb90fee021670af7297017e0e98480b332d11f51995"
    ["katex@$katex_version/dist/fonts/KaTeX_Size4-Regular.woff2"]="a4af7d414440a1c1790825cfb700cf9cf43b0f2c4b04f0ebc523011ad9853ec0"
    ["katex@$katex_version/dist/fonts/KaTeX_Typewriter-Regular.woff2"]="71d517d67827787cfabdf186914cc3358eda539e37931941f2b2fd4a21f68c0b"
)
for font in "${katex_fonts[@]}"; do
    if [[ -z "${pins["katex@$katex_version/dist/fonts/KaTeX_$font.woff2"]+set}" ]]; then
        pins["katex@$katex_version/dist/fonts/KaTeX_$font.woff2"]=""
    fi
done

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
out="$root/src/MDownPad.Core/Export/Vendor"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

sha256() {
    if command -v sha256sum >/dev/null; then sha256sum "$1" | cut -d' ' -f1; else shasum -a 256 "$1" | cut -d' ' -f1; fi
}

# Downloads every pinned file into $work (same relative path) and verifies it.
unpinned=0
mismatched=0
for path in $(printf '%s\n' "${!pins[@]}" | sort); do
    dest="$work/$path"
    mkdir -p "$(dirname "$dest")"
    curl --fail --silent --show-error --location --proto '=https' --output "$dest" "$cdn/$path"
    actual="$(sha256 "$dest")"
    expected="${pins[$path]}"
    if [[ -z "$expected" ]]; then
        echo "UNPINNED  $path  $actual"
        unpinned=1
    elif [[ "$actual" != "$expected" ]]; then
        echo "MISMATCH  $path  expected $expected, got $actual" >&2
        mismatched=1
    fi
done

if (( mismatched )); then
    echo "SHA-256 mismatch: nothing written." >&2
    exit 1
fi
if (( unpinned )); then
    echo "Pin the values printed above in build/vendor.sh, then run it again. Nothing written." >&2
    exit 1
fi

mermaid="$work/mermaid@$mermaid_version"
katex="$work/katex@$katex_version"

# katex.css: keep only the woff2 source of each @font-face, inlined as a data: URI.
FONT_DIR="$katex/dist/fonts" perl -0777 -MMIME::Base64 -pe '
    s/,url\(fonts\/[^)]+\.(?:woff|ttf)\) format\("(?:woff|truetype)"\)//g;
    s{url\(fonts/([A-Za-z0-9_-]+\.woff2)\)}{
        my $file = "$ENV{FONT_DIR}/$1";
        open(my $fh, "<:raw", $file) or die "missing font $file";
        local $/; my $data = <$fh>; close $fh;
        "url(data:font/woff2;base64," . encode_base64($data, "") . ")"
    }ge;
' "$katex/dist/katex.min.css" > "$work/katex.css"

if grep -q 'url(fonts/' "$work/katex.css"; then
    echo "katex.css still references font files: the CSS layout changed." >&2
    exit 1
fi

mkdir -p "$out"
gzip -9 -n -c "$mermaid/dist/mermaid.min.js" > "$out/mermaid.min.js.gz"
gzip -9 -n -c "$katex/dist/katex.min.js" > "$out/katex.min.js.gz"
gzip -9 -n -c "$work/katex.css" > "$out/katex.css.gz"

{
    echo "Third-party components embedded in MDownPad's HTML export"
    echo "======================================================"
    echo
    echo "Mermaid $mermaid_version (mermaid.min.js.gz), https://github.com/mermaid-js/mermaid"
    echo "The minified bundle includes third-party dependencies; their licence notices are kept inside"
    echo "mermaid.min.js itself. Mermaid's own licence:"
    echo
    cat "$mermaid/LICENSE"
    echo
    echo "------------------------------------------------------"
    echo
    echo "KaTeX $katex_version (katex.min.js.gz, katex.css.gz with the KaTeX woff2 fonts inlined),"
    echo "https://github.com/KaTeX/KaTeX"
    echo
    cat "$katex/LICENSE"
} > "$out/LICENSES.txt"

ls -l "$out"
