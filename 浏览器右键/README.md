# PinDo 浏览器右键扩展

发布时将整个 `便携组件` 目录复制为「浏览器右键」，不要移动其中的文件。安装和撤销见[先读我](便携组件/先读我.txt)。

## 从源码重建

在 Windows、.NET Framework 4.8 与 PowerShell 7 环境运行 `./build.ps1`。添加 `-Test` 可用 Node.js 和独立测试管道验证浏览器事件及连接协议。测试不会运行注册程序。

- 浏览器仅请求 `contextMenus` 和 `nativeMessaging` 两项权限。扩展固定公钥用于稳定开发模式的扩展 ID。未使用网站权限、注入脚本、网络请求或剪贴板。
- 仅当前用户的两个 `NativeMessagingHosts` 子项配置默认值，分别在 `HKCU\SOFTWARE\Google\Chrome` 和 `HKCU\SOFTWARE\Microsoft\Edge` 下，主机名称为 `cn.pindo.selection.preview`。撤销工具只清理指向自身目录的连接。
- 当前端点击选区菜单，浏览器按原生消息协议发送单个 JSON 对象，仅含 `text` 字段。桥接程序检查扩展来源和当前用户的管道所有者，将原文作为 UTF-8 发送至 `PinDo.0.5.0.Selection.<SID>`，四字节小端长度作为前缀。返回值为单字节确认。每次只接收一条消息，不持久化文字。最终是否保存由 PinDo 用户决定。
- 测试覆盖模拟的安装事件、选区与错误反馈、最小权限、扩展标识、错误来源、UTF-8、超长和异常输入、确认、拒绝及超时。真实浏览器加载与用户级注册需在安装时核对。

相关文档见 [Chrome 右键菜单](https://developer.chrome.com/docs/extensions/reference/api/contextMenus)、[Chrome 原生消息](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging)、[Edge 原生消息](https://learn.microsoft.com/en-us/microsoft-edge/extensions/developer-guide/native-messaging)和[固定扩展标识](https://developer.chrome.com/docs/extensions/reference/manifest/key)。
