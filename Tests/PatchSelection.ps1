param([string]$Exe = "$PSScriptRoot\..\bin\Release\GuguToolbox.exe")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, WindowsBase
[void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$app = New-Object GuguToolbox.App
$app.InitializeComponent()
$window = New-Object GuguToolbox.MainWindow
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
$type = $window.GetType()
$type.GetField('_gamePath',$flags).SetValue($window,'fixture')
$items = [GuguToolbox.PatchCatalog]::Parse([IO.File]::ReadAllText("$PSScriptRoot\..\Patches\catalog.json"))
$action = $window.FindName('btnApplyPatch')
$hint = $window.FindName('txtDropHint')
$initial = $hint.Text
if ($initial -notmatch 'ZIP$' -or $initial -match 'YunQ|GUGU') { throw 'Local ZIP prompt must be generic' }
$hint.Text = 'test'
$type.GetMethod('ClearLocalSelection',$flags).Invoke($window,$null)
if ($hint.Text -ne $initial) { throw 'Local ZIP reset prompt changed' }
Write-Output 'PASS: generic local ZIP prompt on open and reset'
function Test-Selection($installed, $expected, $choices) {
    $type.GetField('_known',$flags).SetValue($window, [GuguToolbox.PatchVariant[]]$choices)
    $type.GetField('_installed',$flags).SetValue($window,$installed.psobject.BaseObject)
    $type.GetMethod('SelectCompatibleUpdate',$flags).Invoke($window,(,$null))
    $type.GetMethod('ShowPatchOptions',$flags).Invoke($window,@($true))
    $selected = $type.GetMethod('SelectedPatch',$flags).Invoke($window,$null)
    if ($selected.File -ne $expected.File) { throw "Unexpected selection: $($selected.File)" }
    $upgrade = $installed.Version -ne $expected.Version
    if ($action.IsEnabled -ne $upgrade -or ($upgrade -and $action.Content -notlike "*V$($expected.Version)")) {
        throw "Wrong action: $($action.Content)"
    }
}
$older = @($items | Where-Object Version -eq '101.24.1')
if ($older.Count -ne 4) {throw 'Expected four upgrade fixtures'}
foreach ($item in $older) {
    $next = $items | Where-Object { $_.Edition -eq $item.Edition -and $_.Font -eq $item.Font } | Select-Object -First 1
    if ([version]$next.Version -le [version]$item.Version) {throw 'Missing newer release'}
    Test-Selection $item $next $items
    Test-Selection $next $next $items
    $partial = $items | Where-Object { $_.Version -eq $item.Version -or $_.Edition -ne $item.Edition -or $_.Font -ne $item.Font }
    Test-Selection $item $item $partial
}
Write-Output 'PASS: WPF update selection, up-to-date and partial releases for all four variants'
