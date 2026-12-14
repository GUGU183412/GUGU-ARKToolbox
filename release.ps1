param(
    [switch]$SingleFile,
    [switch]$Offline,
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
if ($Offline -and $SingleFile) { throw "Use -SingleFile for the online EXE or -Offline for the bundled ZIP." }

$version = "0.1.9"
$productName = "GUGU" + [char]0x65B9 + [char]0x821F + [char]0x5DE5 + [char]0x5177 + [char]0x7BB1
$releaseName = $productName + "V" + $version
$outputFolderName = [string][char]0x53D1 + [char]0x5E03 + [char]0x7248 + [char]0x672C
$projectFile = Join-Path $PSScriptRoot "GUGUToolbox.sln"
$sourceExe = Join-Path $PSScriptRoot "bin\Release\GuguToolbox.exe"
$sourceConfig = "$sourceExe.config"
$testProject = Join-Path $PSScriptRoot "Tests\GUGUToolbox.PatchTests.csproj"
$testExe = Join-Path $PSScriptRoot "Tests\bin\Debug\GUGUToolbox.PatchTests.exe"
$outputRoot = Join-Path $PSScriptRoot $outputFolderName
$dist = Join-Path $outputRoot "v$version"
$outputDirectory = Join-Path $dist $releaseName
$releaseExe = Join-Path $outputDirectory "$releaseName.exe"
$releaseConfig = "$releaseExe.config"
$zipPath = Join-Path $dist "GUGU-ARKToolbox-v$version.zip"
$offlinePath = Join-Path $dist "GUGU-ARKToolbox-v$version-offline.zip"
$map = Join-Path $PSScriptRoot "Maps\dragontopia-v1.gugumap"
$patchRoot = Join-Path $outputRoot ("GUGU" + [char]0x6C49 + [char]0x5316 + "\Patches")
$catalog = Join-Path $PSScriptRoot "Patches\catalog.json"
$packages = Get-Content -LiteralPath $catalog -Raw -Encoding UTF8 | ConvertFrom-Json
$packagePaths = @()
$componentRoot = Join-Path (Split-Path $patchRoot -Parent) "Components"
$testPaths = @()
if ($Offline) {
    foreach ($package in $packages) {
        if ($package.Parts) {
            foreach ($component in @($package.Parts.Core, $package.Parts.Text, $package.Parts.Typeface)) {
                if ($component.File -cnotmatch '^GUGU-(core|font|text)-[0-9a-f]{64}\.zip$') {
                    throw "Unexpected component name."
                }
                $file = Join-Path $componentRoot $component.File
                if ($packagePaths -contains $file) { continue }
                if ((Get-FileHash -LiteralPath $file).Hash -ne $component.Sha256) {
                    throw "Hash mismatch: $file"
                }
                $packagePaths += $file
            }
            if ($testPaths -notcontains $componentRoot) { $testPaths += $componentRoot }
            continue
        }
        if ($package.File -notmatch '^GUGU-[0-9.]+-[A-Za-z0-9_]+-[A-Za-z0-9_]+\.zip$') {
            throw "Unexpected package name."
        }
        $file = Join-Path $patchRoot $package.File
        if ((Get-FileHash -LiteralPath $file).Hash -ne $package.Sha256) {
            throw "Hash mismatch: $file"
        }
        $packagePaths += $file
        $testPaths += $file
    }
}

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
& $testExe @testPaths
if ($LASTEXITCODE -ne 0) {
    throw "Patch tests failed with exit code $LASTEXITCODE. Release package was not created."
}

if (-not (Test-Path $sourceExe)) {
    throw "Build output was not found: $sourceExe"
}

# Exercise the compiled WPF controls in an isolated .NET Framework STA process.
& powershell.exe -NoProfile -NonInteractive -STA -File (Join-Path $PSScriptRoot "Tests\EnvironmentCommands.ps1") -Exe $sourceExe
if ($LASTEXITCODE -ne 0) {
    throw "Environment command tests failed. Release package was not created."
}
& powershell.exe -NoProfile -NonInteractive -STA -File (Join-Path $PSScriptRoot "Tests\PatchSelection.ps1") -Exe $sourceExe
if ($LASTEXITCODE -ne 0) {
    throw "Patch selection tests failed. Release package was not created."
}

$singleDirectory = Join-Path $outputRoot "Standalone"
$singleExe = Join-Path $singleDirectory "$releaseName.exe"
New-Item -ItemType Directory -Path $singleDirectory -Force | Out-Null
Copy-Item -LiteralPath $sourceExe -Destination $singleExe -Force
Write-Host "Standalone: $singleExe"
Write-Host "SHA256: $((Get-FileHash -LiteralPath $singleExe -Algorithm SHA256).Hash)"
if ($SingleFile) { return }

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$publicExe = Join-Path $dist "GUGU-ARKToolbox-v$version.exe"
Copy-Item -LiteralPath $sourceExe -Destination $publicExe
Copy-Item -LiteralPath $sourceExe -Destination $releaseExe

if (Test-Path $sourceConfig) {
    Copy-Item -LiteralPath $sourceConfig -Destination $releaseConfig
}

Copy-Item -LiteralPath (Join-Path $PSScriptRoot "README.md") -Destination $outputDirectory
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "icon.png") -Destination $outputDirectory

