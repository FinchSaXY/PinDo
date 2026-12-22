# PinDo v0.4.1

> **历史版本**　以下说明和安装包仅对应当时的版本。[下载最新版 Windows 和安卓，查看最新校验值](https://github.com/FinchSaXY/PinDo/releases/latest)

## 本版更新

- **Windows 桌面清单**　支持置顶和鼠标穿透。开启「背景」后，鼠标可直接操作下方窗口。
- **安卓看板与项目进度**　电脑和手机都能给子任务单独设置到期日，勾选后自动更新项目进度。
- **离线使用与双向同步**　无需注册 PinDo 账号或配置 API 密钥。可通过坚果云同步任务、分类配色和看板设置。

**[下载 Windows 版（ZIP）](https://github.com/FinchSaXY/PinDo/releases/download/v0.4.1/PinDo-v0.4.1-Windows.zip)　·　[下载安卓版（APK）](https://github.com/FinchSaXY/PinDo/releases/download/v0.4.1/PinDo-v0.4.1-Android.apk)　·　[图文入门](https://github.com/FinchSaXY/PinDo/blob/main/docs/getting-started.md)**

### 下载后怎么用

- **Windows**　把 ZIP 完整解压到可写文件夹，双击 `PinDo.exe`。建议 Windows 10 或 11，需要 .NET Framework 4.8。压缩包里还有中文说明、本地更新脚本和预览示例。
- **Android 8.0 及以上**　下载 APK，核对来源后安装。打开应用即可使用看板。升级请保留原应用数据，使用相同签名的新版覆盖安装。
- **校验文件**　Windows 版未做 Authenticode 签名。可使用 PowerShell 的 `Get-FileHash` 与 [SHA256SUMS.txt](https://github.com/FinchSaXY/PinDo/releases/download/v0.4.1/SHA256SUMS.txt) 核对。下方的 `Source code` 是开发用的源码。

### 第一次打开，试试这三件事

1. 先点「今天」，再点「添加任务」，到期日就填好了。给项目里的步骤分别设日期，今天要做的那一步也能筛出来。
2. 点任务标题添加子任务。勾完一步，主任务就会更新进度。完成备注里可以留交付记录，写周报时打开「已完成」回看。
3. 在 Windows 上点图钉置顶，再点「背景」让鼠标穿透。**双击「背景」恢复操作。**

[看两端截图](https://github.com/FinchSaXY/PinDo#readme) · [备份和升级](https://github.com/FinchSaXY/PinDo/blob/main/docs/getting-started.md#备份和升级)

### 可选的同步和自动化

- [连接自己的坚果云](https://github.com/FinchSaXY/PinDo/blob/main/坚果云同步使用说明.md)，任务、子任务、分类配色和看板设置会双向同步。首次连接前请备份，删除也会同步。手机后台同步可能受省电策略影响。
- [用 Codex 或本地脚本整理待办](https://github.com/FinchSaXY/PinDo/blob/main/docs/codex.md)。先预览再写入，已写入的任务可能在人工确认前同步。

### 验证范围

Windows 每日更新、离线读写、冲突恢复和模拟多设备 WebDAV 互操作测试已通过。Android 通过 Robolectric 启动和界面测试，尚未覆盖实际手机与所有厂商的后台省电策略。

PinDo 按 MIT 许可开放源码，Android 使用的 Gson 2.10 保留 Apache 2.0 许可。
