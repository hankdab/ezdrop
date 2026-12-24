[CmdletBinding()]
param([ValidateSet('Inspect','Configure','Restore')][string]$Action = 'Inspect', [int]$LauncherPid = 0, [string]$ExpectedId)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$targetId = 'USB\VID_0BDA&PID_C820&MI_02'
$stateRoot = Join-Path $env:ProgramData 'ezdrop\drivers'
if (Test-Path -LiteralPath (Join-Path $projectRoot 'drivers\tap')) { $stateRoot = Join-Path $projectRoot 'driver-state' }
$inboxInf = Join-Path $env:WINDIR 'INF\netrtwlanu.inf'
$devices = @(Get-PnpDevice -PresentOnly | Where-Object InstanceId -Match '^USB\\VID_0BDA&PID_C820&MI_02\\')
if ($devices.Count -ne 1) { throw "Expected exactly one RTL8821CU Wi-Fi MI_02, found $($devices.Count). No changes." }
$device = $devices[0]
if ($ExpectedId -and $device.InstanceId -ne $ExpectedId) { throw 'The selected Wi-Fi adapter changed. No changes.' }
function DriverService { (Get-PnpDeviceProperty -InstanceId $device.InstanceId -KeyName DEVPKEY_Device_Service).Data }
$deviceKey = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($device.InstanceId)).TrimEnd('=').Replace('/','_').Replace('+','-')
$backupDir = Join-Path $stateRoot $deviceKey
function MatchesDevice([string]$inf) {
    (Test-Path -LiteralPath $inf -PathType Leaf) -and (Select-String -LiteralPath $inf -SimpleMatch $targetId -Quiet)
}
function GetRestoreInf {
    $record = Join-Path $backupDir 'restore-inf.txt'
    if (Test-Path -LiteralPath $record) {
        $relative = (Get-Content -LiteralPath $record -Raw).Trim()
        if ($relative -ne 'inbox') {
            if ($relative -notmatch '^oem[0-9]+\\(?:[\w.-]+\\)?[\w.-]+\.inf$' -or $relative.Contains('..')) { throw 'Invalid saved Wi-Fi driver record.' }
            $saved = Join-Path $backupDir $relative
            if (MatchesDevice $saved) { return $saved }
            throw 'Saved Wi-Fi driver is incomplete.'
        }
    }
    if (MatchesDevice $inboxInf) { return $inboxInf }
    throw 'Install a matching Realtek Wi-Fi driver first so Windows can restore normal Wi-Fi.'
}
if ($Action -eq 'Inspect') {
    $available = try { GetRestoreInf } catch { $null }
    [pscustomobject]@{Device=$device.InstanceId;Service=(DriverService);Status=$device.Status;RestoreInf=$available} | ConvertTo-Json
    return
}
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run as Administrator to configure or restore.' }
$activePrograms = @(Get-Process radio_probe,devourer-bridge,awdl_link,ezdrop -ErrorAction SilentlyContinue | Where-Object {
    -not ($_.Id -eq $LauncherPid -and $_.ProcessName -eq 'ezdrop' -and $_.Path -eq (Join-Path $projectRoot 'ezdrop.exe'))
})
if ($activePrograms.Count) { throw 'Stop the radio programs before changing drivers.' }
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Rtl8821Restore {
    [DllImport("newdev.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    public static extern bool UpdateDriverForPlugAndPlayDevices(IntPtr hwnd, string hardwareId, string inf, uint flags, out bool reboot);
}
'@
function RestoreDriver {
    $restoreInf = GetRestoreInf
    $reboot = $false
    if (-not [Rtl8821Restore]::UpdateDriverForPlugAndPlayDevices([IntPtr]::Zero, $targetId, $restoreInf, 1, [ref]$reboot)) {
        throw [ComponentModel.Win32Exception]::new([Runtime.InteropServices.Marshal]::GetLastWin32Error())
    }
    if ($reboot -or -not (DriverService) -or (DriverService) -eq 'WinUSB') { throw 'Restart Windows and check that the Wi-Fi driver is active.' }
    Write-Output "Wi-Fi driver restored. Reboot requested: $reboot"
}
if ($Action -eq 'Restore') {
    if ($device.Class -eq 'Net' -and (DriverService) -ne 'WinUSB') { Write-Output 'Already using a network driver.'; return }
    if ((DriverService) -ne 'WinUSB') { throw 'Unexpected driver; refusing to replace it.' }
    RestoreDriver
    return
}
$service = DriverService
if ($service -eq 'WinUSB') { Write-Output 'Wi-Fi MI_02 already uses WinUSB.'; return }
$signed = Get-CimInstance Win32_PnPSignedDriver | Where-Object DeviceID -EQ $device.InstanceId
$vendorInf = $signed.InfName -match '^oem[0-9]+\.inf$' -and $device.Class -eq 'Net'
if (-not $vendorInf -and $service -and $signed.InfName -ne 'netrtwlanu.inf') { throw "Unexpected existing driver: $service. No changes." }
if (-not $vendorInf -and -not (MatchesDevice $inboxInf)) { throw 'Install the matching Realtek Wi-Fi driver first. No USB changes made.' }
$network = Get-NetAdapter -IncludeHidden | Where-Object PnPDeviceID -EQ $device.InstanceId
if ($network.Status -eq 'Up') { throw 'The target Wi-Fi adapter is connected. Disconnect it before configuring.' }
$helper = Join-Path $projectRoot 'build\installer\Release\rtl8821cu-usb.exe'
if (Test-Path -LiteralPath (Join-Path $projectRoot 'engine\rtl8821cu-usb.exe')) { $helper = Join-Path $projectRoot 'engine\rtl8821cu-usb.exe' }
if (-not (Test-Path -LiteralPath $helper)) { throw 'Build the target-specific USB helper first.' }
New-Item -ItemType Directory -Path $stateRoot -Force | Out-Null
& icacls.exe $stateRoot /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
if ($LASTEXITCODE) { throw 'Cannot protect driver setup state.' }
New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
$recordValue = 'inbox'
if ($vendorInf) {
    $short = [IO.Path]::GetFileNameWithoutExtension($signed.InfName)
    $export = Join-Path $backupDir $short
    New-Item -ItemType Directory -Path $export -Force | Out-Null
    & pnputil.exe /export-driver $signed.InfName $export
    if ($LASTEXITCODE -ne 0) { throw 'Could not back up the current Wi-Fi driver.' }
    $files = @(Get-ChildItem -LiteralPath $export -Filter '*.inf' -File -Recurse | Where-Object { MatchesDevice $_.FullName })
    if ($files.Count -ne 1) { throw 'Expected one matching exported Wi-Fi driver. No USB changes made.' }
    $recordValue = $files[0].FullName.Substring($backupDir.Length + 1)
}
$recordValue | Set-Content -LiteralPath (Join-Path $backupDir 'restore-inf.txt') -Encoding UTF8
$restoreInf = GetRestoreInf
$otherInterfaces = @(Get-PnpDevice -PresentOnly | Where-Object {
    $_.InstanceId -match '^USB\\VID_0BDA&PID_C820' -and $_.InstanceId -ne $device.InstanceId
} | ForEach-Object {
    [pscustomobject]@{InstanceId=$_.InstanceId;Service=(Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName DEVPKEY_Device_Service).Data}
})
$snapshot = [pscustomobject]@{Device=$device.InstanceId;Service=$service;RestoreInf=$restoreInf;OtherInterfaces=$otherInterfaces;CapturedAt=(Get-Date).ToString('o')}
$snapshot | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $stateRoot 'original.json') -Encoding utf8
try {
    & $helper --install (Join-Path $stateRoot 'winusb')
    if ($LASTEXITCODE) { throw "WinUSB setup failed with code $LASTEXITCODE" }
    if ((DriverService) -ne 'WinUSB') { throw 'MI_02 did not bind to WinUSB.' }
    foreach ($other in $otherInterfaces) {
        $actual = (Get-PnpDeviceProperty -InstanceId $other.InstanceId -KeyName DEVPKEY_Device_Service).Data
        if ($actual -ne $other.Service) { throw "Unexpected sibling driver change: $($other.InstanceId)" }
    }
    Write-Output 'WinUSB configured for Wi-Fi MI_02. Bluetooth and parent driver bindings preserved.'
} catch {
    $failure = $_
    try { RestoreDriver } catch { Write-Warning "Automatic restoration failed: $_" }
    throw $failure
}
