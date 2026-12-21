# 在 Codex 中整理 PinDo 待办

[通用指南和可复制的提示词](automation.md) · [PinDo 首页](../README.md)

Windows 版通过 `每日更新.ps1` 接收任务变更。Codex 是一种可选工具，其他能在 Windows 本机运行 PowerShell 的 AI 工具或脚本也可以使用这个入口。

1. 在支持本地项目的 Codex 桌面应用里打开 `PinDo-Preview.exe` 所在的「划词预览版」文件夹。
2. 先按[通用指南](automation.md#让-ai-工具整理本地笔记)准备指定笔记，在普通对话里试跑预览提示词。核对结果后再提交。「待确认」里的变更已经写入，开启坚果云后可能已经同步。
3. 需要定期整理时，按[定时整理步骤](automation.md#每天定时整理)设置本机定时任务。在定时任务列表里核对下次运行时间和工作目录。运行时请保持电脑开机和桌面应用运行，首次执行后核对看板与任务记录。具体入口与条件见 [OpenAI 定时任务说明](https://learn.chatgpt.com/docs/automations?surface=app)。

只给工具处理获准使用的资料。普通聊天工具也能[先整理行动项，再逐条添加](automation.md#只用对话整理)。
