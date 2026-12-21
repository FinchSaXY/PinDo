using System;
using System.Drawing;

namespace DeskCard
{
    internal static class SelectionPlacementTests
    {
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        internal static void Run()
        {
            const uint popup = 0x80000000;
            Check(SelectionPlacement.IsMenuClass("#32768", popup), "native menu");
            Check(SelectionPlacement.IsMenuClass("Qt51514QWindowPopupDropShadowSaveBits", popup), "Qt menu");
            Check(!SelectionPlacement.IsMenuClass("Qt51514QWindowToolSaveBits", popup), "tool window");
            // Weixin 4.2.0.13 at 96 dpi. The 162 x 181 visible menu sits
            // inside a 210 x 229 frameless tool window, without WS_POPUP.
            var tool = new Rectangle(40, 25, 210, 229);
            Check(SelectionPlacement.IsChatPopup("Qt51514QWindowToolSaveBits", 0x16000000, tool, 1),
                "Weixin Copy menu without WS_POPUP must be recognised");
            Check(!SelectionPlacement.IsChatPopup("Qt51514QWindowIcon", 0x16000000, tool, 1),
                "do not treat a normal Qt window as a menu");
            Check(!SelectionPlacement.IsChatPopup("Qt51514QWindowToolSaveBits", 0x56C70000, tool, 1),
                "do not classify child or captioned windows as chat menus");
            var face = SelectionPlacement.MenuFace("Qt51514QWindowToolSaveBits", 0x16000000, 0x80088, tool, 1);
            Check(face == new Rectangle(64,49,162,181), "exclude the actual Weixin drop shadow");
            Check(SelectionPlacement.MenuFace("Qt51514QWindowToolSaveBits", 0x16000000, 0x88, tool, 1).IsEmpty,
                "reject unrelated non-layered Qt tool");
            Check(SelectionPlacement.MenuFace("Qt51514QWindowToolSaveBits", 0x16000000, 0x80088,
                new Rectangle(-500,20,420,458),2) == new Rectangle(-452,68,324,362), "Weixin menu shadow on second 200% monitor");
            var copyRow = new Rectangle(76,57,130,28);
            bool hitsLabel = false;
            foreach (var point in SelectionMenuCopy.Probes(new Point(64,49),face,1))
                if (copyRow.Contains(point)) hitsLabel = true;
            Check(hitsLabel, "test the first menu row, not its transparent shadow");
            Check(!SelectionPlacement.IsMenuClass("Qt51514QWindowPopup", popup | 0x00C00000), "captioned window");
            Check(!SelectionPlacement.IsMenuClass("PopupMenu", 0), "non-popup");
            var click = new Point(161, 51);
            var area = new Rectangle(0, 0, 1600, 900);
            var menu = new Rectangle(161, 51, 158, 181);
            Check(SelectionPlacement.FindMenu(IntPtr.Zero, click, 1).IsEmpty, "invalid owner");
            Check(SelectionPlacement.MenuDistance(click, menu, 1) == 0, "menu opens right/down");
            Check(SelectionPlacement.MenuDistance(new Point(315, 229), menu, 1) == 7, "menu opens left/up");
            Check(SelectionPlacement.MenuDistance(new Point(205, 191), menu, 1) == Double.MaxValue, "far popup");
            Check(SelectionPlacement.MenuDistance(click, area, 1) == Double.MaxValue, "large window");
            Check(SelectionPlacement.Bounds(click, area, 1, menu) == new Rectangle(161, 235, 158, 36),
                "row below menu");
            Check(SelectionPlacement.Bounds(click, area, 1, Rectangle.Empty) == new Rectangle(161, 12, 148, 36),
                "align above pointer when menu is unknown");
            Check(SelectionPlacement.Bounds(new Point(64,49),area,1,face,true) == new Rectangle(64,10,148,36),
                "keep the Weixin add button above the visible menu");
            foreach (var anchor in new[] {face, new Rectangle(1400,650,162,181), new Rectangle(5,200,162,181)})
            {
                var feedback = SelectionPlacement.Feedback(anchor, area, 1, new Size(272,52));
                Check(area.Contains(feedback) && !anchor.IntersectsWith(feedback), "feedback clears Weixin Copy");
            }
            Check(SelectionPlacement.Bounds(new Point(8, 8), area, 1, Rectangle.Empty).Left > 166,
                "leave space for the native Copy command near the top left");
            var other = new Rectangle(-1920, -120, 1920, 1040);
            var flipped = new Rectangle(-250, 570, 240, 320);
            Check(SelectionPlacement.Bounds(new Point(-10, 890), other, 1.5, flipped) ==
                new Rectangle(-250, 511, 240, 54), "row above menu on secondary monitor");
            foreach (int x in new [] { 1, 730, 1410 })
            {
                var tall = new Rectangle(x, 15, 170, 870);
                var row = SelectionPlacement.Bounds(tall.Location, area, 1, tall);
                Check(area.Contains(row) && !row.IntersectsWith(tall) && row.Top == tall.Top,
                    "tall menu uses free side");
            }
            foreach (var screen in new [] { area, other, new Rectangle(-10, -10, 21, 16) })
                foreach (var scale in new [] { 1.0, 1.25, 1.5, 2.0 })
                    foreach (int x in new [] { screen.Left, screen.Right - 1 })
                        foreach (int y in new [] { screen.Top, screen.Bottom - 1 })
                        {
                            var row = SelectionPlacement.Bounds(new Point(x, y), screen, scale, Rectangle.Empty);
                            Check(row.Width > 0 && row.Height > 0 && screen.Contains(row), "work area clamp");
                        }
            Console.WriteLine("PASS selection placement: menu class, anchor, flipping, side fallback, DPI, display edges");
        }
    }
}
