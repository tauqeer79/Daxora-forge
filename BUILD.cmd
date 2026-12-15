@echo off
rem Restore, build and run the tests. Requires the .NET 8 SDK and access to nuget.org (or your internal feed).
dotnet restore BI.NextGen.DataEngineering.sln || exit /b 1
dotnet build BI.NextGen.DataEngineering.sln --no-restore -c Release || exit /b 1
dotnet run --project tests\DataEngineering.Tests -c Release --no-build || exit /b 1
echo.
echo Build and tests succeeded. Start the app with:  dotnet run --project src\DataEngineering.Web
