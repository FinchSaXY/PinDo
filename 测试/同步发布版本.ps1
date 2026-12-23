param([switch] $Write, [switch] $Release)

# Read-only by default. Only current product labels and links belong here.
# Never rewrite old release notes, migration sources or protocol identifiers.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$manifest = [xml](Get-Content -LiteralPath (Join-Path $root '安卓/AndroidManifest.xml') -Raw -Encoding UTF8)
$version = [string]$manifest.manifest.versionName
$code = [string]$manifest.manifest.versionCode
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $code -notmatch '^[1-9]\d*$') {
    throw '请检查 AndroidManifest.xml 的 versionName 和 versionCode。'
}

$win = "PinDo-v$version-Windows.zip"
$apk = "PinDo-v$version-Android.apk"
$base = "https://github.com/FinchSaXY/PinDo/releases/download/v$version"
$files = [ordered]@{
    '源码/AppBrand.cs' = @("PinDo $version", "AssemblyVersion(`"$version.0`")", "AssemblyFileVersion(`"$version.0`")", "AssemblyInformationalVersion(`"$version`")")
    'README.md' = @("**$version 更新**", "docs/release-v$version.md", "Windows 与安卓 · v$version", "下载安卓 $version", "下载 Windows $version", "$base/$win", "$base/$apk", "/releases/tag/v$version")
    '安卓/使用说明.md' = @("PinDo 安卓 $version", "内部版本号 $code", "$base/$apk", "$base/SHA256SUMS.txt")
    'docs/getting-started.md' = @("$base/$win", "$base/$apk", "$base/SHA256SUMS.txt")
    'docs/preview-0.5.md' = @("PinDo Windows $version", "安卓 $version", "$base/$win")
    'docs/build.md' = @($win, "PinDo-v$version.apk")
    'docs/划词试用.txt' = @("PinDo $version")
    'docs/预览版使用说明.txt' = @("PinDo $version", "文件版本 $version.0", $win)
    '浏览器右键/便携组件/先读我.txt' = @("PinDo $version")
    '浏览器右键/便携组件/扩展/manifest.json' = @("`"version`": `"$version`"")
}
$notes = "docs/release-v$version.md"
if ($Release) {
    $files[$notes] = @("PinDo v$version", "$base/$win", "$base/$apk", "$base/SHA256SUMS.txt")
}

$changes = [ordered]@{}
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$number = '\d+\.\d+\.\d+'
foreach ($file in $files.Keys) {
    $path = Join-Path $root $file
    # Preserve the original BOM, line endings and all non-version text.
    $original = $utf8.GetString([IO.File]::ReadAllBytes($path))
    $text = $original
    # 本地安装包链接和首页摘要也应跟随当前版本。保留历史版本的迁移与许可说明。
    if ($file -eq 'README.md') {
        $text = $text -replace "(?<=\*\*)$number(?= 更新\*\*)", $version
        $text = $text -replace "(?<=docs/release-v)$number(?=\.md\))", $version
        $text = $text -replace "(?<=\.\./开源发布/v)$number(?=/)", $version
    } elseif ($file -eq '源码/AppBrand.cs') {
        $text = $text -replace "(?<=Assembly(?:File)?Version\(`")$number\.\d+", "$version.0"
        $text = $text -replace "(?<=AssemblyInformationalVersion\(`")$number", $version
    } elseif ($file.EndsWith('/manifest.json')) {
        $text = $text -replace "(?<=`"version`": `")$number", $version
    } elseif ($file -eq '安卓/使用说明.md') {
        $text = $text -replace '(?<=内部版本号 )\d+', $code
        $text = $text -replace "(?<=安装本地 )$number(?= 正式版)", $version
        $text = $text -replace '(?<=版本代码 )\d+(?=）)', $code
    }
    $text = $text -replace "(?<=文件版本 )$number\.\d+", "$version.0"
    $text = $text -replace "(?<=PinDo-v|/releases/(?:download|tag)/v|[> ·]v|PinDo |(?<!从 )(?:安卓 |Android |Windows ))$number(?!\d)", $version
    foreach ($expected in $files[$file]) {
        if (!$text.Contains($expected)) { throw "$file 缺少 $expected，请核对发布说明或链接格式。" }
    }
    if ($text -cne $original) {
        if ($file -eq $notes) { throw "$file 与 v$version 不一致，请核对本次更新内容。" }
        $changes[$file] = $text
    }
}
if ($changes.Count -and !$Write) {
    throw "与 v$version 不一致的文件有 $($changes.Keys -join '、')。请运行 测试/同步发布版本.ps1 -Write 后复核。"
}
foreach ($file in $changes.Keys) {
    [IO.File]::WriteAllBytes((Join-Path $root $file), $utf8.GetBytes($changes[$file]))
    Write-Host "已同步 $file"
}
Write-Host "PinDo v$version · 安卓内部版本 $code · 已核对 $($files.Count) 份文件"
return $version
