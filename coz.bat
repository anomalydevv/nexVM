@echo off
rem coz.bat — sifreli GitHub kasasini acar. Sifre bu dosyada YAZMAZ.
rem Ilk kullanimda kurulum yapar (sifre+token sorar), sonrakilerde sifre sorar.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0auth\auth.ps1" %*
