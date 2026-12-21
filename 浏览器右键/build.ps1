param([switch] $Test)
$ErrorActionPreference = 'Stop'
$package = Join-Path $PSScriptRoot '便携组件'
$icons = Join-Path (Split-Path -Parent $PSScriptRoot) '源码/图标'
$icon = Join-Path $icons 'PinDo.ico'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$hostCode = Join-Path $PSScriptRoot 'SelectionHost.cs'
$setupCode = Join-Path $PSScriptRoot 'BrowserSetup.cs'
$hostExe = Join-Path $package 'PinDo.Selection.exe'
$setupExe = Join-Path $package 'PinDo.BrowserSetup.exe'
$options = @('/nologo','/codepage:65001','/optimize+',"/win32icon:$icon")
Copy-Item -LiteralPath (Join-Path $icons 'PinDo.png') -Destination (Join-Path $package '扩展/PinDo.png') -Force
& $compiler @options '/target:exe' '/r:System.Web.Extensions.dll' "/out:$hostExe" $hostCode
if ($LASTEXITCODE) { throw 'Browser bridge build failed' }
& $compiler @options '/target:winexe' '/r:System.Windows.Forms.dll' "/out:$setupExe" $setupCode
if ($LASTEXITCODE) { throw 'Browser setup build failed' }
if ($Test) {
    $testExe = Join-Path $PSScriptRoot 'SelectionTests.exe'
    & $compiler @options '/target:exe' '/r:System.Web.Extensions.dll' "/out:$testExe" '/main:SelectionTests' $hostCode (Join-Path $PSScriptRoot 'SelectionTests.cs')
    if ($LASTEXITCODE) { throw 'Browser test build failed' }
    & $testExe
    if ($LASTEXITCODE) { throw 'Browser bridge tests failed' }
    & node (Join-Path $PSScriptRoot 'test-menu.js')
    if ($LASTEXITCODE) { throw 'Context menu tests failed' }
}
Get-Item -LiteralPath $hostExe, $setupExe | Select-Object Name,Length
