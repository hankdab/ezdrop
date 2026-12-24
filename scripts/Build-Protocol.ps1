$ErrorActionPreference = 'Stop'
$projectRoot = (Split-Path -Parent $PSScriptRoot).Replace('\', '/')
# Keep actual files in the workspace; MinGW/CMake need an ASCII compiler path.
$projectAlias = Join-Path $env:TEMP 'ezdrop-rtl8821cu-build'
if (Test-Path -LiteralPath $projectAlias) {
    $existingAlias = Get-Item -LiteralPath $projectAlias
    if ($existingAlias.LinkType -ne 'Junction' -or $existingAlias.Target.Replace('\', '/') -ne $projectRoot) { throw 'Build alias target mismatch.' }
} else {
    New-Item -ItemType Junction -Path $projectAlias -Target $projectRoot | Out-Null
}
$projectRoot = $projectAlias.Replace('\', '/')
$cmakeRoot = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\Common7\IDE\CommonExtensions\Microsoft\CMake'
$cmake = Join-Path $cmakeRoot 'CMake\bin\cmake.exe'
$ctest = Join-Path $cmakeRoot 'CMake\bin\ctest.exe'
$ninja = Join-Path $cmakeRoot 'Ninja\ninja.exe'
$compiler = "$projectRoot/deps/mingw64/bin"
$env:PATH = "$compiler;$env:PATH"
& (Join-Path $PSScriptRoot 'Prepare-ProtocolSources.ps1')
$repo = Join-Path $projectRoot 'src'
$build = Join-Path $projectRoot 'build\awdl-ascii'
& $cmake -S $repo -B $build --fresh -G Ninja -DCMAKE_BUILD_TYPE=Release "-DCMAKE_MAKE_PROGRAM=$ninja" "-DCMAKE_C_COMPILER=$compiler/gcc.exe" "-DCMAKE_CXX_COMPILER=$compiler/g++.exe" "-DFETCHCONTENT_SOURCE_DIR_OWL=$projectRoot/deps/owl-patched" "-DFETCHCONTENT_SOURCE_DIR_OMDROP_OWL=$projectRoot/deps/owly-ca3de11584370325647b63f8d2ecf571bb10e9d2" "-DFETCHCONTENT_SOURCE_DIR_GOOGLETEST=$projectRoot/deps/googletest-1.15.2"
if ($LASTEXITCODE) { throw 'Protocol configuration failed.' }
& $cmake --build $build --parallel 6
if ($LASTEXITCODE) { throw 'Protocol build failed.' }
& $ctest --test-dir $build -E 'netif.tap_round_trip_with_windows_stack' --output-on-failure
if ($LASTEXITCODE) { throw 'Protocol tests failed.' }
