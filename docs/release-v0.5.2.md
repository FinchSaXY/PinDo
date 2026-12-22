# PinDo v0.5.2

> **历史版本**　以下说明和安装包仅对应当时的版本。[下载最新版 Windows 和安卓，查看最新校验值](https://github.com/FinchSaXY/PinDo/releases/latest)

## 本版更新

- **Windows 右键添加**　修复「＋ 添加到 PinDo」遮挡原菜单的问题。按钮会根据菜单展开方向和屏幕剩余空间调整位置，菜单延迟出现或改变方向时也会跟随调整。
- **安卓**　本次仅更新 Windows。安卓沿用 v0.5.1，无需重复安装。

原菜单向下展开时，按钮显示在上方，向上展开时则优先显示在下方。靠近屏幕边缘时，按钮可移到菜单侧边。若 Windows 无法获取菜单边界，PinDo 会按可用空间估算位置。

## 下载与更新

- **[Windows 0.5.2（ZIP）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.2/PinDo-v0.5.2-Windows.zip)**　完整解压，打开「划词预览版」里的 `PinDo-Preview.exe`。
- **[安卓 0.5.1（APK）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.2/PinDo-v0.5.1-Android.apk)**　随附原版签名包，安卓功能没有变，已安装 0.5.1 的用户不用更新。
- [两个安装包的 SHA-256 校验值](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.2/SHA256SUMS.txt) · [图文教程与旧版迁移](https://github.com/FinchSaXY/PinDo/blob/main/docs/getting-started.md#备份和升级) · [坚果云同步](https://github.com/FinchSaXY/PinDo/blob/main/坚果云同步使用说明.md)

Windows 0.5.x 用户可在「设置 → 备份与迁移」中先备份，从托盘关闭程序，再把新版「划词预览版」里的文件覆盖到原程序目录，保留原路径和 `PinDo-Preview-Data` 文件夹。

### 一句话安装并设置每日更新

把下面这句话复制给 Codex 等能在 Windows 本机读写文件、运行 PowerShell 并设置定时任务的 AI 工具。可以把 18:00 换成你习惯的时间。

```text
请从 https://github.com/FinchSaXY/PinDo 下载并校验最新版 Windows 包，帮我安装 PinDo（升级前先备份并保留清单），
按仓库的 docs/automation.md 先用我指定的笔记预览一次，等我确认后设置每天 18:00 根据当天笔记
调用「每日更新.ps1」新增待办、更新状态，把「当前状态｜当天进展」按日期追加到「完成备注」，状态没变也记新进展，没有新信息就跳过。
```

定时整理时电脑需开机，AI 工具需能运行。只授权它读取你指定的笔记和更新看板所需的文件。
