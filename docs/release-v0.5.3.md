> **历史版本**　以下说明和安装包仅对应当时的版本。[下载最新版 Windows 和安卓，查看最新校验值](https://github.com/FinchSaXY/PinDo/releases/latest)

# PinDo v0.5.3 · 会议提前提醒，普通待办未完成再提醒

Windows 和安卓现在可以分别选择「全部开启」「仅会议」或「全部关闭」。如果只想收到会议提醒和未完成的待办，也可以单独关掉「普通任务定时提醒」。

## 什么时候会收到通知？

| 记下的事 | 默认提醒方式（全部开启时） |
| --- | --- |
| 明天下午开个会 | 暂按 13:00 开始，12:45 提醒一次。即使忘了勾完成，开会时和会后也不会重复提醒。 |
| 明早取快递 | 保留「早上」，不填具体时刻。到中午 12:00 还没完成才提醒一次。 |
| 明天下午三点前交材料 | 保留 15:00 的截止时间。到点提醒，15:30 仍未完成再提醒一次。 |
| 明天还书 | 只记日期。到期日过后的第一个早上 09:00 还没完成才提醒一次。 |

普通待办写了时段时，早上或上午在 12:00 检查，中午在 14:00，下午在 18:00，傍晚在 20:00，晚上在 22:00。没有日期的任务不自动提醒。

## 下载与更新

- **[安卓 0.5.3（APK）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.3/PinDo-v0.5.3-Android.apk)**　Android 8.0 及以上。建议先在「设置 → 导出备份」保存清单，再覆盖安装，无需卸载。打开「设置 → 手机提醒」，选择提醒类别，点「保存」并允许系统通知。首次使用默认关闭，已开启手机提醒的用户升级后默认三类全开。
- **[Windows 0.5.3（ZIP）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.3/PinDo-v0.5.3-Windows.zip)**　0.5.x 用户先在「设置 → 备份与迁移」备份，从托盘关闭程序，再用新版「划词预览版」内的文件覆盖原程序，保留原目录中的 `PinDo-Preview-Data`。打开「设置 → 提醒设置」选择提醒类别，默认全部开启。
- [安装包 SHA-256 校验值](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.3/SHA256SUMS.txt) · [图文教程与旧版迁移](https://github.com/FinchSaXY/PinDo/blob/main/docs/getting-started.md#备份和升级) · [坚果云同步](https://github.com/FinchSaXY/PinDo/blob/main/坚果云同步使用说明.md)

电脑和手机各自发送通知。跨设备使用时，请让任务和完成状态在提醒前同步到另一台设备。Windows 需要保持 PinDo 运行，手机省电或后台限制可能延迟通知。
