using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskCard
{
    internal abstract class SyncDialog : Window
    {
        protected readonly StackPanel Body = new StackPanel { Margin = new Thickness(24, 18, 24, 22) };
        protected readonly Brush Accent = TaskEditor.Brush(0x21756F);
        protected readonly Brush Muted = TaskEditor.Brush(0x47686C);

        protected SyncDialog(Window owner, string title, double width)
        {
            Owner = owner;
            Title = title;
            Width = Math.Min(width, SystemParameters.WorkArea.Width);
            MaxHeight = SystemParameters.WorkArea.Height;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = owner.Topmost;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Foreground = TaskEditor.Brush(0x183C43);
            Background = TaskEditor.Brush(0xF4FCFA);
            UseLayoutRounding = true;
            Content = new ScrollViewer { Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        }

        protected TextBlock Note(string text)
        {
            var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 21,
                Margin = new Thickness(0, 6, 0, 5), Foreground = Muted };
            Body.Children.Add(note);
            return note;
        }

        protected Button ActionButton(Panel panel, string label, bool primary = false)
        {
            var button = primary ? TaskEditor.CreateButton(label, Accent, Brushes.White, TaskEditor.Brush(0x155751))
                : TaskEditor.CreateButton(label, TaskEditor.Brush(0xDFF2EF), Accent, TaskEditor.Brush(0xC5E9E4));
            button.Margin = new Thickness(0, 6, 8, 0);
            button.Padding = new Thickness(13, 7, 13, 7);
            button.IsEnabledChanged += delegate { button.Opacity = button.IsEnabled ? 1 : 0.52; };
            panel.Children.Add(button);
            return button;
        }
    }

    internal sealed class CloudSettingsDialog : SyncDialog
    {
        internal Action<string, string, bool> SaveSettings;
        internal Action SyncNow;
        internal Action Review;
        private readonly TextBlock status;
        private readonly Button now, review, save;

        internal CloudSettingsDialog(Window owner, SyncSettings account) : base(owner, "坚果云同步", 446)
        {
            var enabled = new CheckBox { Content = "开启自动双向同步", FontSize = 15, FontWeight = FontWeights.SemiBold,
                Foreground = Accent, IsChecked = account == null || account.Enabled, Margin = new Thickness(0, 2, 0, 4) };
            Body.Children.Add(enabled);
            Note("自动合并电脑和手机上的任务、子任务、分类和状态。删除操作也会同步。窗口最小化后仍可同步。");
            Note("坚果云邮箱");
            var email = new TextBox { Text = account == null ? "" : account.Email, Padding = new Thickness(8, 6, 8, 6) };
            AutomationProperties.SetName(email, "坚果云邮箱");
            Body.Children.Add(email);
            bool stored = account != null && !String.IsNullOrEmpty(account.ProtectedPassword);
            Note(stored ? "应用密码（同一账号留空可沿用）" : "应用密码");
            var password = new PasswordBox { Padding = new Thickness(8, 6, 8, 6) };
            AutomationProperties.SetName(password, "坚果云应用密码");
            Body.Children.Add(password);
            Note("登录坚果云网页版，在「账户信息 → 安全选项」中添加第三方应用。请在此填写生成的应用密码，勿填登录密码。");
            status = Note("");
            status.Padding = new Thickness(10, 8, 10, 8);
            status.Background = Brushes.White;
            status.Foreground = Accent;
            var controls = new WrapPanel();
            Body.Children.Add(controls);
            save = ActionButton(controls, "保存设置", true);
            now = ActionButton(controls, "立即同步");
            review = ActionButton(controls, "处理冲突");
            ActionButton(controls, "关闭").IsCancel = true;
            now.Click += delegate { SyncNow(); };
            review.Click += delegate { Review(); };
            save.Click += delegate
            {
                string address = email.Text.Trim();
                string secret = password.Password.Trim();
                bool use = enabled.IsChecked == true;
                if (use && (address.IndexOf('@') < 1 || address.EndsWith("@") || address.Contains(":") ||
                    address.Any(Char.IsWhiteSpace) || address.Any(Char.IsControl)))
                {
                    AppDialog.Notice(this, "坚果云同步", "请输入坚果云账号的邮箱。");
                    email.Focus();
                    return;
                }
                if (use && secret.Length == 0 && (!stored || !String.Equals(address, account.Email, StringComparison.OrdinalIgnoreCase)))
                {
                    AppDialog.Notice(this, "坚果云同步", "请输入坚果云生成的应用密码。");
                    password.Focus();
                    return;
                }
                try { SaveSettings(address, secret, use); }
                catch (Exception) { AppDialog.Notice(this, "坚果云同步", "设置保存失败，请检查本机同步记录和文件权限。"); }
            };
            Closed += delegate { password.Clear(); };
        }

        internal void RefreshStatus(string message, bool enabled, bool busy, int conflicts)
        {
            status.Text = message;
            save.IsEnabled = !busy;
            now.IsEnabled = enabled && !busy;
            review.IsEnabled = enabled && !busy;
            review.Visibility = conflicts == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    internal sealed class SyncConflictDialog : SyncDialog
    {
        private readonly Dictionary<string, object> records;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit = 160 };
        private readonly ListBox versions = new ListBox { Height = 268, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        private readonly string device;
        internal string RecordKey { get; private set; }
        internal string Writer { get; private set; }

        internal SyncConflictDialog(Window owner, string document, string device) : base(owner, "处理同步冲突", 510)
        {
            this.device = device;
            var root = (Dictionary<string, object>)json.DeserializeObject(document);
            records = (Dictionary<string, object>)root["records"];
            Note("两台设备分别改动了同一项。请选择要保留的版本，保存后会同步到其他设备。");
            var selector = new ComboBox { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 4, 0, 10) };
            foreach (string key in DeskSync.ConflictKeys(document))
            {
                string label = key == "colors" ? "看板与分类设置" : key == "statuses" ? "状态管理" :
                    key == "order:root" ? "任务排列顺序" :
                    key.StartsWith("order:", StringComparison.Ordinal) ? "子任务顺序 · " + TitleFor(key.Substring(6)) :
                    "任务 · " + TitleFor(key.Substring(5));
                selector.Items.Add(new ComboBoxItem { Content = label, Tag = key });
            }
            Body.Children.Add(selector);
            ScrollViewer.SetHorizontalScrollBarVisibility(versions, ScrollBarVisibility.Disabled);
            Body.Children.Add(versions);
            var controls = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            Body.Children.Add(controls);
            ActionButton(controls, "暂不处理").IsCancel = true;
            var confirm = ActionButton(controls, "保留所选版本", true);
            confirm.IsEnabled = false;
            versions.SelectionChanged += delegate { confirm.IsEnabled = versions.SelectedItem != null; };
            selector.SelectionChanged += delegate
            {
                RecordKey = (string)((ComboBoxItem)selector.SelectedItem).Tag;
                versions.Items.Clear();
                foreach (Dictionary<string, object> revision in (object[])records[RecordKey])
                {
                    string writer = (string)revision["writer"];
                    string source = writer == this.device ? "本机" : "其他设备 · " + writer.Substring(0, 8);
                    string detail = Describe(revision["value"]);
                    var text = new TextBlock { Text = source + "\n" + detail, TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(9, 8, 9, 8), LineHeight = 21 };
                    var card = new StackPanel();
                    card.Children.Add(text);
                    AddPreviews(card, revision["value"] as Dictionary<string, object>);
                    versions.Items.Add(new ListBoxItem { Content = card, Tag = writer });
                }
            };
            selector.SelectedIndex = 0;
            confirm.Click += delegate
            {
                if (versions.SelectedItem == null) return;
                Writer = (string)((ListBoxItem)versions.SelectedItem).Tag;
                DialogResult = true;
            };
        }

        private void AddPreviews(Panel card, Dictionary<string, object> data)
        {
            if (data == null || !data.ContainsKey("task")) return;
            var task = data["task"] as Dictionary<string, object>;
            object attached;
            if (task == null || !task.TryGetValue("CompletionImages", out attached) || !(attached is object[])) return;
            var images = new WrapPanel { Margin = new Thickness(8, 2, 8, 8) };
            var codec = new DataContractJsonSerializer(typeof(TaskNoteImage));
            foreach (object value in (object[])attached)
            {
                if (value == null) continue;
                var image = TaskStore.DecodeSyncPart<TaskNoteImage>(codec, json, value).GetPreview();
                if (image != null)
                    images.Children.Add(new Image { Source = image, MaxHeight = 130, MaxWidth = 182, Margin = new Thickness(3) });
            }
            if (images.Children.Count > 0) card.Children.Add(images);
        }

        private string TitleFor(string id)
        {
            object heads;
            if (records.TryGetValue("task:" + id, out heads))
                foreach (Dictionary<string, object> revision in (object[])heads)
                {
                    var data = revision["value"] as Dictionary<string, object>;
                    if (data != null) return Convert.ToString(((Dictionary<string, object>)data["task"])["Title"]);
                }
            return "已删除 · " + id.Substring(0, 8);
        }

        private string Describe(object value)
        {
            if (value == null) return "删除此项";
            var order = value as object[];
            if (order != null) return order.Length == 0 ? "无排序记录" :
                String.Join(" → ", order.Select(id => TitleFor((string)id)));
            var data = (Dictionary<string, object>)value;
            if (RecordKey == "colors")
            {
                var profile = TaskStore.DecodeSyncPart<CategoryColorProfile>(
                    new DataContractJsonSerializer(typeof(CategoryColorProfile)), json, data);
                profile.NormalizeBoard();
                var pins = profile.GetPinnedCategories();
                var options = profile.Options().Select(entry => entry.Name + "  " + entry.Hex +
                    (pins.Contains(entry.Id) ? "  ·  已固定" : "")).ToArray();
                return "看板  " + (profile.BoardTitle ?? "桌面任务") + "\n背景  " +
                    (profile.BoardColor ?? CategoryColorProfile.DefaultBoardColor) + "  ·  透明度 " +
                    (profile.SharedTransparency ?? BackgroundTransparency.Default) + "%\n" +
                    (options.Length == 0 ? "没有分类" : String.Join("\n", options));
            }
            if (RecordKey == "statuses")
            {
                var profile = TaskStore.DecodeSyncPart<StatusProfile>(
                    new DataContractJsonSerializer(typeof(StatusProfile)), json, data);
                return String.Join("\n", profile.Options().Select(entry => entry.Name + "  " + entry.Hex +
                    "  ·  " + Choice((int)entry.Kind, "待开始", "进行中", "已完成", "等待")));
            }
            var task = (Dictionary<string, object>)data["task"];
            var result = new StringBuilder(Convert.ToString(task["Title"]));
            if (data["parent"] != null) result.Append("\n所属任务  " + TitleFor((string)data["parent"]));
            foreach (var field in task)
            {
                if (field.Value == null) continue;
                switch (field.Key)
                {
                    case "Id": case "Title": break;
                    case "State": result.Append("\n状态  " + Choice(field.Value, "待办", "进行中", "已完成", "等待中")); break;
                    case "Priority": result.Append("\n优先级  " + Choice(field.Value, "普通", "中等", "紧急")); break;
                    case "Category": result.Append("\n分类  " + Choice(field.Value, "个人", "工作", "科研")); break;
                    case "DueDate": result.Append("\n截止日期  " + field.Value); break;
                    case "CompletedDate": result.Append("\n完成日期  " + field.Value); break;
                    case "CreatedDate": result.Append("\n创建日期  " + field.Value); break;
                    case "CompletionNote": result.Append("\n完成记录  " + field.Value); break;
                    case "CompletionImages": result.Append("\n附图  " + ((object[])field.Value).Length + " 张"); break;
                    case "Expanded": result.Append("\n子任务  " + (Convert.ToBoolean(field.Value) ? "已展开" : "已折叠")); break;
                    case "CategoryId": result.Append("\n分类标识  " + field.Value); break;
                    case "StatusId": result.Append("\n状态标识  " + field.Value); break;
                    case "NameColor": result.Append("\n标题颜色  " + field.Value); break;
                    case "ManualOrder": result.Append("\n手动排序  " + field.Value); break;
                    default: result.Append("\n" + field.Key + "  " + json.Serialize(field.Value)); break;
                }
            }
            return result.ToString();
        }

        private static string Choice(object value, params string[] options)
        {
            int index;
            return Int32.TryParse(Convert.ToString(value), out index) && index >= 0 && index < options.Length
                ? options[index] : Convert.ToString(value);
        }
    }
}