$patches = Join-Path $outputDirectory "Patches"
New-Item -ItemType Directory -Path $patches -Force | Out-Null
Copy-Item -LiteralPath $catalog -Destination $patches
$contents = @($releaseExe, (Join-Path $outputDirectory "README.md"), (Join-Path $outputDirectory "icon.png"))
if (Test-Path $sourceConfig) { $contents += $releaseConfig }
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
function Write-ToolboxPackage([string]$path, [string[]]$archives) {
    $temp = "$path.$([Guid]::NewGuid()).tmp"
    $output = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($item in $contents) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($output, $item, [IO.Path]::GetFileName($item)) | Out-Null
        }
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($output, $catalog, "Patches/catalog.json") | Out-Null
        if ($archives.Count -gt 0) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($output, $map, "Maps/" + [IO.Path]::GetFileName($map)) | Out-Null
        }
        foreach ($item in $archives) {
            $entry = "Patches/" + [IO.Path]::GetFileName($item)
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($output, $item, $entry, [IO.Compression.CompressionLevel]::NoCompression) | Out-Null
        }
    } finally { $output.Dispose() }
    Move-Item -LiteralPath $temp -Destination $path -Force
}
Write-ToolboxPackage $zipPath @()
if ($Offline) {
    foreach ($item in $packagePaths) { Copy-Item -LiteralPath $item -Destination $patches }
    New-Item -ItemType Directory -Path (Join-Path $outputDirectory "Maps") -Force | Out-Null
    Copy-Item -LiteralPath $map -Destination (Join-Path $outputDirectory "Maps")
    Write-ToolboxPackage $offlinePath $packagePaths
}
$published = @($publicExe, $zipPath, $map)
if ($Offline) { $published += $offlinePath }
$checks = foreach ($item in $published) {
    (Get-FileHash -LiteralPath $item -Algorithm SHA256).Hash.ToLowerInvariant() + "  " + [IO.Path]::GetFileName($item)
}
$checks | Set-Content -LiteralPath (Join-Path $dist "SHA256SUMS.txt") -Encoding ascii
$hash = Get-FileHash -LiteralPath $zipPath -Algorithm SHA256

Write-Host "Release package: $zipPath" -ForegroundColor Green
Write-Host "SHA256: $($hash.Hash)" -ForegroundColor Green

if (-not $NoPause) {
    Read-Host "Press Enter to open the release folder"
    Start-Process explorer.exe -ArgumentList $dist
}
