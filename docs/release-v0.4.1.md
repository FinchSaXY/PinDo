PinDo 是一张可以放在 Windows 桌面上、也能在 Android 上继续使用的任务清单。任务保存在本机，离线可用。无需 PinDo 账号、大模型或 API 密钥。

### 选哪个文件

- **PinDo-v0.4.1-Windows.zip**　完整解压到可写目录，打开 PinDo.exe。内含每日更新脚本、预览示例和中文指南。
- **PinDo-v0.4.1-Android.apk**　适用于 Android 8.0 及以上版本。升级时保留应用和本地数据。
- **SHA256SUMS.txt**　可用 PowerShell 的 `Get-FileHash` 核对下载文件。Windows 版未做 Authenticode 签名。

### 日常使用

在桌面上按今天、紧急或状态筛选，给项目拆分子任务，完成后保留记录。需要多端同步时，在电脑和手机连接同一坚果云账号。要从笔记生成任务时，可让 Codex 或其他工作流调用 Windows 本地脚本。先用示例预览，再决定是否提交。

脚本提交的变更会保存并标记为待确认，可能在确认前同步。云端使用坚果云 WebDAV，删除也会同步。首次连接和升级前请备份。手机应用内提供看板，背景透明度用于电脑背景模式。

### 验证范围

Windows 每日更新、离线读写、冲突恢复和模拟多设备 WebDAV 互操作测试已通过。Android 在 Robolectric 运行启动及界面测试，尚未覆盖实际手机与所有厂商的后台省电策略。

[看板截图与入门](https://github.com/FinchSaXY/PinDo#readme) · [Codex 工作流示例](https://github.com/FinchSaXY/PinDo/blob/v0.4.1/docs/codex.md) · [坚果云设置](https://github.com/FinchSaXY/PinDo/blob/v0.4.1/坚果云同步使用说明.md)

PinDo 按 MIT 许可开放源码，Android 使用的 Gson 2.10 保留 Apache 2.0 许可。
