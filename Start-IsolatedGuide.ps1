param([ValidateRange(1024,65535)][int]$Port=55524)
$ErrorActionPreference = "Stop"
# A new, local-only instance. Never reuse an existing metadata directory or installation settings.
$root = Join-Path ([IO.Path]::GetTempPath()) ("daxora-guide-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $root | Out-Null
$site = Join-Path $root "app"
$store = Join-Path $root "data"
$config = Join-Path $root "isolated.json"
@{DataEngineering=@{DataPath=$store;MetadataProvider="Files"};ConnectionStrings=@{Metadata=""}} |
    ConvertTo-Json | Set-Content -LiteralPath $config -Encoding utf8
$env:BI_NEXTGEN_CONFIG = $config
$env:DataEngineering__DataPath = $store
$env:DataEngineering__MetadataProvider = "Files"
$env:ASPNETCORE_ENVIRONMENT = "Production"
$env:DOTNET_ENVIRONMENT = "Production"
$env:ConnectionStrings__Metadata = $null
dotnet publish (Join-Path $PSScriptRoot "src/DataEngineering.Web") -c Release -o $site --no-restore
if ($LASTEXITCODE -ne 0) {throw "Publish failed. No application was started."}
$settings = Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
if ($settings.DataEngineering.DataPath -ne $store -or $settings.DataEngineering.MetadataProvider -ne "Files" -or (Test-Path -LiteralPath $store)) {throw "Expected a new private file store."}
Set-Location -LiteralPath $site
Write-Host "New isolated preview at http://127.0.0.1:$Port/setup"
Write-Host "Temporary data directory: $store"
dotnet DataEngineering.Web.dll --urls "http://127.0.0.1:$Port" --DataEngineering:DataPath $store --DataEngineering:MetadataProvider Files
