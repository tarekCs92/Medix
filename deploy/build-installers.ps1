<#
.SYNOPSIS
    Publishes self-contained win-x64 builds of Medix.Web (Edge) and Medix.PrintAgent,
    and compiles Inno Setup installers if iscc.exe is available.
#>
param(
    [string]$Version = "1.0.0",
    [string]$OutputRoot = "$PSScriptRoot\out"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path $PSScriptRoot -Parent
$edgeOut = Join-Path $OutputRoot "edge"
$agentOut = Join-Path $OutputRoot "print-agent"

New-Item -ItemType Directory -Path $edgeOut -Force | Out-Null
New-Item -ItemType Directory -Path $agentOut -Force | Out-Null

Write-Host "Publishing Medix.Web (win-x64 self-contained)..."
dotnet publish "$repoRoot\src\backend\src\Medix.Web\Medix.Web.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -o $edgeOut
if ($LASTEXITCODE -ne 0) { throw "Medix.Web publish failed." }

Write-Host "Publishing Medix.PrintAgent (win-x64 self-contained)..."
dotnet publish "$repoRoot\src\agent\Medix.PrintAgent\Medix.PrintAgent.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -o $agentOut
if ($LASTEXITCODE -ne 0) { throw "Medix.PrintAgent publish failed." }

# Produce Edge release zip + SHA-256 + latest.json manifest for auto-update hosting.
$zipName = "medix-edge-$Version.zip"
$zipPath = Join-Path $OutputRoot $zipName
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path "$edgeOut\*" -DestinationPath $zipPath -CompressionLevel Optimal
$sha = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest = @{
    version = $Version
    fileName = $zipName
    sha256 = $sha
    releaseNotes = "Medix Edge $Version"
    minSupportedVersion = $null
    publishedAtUtc = (Get-Date).ToUniversalTime().ToString("O")
} | ConvertTo-Json
Set-Content -Path (Join-Path $OutputRoot "latest.json") -Value $manifest -Encoding UTF8
Write-Host "Created update package: $zipPath (sha256: $sha)"

# Compile Inno Setup installers if installed.
$iscc = Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if ($iscc) {
    & $iscc "/DAppVersion=$Version" "/DSourceDir=$edgeOut" "$PSScriptRoot\installers\Medix.Edge.iss"
    & $iscc "/DAppVersion=$Version" "/DSourceDir=$agentOut" "$PSScriptRoot\installers\Medix.PrintAgent.iss"
} else {
    Write-Warning "Inno Setup (iscc.exe) not found. Self-contained publish folders and update zip are ready in '$OutputRoot'."
}
