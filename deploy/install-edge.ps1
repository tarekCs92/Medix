<#
.SYNOPSIS
    Installs Medix Edge Server as a native Windows Service connected to SQL Server Express (MEDIX).
.NOTES
    Run as Administrator.
#>
param(
    [string]$InstallDir = "C:\Medix\Edge",
    [string]$BackupDir = "C:\Medix\Backups",
    [string]$SqlInstance = ".\MEDIX",
    [string]$DatabaseName = "MedixEdge",
    [string]$ServiceName = "MedixEdge",
    [int]$Port = 5080,
    [string]$SqlExpressSetupPath = ""
)

$ErrorActionPreference = "Stop"

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run install-edge.ps1 as Administrator."
}

# 1. Check/install SQL Server Express instance if installer provided and service missing.
$sqlSvcName = if ($SqlInstance -like "*\*") { "MSSQL`$" + $SqlInstance.Split('\')[1] } else { "MSSQLSERVER" }
if (-not (Get-Service -Name $sqlSvcName -ErrorAction SilentlyContinue)) {
    if ($SqlExpressSetupPath -and (Test-Path $SqlExpressSetupPath)) {
        Write-Host "Installing SQL Server Express instance '$SqlInstance' silently..."
        $instanceName = if ($SqlInstance -like "*\*") { $SqlInstance.Split('\')[1] } else { "MSSQLSERVER" }
        & $SqlExpressSetupPath /QS /ACTION=Install /FEATURES=SQLENGINE /INSTANCENAME=$instanceName `
            /SQLSVCACCOUNT="NT Service\$sqlSvcName" /SQLSYSADMINACCOUNTS="BUILTIN\Administrators" `
            /ADDCURRENTUSERASSQLADMIN=True /TCPENABLED=1 /IACCEPTSQLSERVERLICENSETERMS
        if ($LASTEXITCODE -ne 0) { throw "SQL Server Express setup failed with exit code $LASTEXITCODE." }
    } else {
        Write-Warning "SQL Server service '$sqlSvcName' was not found. Make sure SQL Server Express is installed before starting $ServiceName."
    }
}

# 2. Ensure directories exist.
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
New-Item -ItemType Directory -Path $BackupDir -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $InstallDir "logs") -Force | Out-Null

# 3. Generate appsettings.Production.json from template if missing (never overwrites existing secret).
$prodConfigPath = Join-Path $InstallDir "appsettings.Production.json"
$templatePath = Join-Path $PSScriptRoot "appsettings.Edge.template.json"
if (-not (Test-Path $prodConfigPath) -and (Test-Path $templatePath)) {
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $keyBytes = New-Object byte[] 48
    $rng.GetBytes($keyBytes)
    $secret = [Convert]::ToBase64String($keyBytes)

    $json = Get-Content $templatePath -Raw
    $json = $json.Replace("__REPLACE_WITH_48_BYTE_SECRET__", $secret)
    $json = $json.Replace("http://0.0.0.0:5080", "http://0.0.0.0:$Port")
    $json = $json.Replace("Server=.\\MEDIX;Database=MedixEdge;", "Server=$($SqlInstance.Replace('\','\\'));Database=$DatabaseName;")
    $json = $json.Replace("D:\\MedixBackups", $BackupDir.Replace('\','\\'))
    Set-Content -Path $prodConfigPath -Value $json -Encoding UTF8
    Write-Host "Generated $prodConfigPath with a random 48-byte JWT signing key."
}

# 4. Windows Firewall rule for LAN POS terminals.
$fwRule = "Medix Edge LAN ($Port)"
if (-not (Get-NetFirewallRule -DisplayName $fwRule -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName $fwRule -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow | Out-Null
    Write-Host "Added firewall rule: $fwRule"
}

# 5. Register native Windows Service.
$exePath = Join-Path $InstallDir "Medix.Web.exe"
if (-not (Test-Path $exePath)) {
    throw "Medix.Web.exe not found in '$InstallDir'. Publish the self-contained build there first."
}

if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 2
}

$binPath = "`"$exePath`" --environment Production"
sc.exe create $ServiceName binPath= $binPath start= auto DisplayName= "Medix Core Edge Server" | Out-Null
sc.exe description $ServiceName "Medix Core offline-first pharmacy ERP/POS branch server." | Out-Null
sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/15000/restart/60000 | Out-Null
Start-Service -Name $ServiceName
Write-Host "Service '$ServiceName' installed and started. Open http://localhost:$Port/Sync/Sync/Activate to activate this branch."
