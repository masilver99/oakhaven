@echo off
cd /d "%~dp0"
if not defined Oakhaven__Port set "Oakhaven__Port=5188"
echo Open http://127.0.0.1:%Oakhaven__Port%/admin once the server is listening.
dotnet run --project src\Oakhaven.Web
if errorlevel 1 pause
