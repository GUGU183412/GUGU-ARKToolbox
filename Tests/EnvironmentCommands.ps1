# Run with Windows PowerShell (STA). Only build the command, never send input to the game.
param([string]$Exe = "$PSScriptRoot\..\bin\Release\GuguToolbox.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, WindowsBase
[void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$app = New-Object GuguToolbox.App
$app.InitializeComponent()
$window = New-Object GuguToolbox.MainWindow
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
$build = $window.GetType().GetMethod('BuildEffectCommand', $flags)
$select = $window.GetType().GetMethod('SetEffects', $flags)
$presets = $window.GetType().GetField('_presets', $flags).GetValue($window)
$controls = [ordered]@{
    chkRemoveSomeLight = 'r.Lumen.DiffuseIndirect.Allow'
    chkCloseSomeTreeLight = 'r.DistanceFieldShadowing'
    chkRemoveGroundGrass = 'grass.SizeScale'
    chkRemoveVolumetricCloud = 'r.VolumetricCloud'
    chkRemoveFog = 'r.Fog'
    chkRemoveUnderwater = 'r.VolumetricFog'
    chkRemoveWaterSurface = 'r.Water.SingleLayer'
    chkRemoveWaterReflection = 'r.Water.SingleLayer.Reflection'
}

function Assert-EffectCommands([string]$case, [string]$bits) {
    $line = $build.Invoke($window, $null)
    $commands = $line.Split('|')
    if ($commands.Count -ne 8) { throw "$case expected eight commands, got $line" }
    $i = 0
    foreach ($item in $controls.GetEnumerator()) {
        $expected = "$($item.Value) $($bits[$i])"
        if ($commands -cnotcontains $expected) { throw "$case missing $expected in $line" }
        if ($window.FindName($item.Key).ToolTip -cne $expected) { throw "$case incorrect tooltip for $expected" }
        $i++
    }
}

for ($mask = 0; $mask -lt 256; $mask++) {
    $bits = [Convert]::ToString($mask, 2).PadLeft(8, '0')
    $i = 0
    foreach ($name in $controls.Keys) {
        $window.FindName($name).IsChecked = $bits[$i] -eq '0'
        $i++
    }
    Assert-EffectCommands "selection $mask" $bits
}
foreach ($case in @{
    balancedPreset = '10101011'
    performancePreset = '00000000'
    clearPreset = '11000011'
    waterPreset = '11111000'
}.GetEnumerator()) {
    $boxes = $presets[$window.FindName($case.Key)]
    $select.Invoke($window, (,$boxes))
    Assert-EffectCommands $case.Key $case.Value
}
Write-Output 'PASS: 256 effect selections and four presets'
