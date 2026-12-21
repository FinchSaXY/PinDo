using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class BrowserSetup
{
    private const string Host = "cn.pindo.selection.preview";
    private static readonly string[] Keys = {
        @"SOFTWARE\Google\Chrome\NativeMessagingHosts\" + Host,
        @"SOFTWARE\Microsoft\Edge\NativeMessagingHosts\" + Host
    };

    [STAThread]
    public static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        const string title = "PinDo · 浏览器右键";
        bool register = args.Length == 1 && args[0] == "register";
        if (!register && (args.Length != 1 || args[0] != "unregister"))
        {
            MessageBox.Show("请双击「注册连接.cmd」或「撤销连接.cmd」。", title);
            return 1;
        }

        string folder = AppDomain.CurrentDomain.BaseDirectory;
        string manifest = Path.Combine(folder, Host + ".json");
        try
        {
            if (register && (!File.Exists(manifest) || !File.Exists(Path.Combine(folder, "PinDo.Selection.exe"))
                || !File.Exists(Path.Combine(folder, "扩展", "manifest.json"))))
                throw new FileNotFoundException("文件不全，请先完整解压「浏览器右键」文件夹。");

            bool replace = false;
            foreach (string name in Keys)
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(name))
                    replace |= key != null && !Matches(key, manifest);

            if (register && replace && MessageBox.Show("这台电脑已有其他路径的 PinDo 预览版连接。要改用当前文件夹吗？",
                title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes) return 0;

            int changed = 0;
            foreach (string name in Keys)
            {
                if (register)
                {
                    using (var key = Registry.CurrentUser.CreateSubKey(name))
                        key.SetValue("", manifest, RegistryValueKind.String);
                    changed++;
                }
                else
                {
                    // Only undo this folder's registration. Never delete an unrelated entry.
                    using (var key = Registry.CurrentUser.OpenSubKey(name, true))
                    {
                        if (key == null || !Matches(key, manifest)) continue;
                        key.DeleteValue("", false);
                        changed++;
                        if (key.SubKeyCount > 0 || key.ValueCount > 0) continue;
                    }
                    Registry.CurrentUser.DeleteSubKey(name, false);
                }
            }
            string result = register
                ? "已为当前用户注册。请在 Chrome 或 Edge 的扩展管理页开启开发人员模式，加载以下文件夹：\n\n" + Path.Combine(folder, "扩展")
                : (changed == 0 ? "当前文件夹没有已注册的连接。" : "已撤销当前文件夹的连接。") + "\n请在浏览器中移除「添加到 PinDo」扩展。";
            MessageBox.Show(result, title);
            return 0;
        }
        catch (Exception e)
        {
            MessageBox.Show("未能完成操作。\n" + e.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    private static bool Matches(RegistryKey key, string manifest)
    {
        return String.Equals(key.GetValue("") as string, manifest, StringComparison.OrdinalIgnoreCase);
    }
}
