# PinDo v0.5.7

Windows 和安卓一同更新。两端沿用上一版的离线字段模型，权重为 114,712 字节（约 115 KB）。本次改进集中在日期解析，已有清单和同步设置可继续使用。

## 本版更新

- **中文日期**　支持“三月十日”“十一月二十日”“二月二号”和“二〇二七年五月四日”等写法，并检查闰年及每月的有效天数。
- **周次和时刻**　“补上上星期二缺的车票”按“补上 / 上星期二”解析。像“2026-12-3017:00”这样日期和时刻连在一起的写法，能在日和小时各占两位且时刻有效时拆开。
- **减少误报**　改进对电池型号、门牌号、地铁线路、储物柜、工单编号、书名、比分和计量单位的识别，减少误设截止日期的情况。

人名里有“周一”“周三”等字样，或通知里同时出现开始和结束时间时，保存前请核对日期与提醒。

## 下载与升级

| 安装包 | 升级步骤 |
| --- | --- |
| [Windows 0.5.7（ZIP）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.7/PinDo-v0.5.7-Windows.zip) | Windows 10 / 11。先在「设置 → 备份与迁移」备份，从托盘退出。用新版「划词预览版」里的文件覆盖原程序，保留原目录里的 `PinDo-Preview-Data`。 |
| [安卓 0.5.7（APK）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.7/PinDo-v0.5.7-Android.apk) | Android 8.0 及以上。建议先从「设置 → 导出备份」保存清单，再直接覆盖安装，无需卸载。 |

[SHA-256 校验值](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.7/SHA256SUMS.txt) · [安装与迁移](https://github.com/FinchSaXY/PinDo/blob/v0.5.7/docs/getting-started.md) · [坚果云同步](https://github.com/FinchSaXY/PinDo/blob/v0.5.7/坚果云同步使用说明.md)
