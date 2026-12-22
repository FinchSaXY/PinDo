param(
    [string] $AndroidSdk = $env:ANDROID_HOME,
    [string] $JavaDirectory = $env:JAVA_HOME,
    [string] $GsonJar,
    [string] $SigningKey = $env:PINDO_KEYSTORE,
    [string] $BuildSdk,
    [string] $PreviousApk
)

$ErrorActionPreference = 'Stop'
if ($PreviousApk) {
    $null = & (Join-Path $PSScriptRoot '../测试/同步发布版本.ps1')
}
$androidInstall = Join-Path ${env:ProgramFiles(x86)} 'Android'
if (-not $AndroidSdk) {
    $AndroidSdk = $env:ANDROID_SDK_ROOT
}
if (-not $AndroidSdk) {
    $AndroidSdk = Join-Path $androidInstall 'android-sdk'
}
if (-not $JavaDirectory) {
    $jdk = Get-ChildItem -LiteralPath (Join-Path $androidInstall 'openjdk') -Directory -Filter 'jdk-17*' |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $jdk) { throw '请通过 -JavaDirectory 指定 JDK 17 的安装目录。' }
    $JavaDirectory = $jdk.FullName
}
if (-not $GsonJar) {
    $GsonJar = (Get-ChildItem -Path (Join-Path $AndroidSdk 'cmdline-tools/*/lib/external/com/google/code/gson/gson/*/gson-*.jar') -File |
        Sort-Object Name -Descending | Select-Object -First 1).FullName
    if (-not $GsonJar) { throw '请通过 -GsonJar 指定 Gson JAR 的位置。' }
}

function Invoke-BuildTool([string] $Executable, [string[]] $Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "构建工具运行失败（退出码 $LASTEXITCODE）：$Executable" }
}

if (-not $BuildSdk) { $BuildSdk = $AndroidSdk }
$buildTools = Join-Path $BuildSdk 'build-tools/37.0.0'
if (-not (Test-Path -LiteralPath $buildTools)) { $buildTools = Join-Path $BuildSdk 'build-tools/android-37.0' }
$androidJar = @('android-37.2','android-37.1','android-37.0','android-37') |
    ForEach-Object { Join-Path $BuildSdk "platforms/$_/android.jar" } |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (-not $androidJar) { throw '需要 Android SDK Platform 37 和 Build Tools 37.0.0，可用 -BuildSdk 指向独立的 SDK 目录。' }
$lambda = Join-Path $buildTools 'core-lambda-stubs.jar'
$java = Join-Path $JavaDirectory 'bin/java.exe'
$javac = Join-Path $JavaDirectory 'bin/javac.exe'
$aapt = Join-Path $buildTools 'aapt2.exe'
$d8 = Join-Path $buildTools 'lib/d8.jar'
$apkSigner = Join-Path $buildTools 'lib/apksigner.jar'
$zipAlign = Join-Path $buildTools 'zipalign.exe'
foreach ($file in $androidJar, $GsonJar, $java, $javac, $lambda, $aapt, $d8, $apkSigner, $zipAlign) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "缺少构建文件 $file" }
}

if (-not $SigningKey -or -not $env:PINDO_STORE_PASS) { throw '请设置 PINDO_KEYSTORE 和 PINDO_STORE_PASS，使用自己的密钥库和密码。' }
$SigningKey = [IO.Path]::GetFullPath($SigningKey)
if (-not (Test-Path -LiteralPath $SigningKey -PathType Leaf)) {
    throw '指定的密钥库文件不存在。'
}

