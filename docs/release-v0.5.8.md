# PinDo v0.5.8

修复 Windows 和安卓使用坚果云自动同步时，反复下载未改动文件的问题。建议所有连接同一账号的设备一起升级。原有任务、同步设置和云端文件都可以保留。

## 同步变化

- 坚果云没有返回文件版本标识时，PinDo 会同时核对修改时间和字节数。电脑重启或手机后台进程重建后，已合并的文件也可以跳过下载。
- 用 4 份未修改的文件模拟连续 5 轮同步。旧版每端下载 20 次，新版每端只在首轮下载 4 次。后续单个文件变化时，只下载变动的文件。实际用量还会受到任务修改、附图和定期复查的影响。
- 同一秒内的等长改动可能暂时无法区分。缺少版本标识时，满 6 小时后的下一轮会重新读取。需要马上核对时，点「立即同步」会重新下载全部设备文件。

已用完的坚果云流量需等账号额度恢复。升级不会重置当月用量。

## 下载与升级

| 安装包 | 升级步骤 |
| --- | --- |
| [Windows 0.5.8（ZIP）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.8/PinDo-v0.5.8-Windows.zip) | Windows 10 / 11。先在「设置 → 备份与迁移」备份，再从托盘退出。用新版「划词预览版」里的文件覆盖原程序，保留原目录里的 `PinDo-Preview-Data`。 |
| [安卓 0.5.8（APK）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.8/PinDo-v0.5.8-Android.apk) | Android 8.0 及以上。建议先从「设置 → 导出备份」保存清单，再直接覆盖安装，无需卸载。 |

[SHA-256 校验值](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.8/SHA256SUMS.txt) · [安装与迁移](https://github.com/FinchSaXY/PinDo/blob/v0.5.8/docs/getting-started.md) · [坚果云同步](https://github.com/FinchSaXY/PinDo/blob/v0.5.8/坚果云同步使用说明.md)
