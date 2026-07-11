param(
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$version = "0.1.6"
$productName = "GUGU" + [char]0x65B9 + [char]0x821F + [char]0x5DE5 + [char]0x5177 + [char]0x7BB1
$releaseName = $productName + "V" + $version
$outputFolderName = [string][char]0x53D1 + [char]0x5E03 + [char]0x7248 + [char]0x672C
$projectFile = Join-Path $PSScriptRoot "GUGUToolbox.sln"
$sourceExe = Join-Path $PSScriptRoot "bin\Release\GuguToolbox.exe"
$sourceConfig = "$sourceExe.config"
$testProject = Join-Path $PSScriptRoot "Tests\GUGUToolbox.PatchTests.csproj"
$testExe = Join-Path $PSScriptRoot "Tests\bin\Debug\GUGUToolbox.PatchTests.exe"
$outputRoot = Join-Path $PSScriptRoot $outputFolderName
$outputDirectory = Join-Path $outputRoot $releaseName
$releaseExe = Join-Path $outputDirectory "$releaseName.exe"
$releaseConfig = "$releaseExe.config"
$zipPath = Join-Path $outputRoot "$releaseName.zip"

$vswherePath = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
$msbuildPath = $null

if (Test-Path $vswherePath) {
    $msbuildPath = & $vswherePath -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
}

if (-not $msbuildPath) {
    $fallbackPaths = @(
        "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
        "C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe",
        "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe"
    )
    $msbuildPath = $fallbackPaths | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if (-not $msbuildPath) {
    throw "Visual Studio MSBuild was not found. Install the .NET desktop development workload."
}

Write-Host "Building $releaseName..." -ForegroundColor Cyan
& $msbuildPath $projectFile /t:Rebuild /p:Configuration=Release /p:Platform="Any CPU" /v:minimal
if ($LASTEXITCODE -ne 0) {
    throw "Release build failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path $testProject)) {
    throw "Patch test project was not found: $testProject"
}

if (-not (Test-Path $testExe)) {
    throw "Patch test executable was not found: $testExe"
}

Write-Host "Running patch tests..." -ForegroundColor Cyan
& $testExe
if ($LASTEXITCODE -ne 0) {
    throw "Patch tests failed with exit code $LASTEXITCODE. Release package was not created."
}

if (-not (Test-Path $sourceExe)) {
    throw "Build output was not found: $sourceExe"
}

if (Test-Path $outputDirectory) {
    Remove-Item -LiteralPath $outputDirectory -Recurse -Force
}
if (Test-Path $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
Copy-Item -LiteralPath $sourceExe -Destination $releaseExe

if (Test-Path $sourceConfig) {
    Copy-Item -LiteralPath $sourceConfig -Destination $releaseConfig
}

Copy-Item -LiteralPath (Join-Path $PSScriptRoot "README.md") -Destination $outputDirectory
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "icon.png") -Destination $outputDirectory

Compress-Archive -Path (Join-Path $outputDirectory "*") -DestinationPath $zipPath -CompressionLevel Optimal
$hash = Get-FileHash -LiteralPath $zipPath -Algorithm SHA256

Write-Host "Release package: $zipPath" -ForegroundColor Green
Write-Host "SHA256: $($hash.Hash)" -ForegroundColor Green

if (-not $NoPause) {
    Read-Host "Press Enter to open the release folder"
    Start-Process explorer.exe -ArgumentList $outputRoot
}
