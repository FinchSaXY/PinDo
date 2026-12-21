# PinDo v0.5.1 · 桌面看板的「Pin」按钮

Windows 看板顶部的「背景」改名为 **Pin**。单击后，清单留在桌面，鼠标可以直接操作下面的窗口。**双击 Pin 恢复操作。** 左侧图钉仍负责置顶。

配好 Windows 自动整理后，AI 可以根据当天笔记更新任务状态，再把当天的进展按日期追加到「完成备注」。连续几天都显示「进行中」时，也能看出每天做了什么。这次补充了[通用 AI 提示词和设置步骤](https://github.com/FinchSaXY/PinDo/blob/main/docs/automation.md)，支持能在本机运行 PowerShell 的工具。日常通知识别无需接入外部 AI。

## 下载与使用

- **Windows 10 / 11**　[下载 v0.5.1 ZIP](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.1/PinDo-v0.5.1-Windows.zip) · [SHA-256 校验值](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.1/SHA256SUMS.txt)。完整解压，进入「划词预览版」，运行 `PinDo-Preview.exe`。选中文字，右击「＋ 添加到 PinDo」直接保存。
- **安卓 8.0 及以上**　[下载已签名的 v0.5.0 APK](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.0/PinDo-v0.5.0-Android.apk) · [安卓校验值](https://github.com/FinchSaXY/PinDo/releases/download/v0.5.0/SHA256SUMS.txt)。复制通知，打开 PinDo，点「粘贴添加」，核对后点「添加」。安卓 0.5.1 源码已改用「Pin」，安装包仍为 0.5.0，点「背景」可调整看板颜色和电脑透明度。
- **同步**　电脑和手机使用同一个坚果云账号，各自创建应用密码。开启同步后，任务、进度备注、通知原文和删除操作都会同步。[坚果云设置](https://github.com/FinchSaXY/PinDo/blob/main/坚果云同步使用说明.md)

## Windows 升级

先在「设置 → 备份与迁移」备份。使用 0.5.0 时，从托盘关闭程序，把压缩包里「划词预览版」内的文件覆盖到原程序目录，保留 `PinDo-Preview-Data` 和原来的程序路径。使用 0.4.1 时，请按[图文升级指南](https://github.com/FinchSaXY/PinDo/blob/main/docs/getting-started.md#备份和升级)导入清单并重新连接同步。

## 使用案例 · 任务状态没变，今天做了什么？

让 AI 每天从工作笔记里整理「准备项目汇报」的进展。周五点开这条任务，在「完成备注」里就能看到这几天的过程。

```text
2026-12-14 进行中｜整理了三组数据，列出汇报提纲。
2026-12-15 进行中｜完成初稿，发现两处数据口径不一致。
2026-12-16 等待｜已发给业务组核对，等对方回复。
2026-12-17 已完成｜收到确认，修正图表并提交终稿。
```

前两天的任务状态相同，做了什么、卡在哪里、后来怎样解决，都能从记录里找到。
