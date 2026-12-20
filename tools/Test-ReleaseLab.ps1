# Run in a dedicated pwsh process. Never use inherited installation settings.
[CmdletBinding()]
param(
 [Parameter(Mandatory)][string]$Lab,
 [Parameter(Mandatory)][string]$PgDirectory,
 [Parameter(Mandatory)][string]$PgSecret,
 [Parameter(Mandatory)][ValidateRange(1025,65535)][int]$Port,
 [Parameter(Mandatory)][ValidatePattern('^DxReal_[0-9a-f]{8}$')][string]$Instance,
 [Parameter(Mandatory)][string]$Python,
 [string]$Browser="$env:ProgramFiles/Google/Chrome/Application/chrome.exe",
 [string]$Psql="$env:ProgramFiles/PostgreSQL/18/bin/psql.exe",
 [switch]$RequireCdc
)
$ErrorActionPreference='Stop'
$failed=[Collections.Generic.List[string]]::new()
function Test-Gate($Name,[scriptblock]$Probe) {
 try {if(!(& $Probe)){throw 'unavailable'};Write-Host "PASS $Name"}
 catch {$failed.Add($Name);Write-Host "BLOCKED $Name"}
}
$root=(Resolve-Path -LiteralPath $Lab).Path
Test-Gate 'Persistent local build directory outside Temp' {
 $root.StartsWith("$env:LOCALAPPDATA\DaxoraIsolated", [StringComparison]::OrdinalIgnoreCase) -and
 !(Get-Item -LiteralPath $root).LinkType
}
if($failed.Count){throw 'Unsafe build directory'}
Test-Gate 'Storage for two builds and fixtures (10 GiB)' { (Get-Item $root).PSDrive.Free -ge 10GB }
Test-Gate 'Available memory (4 GiB)' {(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory -ge 4MB}
Test-Gate 'No inherited application or worker settings' {
 !(Get-ChildItem Env: | Where-Object Name -Match '^(BI_NEXTGEN_CONFIG$|DataEngineering__|ConnectionStrings__|DAXORAINSIGHT_PG_|DAXORAINSIGHT_INTEGRATION_|SQLSERVER_TEST_|PG_TEST_)')
}
foreach($component in 'Web','Runtime'){
 $dir=Join-Path $root $component
 Test-Gate "$component deployment, SQL Server runtime and PostgreSQL driver" {
  foreach($file in "DataEngineering.$component.dll",'Microsoft.Data.SqlClient.dll','Npgsql.dll','runtimes/win/lib/net8.0/Microsoft.Data.SqlClient.dll'){
   $null=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $dir $file))
  }
  $deps=Get-Content "$dir/DataEngineering.$component.deps.json" -Raw|ConvertFrom-Json -AsHashtable
  ($deps.libraries.Keys -like 'Microsoft.Data.SqlClient/*').Count -eq 1 -and (Test-Path "$dir/DataEngineering.$component.runtimeconfig.json")
 }
}
Test-Gate 'SQL Server ODBC 18 x64' { [bool](Get-OdbcDriver -Name 'ODBC Driver 18 for SQL Server' -Platform '64-bit') }
Test-Gate 'Authenticated isolated PostgreSQL directory and loopback binding' {
 $old=$env:PGPASSWORD
 try {
  $env:PGPASSWORD=[Net.NetworkCredential]::new('',(Get-Content -LiteralPath $PgSecret -Raw|ConvertTo-SecureString)).Password
  $path=& $Psql -X -w -h 127.0.0.1 -U postgres -d postgres -p $Port -Atc "select current_setting('data_directory') where inet_server_addr()='127.0.0.1'" 2>$null
  $LASTEXITCODE -eq 0 -and $path -eq (Resolve-Path $PgDirectory).Path.Replace('\','/')
 }finally{$env:PGPASSWORD=$old}
}
Test-Gate 'LocalDB Windows authentication' {
 $result=& sqlcmd -S "(localdb)\$Instance" -E -C -b -W -h -1 -l 5 -Q "SET NOCOUNT ON; SELECT CONVERT(int,SERVERPROPERTY('IsLocalDB'))" 2>$null
 $LASTEXITCODE -eq 0 -and $result -eq '1'
}
if($RequireCdc){Test-Gate 'CDC requires a separate CDC-capable SQL Server fixture' {
 $edition=& sqlcmd -S "(localdb)\$Instance" -E -C -b -W -h -1 -l 5 -Q "SET NOCOUNT ON; SELECT CONVERT(int,SERVERPROPERTY('EngineEdition'))" 2>$null
 $LASTEXITCODE -eq 0 -and $edition -in '2','3'
}}
Test-Gate 'Playwright launches Chromium' {
 & $Python -c 'from playwright.sync_api import sync_playwright;import sys;p=sync_playwright().start();b=p.chromium.launch(executable_path=sys.argv[1]);b.close();p.stop()' $Browser 2>$null
 $LASTEXITCODE -eq 0
}
Test-Gate 'GovAI authenticated warehouse model catalog' {
 $uri=[uri]$env:ReportStudio__Ai__Endpoint
 if($uri.Scheme -ne 'https' -or $uri.Host -ne 'llmapi.govai.ae' -or !$env:ReportStudio__Ai__ApiKey){return $false}
 $catalog=Invoke-RestMethod 'https://llmapi.govai.ae/models' -Headers @{Authorization="Bearer $env:ReportStudio__Ai__ApiKey"} -MaximumRedirection 0 -TimeoutSec 10
 $catalog.data.id -contains 'deepseek-v4.1-flash'
}
if($failed.Count){throw "Regression blocked by $($failed.Count) prerequisite(s)"}

