@echo off
rem Build.bat — portable derleme. Derleyici: proje dizinindeki tools\dotnet.
rem Ilk calismada SDK otomatik iner (admin gerekmez). Cikti: publish\nexVM.exe
setlocal
cd /d "%~dp0"
set DOTNET=%~dp0tools\dotnet\dotnet.exe
if not exist "%DOTNET%" (
  echo [1/4] Portable .NET indiriliyor...
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\get-dotnet.ps1" -InstallDir "%~dp0tools\dotnet"
  if not exist "%DOTNET%" ( echo HATA: dotnet kurulamadi & exit /b 1 )
)
echo [2/4] nexVM derleniyor...
"%DOTNET%" build "%~dp0nexVM\nexVM.csproj" -c Release --nologo -v q
if errorlevel 1 exit /b 1
echo [3/4] SetupMedia + BIOS rom...
"%DOTNET%" build "%~dp0SetupMedia\SetupMedia.csproj" -c Release --nologo -v q
if errorlevel 1 exit /b 1
"%DOTNET%" "%~dp0SetupMedia\bin\Release\net10.0\SetupMedia.dll" --bios "%~dp0X_BIOS\bios_main.asmb" --bios-out "%~dp0X_BIOS\Bios.rom"
if errorlevel 1 exit /b 1
echo [4/4] Portable exe paketleniyor...
"%DOTNET%" publish "%~dp0nexVM\nexVM.csproj" -c Release -r win-x64 --self-contained -o "%~dp0publish" --nologo -v q
if errorlevel 1 exit /b 1
echo TAMAM: publish\nexVM.exe - kurulum gerektirmez, tasiyabilirsiniz.
