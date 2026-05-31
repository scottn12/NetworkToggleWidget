# Registers NetworkToggleWidget to launch elevated at logon (no UAC prompt).
# Re-run safely; the task will be replaced.
param(
    [string]$ExePath = (Join-Path $PSScriptRoot '..\publish\NetworkToggleWidget.exe'),
    [string]$TaskName = 'NetworkToggleWidget'
)

$ErrorActionPreference = 'Stop'
$ExePath = (Resolve-Path $ExePath).Path

$action    = New-ScheduledTaskAction -Execute $ExePath
$trigger   = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Highest
$settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit 0

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger `
    -Principal $principal -Settings $settings -Force | Out-Null

Write-Host "Registered scheduled task '$TaskName' -> $ExePath"
Write-Host "Remove with: Unregister-ScheduledTask -TaskName '$TaskName' -Confirm:`$false"
