@echo off
rem Builds, tests and publishes release folders: publish\web and publish\agent (framework-dependent, .NET 8 runtime required).
call BUILD.cmd || exit /b 1
dotnet publish src\DataEngineering.Web -c Release -o publish\web --no-build || exit /b 1
dotnet publish src\DataEngineering.Runtime -c Release -o publish\agent --no-build || exit /b 1
rem The web server hands out one-click agent installers (Windows, Linux, Docker) built from this copy of the agent.
if exist publish\web\agent-package rmdir /s /q publish\web\agent-package
xcopy /e /i /q /y publish\agent publish\web\agent-package >nul || exit /b 1
echo.
echo Published to publish\web and publish\agent. See deploy\README-deploy.md.
