# PinDo v0.5.5

> **历史版本**　以下说明和安装包仅对应当时的版本。[下载最新版 Windows 和安卓，查看最新校验值](https://github.com/FinchSaXY/PinDo/releases/latest)

## 本版更新

- **安卓快速添加**　点按「粘贴/快速添加」可粘贴通知，长按可直接输入待办。剪贴板为空或内容无法识别时，点按也会打开输入框。
- **分类推荐**　Windows 和安卓根据当前看板中的相似任务推荐分类，优先参考手动选择的分类。识别在本机完成，无需配置 AI 服务。

## 下载与升级

| 安装包 | 从旧版升级 |
| --- | --- |
| **[Windows 0.5.5（ZIP）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.5/PinDo-v0.5.5-Windows.zip)** | Windows 10 / 11。使用 0.5.x 的用户先在「设置 → 备份与迁移」备份，再从托盘退出。用新版「划词预览版」内的文件覆盖原程序，保留原目录里的 `PinDo-Preview-Data`。 |
| **[安卓 0.5.5（APK）](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.5/PinDo-v0.5.5-Android.apk)** | Android 8.0 及以上。先在「设置 → 导出备份」保存清单，再直接覆盖安装。沿用原签名，无需卸载。 |

[SHA-256 校验值](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.5/SHA256SUMS.txt) · [首次安装和旧版迁移](https://github.com/FinchSaXY/PinDo/blob/main/docs/getting-started.md) · [坚果云同步](https://github.com/FinchSaXY/PinDo/blob/main/坚果云同步使用说明.md)

## 快速添加

- **安卓**　粘贴通知后，核对名称、分类、时间和地点，点「添加」保存。直接输入时也可按键盘上的「完成」保存。时间有歧义或与未完成任务重复时，应用会提示核对。首次使用提醒需在「设置 → 手机提醒」中开启并允许系统通知。
- **Windows**　选中文字，右键选择「＋ 添加到 PinDo」。如需预览分类和提醒，复制后按 `Ctrl+Alt+Shift+D`。

## 分类推荐

将「带麦片」移到自建的「早餐」分类后，在「全部」中输入「明早买燕麦片」，PinDo 会推荐「早餐」。已选中具体分类时，新任务直接归入该分类。

推荐依据包括当前看板的主任务标题和分类名称。自动推荐结果不计入手动选择记录。删除任务或分类后，相应记录不再参与推荐。升级会保留原有任务的分类。

开启坚果云同步后，分类选择记录随任务同步。建议先升级电脑和手机，再同步清单。
