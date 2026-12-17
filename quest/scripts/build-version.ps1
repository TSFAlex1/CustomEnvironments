# Builds the mod for one Quest game version: pwsh scripts/build-version.ps1 -Version 1.40.8
# Needs qpm, cmake, ninja and the Android NDK (see docs/QUEST.md). Output: build-<version>/libCustomEnvironments.so
Param(
    [Parameter(Mandatory=$true)] [ValidateSet("1.40.8", "1.45.3")] [string] $Version,
    [Switch] $Clean
)
$ErrorActionPreference = "Stop"
Set-Location "$PSScriptRoot/.."
Copy-Item "qpm.$Version.json" "qpm.json" -Force
Remove-Item "qpm.shared.json" -ErrorAction SilentlyContinue
if ($Clean) { Remove-Item "extern", "build" -Recurse -Force -ErrorAction SilentlyContinue }
Remove-Item "extern" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "build" -Recurse -Force -ErrorAction SilentlyContinue
qpm restore
if ($LASTEXITCODE -ne 0) { throw "qpm restore failed" }
& "$PSScriptRoot/patch-deps.ps1"
New-Item -ItemType Directory -Force build | Out-Null
cmake -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo "-DGAME_VERSION=$Version" -B build
if ($LASTEXITCODE -ne 0) { throw "cmake configure failed" }
cmake --build ./build
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$out = "build-$Version"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item build $out -Recurse
Write-Host "Built $out/libCustomEnvironments.so"
