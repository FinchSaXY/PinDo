using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DeskCard;

internal static class TaskbarTests
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr handle, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr handle, uint command);

    // Use a hidden native handle. Do not start sync, show a tray icon or open a board.
    [STAThread]
    private static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "PinDo-Taskbar-" + Guid.NewGuid().ToString("N"));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        TaskCardWindow board = null;
        try
        {
            string file = DataLocation.DefaultTaskFile(root);
            DataLocation.Prepare(file, null);
            var store = new TaskStore(file, Path.Combine(root, "sync"));
            board = new TaskCardWindow(store, store.Load()) { ShowActivated = false };
            if (!board.ShowInTaskbar || board.Icon == null || board.ResizeMode != ResizeMode.CanMinimize)
                throw new Exception("The board must expose a taskbar icon and support minimize.");
            IntPtr handle = new WindowInteropHelper(board).EnsureHandle();
            const int appWindow = 0x40000, toolWindow = 0x80, minimizeBox = 0x20000;
            int extended = GetWindowLong(handle, -20);
            if (board.IsVisible || (extended & (appWindow | toolWindow)) != appWindow ||
                (GetWindowLong(handle, -16) & minimizeBox) == 0 || GetWindow(handle, 4) != IntPtr.Zero)
                throw new Exception("Unexpected native window styles or hidden owner.");
            Console.WriteLine("PASS PinDo taskbar style, no owner, icon and minimize support");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            if (board != null) board.Close();
            app.Shutdown();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
