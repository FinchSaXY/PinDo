using System;
using System.Drawing;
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

        internal TaskCardTray(Action show, Action minimize, Action close)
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
                menu.Items.Add(CreateMenuItem("最小化", minimize));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(CreateMenuItem("关闭程序", close));

                notifyIcon = new NotifyIcon();
                notifyIcon.Icon = glyph;
                notifyIcon.Text = AppBrand.Name;
                notifyIcon.ContextMenuStrip = menu;
                notifyIcon.MouseClick += OnMouseClick;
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

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            if (notifyIcon != null)
            {
                notifyIcon.MouseClick -= OnMouseClick;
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
