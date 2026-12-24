$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$cmake = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
$archive = Join-Path $projectRoot 'deps\wdk-redist.msi'
$manifest = Get-Content (Join-Path $projectRoot 'src\installer\dependencies.json') -Raw | ConvertFrom-Json
$expected = ($manifest.files | Where-Object name -eq 'wdk-redist').sha256
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw 'WDK archive is incomplete or has an unexpected SHA-256 hash.' }
$embedderPath = Join-Path $projectRoot 'deps\libwdi-1.5.1\libwdi\embedder.c'
$embedderSource = [IO.File]::ReadAllText($embedderPath)
# GetFullPathNameA returns ACP. Upstream incorrectly decodes that result as UTF-8.
$before = 'MultiByteToWideChar(CP_UTF8, 0, fullpath, -1, wfullpath, MAX_PATH);'
$after = 'MultiByteToWideChar(CP_ACP, 0, fullpath, -1, wfullpath, MAX_PATH);'
if ($embedderSource.Contains($before)) { [IO.File]::WriteAllText($embedderPath, $embedderSource.Replace($before,$after), [Text.UTF8Encoding]::new($false)) }
elseif (-not $embedderSource.Contains($after)) { throw 'Unexpected libwdi embedder source.' }
& 'C:\Program Files\7-Zip\7z.exe' x $archive ('-o' + (Join-Path $projectRoot 'deps\wdk-redist')) -y | Out-Null
if ($LASTEXITCODE) { throw 'Cannot extract WDK redistributables.' }
$destination = Join-Path $projectRoot 'deps\wdk-embed\redist\wdf\x64'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
foreach ($name in @('WdfCoInstaller01011.dll','winusbcoinstaller2.dll')) {
    $source = Join-Path $projectRoot ("deps\wdk-redist\_${name}_00001")
    $signature = Get-AuthenticodeSignature -LiteralPath $source
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { throw "Microsoft signature verification failed: $name ($($signature.Status))" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $destination $name) -Force
}
& $cmake -S (Join-Path $projectRoot 'installer') -B (Join-Path $projectRoot 'build\installer') -G 'Visual Studio 17 2022' -A x64
if ($LASTEXITCODE) { throw 'USB helper configuration failed.' }
& $cmake --build (Join-Path $projectRoot 'build\installer') --config Release --parallel 6
if ($LASTEXITCODE) { throw 'USB helper build failed.' }
