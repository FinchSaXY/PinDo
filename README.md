<p align="center"><img src="源码/图标/PinDo.png" width="76" alt="PinDo 图钉和完成勾"></p>

<h1 align="center">PinDo</h1>

<p align="center"><strong>把待办钉在 Windows 桌面上，出门用安卓继续勾。</strong></p>

<p align="center">本地优先 · 可选坚果云双向同步 · 支持 Codex 和本地脚本更新任务</p>

<p align="center">
  <a href="https://github.com/FinchSaXY/PinDo/releases/latest">下载最新版</a> ·
  <a href="坚果云同步使用说明.md">设置双向同步</a> ·
  <a href="docs/codex.md">接入工作流</a> ·
  <a href="docs/build.md">从源码构建</a>
</p>

<p align="center">
  <img src="docs/images/desktop.png" height="482" alt="Windows 版，桌面上的本周计划">
  &nbsp;&nbsp;
  <img src="docs/images/android.png" height="482" alt="Android 版，同一份本周计划">
</p>

## 打开电脑就能看见下一步

把「准备项目周会」拆成「核对上周进度」和「制作汇报幻灯片」。勾掉第一项，父任务会显示 1/2 的进度。点「今天」就能找到今天到期的子任务，回到「全部」还能看见它属于哪个项目。

- **留在桌面**。在 Windows 上可置顶、收起到角落，或进入半透明背景模式让鼠标穿透。名字和颜色随你调整。
- **按自己的方式分类**。自定义分类和状态，按今天、紧急程度或完成情况筛选。可以给完成记录附上文字和截图。
- **断网也能用**。日常记录保存在本机，不需要注册 PinDo 账号，也无需配置大模型或 API 密钥。

## 开始使用

| 平台 | 下载后怎么做 |
| --- | --- |
| Windows | 下载 [PinDo-v0.4.1-Windows.zip](https://github.com/FinchSaXY/PinDo/releases/download/v0.4.1/PinDo-v0.4.1-Windows.zip)，完整解压到有写入权限的文件夹，双击 `PinDo.exe`。依赖 .NET Framework 4.8，建议使用 Windows 10 或 11。 |
| Android 8.0 及以上 | 下载 [PinDo-v0.4.1-Android.apk](https://github.com/FinchSaXY/PinDo/releases/download/v0.4.1/PinDo-v0.4.1-Android.apk)。确认发布来源和校验值后安装。手机端提供应用内看板。 |

初次使用先点「添加任务」。Windows 更新时先退出原程序，备份并保留原目录内的「桌面任务卡片数据」，再替换程序和脚本。安卓请保留原应用数据，在相同签名的版本间覆盖升级。

## 两个可选用法

### 让电脑和手机看到同一张清单

在坚果云生成第三方应用密码。电脑打开「设置 → 坚果云同步」，手机点「同步」，分别连接同一坚果云账号。任务、子任务、固定分类、状态配色、看板名称和背景参数会一起同步。窗口坐标和鼠标穿透只在各自的电脑上生效。

删除也会传到其他设备。任务和附图经 HTTPS 发送到你指定的坚果云账号，云端文件没有额外的端到端加密。Android 后台更新会受系统省电策略影响。见[同步步骤与冲突处理](坚果云同步使用说明.md)。

### 让 Codex 或自己的工作流整理待办

例如每天傍晚从指定的会议笔记提取行动项，交给 Windows 版 `每日更新.ps1`。先在 PowerShell 7 中预览一条示例，命令本身不会修改清单。

```powershell
.\examples\每日更新示例.ps1
```

想试着写入时，先在界面创建并保存一条任务，确认有「工作」分类和「待开始」状态，再运行 ` .\examples\每日更新示例.ps1 -PinDoDir . -Apply `。「待确认」里可以看到新增和修改标记。**提交后变更已经保存，启用同步时可能在人工确认前传到其他设备。**

脚本走本地标准输入。用 Codex 读笔记时，只有你授权的外部工作流需要相应服务。请先选好允许处理的资料范围。详见[可复制的 Codex 提示词和脚本示例](docs/codex.md)。

## 开发与许可

Windows 使用 C# 和 WPF，Android 使用 Java 原生界面。详见[构建和测试](docs/build.md)以及[坚果云同步协议](同步协议.md)。

PinDo 使用 [MIT 许可证](LICENSE)。Android 包含 Gson 2.10，见[第三方声明](THIRD-PARTY-NOTICES.txt)和 [Apache 2.0 许可证](LICENSE-Apache-2.0.txt)。提交问题时请使用虚构任务，移除账号、同步文件、私人笔记和截图中的个人信息。
