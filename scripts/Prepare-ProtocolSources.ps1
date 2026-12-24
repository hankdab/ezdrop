$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$owlOriginal = Join-Path $projectRoot 'deps\owl-832d70f815c3d4a06a02117bf0fc5e868daa1ff0'
$owlPatched = Join-Path $projectRoot 'deps\owl-patched'
$radiotap = Join-Path $projectRoot 'deps\radiotap-library-94984dd829a605a2d7af55241145c159607f3b30'
$stamp = Join-Path $owlPatched 'ezdrop-patches.json'
if (Test-Path -LiteralPath $stamp) { Write-Output 'Pinned protocol sources are already prepared.'; return }
if (-not (Test-Path -LiteralPath $owlPatched)) {
    New-Item -ItemType Directory -Path $owlPatched | Out-Null
    Get-ChildItem -LiteralPath $owlOriginal -Force | Copy-Item -Destination $owlPatched -Recurse
}
Get-ChildItem -LiteralPath $radiotap -Force | Copy-Item -Destination (Join-Path $owlPatched 'radiotap') -Recurse -Force
$patches = @()
$patches += Get-ChildItem (Join-Path $projectRoot 'deps\owly-ca3de11584370325647b63f8d2ecf571bb10e9d2\patches') -Filter 'owl-*.patch' | Sort-Object Name
$patches += Get-ChildItem (Join-Path $projectRoot 'src\patches') -Filter 'win-*.patch' | Sort-Object Name
Push-Location -LiteralPath $projectRoot
try {
    foreach ($patch in $patches) {
        & git apply --directory=deps/owl-patched --reverse --check $patch.FullName 2>$null
        if ($LASTEXITCODE -eq 0) { Write-Output "Already applied: $($patch.Name)"; continue }
        & git apply --directory=deps/owl-patched --check $patch.FullName
        if ($LASTEXITCODE) { throw "Patch check failed: $($patch.Name)" }
        & git apply --directory=deps/owl-patched $patch.FullName
        if ($LASTEXITCODE) { throw "Patch failed: $($patch.Name)" }
        Write-Output "Applied: $($patch.Name)"
    }
} finally { Pop-Location }
$patches | ForEach-Object { [pscustomobject]@{Name=$_.Name;Sha256=(Get-FileHash $_.FullName).Hash} } | ConvertTo-Json | Set-Content -LiteralPath $stamp -Encoding utf8
