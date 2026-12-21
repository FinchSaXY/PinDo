using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Accessibility;

namespace DeskCard
{
    // Points are for accessibility hit testing only. Never inspect chat text.
    // The command itself can only be invoked after an explicit PinDo click.
    internal static class SelectionMenuCopy
    {
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("oleacc.dll")]
        private static extern int AccessibleObjectFromPoint(Point point,
            [MarshalAs(UnmanagedType.Interface)] out IAccessible obj,
            [MarshalAs(UnmanagedType.Struct)] out object child);
        [DllImport("oleacc.dll")]
        private static extern int WindowFromAccessibleObject(
            [MarshalAs(UnmanagedType.Interface)] IAccessible obj, out IntPtr hwnd);

        private static bool SameProcess(IntPtr window, uint pid)
        {
            uint owner;
            return window != IntPtr.Zero && GetWindowThreadProcessId(window, out owner) != 0 && owner == pid;
        }

        internal static IEnumerable<Point> Probes(Point click, Rectangle menu, double scale)
        {
            if (!(scale > 0 && scale <= 8)) yield break;
            int dx = (int)Math.Round(48 * scale), dy = (int)Math.Round(21 * scale);
            if (!menu.IsEmpty)
            {
                if (SelectionPlacement.MenuDistance(click, menu, scale) == Double.MaxValue) yield break;
                yield return new Point(menu.Left + Math.Min(dx, menu.Width / 2),
                    menu.Top + Math.Min(dy, menu.Height / 2));
                yield break;
            }
            // Some Weixin versions draw a menu without a distinct popup HWND.
            yield return new Point(click.X + dx, click.Y + dy);
            yield return new Point(click.X - dx, click.Y + dy);
            yield return new Point(click.X + dx, click.Y - dy);
            yield return new Point(click.X - dx, click.Y - dy);
        }

        internal static bool InRow(Point point, Rectangle menu, double scale, System.Windows.Rect row)
        {
            if (row.IsEmpty || !row.Contains(point.X, point.Y) ||
                row.Width < 48 * scale || row.Width > 560 * scale ||
                row.Height < 12 * scale || row.Height > 72 * scale) return false;
            return menu.IsEmpty || (row.Left >= menu.Left - 4 * scale && row.Right <= menu.Right + 4 * scale &&
                row.Top >= menu.Top - 4 * scale && row.Bottom <= menu.Bottom + 4 * scale);
        }

