<#
  Installs a Runtime agent as a Windows service on a server that can reach your databases.
  Register the agent first in Admin > Runtime Settings and copy its token (shown once).
    .\install-agent.ps1 -Folder C:\BI\Agent -ControlPlaneUrl https://etl.corp.local -Name etl-prod-01 -Token deagent_xxx -OutputRoot D:\BIExports
#>
param(
  [Parameter(Mandatory)] [string] $Folder,
  [Parameter(Mandatory)] [string] $ControlPlaneUrl,
  [Parameter(Mandatory)] [string] $Name,
  [Parameter(Mandatory)] [string] $Token,
  [string] $OutputRoot = "D:\BIExports",
  [string] $ServiceName = "BINextGenAgent"
)
$ErrorActionPreference = "Stop"
$exe = Join-Path $Folder "DataEngineering.Runtime.exe"
if (-not (Test-Path $exe)) { throw "DataEngineering.Runtime.exe not found in $Folder. Run PUBLISH.cmd first." }
New-Item -ItemType Directory -Force -Path $OutputRoot, (Join-Path $Folder "work") | Out-Null
@{ Agent = @{ ControlPlaneUrl = $ControlPlaneUrl; Token = $Token; Name = $Name; WorkPath = (Join-Path $Folder "work"); OutputRoot = $OutputRoot; PollSeconds = 5 } } |
  ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 (Join-Path $Folder "appsettings.json")
# The token is a credential: only SYSTEM and Administrators may read the settings file.
icacls (Join-Path $Folder "appsettings.json") /inheritance:r /grant:r "SYSTEM:R" "Administrators:F" | Out-Null

if (Get-Service $ServiceName -ErrorAction SilentlyContinue) { Stop-Service $ServiceName; sc.exe delete $ServiceName | Out-Null; Start-Sleep 2 }
sc.exe create $ServiceName binPath= "`"$exe`" --contentRoot `"$Folder`"" start= delayed-auto DisplayName= "BI NextGen Runtime Agent ($Name)" | Out-Null
sc.exe failure $ServiceName reset= 86400 actions= restart/10000/restart/30000/restart/60000 | Out-Null
Start-Service $ServiceName
Write-Host "Agent $Name installed. It appears as Online in Admin > Runtime Settings within a minute."
