# Builds the MDownPad Microsoft Store edition (-p:StoreBuild=true) for win-x64 and win-arm64, lays out one MSIX package
# per architecture, packs them with makeappx and bundles them into the file to upload to Partner Center.
#
# Usage: pwsh build/publish-store.ps1 [-Version 0.3.0] [-TestSign] [-SkipPack]
#   -TestSign  also writes a copy of the bundle signed with a self-signed certificate (subject = publisher), so it
#              can be installed on this PC; the certificate is exported as artifacts/store/MDownPad-test.cer.
#   -SkipPack  stops after the layouts (works on any OS with PowerShell 7).
# Output: artifacts/store/layout-<rid>/, MDownPad-<version>.0-<arch>.msix, MDownPad-<version>.0.msixbundle (unsigned:
#         the Store signs it), and with -TestSign MDownPad-<version>.0-testsigned.msixbundle.
# Needs the Windows SDK (makepri.exe, makeappx.exe, signtool.exe) unless -SkipPack is given.
param(
    [string]$Version = "",
    [switch]$TestSign,
    [switch]$SkipPack
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$maxBytes = 60MB
$root = Split-Path -Parent $PSScriptRoot

$dotnet = if ($env:DOTNET) {
    $env:DOTNET
} elseif (Test-Path -PathType Leaf (Join-Path $HOME ".dotnet/dotnet")) {
    Join-Path $HOME ".dotnet/dotnet"
} elseif (Test-Path -PathType Leaf (Join-Path $HOME ".dotnet/dotnet.exe")) {
    Join-Path $HOME ".dotnet/dotnet.exe"
} else {
    "dotnet"
}

function Find-SdkTool([string]$name) {
    $kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    $tool = Get-ChildItem -Path $kits -Filter $name -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Name -eq "x64" } |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if (-not $tool) {
        throw "$name not found under $kits. Install the Windows SDK: https://developer.microsoft.com/windows/downloads/windows-sdk/"
    }
    $tool.FullName
}

function Invoke-Tool([string]$exe, [string[]]$arguments) {
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $exe) failed with exit code $LASTEXITCODE" }
}

function Escape-Xml([string]$value) { [System.Security.SecurityElement]::Escape($value) }

