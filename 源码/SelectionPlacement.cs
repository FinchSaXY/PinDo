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
            Rectangle ignored;
            return FindMenu(owner, click, scale, chat, out ignored);
        }

        // Snapped or animated menus need not have a corner at the pointer.
        // The extra rectangle is for layout only. Never use it to authorize Copy.
        internal static Rectangle FindMenu(IntPtr owner, Point click, double scale, bool chat, out Rectangle avoid,
            IntPtr exclude = default(IntPtr))
        {
            avoid = Rectangle.Empty;
            uint source;
            if (owner == IntPtr.Zero || GetWindowThreadProcessId(owner, out source) == 0)
                return Rectangle.Empty;

            var best = Rectangle.Empty;
            var nearby = Rectangle.Empty;
            double nearest = Double.MaxValue;
            var name = new StringBuilder(256);
            EnumWindows(delegate(IntPtr hwnd, IntPtr data)
            {
                uint pid;
                Rect r;
                if (hwnd == exclude || GetWindowThreadProcessId(hwnd, out pid) == 0 || pid != source ||
                    !IsWindowVisible(hwnd) || !GetWindowRect(hwnd, out r)) return true;

                var raw = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (GetClassName(hwnd, name, name.Capacity) == 0) return true;
                var style = GetWindowLong(hwnd, -16);
                string kind = name.ToString();
                bool known = IsMenuClass(kind, style) || (chat && IsChatPopup(kind, style, raw, scale));
                if (!known && (hwnd == owner || (style & 0xC0C00000u) != 0x80000000u)) return true;
                var box = MenuFace(kind, style, GetWindowLong(hwnd, -20), raw, scale);
                var obstacle = box.IsEmpty ? raw : box;
                if (nearby.IsEmpty && obstacle.Width >= 80 * scale && obstacle.Width <= 640 * scale &&
                    obstacle.Height >= 20 * scale && obstacle.Height <= 1200 * scale)
                {
                    int pad = (int)Math.Ceiling(16 * scale);
                    if (Rectangle.Inflate(obstacle, pad, pad).Contains(click)) nearby = obstacle;
                }
                if (!known || hwnd == owner) return true;
                var distance = MenuDistance(click, box, scale);
                if (distance >= nearest) return true;
                nearest = distance;
                best = box;
                return distance != 0; // EnumWindows visits the topmost candidate first.
            }, IntPtr.Zero);
            avoid = best.IsEmpty ? nearby : best;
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
            int w = Math.Min(area.Width, found && !chat ? menu.Width : (int)Math.Ceiling(148 * scale));
            if (found)
            {
                // The edge nearest the original click stays close to the pointer
                // regardless of the direction in which the app opened its menu.
                bool up = Math.Abs(click.Y - menu.Bottom) < Math.Abs(click.Y - menu.Top);
                int above = menu.Top - h - gap, below = menu.Bottom + gap;
                int x = Math.Max(area.Left, Math.Min(menu.Left, area.Right - w));
                if (up ? below + h <= area.Bottom : above >= area.Top)
                    return new Rectangle(x, up ? below : above, w, h);

                // At a display edge keep the button next to the clicked end of the
                // menu. Clamping a candidate after choosing a side can put it back
                // on top of the menu, so check the available width first.
                int right = area.Right - menu.Right - gap, left = menu.Left - area.Left - gap;
                bool nearLeft = Math.Abs(click.X - menu.Left) <= Math.Abs(click.X - menu.Right);
                bool useLeft = left >= w && right >= w ? nearLeft : left >= right;
                int free = useLeft ? left : right;
                if (free >= Math.Min(w, 116 * scale))
                {
                    int sideWidth = Math.Min(w, free);
                    int y = Math.Max(area.Top, Math.Min(up ? menu.Bottom - h : menu.Top, area.Bottom - h));
                    return new Rectangle(useLeft ? menu.Left - gap - sideWidth : menu.Right + gap, y, sideWidth, h);
                }
                if (up ? above >= area.Top : below + h <= area.Bottom)
                    return new Rectangle(x, up ? above : below, w, h);
                return Rectangle.Empty;
            }

            // While waiting for a popup (or if the app draws it inline), leave
            // the likely opening direction clear, including bottom corners.
            bool lower = area.Bottom - click.Y < click.Y - area.Top;
            int fallbackY = lower ? click.Y + gap : click.Y - gap - h;
            int fallbackX = click.X;
            bool atEdge = fallbackY < area.Top || fallbackY + h > area.Bottom;
            if (atEdge || chat || click.Y - area.Top >= 88 * scale)
            {
                // An inline menu can flip inside its own app even in the middle
                // of the screen. Offset horizontally as well as vertically.
                int reserve = (int)Math.Ceiling(172 * scale);
                bool opensLeft = area.Right - click.X < reserve;
                if (!opensLeft && click.X - gap - w >= area.Left)
                    fallbackX = click.X - gap - w;
                else if (opensLeft && click.X + gap + w <= area.Right)
                    fallbackX = click.X + gap;
                else
                    fallbackX = opensLeft ? click.X - reserve - gap - w : click.X + reserve + gap;
                if (atEdge) fallbackY = lower ? click.Y - h : click.Y;
            }
            return new Rectangle(Math.Max(area.Left, Math.Min(fallbackX, area.Right - w)),
                Math.Max(area.Top, Math.Min(fallbackY, area.Bottom - h)), w, h);
        }
    }
}
