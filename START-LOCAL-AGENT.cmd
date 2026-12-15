@echo off
rem Starts a Runtime agent on this machine for development/testing, talking to the web app at http://localhost:5180.
rem Usage: START-LOCAL-AGENT.cmd deagent_xxxxxxxx   (the token shown once in Admin > Runtime Settings > Register agent)
rem The token is remembered in %ProgramData%\BI-NextGen\agent-token.txt so next time you can run it without arguments.
setlocal
set TOKENFILE=%ProgramData%\BI-NextGen\agent-token.txt
if not "%~1"=="" (
  if not exist "%ProgramData%\BI-NextGen" mkdir "%ProgramData%\BI-NextGen"
  > "%TOKENFILE%" echo %~1
)
if not exist "%TOKENFILE%" (
  echo Register an agent in Admin ^> Runtime Settings, then run: START-LOCAL-AGENT.cmd ^<token^>
  exit /b 1
)
set /p AGENT_TOKEN=<"%TOKENFILE%"
set Agent__ControlPlaneUrl=http://localhost:5180
set Agent__Token=%AGENT_TOKEN%
set Agent__Name=%COMPUTERNAME%-local
set Agent__WorkPath=%ProgramData%\BI-NextGen\agent\work
set Agent__OutputRoot=%ProgramData%\BI-NextGen\agent\output
echo Starting the Runtime agent against %Agent__ControlPlaneUrl% ... (Ctrl+C to stop)
dotnet run --project "%~dp0src\DataEngineering.Runtime\DataEngineering.Runtime.csproj"
