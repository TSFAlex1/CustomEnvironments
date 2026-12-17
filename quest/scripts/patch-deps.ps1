# The restored dependencies are not edited by hand, but beatsaber-hook 9 declares one constructor constexpr with a
# parameter type that is not a literal type. Clang 18 (Android NDK 27) rejects that; newer compilers accept it.
# Dropping the 'constexpr' changes nothing at run time, so it is removed here after every restore.
Param([string] $Root = "$PSScriptRoot/..")
$file = Join-Path $Root "extern/includes/beatsaber-hook/shared/find.hpp"
if (-not (Test-Path $file)) { return }
$text = Get-Content $file -Raw
$pattern = 'constexpr (find_method_info\(\s*std::convertible_to<std::string_view> auto const& name, i2c::view<Il2CppClass const\*> generics)'
if ($text -match $pattern) {
    ($text -replace $pattern, '$1') | Set-Content $file -NoNewline
    Write-Host "Patched find.hpp (constexpr constructor)"
}
