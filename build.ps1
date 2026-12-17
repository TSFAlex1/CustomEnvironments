# Builds the mod for every supported game version and the creator tool, runs the checks,
# and writes the release zips to dist/.
param(
    [string]$InstancesRoot = "D:\BSManager\BSInstances",
    [string[]]$Versions = @("1.40.8", "1.44.1", "1.47.0"),
    # Used for a version that is not installed. The result is untested.
    [string]$FallbackVersion = "1.44.1"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$modVersion = "1.2.0"
$dist = Join-Path $root "dist"

function Invoke-Step([string]$What, [scriptblock]$Command) {
    Write-Host "== $What"
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed" }
}

Invoke-Step "checks" { dotnet run --project "$root\tests\CoreTests" -c Release }
Invoke-Step "envtool" { dotnet build "$root\tools\envtool" -c Release -clp:ErrorsOnly }
$envtool = "$root\tools\envtool\bin\Release\net472\envtool.exe"

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force "$dist\stage\examples" | Out-Null

foreach ($name in "NeonHighway", "Showcase", "Starter") {
    Invoke-Step "pack $name" { & $envtool pack "$root\examples\Environments\$name" "$dist\stage\examples\$name.bsenv" --strict }
}
Invoke-Step "re-pack sample map environment" { & $envtool pack "$root\examples\Environments\NeonHighway" "$root\examples\SampleMap\Custom Environment Demo\neon-highway.bsenv" --strict }
Invoke-Step "check sample map" { & $envtool check-map "$root\examples\SampleMap\Custom Environment Demo" --strict }

foreach ($version in $Versions) {
    $game = Join-Path $InstancesRoot $version
    if (-not (Test-Path "$game\Beat Saber_Data\Managed\Main.dll")) {
        Write-Warning "$version is not installed: building against $FallbackVersion. This build is UNTESTED."
        $game = Join-Path $InstancesRoot $FallbackVersion
    }
    Invoke-Step "mod for $version" {
        dotnet build "$root\src\Plugin" -c Release --no-incremental "-p:GameVersion=$version" "-p:BeatSaberDir=$game" -clp:ErrorsOnly
    }

    $stage = "$dist\stage\$version"
    New-Item -ItemType Directory -Force "$stage\Plugins", "$stage\CustomEnvironments\Environments" | Out-Null
    Copy-Item "$root\src\Plugin\bin\$version\CustomEnvironments.dll" "$stage\Plugins"
    Copy-Item "$dist\stage\examples\*.bsenv" "$stage\CustomEnvironments\Environments"
    Compress-Archive -Path "$stage\*" -DestinationPath "$dist\CustomEnvironments-$modVersion-bs$version.zip"
}

$kit = "$dist\stage\creator-kit"
New-Item -ItemType Directory -Force "$kit\envtool" | Out-Null
Copy-Item "$root\tools\envtool\bin\Release\net472\envtool.exe", "$root\tools\envtool\bin\Release\net472\Newtonsoft.Json.dll" "$kit\envtool"
"First time, in this folder: .\envtool setup   (then open a new terminal and type plain: envtool)" | Set-Content "$kit\envtool\README.txt"
Copy-Item "$root\docs", "$root\examples" $kit -Recurse
Copy-Item "$root\README.md", "$root\LICENSE" $kit
Compress-Archive -Path "$kit\*" -DestinationPath "$dist\CustomEnvironments-$modVersion-creator-kit.zip"

Remove-Item "$dist\stage" -Recurse -Force
Get-ChildItem $dist | Select-Object Name, Length
