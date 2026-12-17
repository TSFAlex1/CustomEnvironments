# Builds and packages both Quest versions:  pwsh scripts/build-all.ps1
# Needs qpm, cmake, ninja on the PATH and ANDROID_NDK_HOME (see docs/QUEST.md).
$ErrorActionPreference = "Stop"
foreach ($version in "1.40.8", "1.45.3") {
    & "$PSScriptRoot/build-version.ps1" -Version $version
    & "$PSScriptRoot/package-version.ps1" -Version $version
}
