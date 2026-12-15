# Verify exported publication evidence in a new, isolated PostgreSQL database.
# psql, createdb and the usual PGHOST/PGPORT/PGUSER credentials must be available.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$evidence=(Resolve-Path -LiteralPath $EvidenceDirectory).Path
$db='daxora_restore_'+[guid]::NewGuid().ToString('N').Substring(0,12)
& createdb --maintenance-db=postgres $db
if($LASTEXITCODE){throw "Could not create isolated database $db"}
function Quote-Identifier([string]$name) { return '"' + $name.Replace('"','""') + '"' }
function Scalar([string]$sql) {
    $result= & psql --no-psqlrc --no-align --tuples-only --set ON_ERROR_STOP=1 --dbname $db --command $sql
    if($LASTEXITCODE){throw "Verification query failed"}
    return ([string]$result).Trim()
}
$results=@()
foreach($folder in Get-ChildItem -LiteralPath $evidence -Directory) {
    $dump=Join-Path $folder.FullName 'published-warehouse.sql'
    if(!(Test-Path -LiteralPath $dump)){continue}
    & psql --no-psqlrc --quiet --set ON_ERROR_STOP=1 --dbname $db --file $dump | Out-Null
    if($LASTEXITCODE){throw "Restore failed for $($folder.Name)"}
    $metadata=Get-ChildItem -LiteralPath $folder.FullName -File | Where-Object Name -in 'publication.json','constellation.json','snapshots.json','native-publication.json' | Select-Object -First 1
    $model=Get-Content -LiteralPath $metadata.FullName -Raw | ConvertFrom-Json
    $schema=Quote-Identifier $model.destination
    $check=@()
    foreach($table in $model.Manifests | Where-Object {$_.Semantics.Role -in 'Fact','Dimension','DateDimension'} | Select-Object -Expand DestinationTable -Unique) {
        $quoted=Quote-Identifier $table
        $check+= [pscustomobject]@{ Table=$table; Rows=[long](Scalar "select count(*) from $schema.$quoted") }
    }
    if($metadata.Name -eq 'publication.json') {
        $fact=$model.Manifests | Where-Object {$_.Semantics.Role -eq 'Fact'} | Select-Object -First 1
        $table=Quote-Identifier $fact.DestinationTable
        $pipeline=Get-Content (Join-Path $folder.FullName 'pipelines.json') -Raw | ConvertFrom-Json | Where-Object {$_.Id -eq $fact.PipelineId}
        $key=Quote-Identifier (($pipeline.Columns | Where-Object SourceName -eq event_id).TargetName)
        $amount=Quote-Identifier (($pipeline.Columns | Where-Object SourceName -eq amount).TargetName)
        $loaded=[decimal]::Parse((Scalar "select sum($amount) from $schema.$table"),[cultureinfo]::InvariantCulture)
        $count=[long](Scalar "select count(distinct $key) from $schema.$table")
        $expectedRows=(Get-Content (Join-Path $folder.FullName 'warehouse-rows.json') -Raw | ConvertFrom-Json).Length
        if($loaded -ne $model.ExpectedFinal -or $count -ne $expectedRows){throw "Restored fact differs in $($folder.Name)"}
    }
    elseif($metadata.Name -eq 'constellation.json') {
        $plans=Get-Content (Join-Path $folder.FullName 'pipelines.json') -Raw | ConvertFrom-Json
        foreach($case in @(@('payroll_line','gross_amount','slip',4,[decimal]2500),@('benefit_payment','amount','voucher',3,[decimal]17))) {
            $plan=$plans | Where-Object {$_.Source.ObjectPath.EndsWith('.'+$case[0]) -and $_.WarehouseSemantics.Role -eq 'Fact'}
            $table=Quote-Identifier $plan.Target.Table
            $measure=Quote-Identifier (($plan.Columns | Where-Object SourceName -eq $case[1]).TargetName)
            $id=Quote-Identifier (($plan.Columns | Where-Object SourceName -eq $case[2]).TargetName)
            if([long](Scalar "select count(*) from $schema.$table") -ne $case[3] -or
               [long](Scalar "select count(distinct $id) from $schema.$table") -ne $case[3] -or
               [decimal]::Parse((Scalar "select sum($measure) from $schema.$table"),[cultureinfo]::InvariantCulture) -ne $case[4]) {
                throw "Restored $($case[0]) failed independent grain or amount checks"
            }
        }
    }
    elseif($metadata.Name -eq 'snapshots.json') {
        $plans=Get-Content (Join-Path $folder.FullName 'pipelines.json') -Raw | ConvertFrom-Json
        $position=$plans | Where-Object {$_.WarehouseSemantics.Role -eq 'Fact' -and $_.WarehouseSemantics.FactPattern -eq 'Snapshot candidate'}
        $table=Quote-Identifier $position.Target.Table
        $measure=Quote-Identifier (($position.Columns | Where-Object SourceName -eq quantity).TargetName)
        $date=Quote-Identifier (($position.Columns | Where-Object SourceName -eq as_of).TargetName)
        foreach($day in @(@('2025-12-30',16),@('2025-12-31',17))) {
            if([decimal]::Parse((Scalar "select sum($measure) from $schema.$table where $date = DATE '$($day[0])'"),[cultureinfo]::InvariantCulture) -ne $day[1]) {
                throw "Restored inventory balance differs on $($day[0])"
            }
        }
        $inspection=$plans | Where-Object {$_.WarehouseSemantics.Role -eq 'Fact' -and $_.WarehouseSemantics.FactPattern -eq 'Factless occurrence'}
        $table=Quote-Identifier $inspection.Target.Table
        if([long](Scalar "select count(*) from $schema.$table") -ne 3){throw 'Restored inspection grain differs'}
    }
    elseif($metadata.Name -eq 'native-publication.json') {
        $pipeline=Get-Content (Join-Path $folder.FullName 'pipelines.json') -Raw | ConvertFrom-Json | Where-Object {$_.WarehouseSemantics.Role -eq 'Fact'}
        $table=Quote-Identifier $pipeline.Target.Table
        $key=Quote-Identifier (($pipeline.Columns | Where-Object SourceName -eq invoice_id).TargetName)
        $amount=Quote-Identifier (($pipeline.Columns | Where-Object SourceName -eq amount).TargetName)
        $expected=if($folder.Name -eq 'dremio'){@(@(11,12.50),@(12,-2),@(13,3.75))}else{@(@(11,13.50),@(12,-2),@(13,3.75),@(14,4.25))}
        if([long](Scalar "select count(*) from $schema.$table") -ne $expected.Count){throw "Unexpected restored invoice count for $($folder.Name)"}
        foreach($invoice in $expected) {
            $value=Scalar "select $amount from $schema.$table where $key=$($invoice[0])"
            if([decimal]::Parse($value,[cultureinfo]::InvariantCulture) -ne $invoice[1]){throw "Restored invoice $($invoice[0]) has the wrong amount in $($folder.Name)"}
        }
    }
    $results+= [pscustomobject]@{ Domain=$folder.Name; Schema=$model.destination; Tables=$check; DumpSha256=(Get-FileHash $dump).Hash }
}
[pscustomobject]@{ Database=$db; Restored=$results } | ConvertTo-Json -Depth 6
