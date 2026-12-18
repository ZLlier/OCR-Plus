@echo off
setlocal
cd /d "%~dp0.."

rem Prefer dotnet installed to user-local dir (this machine has no system SDK)
set "LOCAL_DOTNET=%LOCALAPPDATA%\Microsoft\dotnet"
if exist "%LOCAL_DOTNET%\dotnet.exe" set "PATH=%LOCAL_DOTNET%;%PATH%"

echo ===== Publishing OCR+ (self-contained single file, win-x64) =====
dotnet publish src\OCRPlus\OCRPlus.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true ^
  -o publish
if errorlevel 1 goto :err

echo.
echo Done: publish\OCRPlus.exe
echo Note: end users do NOT need .NET runtime; config.json is created next to the exe.
goto :eof

:err
echo.
echo Publish failed
exit /b 1
