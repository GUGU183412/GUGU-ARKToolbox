# GUGU方舟工具箱 - 编译脚本
# PowerShell 版本

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "GUGU方舟工具箱 - 编译脚本" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""

# 检查 .NET Framework 4.8
Write-Host "正在检查 .NET Framework 4.8..." -ForegroundColor Yellow
$netFramework = Get-ItemProperty -Path "HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" -ErrorAction SilentlyContinue

if (-not $netFramework) {
    Write-Host ""
    Write-Host "[错误] 未检测到 .NET Framework 4.8" -ForegroundColor Red
    Write-Host ""
    Write-Host "请先安装 .NET Framework 4.8 运行时：" -ForegroundColor Yellow
    Write-Host "https://dotnet.microsoft.com/download/dotnet-framework/net48" -ForegroundColor Cyan
    Write-Host ""
    Read-Host "按 Enter 键退出"
    exit 1
}
Write-Host "[✓] .NET Framework 4.8 已安装" -ForegroundColor Green
Write-Host ""

# 查找 MSBuild
Write-Host "正在查找编译工具..." -ForegroundColor Yellow
$msbuildPath = $null

$vswherePath = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
if (Test-Path $vswherePath) {
    $detectedMsBuild = & $vswherePath -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
    if ($detectedMsBuild) {
        $msbuildPath = $detectedMsBuild
    }
}

$possiblePaths = @(
    "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
    "C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
    "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
    "C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\MSBuild.exe",
    "C:\Program Files (x86)\Microsoft Visual Studio\2019\Professional\MSBuild\Current\Bin\MSBuild.exe",
    "C:\Program Files (x86)\Microsoft Visual Studio\2019\Enterprise\MSBuild\Current\Bin\MSBuild.exe",
    "C:\Program Files (x86)\Microsoft Visual Studio\2017\Community\MSBuild\15.0\Bin\MSBuild.exe",
    "C:\Program Files (x86)\Microsoft Visual Studio\2017\Professional\MSBuild\15.0\Bin\MSBuild.exe",
    "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe",
    "C:\Windows\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe"
)

if (-not $msbuildPath) {
    foreach ($path in $possiblePaths) {
        if (Test-Path $path) {
            $msbuildPath = $path
            break
        }
    }
}

if (-not $msbuildPath) {
    Write-Host ""
    Write-Host "[错误] 未找到编译工具 (MSBuild)" -ForegroundColor Red
    Write-Host ""
    Write-Host "您需要安装以下任一软件：" -ForegroundColor Yellow
    Write-Host "1. Visual Studio 2017/2019/2022 (推荐)" -ForegroundColor White
    Write-Host "   下载: https://visualstudio.microsoft.com/zh-hans/downloads/" -ForegroundColor Cyan
    Write-Host "   安装时选择 '.NET 桌面开发' 工作负载" -ForegroundColor White
    Write-Host ""
    Write-Host "2. Visual Studio Build Tools 2022" -ForegroundColor White
    Write-Host "   下载: https://visualstudio.microsoft.com/zh-hans/downloads/" -ForegroundColor Cyan
    Write-Host "   选择 '用于 Visual Studio 的工具' 下的 '生成工具'" -ForegroundColor White
    Write-Host ""
    Read-Host "按 Enter 键退出"
    exit 1
}

Write-Host "[✓] 找到编译工具: $msbuildPath" -ForegroundColor Green
Write-Host ""

# 开始编译
Write-Host "开始编译..." -ForegroundColor Yellow
Write-Host ""

$projectFile = "GUGUToolbox.csproj"
if (-not (Test-Path $projectFile)) {
    Write-Host "[错误] 找不到项目文件: $projectFile" -ForegroundColor Red
    Read-Host "按 Enter 键退出"
    exit 1
}

& $msbuildPath $projectFile /p:Configuration=Release /p:Platform="Any CPU" /t:Rebuild /v:minimal

if ($LASTEXITCODE -eq 0) {
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Green
    Write-Host "[成功] 编译完成！" -ForegroundColor Green
    Write-Host "========================================" -ForegroundColor Green
    Write-Host ""
    Write-Host "程序位置: bin\Release\GuguToolbox.exe" -ForegroundColor Cyan
    Write-Host ""
    
    $openFolder = Read-Host "是否打开输出目录？(Y/N)"
    if ($openFolder -eq "Y" -or $openFolder -eq "y") {
        if (Test-Path "bin\Release") {
            explorer "bin\Release"
        }
    }
} else {
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Red
    Write-Host "[失败] 编译出错" -ForegroundColor Red
    Write-Host "========================================" -ForegroundColor Red
    Write-Host ""
    Write-Host "请检查上面的错误信息" -ForegroundColor Yellow
    Write-Host ""
    Read-Host "按 Enter 键退出"
}
