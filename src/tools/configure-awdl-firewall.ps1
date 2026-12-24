# Run as administrator, after starting the receiver. Scope is only awdl0 and IPv6 link-local peers.
param([Parameter(Mandatory=$true)][string]$PythonExe, [string]$RulePrefix = 'ezdrop')
$ErrorActionPreference = 'Stop'
$PythonExe = (Resolve-Path -LiteralPath $PythonExe).Path
# Windows venv python.exe is a redirector; the base executable owns the sockets.
$basePython = & $PythonExe -E -s -c "import sys; print(getattr(sys, '_base_executable', None) or sys.executable)"
if ($LASTEXITCODE -ne 0 -or -not $basePython) { throw 'Could not resolve the Python network process.' }
$PythonExe = (Resolve-Path -LiteralPath $basePython.Trim()).Path
foreach ($awdlRule in @(@("$RulePrefix TCP on awdl0",'TCP','8771'), @("$RulePrefix mDNS on awdl0",'UDP','5353'))) {
    $awdlExisting = Get-NetFirewallRule -DisplayName $awdlRule[0] -ErrorAction SilentlyContinue
    if ($awdlExisting) {
        $awdlExisting | Get-NetFirewallApplicationFilter | Where-Object { $_.Program -ne $PythonExe } |
            Set-NetFirewallApplicationFilter -Program $PythonExe | Out-Null
    } else {
        New-NetFirewallRule -DisplayName $awdlRule[0] -Direction Inbound -Action Allow -Protocol $awdlRule[1] -LocalPort $awdlRule[2] -InterfaceAlias awdl0 -Program $PythonExe -RemoteAddress 'fe80::/10' -Profile Any | Out-Null
    }
    Write-Output "Allowed $($awdlRule[1]) $($awdlRule[2]) on awdl0 for $PythonExe"
}
