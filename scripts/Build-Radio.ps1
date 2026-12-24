# Build the separate RTL8821CU process. The two CTest cases never claim a radio.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$tools = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools'
$cmakeDir = Join-Path $tools 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin'
$msbuild = Join-Path $tools 'MSBuild\Current\Bin\MSBuild.exe'
$build = Join-Path $root 'build\radio'
$python = Join-Path $root 'deps\airdrop-venv\Scripts\python.exe'
& (Join-Path $PSScriptRoot 'Apply-RadioPatches.ps1')
& $python -B (Join-Path $PSScriptRoot 'fetch-radio-sources.py') --patched
if ($LASTEXITCODE) { throw 'Radio source verification failed.' }
& $msbuild (Join-Path $root 'deps\libusb-1.0.30\msvc\libusb_static.vcxproj') /nologo /m /p:Configuration=Release /p:Platform=x64 /p:PlatformToolset=v143 /verbosity:minimal
if ($LASTEXITCODE) { throw 'libusb build failed.' }
& "$cmakeDir\cmake.exe" -S (Join-Path $root 'radio') -B $build -G 'Visual Studio 17 2022' -A x64
if ($LASTEXITCODE) { throw 'Radio configuration failed.' }
& "$cmakeDir\cmake.exe" --build $build --config Release --parallel 6
if ($LASTEXITCODE) { throw 'Radio build failed.' }
& "$cmakeDir\ctest.exe" --test-dir $build -C Release --output-on-failure
if ($LASTEXITCODE) { throw 'Radio tests failed.' }
(Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $build 'Release\devourer-bridge.exe')).Hash |
    Set-Content -LiteralPath (Join-Path $build 'bridge.sha256') -Encoding ascii
