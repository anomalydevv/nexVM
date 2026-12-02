@echo off
rem NexOS/build.bat — font + kernel + TTY + FS paketi + setup derle + floppy yaz.
rem 1) font.inc 2) kernel.asmb (0x4000) -> kernel.inc 3) TTY.asmb (0x7000) +
rem    System.bin agaci + font.inc -> fs.inc 4) setup.asmb (0x5000) -> SLOT3 floppy.
setlocal
cd /d "%~dp0.."
set DOTNET=%~dp0..\tools\dotnet\dotnet.exe
if not exist "%DOTNET%" ( echo Once Build.bat calistirin. & exit /b 1 )
"%DOTNET%" build "%~dp0..\SetupMedia\SetupMedia.csproj" -c Release --nologo -v q
if errorlevel 1 exit /b 1
set SM="%~dp0..\SetupMedia\bin\Release\net10.0\SetupMedia.dll"
"%DOTNET%" %SM% --dump-font "%~dp0font.inc"
if errorlevel 1 exit /b 1
"%DOTNET%" %SM% --asm "%~dp0kernel.asmb" --out "%~dp0..\Slots\__kern.tmp.floppy" --load 0x4000 --label NEXOSKRN
if errorlevel 1 exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0gen_kernel_inc.ps1" -Floppy "%~dp0..\Slots\__kern.tmp.floppy" -Out "%~dp0kernel.inc"
if errorlevel 1 exit /b 1
"%DOTNET%" %SM% --asm "%~dp0System.bin\TTY.asm" --out "%~dp0..\Slots\__tty.tmp.floppy" --load 0x7000 --label NEXOSTTY
if errorlevel 1 exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pack_fs.ps1" -TtyFloppy "%~dp0..\Slots\__tty.tmp.floppy" -TreeDir "%~dp0System.bin" -FontInc "%~dp0font.inc" -KernelFloppy "%~dp0..\Slots\__kern.tmp.floppy" -Out "%~dp0fs.inc"
if errorlevel 1 exit /b 1
del "%~dp0..\Slots\__tty.tmp.floppy"
del "%~dp0..\Slots\__kern.tmp.floppy"
"%DOTNET%" %SM% --asm "%~dp0setup.asmb" --out "%~dp0..\Slots\SLOT3.nexos_setup.floppy" --load 0x5000 --label NEXOSSETUP
if errorlevel 1 exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -Command "$d=[IO.File]::ReadAllBytes('%~dp0..\Slots\SLOT3.nexos_setup.floppy'); $len=[int]$d[516]-bor([int]$d[517]-shl 8)-bor([int]$d[518]-shl 16); if (0x5000+$len -gt 0xFE00) { throw ('setup MMIO ile cakisiyor: len='+ $len) }; Write-Host ('setup OK: len='+ $len)"
if errorlevel 1 exit /b 1
echo TAMAM: Slots\SLOT3.nexos_setup.floppy
