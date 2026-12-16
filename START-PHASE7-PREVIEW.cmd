@echo off
setlocal
rem The preview never adopts the machine-wide installation or its schedules.
set "BI_NEXTGEN_CONFIG=%LOCALAPPDATA%\Daxora\Phase7Preview\settings.json"
set "DataEngineering__DataPath=%LOCALAPPDATA%\Daxora\Phase7Preview\data"
set "DataEngineering__MetadataProvider=Files"
set "ASPNETCORE_URLS=http://127.0.0.1:55507"
set "ASPNETCORE_ENVIRONMENT=Production"
set "DOTNET_ENVIRONMENT=Production"
pushd "%~dp0"
if not exist "bin\phase7-preview\DataEngineering.Web.dll" (
  dotnet publish src\DataEngineering.Web -c Release -o bin\phase7-preview
  if errorlevel 1 exit /b 1
)
cd /d "%~dp0bin\phase7-preview"
echo Daxora ETL isolated preview at http://127.0.0.1:55507/
echo Open /setup on first use. Stop the preview with Ctrl+C.
dotnet DataEngineering.Web.dll --urls "%ASPNETCORE_URLS%" --DataEngineering:DataPath "%DataEngineering__DataPath%" --DataEngineering:MetadataProvider Files
popd
endlocal
