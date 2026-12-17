# Packages the last build (scripts/build-version.ps1) as a .qmod:  pwsh scripts/package-version.ps1 -Version 1.40.8
# The qmod is written to ../dist. The mod.json is made by qpm; it is NOT validated against the online schema
# (the stock script downloads that schema; this one deliberately does not).
Param(
    [Parameter(Mandatory=$true)] [ValidateSet("1.40.8", "1.45.3")] [string] $Version
)
$ErrorActionPreference = "Stop"
Set-Location "$PSScriptRoot/.."

# The exact version string of the Quest game build a qmod is made for (bsqmods list: github.com/QuestPackageManager/bsqmods/tree/main/mods).
$packageVersions = @{ "1.40.8" = "1.40.8_7379"; "1.45.3" = "1.45.3_30054" }
$packageVersion = $packageVersions[$Version]
$modVersion = (Get-Content "qpm.json" -Raw | ConvertFrom-Json).version

$template = Get-Content "mod.template.json" -Raw | ConvertFrom-Json
$template.packageVersion = $packageVersion
$template.version = $modVersion
$template | ConvertTo-Json -Depth 10 | Set-Content "mod.template.json"
Remove-Item "mod.json" -ErrorAction SilentlyContinue
qpm qmod manifest
if ($LASTEXITCODE -ne 0) { throw "qpm qmod manifest failed" }

$mod = Get-Content "mod.json" -Raw | ConvertFrom-Json
if ($mod.version -ne $modVersion) { throw "mod.json has version $($mod.version), expected $modVersion" }
if ($mod.packageVersion -ne $packageVersion) { throw "mod.json has packageVersion $($mod.packageVersion), expected $packageVersion" }
$files = @("mod.json")
foreach ($name in @($mod.modFiles) + @($mod.lateModFiles) + @($mod.libraryFiles)) {
    if (-not $name) { continue }
    $path = if (Test-Path "build-$Version/$name") { "build-$Version/$name" } elseif (Test-Path "extern/libs/$name") { "extern/libs/$name" } else { throw "Missing file $name" }
    $files += $path
}

$dist = Join-Path (Resolve-Path "..").Path "dist"
New-Item -ItemType Directory -Force $dist | Out-Null
$out = Join-Path $dist "CustomEnvironments-$modVersion-quest-$Version.qmod"
$zip = "$out.zip"
Remove-Item $zip, $out -ErrorAction SilentlyContinue
Compress-Archive -Path $files -DestinationPath $zip
Move-Item $zip $out
Write-Host "Packaged $out ($packageVersion)"
