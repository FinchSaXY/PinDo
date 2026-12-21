using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace DeskCard
{
    // Reproduce a Weixin 4.2 context menu's Win32 metadata in this process.
    // The window stays transparent and never activates. No clipboard or chat access.
    internal static class QtMenuRegression
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct ClassInfo {
            public uint style; public IntPtr callback; public int extraClass,extraWindow;
            public IntPtr instance,icon,cursor,brush; public string menu,name;
        }
        private delegate IntPtr Procedure(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr DefWindowProc(IntPtr h,uint m,IntPtr w,IntPtr l);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern ushort RegisterClass(ref ClassInfo info);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr CreateWindowEx(uint ex,string name,string title,uint style,int x,int y,int w,int h,
            IntPtr p,IntPtr menu,IntPtr inst,IntPtr data);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int cmd);
        [DllImport("user32.dll")] static extern uint SetWindowLong(IntPtr h,int index,uint value);
        [DllImport("user32.dll")] static extern uint GetWindowLong(IntPtr h,int index);
        [STAThread]
        public static int Main()
        {
            Procedure fn = DefWindowProc;
            var info = new ClassInfo { callback=Marshal.GetFunctionPointerForDelegate(fn), name="Qt51514QWindowToolSaveBits",
                instance=Marshal.GetHINSTANCE(typeof(QtMenuRegression).Module) };
            if(RegisterClass(ref info)==0) throw new Exception("class registration failed");
            using(var owner=new Form())
            {
                IntPtr target=owner.Handle;
                var h=CreateWindowEx(0x80088,info.name,"",0x86000000,40,25,210,229,target,IntPtr.Zero,info.instance,IntPtr.Zero);
                if(h==IntPtr.Zero)throw new Exception("window creation failed");
                try {
                    SetLayeredWindowAttributes(h,0,0,2);
                    SetWindowLong(h,-16,0x06000000);
                    ShowWindow(h,4);
                    var point=new Point(64,49);
                    var menu=SelectionPlacement.FindMenu(target,point,1,true);
                    Console.WriteLine("HWND style {0:X}, ex {1:X} -> {2}",GetWindowLong(h,-16),GetWindowLong(h,-20),menu);
                    if(menu!=new Rectangle(64,49,162,181)||!SelectionPlacement.HitPopup(target,h,menu,1)) return 1;
                    if(!SelectionPlacement.FindMenu(target,point,1,false).IsEmpty) return 2;
                    if(!SelectionPlacement.FindMenu(target,new Point(510,720),1,true).IsEmpty) return 3;
                    Rectangle avoid;
                    var edge = new Point(menu.Left + 55, menu.Bottom);
                    if(!SelectionPlacement.FindMenu(target,edge,1,true,out avoid).IsEmpty || avoid!=menu) return 5;
                    var row=SelectionPlacement.Bounds(edge,new Rectangle(0,0,1024,768),1,avoid,true);
                    if(row.Top<=menu.Bottom) return 6;
                    ShowWindow(h,0);
                    if(!SelectionPlacement.FindMenu(target,point,1,true).IsEmpty) return 4;
                    Console.WriteLine("PASS live HWND: scope, shadow, hit, non-chat rejection and disappearance");
                } finally {DestroyWindow(h);GC.KeepAlive(fn);}
            }
            return 0;
        }
    }
}
