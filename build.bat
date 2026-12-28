@echo off
rem Builds build\dist\Setup.exe and build\dist\Portable.exe
cd /d "%~dp0"
set PYTHONUTF8=1
python -m pip install -r requirements.txt || goto bad
powershell -NoProfile -ExecutionPolicy Bypass -File app\bridge\build.ps1 || goto bad
powershell -NoProfile -ExecutionPolicy Bypass -File app\fax\build.ps1 || goto bad
call :make Setup || goto bad
call :make Portable --add-data "%~dp0app\bridge\portable.txt;bridge" || goto bad
echo.
echo DONE: build\dist
if not "%NOPAUSE%"=="1" pause
exit /b 0
:bad
echo FAILED
if not "%NOPAUSE%"=="1" pause
exit /b 1
:make
set "b=%~dp0app\bridge"
python -m PyInstaller --noconfirm --onefile --windowed --name %1 --icon "%b%\app.ico" --version-file "%~dp0tools\version.txt" --collect-data customtkinter --add-data "%b%\HfpBridge.exe;bridge" --add-data "%b%\Voice.exe;bridge" --add-data "%b%\Fax.exe;bridge" --add-data "%b%\AppxManifest.xml;bridge" --add-data "%b%\logo.png;bridge" --add-data "%b%\app.ico;bridge" --add-data "%~dp0app\web;web" --add-data "%~dp0app\whatsnew.txt;." %2 %3 --paths app --distpath build\dist --workpath build\%1 --specpath build\%1 app\main.py
exit /b %errorlevel%
