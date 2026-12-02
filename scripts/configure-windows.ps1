<#
.SYNOPSIS
  Configures LumenCore on Windows with whatever MSVC toolset is installed now.

.DESCRIPTION
  Finds Visual Studio / Build Tools with vswhere, then:
    * drops a stale configure: when the compiler a build directory cached is gone (the toolset was updated, e.g.
      MSVC 14.51 -> 14.52), CMake refuses to configure it ("is not a full path to an existing compiler tool"), so the cache
      is removed and the directory is configured fresh;
    * for the Visual Studio preset, passes the generator that matches the installed major version ("Visual Studio 17 2022",
      "Visual Studio 18 2026", ...) instead of the one the preset names;
    * for the Ninja presets, loads that installation's vcvars64 environment so `cl` is found.
  Everything after -Preset is handed to `cmake --preset`. Quote those arguments ('-DLUMEN_BUILD_TESTS=ON'): PowerShell would
  otherwise try to bind a bare -D... to this script's own parameters.

.EXAMPLE
  scripts\configure-windows.ps1 -Preset windows-x64-vs '-DOpenCV_DIR=C:/opencv/lib' '-DLUMEN_WITH_ONNX=ON'
#>
param(
    [string]$Preset = "windows-x64-vs",
    [Parameter(ValueFromRemainingArguments = $true)] [string[]]$CMakeArgs
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

# --- locate Visual Studio -------------------------------------------------------------------------------------------------
$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) { throw "vswhere.exe not found: install Visual Studio or the Build Tools (with the C++ workload)" }
$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$vsVersion = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationVersion
if (-not $vsPath) { throw "No Visual Studio installation with the MSVC x64 tools (VC.Tools.x86.x64) was found" }
$major = [int]($vsVersion.Split(".")[0])
Write-Host "==> Using $vsPath (version $vsVersion)" -ForegroundColor Cyan

# --- drop a configure whose compiler no longer exists ---------------------------------------------------------------------
# The paths of the toolset a build directory was configured with live in several places: cache entries (CMAKE_AR, CMAKE_LINKER, ...
# and, for Ninja, CMAKE_CXX_COMPILER) and the compiler the generator recorded under CMakeFiles. If any of them is gone, CMake
# fails with "is not a full path to an existing compiler tool", so the directory is configured from scratch.
$buildDir = Join-Path $root "out\build\$Preset"
$cache = Join-Path $buildDir "CMakeCache.txt"
if (Test-Path $cache) {
    $recorded = @()
    $recorded += Select-String -Path $cache -Pattern '^[A-Za-z0-9_]+:(FILEPATH|STRING|UNINITIALIZED)=(.*[/\\]VC[/\\]Tools[/\\].+)$' | ForEach-Object { $_.Matches[0].Groups[2].Value }
    $recorded += Get-ChildItem -Path (Join-Path $buildDir "CMakeFiles") -Recurse -Filter "CMake*Compiler.cmake" -ErrorAction SilentlyContinue |
        Select-String -Pattern '^set\(CMAKE_(C|CXX)_COMPILER "(.+)"\)' | ForEach-Object { $_.Matches[0].Groups[2].Value }
    $missing = $recorded | Where-Object { $_ -match '[/\\]' -and -not (Test-Path $_) } | Select-Object -First 1
    if ($missing) {
        Write-Host "==> $missing no longer exists (the toolset was updated); discarding the old configure of $Preset" -ForegroundColor Yellow
        Remove-Item -Recurse -Force $cache, (Join-Path $buildDir "CMakeFiles")
    }
}

$extra = @()
if ($Preset -like "*-vs*") {
    # CMake's generator names: 15 2017, 16 2019, 17 2022, 18 2026
    $year = switch ($major) { 15 { "2017" } 16 { "2019" } 17 { "2022" } 18 { "2026" } default { $null } }
    if ($year) { $extra += @("-G", "Visual Studio $major $year") }
    else { Write-Warning "Unknown Visual Studio major version $major; using the preset's generator" }
}
else {
    # Ninja presets need cl's own INCLUDE/LIB/PATH
    $vcvars = Join-Path $vsPath "VC\Auxiliary\Build\vcvars64.bat"
    if (-not (Test-Path $vcvars)) { throw "vcvars64.bat not found under $vsPath" }
    cmd /c "`"$vcvars`" >nul && set" | ForEach-Object {
        if ($_ -match '^([^=]+)=(.*)$') { Set-Item -Path "env:$($Matches[1])" -Value $Matches[2] }
    }
}

Push-Location $root
try {
    # CMake writes warnings to stderr; under Windows PowerShell 5.1 "Stop" would turn the first one into a terminating error
    $ErrorActionPreference = "Continue"
    & cmake --preset $Preset @extra @CMakeArgs
    if ($LASTEXITCODE -ne 0) { throw "cmake --preset $Preset failed ($LASTEXITCODE)" }
}
finally { Pop-Location }
