# Run the named PostgreSQL end-to-end tests and export their actual databases.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Port
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$runner=Join-Path $repo 'tests/DataEngineering.Tests/bin/Release/net8.0/DataEngineering.Tests.dll'
if(!(Test-Path -LiteralPath $runner)){throw 'Build the Release test project before running the export.'}
foreach($command in 'dotnet','pg_dump','psql','createdb'){Get-Command $command -ErrorAction Stop | Out-Null}
$output=[IO.Path]::GetFullPath($EvidenceDirectory)
if(Test-Path -LiteralPath $output){throw 'Choose a new output directory so earlier evidence is preserved.'}
$warehouse=Join-Path $output 'warehouse'
[IO.Directory]::CreateDirectory($warehouse) | Out-Null
$settings=@{PGHOST='127.0.0.1';PGPORT="$Port";PGUSER='daxora';DAXORA_PHASE2_PG_PORT="$Port";DAXORA_WAREHOUSE_EVIDENCE=$warehouse;DAXORA_WIDE_WAREHOUSE='1'}
$previous=@{}
foreach($key in (@($settings.Keys)+@('TEST_FILTER','DAXORA_WAREHOUSE_SEED','DAXORA_VOLUME_ROWS'))){$previous[$key]=[Environment]::GetEnvironmentVariable($key)}
try {
    foreach($key in $settings.Keys){[Environment]::SetEnvironmentVariable($key,$settings[$key])}
    [Environment]::SetEnvironmentVariable('DAXORA_WAREHOUSE_SEED',$null)
    [Environment]::SetEnvironmentVariable('DAXORA_VOLUME_ROWS',$null)
    $cases=[ordered]@{laboratory='warehouse publication 1 -';insurance='warehouse publication 2 -';purchasing='warehouse publication 4 -';logistics='warehouse publication 10 -';industrial='warehouse publication 50 -';treasury='warehouse publication currency';compensation='compensation constellation';inventory='inventory snapshot grain'}
    foreach($domain in $cases.Keys) {
        $env:TEST_FILTER=$cases[$domain]
        $log=Join-Path $output "$domain.log"
        & dotnet $runner *> $log
        if($LASTEXITCODE -ne 0 -or !(Select-String -Quiet -LiteralPath $log -Pattern '^1 passed, 0 failed, 0 skipped, 0 partial$')){throw "Incomplete $domain publication. See $log."}
        $folder=Join-Path $warehouse $domain
        $metadata=Get-ChildItem -LiteralPath $folder -File | Where-Object Name -in 'publication.json','constellation.json','snapshots.json' | Select-Object -First 1
        if(!$metadata){throw "Missing published manifest for $domain"}
        $model=Get-Content -LiteralPath $metadata.FullName -Raw | ConvertFrom-Json
        foreach($schema in @($model.source,$model.destination)){if($schema -notmatch '^[A-Za-z_][A-Za-z0-9_]+$'){throw "Invalid generated schema name in $domain"}}
        $dump=Join-Path $folder 'published-warehouse.sql'
        & pg_dump --dbname=postgres --no-owner --no-privileges "--schema=$($model.source)" "--schema=$($model.destination)" "--file=$dump"
        if($LASTEXITCODE -ne 0){throw "Export failed for $domain"}
    }
    & (Join-Path $PSScriptRoot 'Verify-WarehouseExports.ps1') -EvidenceDirectory $warehouse | Set-Content (Join-Path $output 'restore-verification.json')
    Write-Output "Exported and verified $($cases.Count) source and destination fixtures in $output"
}
finally {
    foreach($key in $previous.Keys){[Environment]::SetEnvironmentVariable($key,$previous[$key])}
}
