<#
  Installs the BI NextGen Data Engineering web server as a Windows service (Kestrel, HTTPS).
  Run as Administrator from the published web folder's parent:
    .\install-web.ps1 -Folder C:\BI\DataEngineering\web -DataPath D:\BIData -Url https://etl.corp.local:443 -CertThumbprint <thumbprint>
#>
param(
  [Parameter(Mandatory)] [string] $Folder,
  [Parameter(Mandatory)] [string] $DataPath,
  [string] $Url = "https://+:443",
  [string] $CertThumbprint,
  [string] $ServiceName = "BINextGenDataEngineering",
  [string] $Account = "NT SERVICE\BINextGenDataEngineering"
)
$ErrorActionPreference = "Stop"
$exe = Join-Path $Folder "DataEngineering.Web.exe"
if (-not (Test-Path $exe)) { throw "DataEngineering.Web.exe not found in $Folder. Run PUBLISH.cmd first." }
New-Item -ItemType Directory -Force -Path $DataPath | Out-Null

# Settings live in appsettings.Production.json next to the exe (never in the service command line).
$settings = @{
  DataEngineering = @{ DataPath = $DataPath }
  Kestrel = @{ Endpoints = @{ Https = @{ Url = $Url } } }
}
if ($CertThumbprint) {
  $settings.Kestrel.Endpoints.Https.Certificate = @{ Subject = ""; Store = "My"; Location = "LocalMachine"; AllowInvalid = $false; Thumbprint = $CertThumbprint }
}
$settings | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 (Join-Path $Folder "appsettings.Production.json")

# Upgrade: back up the platform before anything is replaced (metadata, keys, packages, run logs; SQL metadata is exported too).
if (Test-Path (Join-Path $DataPath "metadata")) {
  $backup = Join-Path $DataPath ("backups\installer-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".zip")
  & $exe --contentRoot $Folder --backup $backup
  if ($LASTEXITCODE -ne 0 -or -not (Test-Path $backup)) { throw "The backup before the upgrade failed; nothing was changed. Fix the error above and run the installer again." }
  Write-Host "Backup before upgrade: $backup"
}

if (Get-Service $ServiceName -ErrorAction SilentlyContinue) { Stop-Service $ServiceName; sc.exe delete $ServiceName | Out-Null; Start-Sleep 2 }
sc.exe create $ServiceName binPath= "`"$exe`" --contentRoot `"$Folder`"" start= delayed-auto obj= "$Account" DisplayName= "BI NextGen Data Engineering" | Out-Null
sc.exe description $ServiceName "Control plane: UI, scheduler and agent API." | Out-Null
sc.exe failure $ServiceName reset= 86400 actions= restart/10000/restart/30000/restart/60000 | Out-Null

# The virtual service account needs modify rights on the data folder only.
icacls $DataPath /grant "${Account}:(OI)(CI)M" | Out-Null
[Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Production", "Machine")
Start-Service $ServiceName
Write-Host "Installed and started $ServiceName. Open $Url and complete /setup. Health: $Url/healthz"