        internal static bool CopyName(string label)
        {
            if (String.IsNullOrWhiteSpace(label)) return false;
            string[] parts = label.Trim().Split('\t');
            if (parts.Length > 2 || (parts.Length == 2 &&
                !String.Equals(parts[1].Trim(), "Ctrl+C", StringComparison.OrdinalIgnoreCase))) return false;
            string name = parts[0].Trim();
            // Qt sometimes exposes the accelerator as part of the button name.
            if (parts.Length == 1 && name.EndsWith(" Ctrl+C", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 7).TrimEnd();
            return name == "复制" || name == "複製" || name == "复制(&C)" || name == "複製(&C)" ||
                name == "复制(C)" || name == "複製(C)" ||
                String.Equals(name, "Copy", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "&Copy", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool CopyRole(int role, bool verifiedPopup)
        {
            const int menuItem = 0x0c, listItem = 0x22, pushButton = 0x2b;
            return role == menuItem || (verifiedPopup && (role == listItem || role == pushButton));
        }

        private static AutomationElement MenuItemAt(SelectionCopy source, Point point, Rectangle menu, double scale)
        {
            // Fetch structural properties together. Ask for Name only *after*
            // establishing that the hit is a menu item in the expected place.
            var request = new CacheRequest { TreeScope = TreeScope.Element };
            request.Add(AutomationElement.ProcessIdProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            request.Add(AutomationElement.IsPasswordProperty);
            request.Add(AutomationElement.IsEnabledProperty);
            request.Add(AutomationElement.IsOffscreenProperty);
            request.Add(AutomationElement.BoundingRectangleProperty);
            AutomationElement item;
            using (request.Activate())
            {
                item = source.ElementAt(point);
                if (item == null || item.Cached.ProcessId != source.ProcessId || item.Cached.IsPassword) return null;
                if (item.Cached.ControlType == ControlType.Text || item.Cached.ControlType == ControlType.Image)
                    item = TreeWalker.ControlViewWalker.GetParent(item, request);
            }
            if (item == null || item.Cached.ProcessId != source.ProcessId || item.Cached.IsPassword) return null;
            var type = item.Cached.ControlType;
            if (type != ControlType.MenuItem &&
                (menu.IsEmpty || (type != ControlType.ListItem && type != ControlType.Button))) return null;
            if (item.Cached.IsOffscreen || !item.Cached.IsEnabled ||
                !InRow(point, menu, scale, item.Cached.BoundingRectangle)) return null;
            return item;
        }

        // Weixin can expose the text-selection popup but no document ranges.
        // An ordinary message also has Copy, so require the specific sequence
        // of visible commands within the same verified popup. No Invoke here.
        internal static bool IsSelectionMenu(SelectionCopy source, Rectangle menu, double scale, Func<bool> valid)
        {
            if (!source.IsChat || source.Blocked || menu.IsEmpty || !(scale>0 && scale<=8)) return false;
            try
            {
                int x = menu.Left + Math.Min(menu.Width/2,(int)Math.Round(48*scale));
                int y = menu.Top + (int)Math.Round(16*scale);
                for (int i=0; i<3; ++i)
                {
                    if (!valid() || !source.Active || !menu.Contains(x,y)) return false;
                    var item = MenuItemAt(source,new Point(x,y),menu,scale);
                    if (item == null || !valid()) return false;
                    string label = (item.Current.Name ?? "").Trim();
                    if (i==0 && !CopyName(label) || i==1 && label!="翻译" && label!="翻譯" ||
                        i==2 && label!="搜一搜") return false;
                    var row = item.Cached.BoundingRectangle;
                    y = (int)Math.Round(row.Bottom+row.Height/2);
                }
                return valid() && source.Active;
            }
            catch (Exception) { return false; }
        }

        private static Action UiaCommand(SelectionCopy source, Point point, Rectangle menu, double scale)
        {
            var item = MenuItemAt(source,point,menu,scale);
            object pattern;
            if (item == null || !CopyName(item.Current.Name) ||
                !item.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) return null;
            return ((InvokePattern)pattern).Invoke;
        }

        private static Action MsaaCommand(uint pid, Point point, Rectangle menu, double scale)
        {
            IAccessible item;
            object child;
            IntPtr hwnd;
            if (AccessibleObjectFromPoint(point, out item, out child) != 0 || item == null ||
                !(child is int) || WindowFromAccessibleObject(item, out hwnd) != 0 || !SameProcess(hwnd, pid)) return null;
            object role = item.get_accRole(child);
            if (!(role is int) || !CopyRole((int)role, !menu.IsEmpty)) return null;
            // Unavailable, invisible, offscreen, protected or a submenu.
            const int forbidden = 0x1 | 0x8000 | 0x10000 | 0x20000000 | 0x40000000;
            var state = item.get_accState(child);
            if (!(state is int) || ((int)state & forbidden) != 0) return null;
            int x, y, width, height;
            item.accLocation(out x, out y, out width, out height, child);
            if (width <= 0 || height <= 0 || !InRow(point, menu, scale, new System.Windows.Rect(x, y, width, height)) ||
                !CopyName(item.get_accName(child))) return null;
            return () => item.accDoDefaultAction(child);
        }

        internal static bool TryInvoke(SelectionCopy source, Point click, Rectangle menu, double scale, Func<bool> allowed)
        {
            if (source == null || !source.IsChat || source.ProcessId == 0 || allowed == null) return false;
            if (!allowed() || !source.Active) return false;
            // Reacquire the popup after the PinDo button disappears. Only
            // a verified popup can use Qt button/list-item accessibility roles.
            var current = SelectionPlacement.FindMenu(source.Window, click, scale, true);
            if (!menu.IsEmpty && !current.IsEmpty && menu != current) return false;
            menu = current;
            foreach (var point in Probes(click, menu, scale))
            {
                if (!allowed() || !source.Active) return false;
                IntPtr window = WindowFromPoint(point);
                if (!SameProcess(window, source.ProcessId) ||
                    (!menu.IsEmpty && !SelectionPlacement.HitPopup(source.Window, window, menu, scale))) continue;
                Action command = null;
                try { command = MsaaCommand(source.ProcessId, point, menu, scale); }
                catch (Exception) { } // An external accessibility provider can disappear mid-query.
                if (command == null && allowed() && source.Active && window == WindowFromPoint(point))
                {
                    try { command = UiaCommand(source, point, menu, scale); }
                    catch (Exception) { }
                }
                if (command == null) continue;
                if (window != WindowFromPoint(point) || !SameProcess(window, source.ProcessId) ||
                    !allowed() || !source.Active || !source.ClaimMenuCopy()) return false;
                // Calling the command can destroy its menu and invalidate the COM
                // object even when Copy succeeded. Never dispatch a second command.
                try { command(); }
                catch (Exception) { }
                return true;
            }
            return false;
        }
    }
}
