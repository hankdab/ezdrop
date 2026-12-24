[CmdletBinding()]
param([ValidateSet('Install','Open','Restore','Remove','Attach')][string]$Action = 'Open', [switch]$Quiet, [switch]$OpenWhenReady, [int]$LauncherPid, [string]$ExpectedId, [switch]$ReuseOnly)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$shell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$admin = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $admin.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($Action -eq 'Attach') { exit 1 }
    # The running desktop already listens on this per-session event.
    if ($Action -eq 'Open') {
        $showWindow = $null
        try {
            $showWindow = [Threading.EventWaitHandle]::OpenExisting('Local\ezdrop.ShowWindow', [Security.AccessControl.EventWaitHandleRights]::Modify)
            if ($showWindow.Set()) { return }
        } catch [Threading.WaitHandleCannotBeOpenedException] {
        } catch [UnauthorizedAccessException] {
        } finally { if ($showWindow) { $showWindow.Dispose() } }
    }
    $options = @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"' + $PSCommandPath + '"'),'-Action',$Action)
    if ($Quiet) { $options += '-Quiet' }
    if ($OpenWhenReady) { $options += '-OpenWhenReady' }
    try { $child = Start-Process $shell -Verb RunAs -ArgumentList $options -PassThru -Wait -WindowStyle Hidden; exit $child.ExitCode }
    catch { exit 1 }
}
Add-Type -AssemblyName System.Windows.Forms
function Notice($text) { if (-not $Quiet) { [Windows.Forms.MessageBox]::Show($text,'ezdrop 安装助手') | Out-Null } }
$mutex = New-Object Threading.Mutex($false, 'Global\ezdrop.AdapterSetup')
$held = $false
$logging = $false
$result = 0
try {
    try { $held = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held = $true }
    if (-not $held) { throw '另一个安装助手正在配置网卡，请稍后再试。' }
    $state = Join-Path $root 'driver-state'
    New-Item -ItemType Directory -Path $state -Force | Out-Null
    Start-Transcript -Path (Join-Path $state 'setup.log') -Append | Out-Null
    $logging = $true
    $app = Join-Path $root 'ezdrop.exe'
    $env:DOTNET_ROOT_X64 = Join-Path $root 'dotnet'
    $env:DOTNET_ROOT = $env:DOTNET_ROOT_X64
    $running = @(Get-Process ezdrop -ErrorAction SilentlyContinue)
    if ($running.Count -and $Action -eq 'Open' -and ($running.Path -contains $app)) {
        Start-Process $app -WindowStyle Normal
        return
    }
    if ($Action -eq 'Attach') {
        if ($running.Count -ne 1 -or $running[0].Id -ne $LauncherPid -or $running[0].Path -ne $app) {
            throw '无法验证 ezdrop 窗口，请重新打开应用。'
        }
    } elseif ($running.Count) { throw '请先从托盘退出正在运行的 ezdrop，再试一次。' }
    $cards = @(Get-PnpDevice -PresentOnly | Where-Object InstanceId -Match '^USB\\VID_0BDA&PID_C820&MI_02\\')
    $setup = Join-Path $root 'scripts\Setup-Rtl8821CU.ps1'
    if ($Action -eq 'Remove') {
        if ($cards.Count -eq 1) {
            $key = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($cards[0].InstanceId)).TrimEnd('=').Replace('/','_').Replace('+','-')
            if (Test-Path -LiteralPath (Join-Path $state "$key\restore-inf.txt")) { & $setup -Action Restore }
        }
        foreach ($rule in 'ezdrop TCP on awdl0','ezdrop mDNS on awdl0') {
            Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue | Where-Object {
                ($_ | Get-NetFirewallApplicationFilter).Program -eq (Join-Path $root 'runtime\python.exe')
            } | Remove-NetFirewallRule
        }
        $tapRecord = Join-Path $state 'tap-guid.txt'
        if (Test-Path -LiteralPath $tapRecord) {
            $tap = Get-NetAdapter -Name awdl0 -IncludeHidden -ErrorAction SilentlyContinue
            if ($tap -and $tap.InterfaceDescription -like 'TAP-Windows Adapter V9*' -and "$($tap.InterfaceGuid)" -eq (Get-Content $tapRecord -Raw).Trim()) {
                & pnputil.exe /remove-device $tap.PnPDeviceID
                if ($LASTEXITCODE -notin @(0,3010)) { throw '移除 ezdrop 创建的虚拟网卡失败。' }
            }
            Remove-Item -LiteralPath $tapRecord
        }
        return
    }
    if ($cards.Count -eq 0 -and ($Action -eq 'Open' -or ($Action -eq 'Install' -and $OpenWhenReady -and -not $Quiet))) {
        Start-Process -FilePath $app -WorkingDirectory $root -WindowStyle Normal
        return
    }
    if ($Action -eq 'Attach' -and ($cards.Count -ne 1 -or $cards[0].InstanceId -ne $ExpectedId)) {
        throw '目标网卡已变化，请重新选择。'
    }
    if ($cards.Count -eq 0 -and $Action -eq 'Install') { Write-Output '未插入适配网卡，下次打开 ezdrop 时继续配置。'; return }
    if ($cards.Count -eq 0) { throw '请插入 RTL8821CU 网卡（0BDA:C820），待 Windows 识别后再打开 ezdrop。' }
    if ($cards.Count -gt 1) { throw '检测到多块相同网卡。请每次只插入一块，配置完成后再换下一块。' }
    if ($Action -eq 'Restore') { & $setup -Action Restore; Notice '网卡已使用普通 Wi-Fi 驱动。'; return }
    $service = (Get-PnpDeviceProperty -InstanceId $cards[0].InstanceId -KeyName DEVPKEY_Device_Service).Data
    if ($service -ne 'WinUSB') {
        if ($ReuseOnly) { throw '网卡驱动已变化，请手动确认配置。' }
        $network = Get-NetAdapter -IncludeHidden | Where-Object PnPDeviceID -EQ $cards[0].InstanceId
        if ($network.Status -eq 'Up') { throw '这块 USB 网卡正在上网。请先断开它的 Wi-Fi，再从桌面打开 ezdrop 继续配置。' }
    }
    if ($Action -eq 'Open' -and $service -ne 'WinUSB') {
        $answer = [Windows.Forms.MessageBox]::Show('将这块 RTL8821CU 配置为隔空投送网卡？配置期间它不能用于普通 Wi-Fi。以后可从开始菜单恢复 Wi-Fi。','ezdrop 安装助手','YesNo','Question')
        if ($answer -ne 'Yes') { return }
    }
    $tap = Get-NetAdapter -Name awdl0 -IncludeHidden -ErrorAction SilentlyContinue
    if (-not $tap) {
        & (Join-Path $root 'scripts\install-awdl-tap.ps1') -Install -Package (Join-Path $root 'drivers\tap')
        $tap = Get-NetAdapter -Name awdl0
        $tap.InterfaceGuid | Set-Content -LiteralPath (Join-Path $state 'tap-guid.txt')
    }
    if ($tap.InterfaceDescription -notlike 'TAP-Windows Adapter V9*') { throw 'awdl0 名称已由其他网卡使用。请检查网络适配器后重试。' }
    & (Join-Path $root 'scripts\configure-awdl-firewall.ps1') -PythonExe (Join-Path $root 'runtime\python.exe') -RulePrefix ezdrop
    if ($service -ne 'WinUSB') {
        if ($Action -eq 'Attach') { & $setup -Action Configure -LauncherPid $LauncherPid -ExpectedId $ExpectedId }
        else { & $setup -Action Configure -ExpectedId $cards[0].InstanceId }
    }
    if ($Action -eq 'Open' -or ($Action -eq 'Install' -and $OpenWhenReady -and -not $Quiet)) {
        Start-Process -FilePath $app -WorkingDirectory $root -WindowStyle Normal
    }
} catch {
    $result = 1
    Write-Warning $_.Exception.Message
    Notice ($_.Exception.Message + "`n`n可重新运行助手。日志位于安装目录中的 driver-state\setup.log。")
} finally {
    if ($logging) { Stop-Transcript | Out-Null }
    if ($held) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
exit $result
