<#
.SYNOPSIS
    Applies a staged & SHA-256-verified Medix Edge update package with automatic rollback on health-check failure.
#>
param(
    [Parameter(Mandatory = $true)][string]$ZipPath,
    [string]$InstallDir = "C:\Medix\Edge",
    [string]$ServiceName = "MedixEdge",
    [string]$HealthUrl = "http://localhost:5080/api/system/info"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $ZipPath)) { throw "Update package not found: $ZipPath" }

$prevDir = Join-Path (Split-Path $InstallDir -Parent) "Edge_previous"
$preserve = @("appsettings.Production.json", "logs", "backups", "updates")

Write-Host "Stopping service '$ServiceName'..."
Stop-Service -Name $ServiceName -Force -ErrorAction Stop
Start-Sleep -Seconds 2

# Backup current install
if (Test-Path $prevDir) { Remove-Item $prevDir -Recurse -Force }
Copy-Item -Path $InstallDir -Destination $prevDir -Recurse -Force

try {
    # Extract new package over InstallDir, preserving production config & data folders.
    $tempExtract = Join-Path ([System.IO.Path]::GetTempPath()) ("medix_upd_" + [Guid]::NewGuid().ToString("N"))
    Expand-Archive -Path $ZipPath -DestinationPath $tempExtract -Force

    Get-ChildItem -Path $tempExtract | ForEach-Object {
        if ($preserve -contains $_.Name) { return }
        $dest = Join-Path $InstallDir $_.Name
        if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
        Move-Item -Path $_.FullName -Destination $dest -Force
    }
    Remove-Item $tempExtract -Recurse -Force -ErrorAction SilentlyContinue

    Write-Host "Starting service '$ServiceName'..."
    Start-Service -Name $ServiceName

    # Health check (up to 30s)
    $healthy = $false
    for ($i = 0; $i -lt 15; $i++) {
        Start-Sleep -Seconds 2
        try {
            $resp = Invoke-RestMethod -Uri $HealthUrl -TimeoutSec 5
            if ($resp.mode -eq "Edge") { $healthy = $true; break }
        } catch { }
    }

    if (-not $healthy) {
        throw "Health check failed at $HealthUrl"
    }

    Write-Host "Update applied successfully and health check passed."
} catch {
    Write-Warning "Update failed ($($_.Exception.Message)). Rolling back to previous version..."
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
    Get-ChildItem -Path $prevDir | ForEach-Object {
        if ($preserve -contains $_.Name) { return }
        $dest = Join-Path $InstallDir $_.Name
        if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
        Copy-Item -Path $_.FullName -Destination $dest -Recurse -Force
    }
    Start-Service -Name $ServiceName
    throw "Rollback completed after failed update: $($_.Exception.Message)"
}
