# 默认仅打印示例。加上 -Apply 和 -PinDoDir 后才会调用本机的每日更新脚本。
[CmdletBinding()]
param(
    [string] $PinDoDir,
    [string] $Title = '整理会议纪要',
    [string] $Category = '工作',
    [string] $Status = '待开始',
    [string] $Note = '',
    [string] $Id,
    [string] $Before,
    [switch] $Apply
)
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Title) -or $Title.Length -gt 120 -or $Title -match '\p{Cc}') {
    throw '标题必须是 1 至 120 个字符的单行文字。'
}
if ($Note.Length -gt 100 -or $Note -match '\p{Cc}') {
    throw '请把备注写成不超过 100 个字符的一行文字。'
}
if ([string]::IsNullOrWhiteSpace($Status)) { throw '请填写看板上的状态名称。' }

$change = [ordered]@{ Title = $Title; Status = $Status }
if ($PSBoundParameters.ContainsKey('Id') -or $PSBoundParameters.ContainsKey('Before')) {
    if ([string]::IsNullOrWhiteSpace($Id) -or [string]::IsNullOrWhiteSpace($Before) -or
        -not $PSBoundParameters.ContainsKey('Title') -or -not $PSBoundParameters.ContainsKey('Status')) {
        throw '修改已有任务必须显式传入 -Id、-Title、-Before 和 -Status。'
    }
    $change.Id = $Id
    $change.Before = $Before
    if ($PSBoundParameters.ContainsKey('Category')) { $change.Category = $Category }
} else {
    if ([string]::IsNullOrWhiteSpace($Category)) { throw '新增任务需要填写看板上的分类名称。' }
    $change.Category = $Category
}
if ($Note.Trim().Length -gt 0) { $change.Note = $Note.Trim() }

$batch = @{ Date = (Get-Date -Format 'yyyy-MM-dd'); Changes = @($change) }
if (-not $Apply) {
    ConvertTo-Json -InputObject $batch -Depth 5
    return
}

if ([string]::IsNullOrWhiteSpace($PinDoDir)) { throw '提交时请用 -PinDoDir 指定 PinDo-Preview.exe 所在的目录。' }
$folder = (Resolve-Path -LiteralPath $PinDoDir).ProviderPath
$entry = Join-Path $folder '每日更新.ps1'
foreach ($file in @($entry, (Join-Path $folder 'PinDo-Preview.exe'))) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "缺少文件 $file" }
}
if (-not (Test-Path -LiteralPath (Join-Path $folder 'PinDo-Preview-Data\tasks.json') -PathType Leaf)) {
    throw '请先在该目录打开 PinDo，手动新建并保存一条任务。'
}
& $entry @batch
