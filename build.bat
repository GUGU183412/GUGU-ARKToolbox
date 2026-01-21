@echo off
echo ========================================
echo ARK Effects Toggle - Build Script
echo ========================================
echo.

REM Find MSBuild
set MSBUILD_PATH=

REM Try Visual Studio 2022
if exist "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" (
    set MSBUILD_PATH=C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe
)

REM Try Visual Studio 2019
if exist "C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe" (
    set MSBUILD_PATH=C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe
)

REM Try Visual Studio 2017
if exist "C:\Program Files (x86)\Microsoft Visual Studio\2017\Community\MSBuild\15.0\Bin\MSBuild.exe" (
    set MSBUILD_PATH=C:\Program Files (x86)\Microsoft Visual Studio\2017\Community\MSBuild\15.0\Bin\MSBuild.exe
)

if "%MSBUILD_PATH%"=="" (
    echo Error: MSBuild not found. Please install Visual Studio.
    pause
    exit /b 1
)

echo Found MSBuild at: %MSBUILD_PATH%
echo.

echo Building Release configuration...
"%MSBUILD_PATH%" ArkEffectsToggle.csproj /p:Configuration=Release /p:Platform="Any CPU" /t:Rebuild

if %ERRORLEVEL% EQU 0 (
    echo.
    echo ========================================
    echo Build succeeded!
    echo Output: bin\Release\ArkEffectsToggle.exe
    echo ========================================
) else (
    echo.
    echo ========================================
    echo Build failed!
    echo ========================================
)

echo.
pause
