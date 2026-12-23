# Medix Core Deployment & Installers

## 1. Build self-contained packages
```powershell
pwsh -File deploy/build-installers.ps1 -Version 1.0.0
```
Outputs to `deploy/out/`:
- `edge/` — self-contained `win-x64` `Medix.Web`
- `print-agent/` — self-contained `win-x64` `Medix.PrintAgent`
- `medix-edge-1.0.0.zip` + `latest.json` (drop into Cloud `releases/` folder for Edge auto-update)
- `installers/` — Inno Setup `.exe` installers (when `iscc.exe` is installed)

## 2. Install Edge on a branch PC (Administrator)
```powershell
pwsh -File deploy/install-edge.ps1 -SqlInstance ".\MEDIX" -BackupDir "D:\MedixBackups"
```
Then open `http://localhost:5080/Sync/Sync/Activate`, enter the Cloud URL + one-time activation code from `/Sync/Sync` on Cloud.

## 3. Apply a staged Edge update (with zero open shifts)
```powershell
pwsh -File deploy/apply-update.ps1 -ZipPath "C:\Medix\Edge\updates\staging\medix-edge-1.0.1.zip"
```
Automatically backs up the previous binaries, runs a health check against `/api/system/info`, and rolls back if startup fails.

## 4. Disaster Recovery (restore from Cloud)
1. Reinstall SQL Server Express + `Medix.Edge` on the new PC.
2. On Cloud (`/Sync/Sync`), generate a new activation code for the branch.
3. Activate on the new Edge PC — Bootstrap downloads all platform, shared, and branch data, rebuilds `stock_balances`, and restores `document_sequences`.

## 5. Run full-scale load benchmark (50k products / 1M movements / 3 cashiers)
```powershell
$env:MEDIX_RUN_FULL_LOAD = "1"
dotnet test src/backend -c Release --filter "Full_scale_50k_products_1m_movements_3_cashiers_benchmark"
```