Push-Location $root
try {
    if (-not $Version) {
        $Version = ([xml](Get-Content -Raw "Directory.Build.props")).SelectSingleNode("/Project/PropertyGroup/Version").InnerText
    }
    $packageVersion = "$Version.0"
    if ($packageVersion -notmatch '^\d+\.\d+\.\d+\.0$') {
        throw "Version '$Version' must be MAJOR.MINOR.PATCH (the Store needs a 4-part version ending in .0)."
    }

    $identity = Get-Content -Raw "build/store/identity.json" | ConvertFrom-Json
    $template = Get-Content -Raw "build/store/AppxManifest.xml"

    $out = Join-Path "artifacts" "store"
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    New-Item -ItemType Directory -Path $out | Out-Null

    $layouts = @()
    $summary = @()
    foreach ($rid in @("win-x64", "win-arm64")) {
        $arch = $rid.Substring(4)
        $publishDir = Join-Path $out "publish-$rid"
        $layout = Join-Path $out "layout-$rid"
        Write-Host "==> Publishing the Store edition for $rid"
        & $dotnet publish src/MDownPad.App -c Release -r $rid --self-contained `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true `
            -p:StoreBuild=true -p:Version=$Version -o $publishDir
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $rid" }

        $exe = Join-Path $publishDir "mdownpad.exe"
        $size = (Get-Item $exe).Length
        if ($size -gt $maxBytes) { throw "$exe is $size bytes, above the 60 MB limit" }

        New-Item -ItemType Directory -Path $layout | Out-Null
        Copy-Item $exe (Join-Path $layout "mdownpad.exe")
        Copy-Item -Recurse "build/store/Assets" (Join-Path $layout "Assets")
        $manifest = $template.
            Replace("{{IdentityName}}", (Escape-Xml $identity.IdentityName)).
            Replace("{{Publisher}}", (Escape-Xml $identity.Publisher)).
            Replace("{{PublisherDisplayName}}", (Escape-Xml $identity.PublisherDisplayName)).
            Replace("{{Version}}", $packageVersion).
            Replace("{{Architecture}}", $arch)
        if ($manifest.Contains("{{")) { throw "A placeholder token is left in the manifest for $rid" }
        $manifestPath = Join-Path $layout "AppxManifest.xml"
        [System.IO.File]::WriteAllText((Join-Path (Get-Location) $manifestPath), $manifest, [System.Text.UTF8Encoding]::new($false))

        # Well-formed, and every referenced logo exists.
        $doc = [xml]$manifest
        $logos = @($doc.SelectNodes("//@*[substring(name(), string-length(name()) - 3) = 'Logo']") | ForEach-Object { $_.Value })
        $logos += @($doc.SelectNodes("//*[local-name() = 'Logo']") | ForEach-Object { $_.InnerText })
        foreach ($logo in $logos) {
            if (-not (Test-Path -PathType Leaf (Join-Path $layout ($logo -replace '\\', '/')))) {
                throw "Missing logo $logo in $layout"
            }
        }

        Remove-Item -Recurse -Force $publishDir
        $layouts += [pscustomobject]@{ Rid = $rid; Arch = $arch; Path = $layout }
        $summary += "{0,-10} {1,6:N1} MB  {2}" -f $rid, ($size / 1MB), $layout
    }

    $bundle = $null
    $signedBundle = $null
    if (-not $SkipPack) {
        $makeappx = Find-SdkTool "makeappx.exe"
        $makepri = Find-SdkTool "makepri.exe"
        $packages = Join-Path $out "packages"
        New-Item -ItemType Directory -Path $packages | Out-Null

        # resources.pri lets Windows pick the target-size and unplated logos (makeappx does not create it).
        $priConfig = Join-Path $out "priconfig.xml"
        Invoke-Tool $makepri @("createconfig", "/cf", $priConfig, "/dq", "en-US", "/pv", "10.0.0", "/o")
        foreach ($l in $layouts) {
            Invoke-Tool $makepri @("new", "/pr", $l.Path, "/cf", $priConfig, "/mn", (Join-Path $l.Path "AppxManifest.xml"),
                "/of", (Join-Path $l.Path "resources.pri"), "/o")
        }

        foreach ($l in $layouts) {
            $msix = Join-Path $packages "MDownPad-$packageVersion-$($l.Arch).msix"
            Write-Host "==> Packing $msix"
            Invoke-Tool $makeappx @("pack", "/o", "/d", $l.Path, "/p", $msix)
        }

        $bundle = Join-Path $out "MDownPad-$packageVersion.msixbundle"
        Write-Host "==> Bundling $bundle"
        Invoke-Tool $makeappx @("bundle", "/o", "/bv", $packageVersion, "/d", $packages, "/p", $bundle)

        if ($TestSign) {
            $signtool = Find-SdkTool "signtool.exe"
            $cert = Get-ChildItem Cert:\CurrentUser\My |
                Where-Object { $_.Subject -eq $identity.Publisher -and $_.NotAfter -gt (Get-Date) } |
                Select-Object -First 1
            if (-not $cert) {
                Write-Host "==> Creating a self-signed test certificate for $($identity.Publisher)"
                $cert = New-SelfSignedCertificate -Type Custom -Subject $identity.Publisher -KeyUsage DigitalSignature `
                    -FriendlyName "MDownPad test signing" -CertStoreLocation "Cert:\CurrentUser\My" `
                    -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
            }
            $cer = Join-Path $out "MDownPad-test.cer"
            Export-Certificate -Cert $cert -FilePath $cer | Out-Null

            $signedBundle = Join-Path $out "MDownPad-$packageVersion-testsigned.msixbundle"
            Copy-Item $bundle $signedBundle
            Invoke-Tool $signtool @("sign", "/fd", "SHA256", "/sha1", $cert.Thumbprint, $signedBundle)
        }
    }

    Write-Host ""
    Write-Host "Store edition $packageVersion layouts:"
    $summary | ForEach-Object { Write-Host "  $_" }
    if ($bundle) {
        Write-Host ""
        Write-Host "Upload to Partner Center: $bundle"
    }
    if ($signedBundle) {
        Write-Host ""
        Write-Host "To install the test copy on this PC (once, as administrator, trust the certificate):"
        Write-Host "  Import-Certificate -FilePath $(Join-Path $out 'MDownPad-test.cer') -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
        Write-Host "then:"
        Write-Host "  Add-AppxPackage $signedBundle"
    }
    if ($identity.IdentityName -eq "MDownPad.Dev") {
        Write-Warning ("build/store/identity.json has the placeholder identity (MDownPad.Dev). Packages made from it can " +
            "be installed for testing but not uploaded: copy the values from Partner Center first.")
    }
}
finally {
    Pop-Location
}
