@echo off
chcp 65001 >nul
title ARK 特效工具 - 打包
cls
echo.
echo ========================================
echo    ARK 特效工具 - 打包程序
echo ========================================
echo.

set OUTPUT_DIR=发布版本
set RELEASE_DIR=bin\Release

REM 检查编译文件
if not exist "%RELEASE_DIR%\ArkEffectsToggle.exe" (
    echo [错误] 未找到编译后的程序
    echo.
    echo 请先在 Visual Studio 中编译项目：
    echo 1. 打开项目
    echo 2. 选择 Release 模式
    echo 3. 按 Ctrl+Shift+B 编译
    echo.
    pause
    exit /b 1
)

echo [1/4] 清理旧文件...
if exist "%OUTPUT_DIR%" rmdir /s /q "%OUTPUT_DIR%" 2>nul
mkdir "%OUTPUT_DIR%"

echo [2/4] 复制主程序...
copy "%RELEASE_DIR%\ArkEffectsToggle.exe" "%OUTPUT_DIR%\" >nul

echo [3/4] 复制配置文件...
if exist "%RELEASE_DIR%\ArkEffectsToggle.exe.config" (
    copy "%RELEASE_DIR%\ArkEffectsToggle.exe.config" "%OUTPUT_DIR%\" >nul
)

echo [4/4] 复制图标...
if exist "icon.png" copy "icon.png" "%OUTPUT_DIR%\" >nul

echo.
echo ========================================
echo [完成] 打包成功！
echo ========================================
echo.
echo 输出目录: %OUTPUT_DIR%
echo.
dir /b "%OUTPUT_DIR%"
echo.
pause
start "" "%OUTPUT_DIR%"
