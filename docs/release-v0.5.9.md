# PinDo v0.5.9

Windows 和安卓改为先检查坚果云文件版本，再取回变化的任务文件。没有变动时，「立即同步」也能跳过已核对的文件。

## 更新方式

- Windows 在保存、启动、切回窗口、唤醒和恢复联网时检查更新。检测到匹配的坚果云默认同步目录时，还会监听其他设备文件的变化。未启用坚果云客户端或使用自定义目录的电脑，可以切回 PinDo 或点「立即同步」。
- 安卓在打开应用、回到前台和修改任务时检查更新。只有同时开启手机提醒和自动同步，才向 Android 申请后台检查。省电策略可能推迟后台任务，临近提醒时建议主动打开应用检查。
- 坚果云提供稳定版本标识时，未变的文件无需每 6 小时重新下载。没有标识时按修改时间和大小判断，在下次检查时按需复核。首次升级、信息缺失或服务器未确认新版本时仍可能下载文件。

## 安装

升级前请保留清单备份。Windows 退出后覆盖程序，保留 `PinDo-Preview-Data`。安卓直接覆盖安装。账号和云端同步目录保持不变。

[Windows ZIP](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.9/PinDo-v0.5.9-Windows.zip) · [安卓 APK](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.9/PinDo-v0.5.9-Android.apk) · [SHA-256 校验表](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.9/SHA256SUMS.txt)
