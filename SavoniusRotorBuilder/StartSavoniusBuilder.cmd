@echo off
setlocal
rem Builds the desktop app and opens its embedded dashboard. No local web server is used.
rem Change SWAPI if SolidWorks is installed in another folder.
set "SWAPI=C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\api\redist"
set "OUT=%LOCALAPPDATA%\SavoniusRotorBuilder"

if not exist "%SWAPI%\SolidWorks.Interop.sldworks.dll" echo SolidWorks API files not found. Edit the SWAPI line in this file.& goto :fail
where dotnet >nul 2>nul
if errorlevel 1 echo .NET SDK not found. Install the .NET SDK, then run this file again.& goto :fail
if not exist "%OUT%" mkdir "%OUT%"
dotnet publish "%~dp0SavoniusRotor.csproj" --configuration Release --output "%OUT%" -p:SwApi="%SWAPI%"
if errorlevel 1 echo Build failed. Check the messages above. The first build needs NuGet access to restore WebView2.& goto :fail
start "" "%OUT%\SavoniusRotor.exe"
goto :eof
:fail
echo.
pause
