@echo off
setlocal EnableExtensions

set "PROJECT_DIR=%~dp0"
set "GAME_DIR=%~1"

if not defined GAME_DIR if defined CASUALTIES_UNKNOWN_DIR set "GAME_DIR=%CASUALTIES_UNKNOWN_DIR%"

if not defined GAME_DIR (
    for /f "usebackq delims=" %%I in (`powershell -NoProfile -ExecutionPolicy Bypass -File "%PROJECT_DIR%find-game-dir.ps1"`) do (
        if not defined GAME_DIR set "GAME_DIR=%%I"
    )
)

if not defined GAME_DIR (
    echo Could not find Casualties Unknown automatically.
    echo Pass the game folder path as the first argument, or set CASUALTIES_UNKNOWN_DIR.
    echo Example: build-and-install.bat "D:\SteamLibrary\steamapps\common\Casualties Unknown"
    exit /b 1
)

if not exist "%GAME_DIR%\CasualtiesUnknown_Data\Managed\Assembly-CSharp.dll" (
    echo Invalid game folder: "%GAME_DIR%"
    echo Could not find CasualtiesUnknown_Data\Managed\Assembly-CSharp.dll.
    exit /b 1
)

if not exist "%GAME_DIR%\BepInEx\core\BepInEx.dll" (
    echo BepInEx was not found in "%GAME_DIR%\BepInEx\core".
    exit /b 1
)

dotnet build "%PROJECT_DIR%CraftingTweaks.csproj" -c Release -p:GameDir="%GAME_DIR%"
if errorlevel 1 exit /b 1

if exist "%GAME_DIR%\BepInEx\plugins\CraftingTweaks.dll" (
    del /f /q "%GAME_DIR%\BepInEx\plugins\CraftingTweaks.dll" >nul 2>&1
    if exist "%GAME_DIR%\BepInEx\plugins\CraftingTweaks.dll" (
        echo Could not remove the old root-level CraftingTweaks.dll.
        echo Close CasualtiesUnknown.exe and rerun this script.
        exit /b 1
    )
    echo Removed old root-level CraftingTweaks.dll to avoid duplicate loading.
)

set "PLUGIN_DIR=%GAME_DIR%\BepInEx\plugins\CraftingTweaks"
if not exist "%PLUGIN_DIR%" mkdir "%PLUGIN_DIR%"

set "SOURCE_DLL=%PROJECT_DIR%bin\Release\netstandard2.1\CraftingTweaks.dll"
set "TARGET_DLL=%PLUGIN_DIR%\CraftingTweaks.dll"

copy /Y "%SOURCE_DLL%" "%TARGET_DLL%"
if errorlevel 1 (
    set "GAME_PID="
    for /f "usebackq delims=" %%P in (`powershell -NoProfile -Command "Get-Process CasualtiesUnknown -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Id"`) do (
        if not defined GAME_PID set "GAME_PID=%%P"
    )

    if defined GAME_PID (
        set "LOG_PATH=%PROJECT_DIR%install-after-exit.log"
        powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','%PROJECT_DIR%install-after-exit.ps1','-ProcessId','%GAME_PID%','-SourcePath','%SOURCE_DLL%','-DestinationPath','%TARGET_DLL%','-LogPath','%LOG_PATH%'"
        if errorlevel 1 exit /b 1
        echo CraftingTweaks.dll is locked by CasualtiesUnknown.exe PID %GAME_PID%.
        echo Queued install after the game exits. Log: "%LOG_PATH%"
        exit /b 0
    )

    echo Install failed. If CraftingTweaks is already loaded, close the game and rerun this script.
    exit /b 1
)

echo Installed CraftingTweaks.dll to "%PLUGIN_DIR%"
echo Restart the game so BepInEx can load the new build.
