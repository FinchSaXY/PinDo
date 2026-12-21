using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskCard
{
    internal static class SelectionPlacement
    {
        private delegate bool EnumWindow(IntPtr hwnd, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindow callback, IntPtr data);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        // Weixin 4.2 paints a 24 DIP shadow inside its layered Qt tool HWND.
        // Use the same visible rectangle for discovery, hit testing and dismissal.
        internal static Rectangle MenuFace(string name, uint style, uint extended, Rectangle raw, double scale)
        {
            if (!IsLayeredTool(name, style)) return raw;
            const uint required = 0x80000 | 0x80 | 8; // WS_EX_LAYERED, TOOLWINDOW, TOPMOST
            if ((extended & required) != required || !IsChatPopup(name, style, raw, scale)) return Rectangle.Empty;
            int margin = (int)Math.Round(24 * scale);
            return Rectangle.Inflate(raw, -margin, -margin);
        }

        private static bool IsLayeredTool(string name, uint style)
        {
            return (style & 0xD0C00000u) == 0x10000000u &&
                name.StartsWith("Qt", StringComparison.Ordinal) &&
                name.EndsWith("QWindowToolSaveBits", StringComparison.Ordinal);
        }

        internal static bool HitPopup(IntPtr owner, IntPtr hit, Rectangle expected, double scale)
        {
            IntPtr root = GetAncestor(hit, 2);
            Rect rect;
            var name = new StringBuilder(256);
            uint source, other;
            if (root == IntPtr.Zero || root == owner || !IsWindowVisible(root) || !GetWindowRect(root, out rect) ||
                GetWindowThreadProcessId(owner, out source) == 0 || GetWindowThreadProcessId(root, out other) == 0 ||
                source != other || GetClassName(root, name, name.Capacity) == 0) return false;
            var raw = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            return !expected.IsEmpty && MenuFace(name.ToString(), GetWindowLong(root, -16),
                GetWindowLong(root, -20), raw, scale) == expected;
        }

        // Some custom menu windows have no stable class name. After the button
        // is released, accept a capture only on a separate, visible, same-app
        // popup anchored at the original click. This never authorizes a click.
        internal static bool CapturedMenu(IntPtr owner, IntPtr capture, Point click, double scale)
        {
            if (owner == IntPtr.Zero || capture == IntPtr.Zero) return false;
            IntPtr root = GetAncestor(capture, 2);
            uint pid, other;
            Rect rect;
            if (root == IntPtr.Zero || root == owner || !IsWindowVisible(root) ||
                GetWindowThreadProcessId(owner, out pid) == 0 || GetWindowThreadProcessId(root, out other) == 0 ||
                pid != other || !GetWindowRect(root, out rect)) return false;
            var box = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            return (GetWindowLong(root, -16) & 0xC0C00000u) == 0x80000000u &&
                box.Height >= 60 * scale && box.Height <= 720 * scale &&
                MenuDistance(click, box, scale) != Double.MaxValue;
        }

        // Check window metadata only. A drag can end near an unrelated tool window.
        internal static Rectangle FindMenu(IntPtr owner, Point click, double scale, bool chat = false)
        {
            uint source;
            if (owner == IntPtr.Zero || GetWindowThreadProcessId(owner, out source) == 0)
                return Rectangle.Empty;

            var best = Rectangle.Empty;
            double nearest = Double.MaxValue;
            var name = new StringBuilder(256);
            EnumWindows(delegate(IntPtr hwnd, IntPtr data)
            {
                uint pid;
                Rect r;
                if (hwnd == owner || GetWindowThreadProcessId(hwnd, out pid) == 0 || pid != source ||
                    !IsWindowVisible(hwnd) || !GetWindowRect(hwnd, out r)) return true;

                var box = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (GetClassName(hwnd, name, name.Capacity) == 0) return true;
                var style = GetWindowLong(hwnd, -16);
                if (!IsMenuClass(name.ToString(), style) &&
                    !(chat && IsChatPopup(name.ToString(), style, box, scale))) return true;
                box = MenuFace(name.ToString(), style, GetWindowLong(hwnd, -20), box, scale);
                var distance = MenuDistance(click, box, scale);
                if (distance >= nearest) return true;
                nearest = distance;
                best = box;
                return distance != 0; // EnumWindows visits the topmost candidate first.
            }, IntPtr.Zero);
            return best;
        }

        // Weixin can use a frameless Qt tool window instead of QWindowPopup.
        // This is a geometry hint, never permission to click the first row.
        internal static bool IsChatPopup(string name, uint style, Rectangle box, double scale)
        {
            if (IsLayeredTool(name, style))
                return box.Width >= 158 * scale && box.Width <= 368 * scale &&
                    box.Height >= 108 * scale && box.Height <= 768 * scale;
            return (style & 0xC0C00000u) == 0x80000000u && box.Height >= 60 * scale &&
                box.Width >= 110 * scale && box.Width <= 320 * scale && box.Height <= 720 * scale &&
                (name.StartsWith("Qt", StringComparison.Ordinal) && name.Contains("QWindow") ||
                 name.StartsWith("Weixin", StringComparison.OrdinalIgnoreCase) ||
                 name.StartsWith("WeChat", StringComparison.OrdinalIgnoreCase));
        }

        internal static bool IsMenuClass(string name, uint style)
        {
            const uint popup = 0x80000000, child = 0x40000000, caption = 0x00C00000;
            if ((style & (popup | child)) != popup || (style & caption) == caption) return false;
            return name == "#32768" || name == "Xaml_WindowedPopupClass" ||
                name.IndexOf("PopupMenu", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (name.StartsWith("Qt", StringComparison.Ordinal) &&
                    name.IndexOf("QWindowPopup", StringComparison.Ordinal) >= 0);
        }

        // Context menus flip around the pointer near the right and bottom screen edges.
        internal static double MenuDistance(Point click, Rectangle menu, double scale)
        {
            if (menu.Width < 88 * scale || menu.Width > 540 * scale || menu.Height < 24 * scale)
                return Double.MaxValue;
            int dx = Math.Min(Math.Abs(click.X - menu.Left), Math.Abs(click.X - menu.Right));
            int dy = Math.Min(Math.Abs(click.Y - menu.Top), Math.Abs(click.Y - menu.Bottom));
            return dx <= 32 * scale && dy <= 42 * scale ? dx + dy : Double.MaxValue;
        }

        internal static Rectangle Feedback(Rectangle menu, Rectangle area, double scale, Size size)
        {
            int gap = (int)Math.Ceiling(6 * scale);
            int x = Math.Max(area.Left, Math.Min(menu.Left, area.Right - size.Width));
            int y = menu.Top - gap - size.Height;
            if (y < area.Top) y = menu.Bottom + gap;
            if (y + size.Height > area.Bottom)
            {
                x = menu.Right + gap + size.Width <= area.Right ? menu.Right + gap : menu.Left - size.Width - gap;
                y = Math.Min(menu.Top, area.Bottom - size.Height);
            }
            return new Rectangle(Math.Max(area.Left, x), Math.Max(area.Top, y), size.Width, size.Height);
        }

        internal static Rectangle Bounds(Point click, Rectangle area, double scale, Rectangle menu, bool chat = false)
        {
            if (area.Width <= 0 || area.Height <= 0) return Rectangle.Empty;
            int gap = (int)Math.Ceiling(3 * scale);
            int h = Math.Min(area.Height, (int)Math.Ceiling(36 * scale));
            bool found = menu.Width > 0 && menu.Height > 0 && menu.IntersectsWith(area);
            int w = Math.Min(area.Width, found ? menu.Width : (int)Math.Ceiling(148 * scale));
            int x = found ? menu.Left : click.X;
            int y = click.Y - h - gap;
            if (found)
            {
                if (chat && menu.Top - h - gap >= area.Top)
                {
                    int width = Math.Min(area.Width, (int)Math.Ceiling(148 * scale));
                    return new Rectangle(Math.Max(area.Left, Math.Min(menu.Left, area.Right - width)),
                        menu.Top - h - gap, width, h);
                }
                y = menu.Bottom + gap;
                if (y + h > area.Bottom)
                {
                    y = menu.Top - gap - h;
                    if (y < area.Top)
                    {
                        int right = area.Right - menu.Right - gap, left = menu.Left - area.Left - gap;
                        bool useRight = right >= w || right >= left;
                        int space = useRight ? right : left;
                        if (space >= 116 * scale) w = Math.Min(w, space);
                        x = useRight ? menu.Right + gap : menu.Left - gap - w;
                        y = menu.Top;
                    }
                }
            }
            else if (y < area.Top)
            {
                // With no room above, leave the normal down-right opening menu clear.
                if (click.X - gap - w >= area.Left)
                {
                    x = click.X - gap - w;
                    y = click.Y;
                }
                else
                {
                    x = click.X + (int)Math.Ceiling(172 * scale) + gap;
                    y = click.Y;
                }
            }
            return new Rectangle(Math.Max(area.Left, Math.Min(x, area.Right - w)),
                Math.Max(area.Top, Math.Min(y, area.Bottom - h)), w, h);
        }
    }
}