& (Join-Path $PSScriptRoot 'ExportNoticeWeights.ps1')
$scratchBase = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd([char[]]'\/')
$scratch = Join-Path $scratchBase ('DeskCard-Android-' + [Guid]::NewGuid().ToString('N'))
New-Item -Path $scratch -ItemType Directory | Out-Null
try {
    $classes = Join-Path $scratch 'classes'
    $dex = Join-Path $scratch 'dex'
    New-Item -Path $classes, $dex -ItemType Directory | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'src') -Destination $scratch -Recurse
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'res') -Destination $scratch -Recurse
    $manifest = Join-Path $scratch 'AndroidManifest.xml'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AndroidManifest.xml') -Destination $manifest
    $resources = Join-Path $scratch 'resources.zip'
    $unsigned = Join-Path $scratch 'unsigned.apk'
    $aligned = Join-Path $scratch 'aligned.apk'
    $signed = Join-Path $scratch 'signed.apk'

    $sources = @(Get-ChildItem -LiteralPath (Join-Path $scratch 'src') -Filter '*.java' -File -Recurse |
        Select-Object -ExpandProperty FullName)
    Invoke-BuildTool $javac (@('-source', '8', '-target', '8', '-encoding', 'UTF-8', '-g:source,lines',
        '-bootclasspath', "$lambda;$androidJar", '-classpath', $GsonJar, '-d', $classes) + $sources)
    $bytecode = @(Get-ChildItem -LiteralPath $classes -Filter '*.class' -File -Recurse |
        Select-Object -ExpandProperty FullName)
    Invoke-BuildTool $java (@('-cp', $d8, 'com.android.tools.r8.D8', '--release', '--min-api', '26',
        '--lib', $androidJar, '--output', $dex, $GsonJar) + $bytecode)
    Invoke-BuildTool $aapt @('compile', '--dir', (Join-Path $scratch 'res'), '-o', $resources)
    Invoke-BuildTool $aapt @('link', '-I', $androidJar, '--manifest', $manifest, '-o', $unsigned, $resources)

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::Open($unsigned, [IO.Compression.ZipArchiveMode]::Update)
    try {
        foreach ($notice in 'LICENSE', 'THIRD-PARTY-NOTICES.txt', 'LICENSE-Apache-2.0.txt') {
            $noticeFile = Join-Path $PSScriptRoot $notice
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $noticeFile, "assets/licenses/$notice") | Out-Null
        }
        foreach ($file in Get-ChildItem -LiteralPath $dex -Filter '*.dex' -File) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $file.Name) | Out-Null
        }
    } finally {
        $archive.Dispose()
    }

    Invoke-BuildTool $zipAlign @('-f', '4', $unsigned, $aligned)
    Invoke-BuildTool $java @('-jar', $apkSigner, 'sign', '--ks', $SigningKey, '--ks-key-alias', 'deskcard',
        '--ks-pass', 'env:PINDO_STORE_PASS', '--key-pass', 'env:PINDO_STORE_PASS', '--out', $signed, $aligned)
    Invoke-BuildTool $java @('-jar', $apkSigner, 'verify', '--verbose', $signed)
    Invoke-BuildTool $zipAlign @('-c', '4', $signed)
    $version = ([xml](Get-Content -LiteralPath $manifest -Raw -Encoding UTF8)).manifest.versionName
    if ($version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$') { throw '安装包版本格式无效。' }
    $output = Join-Path $PSScriptRoot "PinDo-v$version.apk"
    $newCert = & $java -jar $apkSigner verify --print-certs $signed | Select-String 'certificate SHA-256 digest'
    if ($LASTEXITCODE -ne 0 -or -not $newCert) { throw '无法验证新版签名。' }
    if ($PreviousApk -and !(Test-Path -LiteralPath $PreviousApk -PathType Leaf)) { throw '找不到指定的旧版 APK。' }
    foreach ($previous in @($PreviousApk,$output)) {
        if (!$previous) { continue }
        if (-not (Test-Path -LiteralPath $previous -PathType Leaf)) { continue }
        $oldCert = & $java -jar $apkSigner verify --print-certs $previous | Select-String 'certificate SHA-256 digest'
        if ($LASTEXITCODE -ne 0 -or -not $oldCert -or "$oldCert" -ne "$newCert") { throw "签名与已发布版本不一致。" }
    }
    Copy-Item -LiteralPath $signed -Destination $output -Force
    Get-Item -LiteralPath $output
} finally {
    $resolvedScratch = (Resolve-Path -LiteralPath $scratch).Path
    if ((Split-Path -Parent $resolvedScratch) -eq $scratchBase -and
        (Split-Path -Leaf $resolvedScratch) -match '^DeskCard-Android-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    }
}
