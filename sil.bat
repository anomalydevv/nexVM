@echo off
rem sil.bat — kasadaki sifreli dosyalari ve giris kalintilarini siler.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0auth\auth.ps1" -Mode clear
del /q "%~dp0auth\github.dat" "%~dp0auth\verifier.txt" 2>nul
echo Silindi.
