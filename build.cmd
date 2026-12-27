@echo off
rem Builds a standalone EXE (no .NET needed on the target PC). Requires .NET 10 SDK and internet access to NuGet.
cd /d "%~dp0"
dotnet publish src\App\App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
if errorlevel 1 (echo BUILD FAILED) else (echo OK: dist\FFmpegConverter.exe)
pause
