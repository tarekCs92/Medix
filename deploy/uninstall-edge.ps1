<#
.SYNOPSIS
    Stops and removes the Medix Edge Windows Service and firewall rule. Preserves database & backups by default.
#>
param(
    [string]$ServiceName = "MedixEdge",
    [int]$Port = 5080
)

$ErrorActionPreference = "Stop"

if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $ServiceName | Out-Null
    Write-Host "Removed service '$ServiceName'."
}

$fwRule = "Medix Edge LAN ($Port)"
if (Get-NetFirewallRule -DisplayName $fwRule -ErrorAction SilentlyContinue) {
    Remove-NetFirewallRule -DisplayName $fwRule | Out-Null
    Write-Host "Removed firewall rule: $fwRule"
}

Write-Host "Uninstall complete. Database and backup files were preserved."
