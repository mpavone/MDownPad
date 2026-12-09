# Publishes MDownPad as a self-contained, trimmed single-file executable for every v1 runtime identifier.
#
# Usage: pwsh build/publish.ps1 [-Version 0.3.0]
# Output: artifacts/<rid>/mdownpad-<version>-<rid>[.exe]; Linux builds also artifacts/mdownpad-<version>-<rid>.tar.gz.
# Fails if a publish fails (trim warnings are errors) or if an executable is larger than 60 MB.
param(
    [string]$Version = "0.3.0"
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$rids = @("win-x64", "win-arm64", "linux-x64", "linux-arm64")
$maxBytes = 60MB

$dotnet = if ($env:DOTNET) {
    $env:DOTNET
} elseif (Test-Path -PathType Leaf (Join-Path $HOME ".dotnet/dotnet")) {
    Join-Path $HOME ".dotnet/dotnet"
} elseif (Test-Path -PathType Leaf (Join-Path $HOME ".dotnet/dotnet.exe")) {
    Join-Path $HOME ".dotnet/dotnet.exe"
} else {
    "dotnet"
}

Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $summary = @()
    foreach ($rid in $rids) {
        $out = Join-Path "artifacts" $rid
        if (Test-Path $out) { Remove-Item -Recurse -Force $out }
        Write-Host "==> Publishing $rid"
        & $dotnet publish src/MDownPad.App -c Release -r $rid --self-contained `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true `
            "-p:Version=$Version" -o $out
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $rid" }

        # Debug symbols (including the native Skia/HarfBuzz ones on Windows) are not shipped.
        Remove-Item -Force (Join-Path $out "*.pdb")

        $ext = if ($rid.StartsWith("win-")) { ".exe" } else { "" }
        $name = "mdownpad-$Version-$rid$ext"
        $exe = Join-Path $out $name
        Move-Item (Join-Path $out "mdownpad$ext") $exe

        if ($rid.StartsWith("linux-")) {
            # tar keeps the executable bit (bsdtar ships with Windows 10 1803 and later).
            tar -czf (Join-Path "artifacts" "mdownpad-$Version-$rid.tar.gz") -C $out $name
            if ($LASTEXITCODE -ne 0) { throw "tar failed for $rid" }
        }

        $size = (Get-Item $exe).Length
        $summary += "{0,-12} {1,6:N1} MB  {2}" -f $rid, ($size / 1MB), $exe
        if ($size -gt $maxBytes) { throw "$exe is $size bytes, above the 60 MB limit" }
    }

    Write-Host ""
    Write-Host "Executables:"
    $summary | ForEach-Object { Write-Host "  $_" }
}
finally {
    Pop-Location
}
