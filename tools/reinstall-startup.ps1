# Idempotent: kill running instance, republish, re-register scheduled task, start it.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

Write-Host "Stopping running instance (if any)..."
Get-Process -Name NetworkToggleWidget -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

Write-Host "Publishing..."
& dotnet publish -c Release -r win-x64 -o (Join-Path $repo 'publish') | Out-Host
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$exe = Join-Path $repo 'publish\NetworkToggleWidget.exe'
if (-not (Test-Path $exe)) { throw "exe missing: $exe" }

Write-Host "Registering scheduled task..."
$action    = New-ScheduledTaskAction -Execute $exe
$trigger   = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Highest
$settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit 0
Register-ScheduledTask -TaskName 'NetworkToggleWidget' -Action $action -Trigger $trigger `
    -Principal $principal -Settings $settings -Force | Out-Null

Write-Host "Starting task..."
Start-ScheduledTask -TaskName 'NetworkToggleWidget'
Start-Sleep -Seconds 2
Get-Process -Name NetworkToggleWidget | Format-Table Id, StartTime, ProcessName -AutoSize
Write-Host "Done."
