@echo off
rem run.bat — calistir. Once publish varsa onu (runtimesiz), yoksa portable dotnet ile.
cd /d "%~dp0"
if exist "%~dp0publish\nexVM.exe" (
  "%~dp0publish\nexVM.exe" %*
  exit /b %errorlevel%
)
set DOTNET=%~dp0tools\dotnet\dotnet.exe
if not exist "%DOTNET%" ( echo Once Build.bat calistirin. & exit /b 1 )
if exist "%~dp0nexVM\bin\Release\net10.0\nexVM.dll" (
  "%DOTNET%" run --project "%~dp0nexVM\nexVM.csproj" -c Release --no-build -- %*
) else (
  "%DOTNET%" run --project "%~dp0nexVM\nexVM.csproj" -c Release -- %*
)
