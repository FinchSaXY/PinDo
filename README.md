<p align="center"><img src="源码/图标/PinDo.png" width="76" alt="PinDo 图钉和完成勾"></p>

<h1 align="center">PinDo</h1>

<p align="center"><strong>把待办钉在 Windows 桌面，抬眼就知道下一步做什么。</strong></p>
<p align="center">离线可用 · 无需注册 · 支持 Android · 可选坚果云双向同步</p>

<p align="center">
  <strong><a href="https://github.com/FinchSaXY/PinDo/releases/download/v0.4.1/PinDo-v0.4.1-Windows.zip">下载 Windows 版（ZIP）</a></strong>　·　
  <strong><a href="https://github.com/FinchSaXY/PinDo/releases/download/v0.4.1/PinDo-v0.4.1-Android.apk">下载安卓版（APK）</a></strong>　·　
  <a href="https://github.com/FinchSaXY/PinDo/releases/latest">最新版本与校验值</a>
</p>

<p align="center">
  <a href="docs/getting-started.md">第一次使用</a>　·　
  <a href="坚果云同步使用说明.md">同步电脑和手机</a>　·　
  <a href="docs/codex.md">用 Codex 整理待办</a>
</p>

**离周会还有三天，幻灯片今天就要交。** 在 PinDo 里，你可以给「准备项目周会」和下面的每一步分别设到期日。点「今天」，展开周会，就能看到「制作汇报幻灯片」。勾掉一步，项目进度跟着更新，省得在每日清单里再抄一遍。

<p align="center">
  <img src="docs/images/desktop.png" height="482" alt="Windows 看板。项目周会还有三天，两个子任务已完成一个，制作汇报幻灯片今天到期。">
  &nbsp;&nbsp;
  <img src="docs/images/android.png" height="482" alt="Android 应用内的同一张看板，保留了分类颜色、子任务和进度。">
</p>

## 哪些操作可以省下来？

- **写东西时不用来回切窗口。** 把清单钉在文档旁边，打开「背景」让卡片半透明。鼠标可以穿过卡片，直接选中下面的文字。要勾任务，双击「背景」就能恢复操作。
- **记一条今天的事，省去翻日历。** 先点「今天」再添加，日期就填好了。要挑最紧急的事，点「紧急」。倒计时条告诉你还剩多少时间，`1/2` 告诉你做完了几步。
- **少翻几次分类。** 比如固定「工作」，再点「科研」，两个分类可以一起看。给等同事回复的事标上「等待」，下次集中跟进。分类、状态和颜色都能自己改。
- **写周报时有据可查。** 当天勾完的任务还看得见，过了当天会从日常视图收起。打开「已完成」就能翻回记录。在电脑上还可以把交付截图直接粘进「完成备注」。
- **出门接着用，回家不用再对一遍清单。** 连接自己的坚果云后，手机上勾完的任务会同步回电脑。换一台电脑，分类配色、看板名称和背景设置也能带过去。

## 下载后怎么开始？

| 平台 | 第一次打开 |
| --- | --- |
| Windows 10 / 11（建议） | 完整解压 ZIP 到有写入权限的文件夹，双击 `PinDo.exe`。需要 .NET Framework 4.8。 |
| Android 8.0 及以上 | 在手机上下载 APK，核对来源和校验值后安装。打开应用即可看到看板。 |

点「添加任务」就能开始。日常使用只需本机，**不用注册 PinDo 账号、配置大模型或填写 API 密钥**。第一次试用可以跟着[图文入门教程](docs/getting-started.md)做一遍上面的周会清单。升级前请先[备份数据](docs/getting-started.md#备份和升级)。

## 同步和自动化（可选）

**多台设备用同一张看板**　电脑进「设置 → 坚果云同步」，手机点「同步」，用同一坚果云账号和各自的应用密码连接。[查看配置步骤和同步范围](坚果云同步使用说明.md)。删除也会同步。云端文件没有额外的端到端加密，安卓后台同步可能受省电设置影响。

**从会议笔记整理待办**　Windows 版附带本地脚本。可以让 Codex 从指定笔记提取行动项，或用自己的脚本批量更新进度。先预览，再决定是否写入。写入后的变更会标为「待确认」，开启同步时可能在确认前传到其他设备。[试用示例和可复制的提示词](docs/codex.md)。

## 开发与许可

Windows 使用 C# 和 WPF，Android 使用 Java 原生界面。参见[构建与测试](docs/build.md)和[同步协议](同步协议.md)。欢迎[反馈问题](https://github.com/FinchSaXY/PinDo/issues)，请使用虚构任务，移除账号、同步文件、私人笔记和截图中的个人信息。

PinDo 采用 [MIT 许可证](LICENSE)。Android 包含 Gson 2.10，详见[第三方声明](THIRD-PARTY-NOTICES.txt)和 [Apache 2.0 许可证](LICENSE-Apache-2.0.txt)。
