using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace DeskCard
{
    internal sealed class TaskCardTray : IDisposable
    {
        private static readonly Color MenuSurface = Color.FromArgb(245, 252, 251);
        private static readonly Color MenuOutline = Color.FromArgb(170, 207, 203);
        private static readonly Color MenuHover = Color.FromArgb(224, 243, 241);

        private readonly Action show;
        private readonly ContextMenuStrip menu;
        private readonly NotifyIcon notifyIcon;
        private readonly Icon glyph;
        private bool disposed;

        internal TaskCardTray(Action show, Action minimize, Action close, Action paste = null)
        {
            this.show = show;
            glyph = AppBrand.TrayIcon();
            try
            {
                menu = new ContextMenuStrip
                {
                    ShowImageMargin = false,
                    BackColor = MenuSurface,
                    ForeColor = Color.FromArgb(24, 60, 67),
                    Renderer = new ToolStripProfessionalRenderer(new TrayColorTable())
                };
                menu.Items.Add(CreateMenuItem("打开 " + AppBrand.Name, show));
                if (paste != null) menu.Items.Add(CreateMenuItem("从剪贴板添加", paste));
                menu.Items.Add(CreateMenuItem("最小化", minimize));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(CreateMenuItem("关闭程序", close));

                notifyIcon = new NotifyIcon();
                notifyIcon.Icon = glyph;
                notifyIcon.Text = AppBrand.Name;
                notifyIcon.ContextMenuStrip = menu;
                notifyIcon.MouseClick += OnMouseClick;
                notifyIcon.BalloonTipClicked += OnReminderClick;
                notifyIcon.Visible = true;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private ToolStripMenuItem CreateMenuItem(string label, Action action)
        {
            var item = new ToolStripMenuItem(label);
            item.Click += delegate
            {
                if (!disposed)
                {
                    menu.Close();
                    action();
                }
            };
            return item;
        }

        private void OnMouseClick(object sender, MouseEventArgs args)
        {
            if (!disposed && args.Button == MouseButtons.Left)
                show();
        }

        private void OnReminderClick(object sender, EventArgs args)
        {
            if (!disposed) show();
        }

        private static string ShortText(string value, int limit)
        {
            string text = value.Replace('\r', ' ').Replace('\n', ' ');
            if (text.Length <= limit) return text;
            return text.Substring(0, Char.IsHighSurrogate(text[limit - 2]) ? limit - 2 : limit - 1) + "…";
        }

        // Keep room for the venue even for a long event title. The time is always
        // the event's start, not when the notification was posted.
        internal static string ReminderText(ReminderBatch due)
        {
            var message = new StringBuilder();
            foreach (TaskItem task in due.Scheduled.Concat(due.Overdue))
            {
                string day = task.DueDate.HasValue && task.DueDate.Value.Date != DateTime.Today
                    ? task.DueDate.Value.ToString("M月d日 ") : "";
                string place = String.IsNullOrWhiteSpace(task.Location) ? "" : " · " + ShortText(task.Location, 42);
                string prefix = (due.Overdue.Contains(task) ? "仍未完成 · " : "") + day +
                    (String.IsNullOrEmpty(task.DueTime) ? "" : task.DueTime + "  ");
                string line = prefix + ShortText(task.Title, 104 - prefix.Length - place.Length) + place;
                if (message.Length + line.Length > 225)
                {
                    message.AppendLine().Append("…点击打开看板");
                    break;
                }
                if (message.Length > 0) message.AppendLine();
                message.Append(line);
            }
            return message.ToString();
        }

        internal void Remind(ReminderBatch due)
        {
            if (disposed || due.Count == 0) return;
            string heading = due.Scheduled.Count == 0 ? "PinDo · " + due.Count + " 项任务仍未完成" :
                due.Overdue.Count > 0 ? "PinDo · " + due.Scheduled.Count + " 项定时提醒，" + due.Overdue.Count + " 项未完成" :
                due.Count == 1 ? "PinDo · 任务提醒" : "PinDo · " + due.Count + " 项任务提醒";
            notifyIcon.ShowBalloonTip(10000, heading, ReminderText(due), ToolTipIcon.Info);
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            if (notifyIcon != null)
            {
                notifyIcon.MouseClick -= OnMouseClick;
                notifyIcon.BalloonTipClicked -= OnReminderClick;
                notifyIcon.Visible = false;
                notifyIcon.Dispose();
            }
            if (menu != null)
                menu.Dispose();
            glyph.Dispose();
        }

        private sealed class TrayColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return MenuSurface; } }
            public override Color MenuBorder { get { return MenuOutline; } }
            public override Color MenuItemSelected { get { return MenuHover; } }
            public override Color MenuItemBorder { get { return MenuOutline; } }
            public override Color SeparatorDark { get { return MenuOutline; } }
            public override Color SeparatorLight { get { return MenuSurface; } }
        }
    }
}
