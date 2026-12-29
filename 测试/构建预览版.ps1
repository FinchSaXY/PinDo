param([switch] $Package, [switch] $Update, [switch] $Headless)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$name = '划词预览版'
$live = Join-Path $root $name
if ($Package -or $Update) {
    $version = & (Join-Path $PSScriptRoot '同步发布版本.ps1')
    $zip = Join-Path $root "PinDo-v$version-Windows.zip"
}
$checks = Join-Path $root 'build/checks-current'
[void][System.IO.Directory]::CreateDirectory($checks)
$program = Join-Path $live 'PinDo-Preview.exe'
function Assert-PinDoClosed {
    if (Get-Process -Name 'PinDo-Preview' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $program }) {
        throw '预览版正在使用，未强制退出。请保存后从托盘关闭程序，再执行更新。'
    }
}
if ($Update) { Assert-PinDoClosed }
$compiler = Join-Path $PSScriptRoot '编译电脑版.ps1'
$suites = [ordered]@{
    QuickCaptureTests = 'DeskCard.QuickCaptureTests'
    TaskOrderingTests = 'DeskCard.TaskOrderingTests'
    PersonalCategoryTests = 'DeskCard.PersonalCategoryTests'
    BoardTransferTests = 'DeskCard.BoardTransferTests'
    NoticeParsingTests = 'DeskCard.NoticeParsingTests'
    NoticeFocusTests = 'DeskCard.NoticeFocusTests'
    TaskReminderTests = 'DeskCard.TaskReminderTests'
    TaskbarTests = 'TaskbarTests'
    ReminderEditorTests = 'DeskCard.TaskEditor'
    QtMenuRegression = 'DeskCard.QtMenuRegression'
    SelectionIntegration = 'DeskCard.TaskCardWindow'
}
if ($Headless) {
    # These tests create desktop windows. Leave the interactive session untouched.
    foreach ($ui in 'ReminderEditorTests','QtMenuRegression','SelectionIntegration') {
        $suites.Remove($ui)
    }
}
foreach ($suite in $suites.Keys) {
    $test = Join-Path $checks "$suite.exe"
    $cases = @(Join-Path $PSScriptRoot "$suite.cs")
    if ($suite -eq 'SelectionIntegration') {
        $cases += Join-Path $PSScriptRoot 'SelectionPlacementTests.cs'
        $cases += Join-Path $PSScriptRoot 'SelectionCopyTests.cs'
        $cases += Join-Path $PSScriptRoot 'SelectionMenuCopyTests.cs'
    }
    & $compiler -Output $test -TestSource $cases -EntryPoint $suites[$suite]
    & $test
    if ($LASTEXITCODE -ne 0) { throw "Failed: $suite" }
}
$exe = Join-Path $checks 'PinDo-Preview.exe'
& $compiler -Output $exe
if (!$Package -and !$Update) {
    Get-Item -LiteralPath $exe | Select-Object FullName, Length
    return
}
& (Join-Path $root '浏览器右键/build.ps1') -Test

# Package only known assets. A previously launched build may contain a private board.
$assets = [ordered]@{
    'PinDo-Preview.exe' = $exe
    '使用说明.txt' = (Join-Path $root 'docs/预览版使用说明.txt')
    '划词试用.txt' = (Join-Path $root 'docs/划词试用.txt')
    '每日更新.ps1' = (Join-Path $root '每日更新.ps1')
    'examples/每日更新示例.ps1' = (Join-Path $root 'examples/每日更新示例.ps1')
    'LICENSE' = (Join-Path $root 'LICENSE')
    'LICENSE-Apache-2.0.txt' = (Join-Path $root 'LICENSE-Apache-2.0.txt')
    'THIRD-PARTY-NOTICES.txt' = (Join-Path $root 'THIRD-PARTY-NOTICES.txt')
}
foreach ($part in 'README.md','字段提取报告.md','real-work.json','real-personal.json','real-research.json') {
    $assets["模型说明/$part"] = Join-Path $root "模型/$part"
}
foreach ($part in '先读我.txt','注册连接.cmd','撤销连接.cmd','PinDo.BrowserSetup.exe','PinDo.Selection.exe',
    'cn.pindo.selection.preview.json','扩展/help.html','扩展/manifest.json','扩展/menu.js','扩展/PinDo.png') {
    $assets["浏览器右键/$part"] = Join-Path $root "浏览器右键/便携组件/$part"
}
$stage = Join-Path $checks 'package.tmp'
$archive = [IO.Compression.ZipArchive]::new([IO.File]::Create($stage), [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($path in $assets.Keys) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $assets[$path], "$name/$path")
    }
} finally { $archive.Dispose() }
$archive = [IO.Compression.ZipFile]::OpenRead($stage)
try {
    foreach ($path in $assets.Keys) {
        $stream = $archive.GetEntry("$name/$path").Open()
        try { $digest = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
        finally { $stream.Dispose() }
        if ($digest -ne (Get-FileHash -LiteralPath $assets[$path]).Hash) { throw "打包校验失败：$path" }
    }
} finally { $archive.Dispose() }

# The fixed live directory may contain a personal board. Replace only release assets,
# never swap the directory or include anything from it in the public archive.
$changes = [ordered]@{}
if ($Update) {
    Assert-PinDoClosed
    foreach ($path in $assets.Keys) { $changes[(Join-Path $live $path)] = $assets[$path] }
}
$changes[$zip] = $stage
$done = [Collections.Generic.Stack[object]]::new()
try {
    foreach ($target in $changes.Keys) {
        $src = $changes[$target]
        $parent = Split-Path -Parent $target
        [void][IO.Directory]::CreateDirectory($parent)
        $hadFile = [IO.File]::Exists($target)
        if ($hadFile -and (Get-FileHash -LiteralPath $target).Hash -eq (Get-FileHash -LiteralPath $src).Hash) { continue }
        $pending = Join-Path $checks 'install.tmp'
        $backup = Join-Path $checks ("replace-" + [Guid]::NewGuid().ToString('N') + ".bak")
        [IO.File]::Copy($src, $pending, $true)
        if ($hadFile) { [IO.File]::Replace($pending, $target, $backup) }
        else { [IO.File]::Move($pending, $target) }
        $done.Push(@{ Target = $target; Backup = $backup; Existed = $hadFile })
        if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $src).Hash) {
            throw "更新校验失败：$target"
        }
    }
} catch {
    foreach ($item in $done) {
        if ($item.Existed) { [IO.File]::Move($item.Backup, $item.Target, $true) }
        else { [IO.File]::Delete($item.Target) }
    }
    throw
}
foreach ($item in $done) { if ($item.Existed) { [IO.File]::Delete($item.Backup) } }
[IO.File]::Delete($stage)
[IO.File]::Delete($exe)
if ($Update) { Get-Item -LiteralPath $program | Select-Object FullName, Length }
Get-Item -LiteralPath $zip | Select-Object FullName, Length
