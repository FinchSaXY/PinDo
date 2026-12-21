using System;
using System.Drawing;
using System.Linq;

namespace DeskCard
{
    internal static class SelectionMenuCopyTests
    {
        private static void Check(bool result, string message)
        {
            if (!result) throw new InvalidOperationException("SelectionMenuCopy: " + message);
        }

        internal static void Run()
        {
            foreach (var name in new [] { "复制", "复制(&C)", "复制(C)", "复制  Ctrl+C", " Copy\tCtrl+C", "&Copy", "複製" })
                Check(SelectionMenuCopy.CopyName(name), "accept exact copy item");
            foreach (var name in new [] { null, "", "复制链接", "复制图片", "复制到 PinDo", "Copy all",
                "Copy\tCtrl+X", "翻译", "转发", "多选", "引用", "删除" })
                Check(!SelectionMenuCopy.CopyName(name), "reject unrelated command");
            Check(SelectionMenuCopy.CopyRole(0x0c, false) && SelectionMenuCopy.CopyRole(0x2b, true)
                && SelectionMenuCopy.CopyRole(0x22, true), "menu and verified Qt commands");
            Check(!SelectionMenuCopy.CopyRole(0x2b, false) && !SelectionMenuCopy.CopyRole(0x22, false)
                && !SelectionMenuCopy.CopyRole(0x2a, true), "no standalone buttons, chat items or text fields");

            var click = new Point(132, 44);
            var menu = new Rectangle(132, 44, 162, 182);
            var row = new System.Windows.Rect(135, 49, 156, 33);
            var point = SelectionMenuCopy.Probes(click, menu, 1).Single();
            Check(SelectionMenuCopy.InRow(point, menu, 1, row), "menu row with HWND");
            Check(SelectionMenuCopy.InRow(SelectionMenuCopy.Probes(click, Rectangle.Empty, 1).First(),
                Rectangle.Empty, 1, row), "menu at click with no popup HWND");
            Check(!SelectionMenuCopy.InRow(point, menu, 1, new System.Windows.Rect(135, 82, 156, 33)),
                "different menu row");
            Check(!SelectionMenuCopy.InRow(point, menu, 1, new System.Windows.Rect(50, 52, 205, 29)),
                "outside popup");
            Check(!SelectionMenuCopy.InRow(point, menu, 1, new System.Windows.Rect(132, 44, 162, 182)),
                "entire popup is not a command");
            Check(!SelectionMenuCopy.Probes(new Point(600, 700), menu, 1).Any(), "stale menu bounds");
            Check(!SelectionMenuCopy.Probes(click, menu, Double.NaN).Any(), "invalid scale");
            var left = new Point(-10, 110);
            var flipped = new Rectangle(-330, 110, 320, 360);
            var zoom = SelectionMenuCopy.Probes(left, flipped, 2).Single();
            Check(SelectionMenuCopy.InRow(zoom, flipped, 2, new System.Windows.Rect(-320, 121, 300, 62)),
                "secondary screen and DPI");
            Check(!SelectionMenuCopy.TryInvoke(null, click, menu, 1, () => true), "no source");
            Console.WriteLine("PASS copy menu labels, hit test, unknown popup, DPI and stale geometry");
        }
    }
}
