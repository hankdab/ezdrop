$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$source = Join-Path $projectRoot 'deps\devourer\src\jaguar2\HalJaguar2.cpp'
$patch = Join-Path $projectRoot 'radio\patches\rtl8821c-primary-and-mac-width.patch'
$before = '43a2ffdb6987d182cd5ad241916b5173583cb28be3fc7efd23e222675f1c4753'
$after = 'c67c1d31b984120eae0483c08281b7bf7a9c0fd2ae5822cdcae69cb945571c25'
$actual = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
if ($actual -eq $after) { Write-Output 'RTL8821C channel correction already applied.'; return }
if ($actual -ne $before) { throw 'HAL differs from pinned devourer 74c6b37; refusing to overwrite local changes.' }
& git -C $projectRoot apply --check --directory=deps/devourer $patch
if ($LASTEXITCODE) { throw 'Radio patch validation failed.' }
& git -C $projectRoot apply --directory=deps/devourer $patch
if ($LASTEXITCODE) { throw 'Radio patch application failed.' }
if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $after) {
    throw 'Patched HAL hash mismatch.'
}
Write-Output 'Applied RTL8821C primary-subchannel and MAC bandwidth correction.'
