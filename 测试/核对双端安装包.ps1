param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [string] $BuildTools,
    [Parameter(Mandatory)] [string] $JavaDirectory,
    [Parameter(Mandatory)] [string] $PreviousApk,
    [switch] $WriteChecksums
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$manifest = ([xml](Get-Content -LiteralPath (Join-Path $root '安卓/AndroidManifest.xml') -Raw -Encoding UTF8)).manifest
$version = [string]$manifest.versionName
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $manifest.versionCode -notmatch '^[1-9]\d*$' -or
    $manifest.package -cne 'com.deskcard.mobile') { throw 'AndroidManifest.xml 的版本或包名无效。' }

$dir = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$zip = Get-Item -LiteralPath (Join-Path $dir "PinDo-v$version-Windows.zip")
$apk = Get-Item -LiteralPath (Join-Path $dir "PinDo-v$version-Android.apk")
$previous = Get-Item -LiteralPath $PreviousApk
$aapt = (Resolve-Path -LiteralPath (Join-Path $BuildTools 'aapt2.exe')).Path
$signer = (Resolve-Path -LiteralPath (Join-Path $BuildTools 'lib/apksigner.jar')).Path
$java = (Resolve-Path -LiteralPath (Join-Path $JavaDirectory 'bin/java.exe')).Path

# 与构建脚本的发布清单逐项比对，拒绝重复路径、额外文件及用户数据目录。
$files = @(
    'PinDo-Preview.exe','使用说明.txt','划词试用.txt','每日更新.ps1','examples/每日更新示例.ps1',
    'LICENSE','LICENSE-Apache-2.0.txt','THIRD-PARTY-NOTICES.txt',
    '模型说明/README.md','模型说明/字段提取报告.md','模型说明/real-work.json',
    '模型说明/real-personal.json','模型说明/real-research.json',
    '浏览器右键/先读我.txt','浏览器右键/注册连接.cmd','浏览器右键/撤销连接.cmd',
    '浏览器右键/PinDo.BrowserSetup.exe','浏览器右键/PinDo.Selection.exe',
    '浏览器右键/cn.pindo.selection.preview.json','浏览器右键/扩展/help.html',
    '浏览器右键/扩展/manifest.json','浏览器右键/扩展/menu.js','浏览器右键/扩展/PinDo.png'
)
$archive = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
try {
    if ($archive.Entries.Count -ne $files.Count) { throw 'Windows ZIP 文件数量不符。' }
    foreach ($file in $files) {
        if (!$archive.GetEntry("划词预览版/$file")) { throw "Windows ZIP 缺少 $file" }
    }
    # 只提取主程序读取版本，不运行它。
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N') + '.exe')
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('划词预览版/PinDo-Preview.exe'), $tmp)
        $fileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($tmp).FileVersion
        if ($fileVersion -cne "$version.0") { throw "Windows 文件版本不符：$fileVersion" }
    } finally { [IO.File]::Delete($tmp) }
} finally { $archive.Dispose() }

function Get-PinDoApkInfo([IO.FileInfo] $File) {
    # 只给原生工具传文件名，避免中文父目录在路径转换时损坏。
    Push-Location -LiteralPath $File.DirectoryName
    try {
        $badging = & $aapt dump badging $File.Name
        if ($LASTEXITCODE -ne 0) { throw "无法读取 APK：$($File.Name)" }
        $line = $badging | Where-Object { $_ -like 'package: *' } | Select-Object -First 1
        if ($line -cnotmatch "^package: name='com\.deskcard\.mobile' versionCode='(\d+)' versionName='(\d+\.\d+\.\d+)'") {
            throw "APK 包名或版本字段无效：$($File.Name)"
        }
        $code = [int]$Matches[1]
        $name = $Matches[2]
        $report = & $java -jar $signer verify --print-certs $File.Name
        if ($LASTEXITCODE -ne 0) { throw "APK 签名验证失败：$($File.Name)" }
        # Android Build Tools 37 uses e.g. "V3.0 Signer:" instead of "Signer #1".
        $certs = @($report | ForEach-Object {
            if ($_ -match '^(?:Signer #\d+|V\d+(?:\.\d+)? Signer:) certificate SHA-256 digest: ([0-9a-f]{64})$') {
                $Matches[1].ToLowerInvariant()
            }
        } | Sort-Object -Unique)
        if ($certs.Count -ne 1) { throw "APK 应有且仅有一个签名证书：$($File.Name)" }
        return @{ Name = $name; Code = $code; Cert = $certs[0] }
    } finally { Pop-Location }
}

$current = Get-PinDoApkInfo $apk
$old = Get-PinDoApkInfo $previous
if ($current.Name -cne $version -or $current.Code -ne [int]$manifest.versionCode) { throw 'APK 版本与清单不一致。' }
if ($old.Code -ge $current.Code -or [version]$old.Name -ge [version]$version) { throw '旧版 APK 的版本应低于本次发布。' }
if ($current.Cert -ne $old.Cert) { throw '新旧 APK 的签名证书不一致。' }

$sums = Join-Path $dir 'SHA256SUMS.txt'
$lines = foreach ($file in $zip,$apk) {
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)"
}
if ($WriteChecksums) { [IO.File]::WriteAllLines($sums, [string[]]$lines, [Text.UTF8Encoding]::new($false)) }
$text = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($sums)).Replace("`r`n", "`n")
$expected = $lines -join "`n"
if (!$text.Equals($expected) -and !$text.Equals("$expected`n")) { throw 'SHA256SUMS.txt 内容或格式不符。' }
Write-Host "PinDo $version 核验通过，Windows $fileVersion，安卓内部版本 $($current.Code)，签名和 SHA-256 校验值一致。"
