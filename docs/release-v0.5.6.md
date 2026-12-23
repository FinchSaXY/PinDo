# PinDo v0.5.6

> **历史版本**　以下说明和安装包仅对应当时的版本。[下载最新版 Windows 和安卓，查看最新校验值](https://github.com/FinchSaXY/PinDo/releases/latest)

## 本版更新

- **日期识别**　“下个星期四开会”和“下周四开会”现在都指向下一周的星期四。只说日期时不擅自指定时刻。输入“下个周四下午三点开会”会填入 15:00，并按会议提醒设置处理。
- **离线模型**　Windows 和安卓使用同一套新版日期提取和分类权重。分类仍优先保留手选结果，再参考当前看板。长通知包含多个时间或多项工作时，请核对日期和分类。
- **任务排序**　在分类内完成任务后，已完成项移到该分类的未完成任务下方。取消完成后恢复原位。
- **许可**　此版本的 PinDo 代码采用 [MIT + NO CLAUDE（MITNC-1.0）](https://github.com/FinchSaXY/PinDo/blob/v0.5.6/LICENSE)。第三方组件保留各自许可。

## 下载与升级

| 安装包 | 升级步骤 |
| --- | --- |
| [Windows 0.5.6（ZIP）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.6/PinDo-v0.5.6-Windows.zip) | Windows 10 / 11。先在「设置 → 备份与迁移」备份，从托盘退出，再用新版「划词预览版」内的文件覆盖原程序。保留原目录里的 `PinDo-Preview-Data`。 |
| [安卓 0.5.6（APK）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.6/PinDo-v0.5.6-Android.apk) | Android 8.0 及以上。建议先从「设置 → 导出备份」保存清单，然后直接覆盖安装，无需卸载。 |

[SHA-256 校验值](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.6/SHA256SUMS.txt) · [首次安装和旧版迁移](https://github.com/FinchSaXY/PinDo/blob/main/docs/getting-started.md) · [坚果云同步](https://github.com/FinchSaXY/PinDo/blob/main/坚果云同步使用说明.md)
