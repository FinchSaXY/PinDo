param(
    [Parameter(Mandatory=$true)][string] $Output,
    [string[]] $TestSource,
    [string] $EntryPoint
)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$refs = @('WindowsBase', 'PresentationCore', 'PresentationFramework', 'UIAutomationTypes', 'UIAutomationClient') |
    ForEach-Object { '/r:' + (Join-Path $framework "WPF/$_.dll") }
$refs += '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Runtime.Serialization.dll', '/r:Accessibility.dll',
    '/r:System.Xml.dll', '/r:System.Xaml.dll', '/r:System.Web.Extensions.dll', '/r:System.Security.dll',
    '/r:System.Xml.Linq.dll', '/r:System.Net.Http.dll'
$sources = @(Get-ChildItem -LiteralPath (Join-Path (Split-Path -Parent $PSScriptRoot) '源码') -Filter '*.cs' |
    Select-Object -ExpandProperty FullName)
$options = @('/nologo', '/codepage:65001', '/optimize+', "/out:$Output")
$icon = (Resolve-Path -LiteralPath (Join-Path (Split-Path -Parent $PSScriptRoot) '源码/图标/PinDo.ico')).Path
$options += "/win32icon:$icon", "/resource:$icon,PinDo.ico"
if ($TestSource) {
    $sources += $TestSource
    $options += '/target:exe', "/main:$EntryPoint"
} else {
    $options += '/target:winexe'
}
& (Join-Path $framework 'csc.exe') @options @refs @sources
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed' }
