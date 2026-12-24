# Exercise the actual installer entry point with device and driver operations replaced by fixtures.
$ErrorActionPreference = 'Stop'
$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run in an elevated test process.' }
$build = (Resolve-Path (Join-Path $PSScriptRoot '..\build')).Path
$fixture = Join-Path $build ('assistant-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory (Join-Path $fixture 'scripts') -Force | Out-Null
$entry = Join-Path $fixture 'Manage-ezdrop.ps1'
Get-Content (Join-Path $PSScriptRoot 'Manage-ezdrop.ps1') -Raw -Encoding UTF8 | Set-Content $entry -Encoding UTF8
$global:testCards = @()
$global:testTap = $null
$global:testTapCreates = 0
$global:testUsbChanges = 0
$global:testService = 'RtlWlanu'
$global:testRuleCalls = 0
$global:testOpens = 0
$global:testConnected = $false
function Get-PnpDevice { param([switch]$PresentOnly) $global:testCards }
function Get-PnpDeviceProperty { param($InstanceId,$KeyName) @{Data=$global:testService} }
function Get-NetAdapter {
    param($Name, [switch]$IncludeHidden, $ErrorAction)
    if ($Name -eq 'awdl0') { return $global:testTap }
    if ($global:testConnected) { [pscustomobject]@{PnPDeviceID=$global:testCards[0].InstanceId;Status='Up'} }
}
function Start-Process { param($FilePath,$WorkingDirectory,$WindowStyle) $global:testOpens++ }
function Get-Process { param($Name, $ErrorAction) if ($global:testLauncher) { $global:testLauncher } }
function Assert($ok, $message) { if (-not $ok) { throw $message } }
@'
param($Action, $LauncherPid, $ExpectedId)
if ($ExpectedId -ne $global:testCards[0].InstanceId) { throw "Mismatched Wi-Fi interface" }
switch ($Action) {
    Inspect { @{Service=$global:testService} | ConvertTo-Json }
    Configure { $global:testService = 'WinUSB'; $global:testUsbChanges++ }
    default { throw 'Unexpected driver action' }
}
'@ | Set-Content (Join-Path $fixture 'scripts\Setup-Rtl8821CU.ps1')
@'
param([switch]$Install,$Package)
$global:testTapCreates++
$global:testTap = [pscustomobject]@{InterfaceDescription='TAP-Windows Adapter V9';InterfaceGuid='fixture'}
'@ | Set-Content (Join-Path $fixture 'scripts\install-awdl-tap.ps1')
'param($PythonExe,$RulePrefix) $global:testRuleCalls++' | Set-Content (Join-Path $fixture 'scripts\configure-awdl-firewall.ps1')
try {
    $global:testCards = @([pscustomobject]@{InstanceId='USB\VID_0BDA&PID_1234&MI_02\wrong'})
    & $entry -Action Install -OpenWhenReady
    Assert ($global:testOpens -eq 1) 'No-card install did not open the waiting window'
    $global:testOpens = 0
    Assert ( $global:testTapCreates -eq 0 -and $global:testUsbChanges -eq 0 -and $global:testRuleCalls -eq 0) 'Unrelated card was touched'
    $global:testCards = @([pscustomobject]@{InstanceId='USB\VID_0BDA&PID_C820&MI_02\first'})
    $global:testConnected = $true
    & $entry -Action Install -Quiet
    Assert ($LASTEXITCODE -eq 1 -and $global:testTapCreates -eq 0 -and $global:testUsbChanges -eq 0 -and $global:testRuleCalls -eq 0) 'Connected Wi-Fi was modified'
    $global:testConnected = $false
    & $entry -Action Install -OpenWhenReady
    Assert ($global:testOpens -eq 1) 'Interactive install did not open the application once'
    Assert ($global:testUsbChanges -eq 1 -and $global:testTapCreates -eq 1 -and $global:testRuleCalls -eq 1) 'First install failed'
    & $entry -Action Install -Quiet
    Assert ($global:testOpens -eq 1) 'Silent install started the application'
    Assert ($global:testUsbChanges -eq 1 -and $global:testTapCreates -eq 1 -and $global:testRuleCalls -eq 2) 'Repeat install duplicated setup'
    $global:testCards += [pscustomobject]@{InstanceId='USB\VID_0BDA&PID_C820&MI_02\second'}
    & $entry -Action Install -Quiet
    Assert ($LASTEXITCODE -eq 1 -and $global:testRuleCalls -eq 2) 'Ambiguous devices accepted'
    $global:testCards = @($global:testCards[1])
    $global:testService = 'RtlWlanu'
    & $entry -Action Install -Quiet
    Assert ($global:testUsbChanges -eq 2 -and $global:testTapCreates -eq 1 -and $global:testRuleCalls -eq 3) 'Replacement card failed'
    $global:testLauncher = [pscustomobject]@{Id=731;Path=(Join-Path $fixture 'ezdrop.exe')}
    $global:testService = 'RtlWlanu'
    $id = $global:testCards[0].InstanceId
    & $entry -Action Attach -LauncherPid 731 -ExpectedId $id -Quiet -ReuseOnly
    Assert ($LASTEXITCODE -eq 1 -and $global:testUsbChanges -eq 2) 'Automatic resume changed a Wi-Fi driver'
    & $entry -Action Attach -LauncherPid 732 -ExpectedId $id -Quiet
    Assert ($LASTEXITCODE -eq 1 -and $global:testUsbChanges -eq 2) 'Wrong launcher accepted'
    & $entry -Action Attach -LauncherPid 731 -ExpectedId 'wrong' -Quiet
    Assert ($LASTEXITCODE -eq 1 -and $global:testUsbChanges -eq 2) 'Wrong card accepted'
    & $entry -Action Attach -LauncherPid 731 -ExpectedId $id -Quiet
    Assert ($LASTEXITCODE -eq 0 -and $global:testUsbChanges -eq 3 -and $global:testOpens -eq 1) 'Hot-plug setup failed or opened duplicate window'
    & $entry -Action Attach -LauncherPid 731 -ExpectedId $id -Quiet
    Assert ($LASTEXITCODE -eq 0 -and $global:testUsbChanges -eq 3 -and $global:testTapCreates -eq 1) 'Hot-plug reconfigured an existing card'
    'PASS: launcher validation and hot-plug reuse.'
    'PASS: unrelated adapter, first install, repeated install, ambiguous adapters and second card.'
} finally {
    $checked = (Resolve-Path -LiteralPath $fixture).Path
    if ((Split-Path $checked -Parent) -eq $build -and (Split-Path $checked -Leaf) -match '^assistant-test-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $checked -Recurse -Force
    }
}
