@echo off
rem Builds build\dist\Setup.exe and build\dist\Portable.exe. Needs only Windows.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File app\build.ps1 || goto bad
echo.
echo DONE: build\dist
if not "%NOPAUSE%"=="1" pause
exit /b 0
:bad
echo FAILED
if not "%NOPAUSE%"=="1" pause
exit /b 1
