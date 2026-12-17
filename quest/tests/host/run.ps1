# Builds the C++ core with the host compiler (MSVC), runs it and compares its output with the C# core's.
# Usage: pwsh tests/host/run.ps1 [more environments to compare]        (needs Visual Studio Build Tools and the .NET SDK)
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$quest = (Resolve-Path "$here/../..").Path
$repo = (Resolve-Path "$quest/..").Path
$out = Join-Path $env:TEMP "ce-host-tests"
New-Item -ItemType Directory -Force $out | Out-Null

$vcvars = Get-ChildItem "C:\Program Files*\Microsoft Visual Studio\*\*\VC\Auxiliary\Build\vcvars64.bat" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $vcvars) { throw "Visual Studio Build Tools (vcvars64.bat) were not found." }

$sources = (Get-ChildItem "$quest/src/core/*.cpp").FullName + "$here/main.cpp"
$list = ($sources | ForEach-Object { '"' + $_ + '"' }) -join " "
$cmd = "`"$($vcvars.FullName)`" >nul && cd /d `"$out`" && cl /nologo /std:c++20 /EHsc /O2 /W3 /utf-8 /I`"$quest/include`" $list /Fe:host_tests.exe /Fo:`"$out\\`""
cmd /c $cmd
if ($LASTEXITCODE -ne 0) { throw "the host build failed" }

& "$out\host_tests.exe" $repo @args > "$out\cpp.txt"
if ($LASTEXITCODE -ne 0) { throw "host_tests failed" }
dotnet run --project "$here/../digest/digest.csproj" -c Release -- $repo @args > "$out\cs.txt"
if ($LASTEXITCODE -ne 0) { throw "the C# digest failed" }
python -I "$here/compare.py" "$out\cs.txt" "$out\cpp.txt"
exit $LASTEXITCODE
