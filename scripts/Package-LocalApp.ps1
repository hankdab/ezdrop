param([ValidateSet('20','80')][string]$RadioWidth = '80')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$repo = Join-Path $projectRoot 'src'
$bundle = Join-Path $projectRoot 'build\bundle'
$engine = Join-Path $bundle 'engine'
foreach ($folder in @($bundle, $engine, "$engine\bleprobe", "$bundle\airdrop", "$bundle\scripts", "$bundle\licenses")) {
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
}
& dotnet build "$repo\tools\bleprobe\bleprobe.csproj" -c Release -o "$projectRoot\build\bleprobe"
if ($LASTEXITCODE) { throw 'BLE helper build failed.' }
& dotnet build "$repo\desktop\ezdrop.csproj" -c Release -o $bundle
if ($LASTEXITCODE) { throw 'Desktop build failed.' }
Get-ChildItem "$projectRoot\build\bleprobe" -File | Copy-Item -Destination "$engine\bleprobe" -Force
Copy-Item "$projectRoot\build\awdl-ascii\awdl_link.exe", "$projectRoot\build\radio\Release\devourer-bridge.exe", "$projectRoot\build\installer\Release\rtl8821cu-usb.exe" -Destination $engine -Force
foreach ($dll in @('libgcc_s_seh-1.dll','libstdc++-6.dll','libwinpthread-1.dll')) {
    Copy-Item "$projectRoot\deps\mingw64\bin\$dll" -Destination $engine -Force
}
Get-ChildItem "$repo\airdrop" -File | Where-Object { $_.Extension -eq '.py' -or $_.Name -in @('media_capabilities.json','requirements.txt','THIRD_PARTY_NOTICES.md') } | Copy-Item -Destination "$bundle\airdrop" -Force
Copy-Item "$repo\desktop\RecoverBluetooth.ps1" -Destination $bundle -Force
Copy-Item "$PSScriptRoot\Setup-Rtl8821CU.ps1" -Destination "$bundle\scripts" -Force
Copy-Item "$projectRoot\deps\owl-patched\COPYING" -Destination "$bundle\licenses\OWL-GPL-3.txt" -Force
Copy-Item "$projectRoot\deps\devourer\LICENSE" -Destination "$bundle\licenses\devourer-GPL-2.txt" -Force
Copy-Item "$repo\THIRD_PARTY_NOTICES.md" -Destination "$bundle\licenses" -Force
# This bundle is for this PC; its tested Python environment stays in the workspace.
@{PythonExe=(Join-Path $projectRoot 'deps\airdrop-venv\Scripts\python.exe');RadioWidth=$RadioWidth} | ConvertTo-Json | Set-Content "$bundle\settings.json" -Encoding utf8
Write-Output "Local test bundle: $bundle"
