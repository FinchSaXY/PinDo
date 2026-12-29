# 从源码构建 PinDo

以下命令从仓库根目录的 PowerShell 7 运行。源码包不带任务库、账号或发布签名。运行测试请使用临时目录和示例数据。

## Windows

在 Windows 10 或 11 上使用带 WPF 的 .NET Framework 4.8 环境。构建脚本使用系统的 64 位 .NET Framework C# 编译器和仓库内的多尺寸图标。

```powershell
.\测试\编译电脑版.ps1 -Output (Join-Path $PWD 'PinDo-Preview.exe')
.\PinDo-Preview.exe
```

首次启动为一份空清单。程序会在旁边创建「PinDo-Preview-Data」目录。已用过早期版本的机器可能会迁移已有数据。测试空白环境时，可运行 ` .\PinDo-Preview.exe --data "指定测试目录\tasks.json" `，应使用全新的可写目录，勿指向自己的任务库。

发布包可以运行 `.\测试\构建预览版.ps1 -Package` 生成。安装 Node.js 后，脚本会测试浏览器右键扩展和 Windows 核心功能，并只打包指定文件到 `PinDo-v0.5.10-Windows.zip`。构建时不应从应用数据目录收集文件。可用 `.\测试\构建预览版.ps1` 仅执行编译和回归。详见[通知识别与测试](preview-0.5.md)。

如需重新生成图标，安装 Inkscape 后执行 ` .\测试\生成图标.ps1 -Inkscape '实际路径\inkscape.com' `。正常编译不需要这一步。

在有人使用桌面时可以运行 ` .\测试\构建预览版.ps1 -Package -Headless `，跳过会创建窗口的提醒编辑器、菜单和划词集成测试。打包内容相同。同步测试单独按下方的回归测试步骤运行。

## Android

项目使用 Java 和原生 Android 界面。使用 JDK 17、Android SDK Platform 37、Build Tools 37、Gson 2.10。支持 Android 8.0 及以上。脚本从 SDK 的命令行工具目录查找 Gson，也可以指定 JAR。

自行构建需要生成自己的签名，妥善备份并将密钥库放在仓库外。下面的密钥生成命令只需首次执行，按提示设置密钥库密码，密钥别名为 `deskcard`。已有自己的密钥时直接指定文件。

```powershell
$env:PINDO_KEYSTORE = Join-Path $HOME 'pindo-local.p12'
& "$env:JAVA_HOME\bin\keytool.exe" -genkeypair -keystore $env:PINDO_KEYSTORE -storetype PKCS12 -alias deskcard -keyalg RSA -keysize 3072 -validity 10000
```

在当前终端安全提示中输入密码。命令完成后移除当前进程中的密码环境变量。

```powershell
$env:PINDO_STORE_PASS = Read-Host '密钥库密码' -MaskInput
try {
    .\安卓\构建.ps1 -BuildSdk $env:ANDROID_HOME -JavaDirectory $env:JAVA_HOME -GsonJar '实际路径\gson-2.10.jar'
} finally {
    Remove-Item Env:PINDO_STORE_PASS -ErrorAction SilentlyContinue
}
```

构建产物在 `安卓\PinDo-v0.5.10.apk`。自行签名的包无法覆盖安装不同签名的官方包。使用独立测试设备或先妥善备份。仓库不提供官方私钥。

## 同步发布版本

两端统一发版时，在 `安卓/AndroidManifest.xml` 设置本次 `versionName` 并递增 `versionCode`。运行 `测试/同步发布版本.ps1 -Write`，同步 Windows 版本、首页下载区、安卓说明、入门教程、便携包说明和浏览器扩展。检查差异后，在 `docs` 下新建本次版本的发布说明，文件名沿用 `release-v版本号.md`，列出本次 ZIP、APK 和 SHA256SUMS.txt 的下载链接。保留旧版发布记录及其原始文件名。

运行 `测试/同步发布版本.ps1 -Release` 核对本次发布说明及当前文档。Windows 打包、更新本机程序和安卓指定 `-PreviousApk` 构建时也会自动检查当前文档。发布后，核对仓库简介、首页、[最新发布](https://github.com/FinchSaXY/PinDo/releases/latest)和实际下载文件的版本与校验值，给上一版加上通往最新版的链接。

## 双端安装包核对

Windows 和安卓使用相同的发布版本号。每次发布都从同一份源码生成两个包，递增安卓内部版本号，再将 ZIP、APK 和 SHA256SUMS.txt 放进同一个 GitHub Release。只修复一端时，另一端也同步发布。两个包都核验通过后再公开草稿，保留旧版下载和校验记录。

将 Windows ZIP 和签名 APK 按照发布说明的文件名放入同一个空目录。下列变量分别指向本次发布目录、包含 aapt2.exe 的 Android Build Tools 目录、JDK 17 和上一次正式发布的 APK。首次核验加上 `-WriteChecksums` 生成校验表，下载复核时省略该开关。

```powershell
.\测试\同步发布版本.ps1 -Release
$params = @{
    ReleaseDirectory = $releaseDir
    BuildTools = $buildTools
    JavaDirectory = $env:JAVA_HOME
    PreviousApk = $previousApk
}
.\测试\核对双端安装包.ps1 @params -WriteChecksums
.\测试\核对双端安装包.ps1 @params
```

核对脚本检查 Windows 文件清单和主程序版本，验证安卓包名、版本、升级顺序与签名证书，并复核两个安装包的 SHA-256。发布后再把线上文件下载到独立目录，核对校验表。更新日常程序时使用同一份已验证的安装包，保留原数据目录。

## 回归测试

安装 Python 3，确保 JDK 17、Android SDK、Gson 和 .NET Framework 可用。多设备测试只访问本机模拟 WebDAV 服务。

```powershell
python -B .\测试\同步互操作.py --java $env:JAVA_HOME --gson '实际路径\gson-2.10.jar'
$test = Join-Path $env:TEMP 'PinDo-SyncTests.exe'
.\测试\编译电脑版.ps1 -Output $test -TestSource (Resolve-Path .\测试\WindowsSyncTests.cs).Path -EntryPoint WindowsSyncTests
python -B .\测试\窗口同步验证.py $test
.\安卓\ui-tests\启动回归.ps1 -JavaHome $env:JAVA_HOME
```

最后一项使用 Robolectric 模拟 Android 13 和 15。首次运行会联网下载 Maven、Android 测试运行库和依赖。测试依赖无需随 Windows 和 Android 程序分发。
