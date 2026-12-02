@echo off
rem NexOS/vos/build_vos.bat — Vortex moduler derleme: Kernel + TTY + Setup.
rem Sira: font -^> kernel -^> kimg -^> tty -^> fsdata -^> setup.
rem Uretimler (gen_*.vos) commitlenmez, tipki font.inc/fs.inc gibi.
setlocal
cd /d "%~dp0..\.."
set DOTNET=%~dp0..\..\tools\dotnet\dotnet.exe
if not exist "%DOTNET%" ( echo Once Build.bat calistirin. & exit /b 1 )
"%DOTNET%" build "%~dp0..\..\SetupMedia\SetupMedia.csproj" -c Release --nologo -v q
if errorlevel 1 exit /b 1
set SM="%~dp0..\..\SetupMedia\bin\Release\net10.0\SetupMedia.dll"
set VOS=%~dp0
"%DOTNET%" %SM% --dump-font "%VOS%gen_font.vos"
if errorlevel 1 exit /b 1
"%DOTNET%" %SM% --vos "%VOS%Kernel.vos" --out "%~dp0..\..\Slots\__kern.tmp.floppy" --load 0x4000 --label NEXOSKRN
if errorlevel 1 exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\gen_kernel_inc.ps1" -Floppy "%~dp0..\..\Slots\__kern.tmp.floppy" -Out "%VOS%gen_kimg.vos"
if errorlevel 1 exit /b 1
"%DOTNET%" %SM% --vos "%VOS%Tty.vos" --out "%~dp0..\..\Slots\__tty.tmp.floppy" --load 0x7000 --label NEXOSTTY
if errorlevel 1 exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\pack_fs.ps1" -TtyFloppy "%~dp0..\..\Slots\__tty.tmp.floppy" -TreeDir "%~dp0..\System.bin" -FontInc "%VOS%gen_font.vos" -KernelFloppy "%~dp0..\..\Slots\__kern.tmp.floppy" -Out "%VOS%gen_fs.vos"
if errorlevel 1 exit /b 1
del "%~dp0..\..\Slots\__tty.tmp.floppy"
del "%~dp0..\..\Slots\__kern.tmp.floppy"
"%DOTNET%" %SM% --vos "%VOS%Setup.vos" --out "%~dp0..\..\Slots\SLOT3.nexos_setup.floppy" --load 0x5000 --label NEXOSSETUP
if errorlevel 1 exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -Command "$d=[IO.File]::ReadAllBytes('%~dp0..\..\Slots\SLOT3.nexos_setup.floppy'); $len=[int]$d[516]-bor([int]$d[517]-shl 8)-bor([int]$d[518]-shl 16); if (0x5000+$len -gt 0xFE00) { throw ('setup MMIO ile cakisiyor: len='+ $len) }; Write-Host ('setup-vos OK: len='+ $len)"
if errorlevel 1 exit /b 1
echo TAMAM: Slots\SLOT3.nexos_setup.floppy (Vortex moduler)
