using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle(DeskCard.AppBrand.Name)]
[assembly: AssemblyProduct(DeskCard.AppBrand.Name)]
[assembly: AssemblyDescription("桌面待办与任务清单")]
[assembly: AssemblyVersion("0.5.0.0")]
[assembly: AssemblyFileVersion("0.5.0.9")]
[assembly: AssemblyInformationalVersion("0.5.0-preview.6")]

namespace DeskCard
{
    internal static class AppBrand
    {
        internal const string Name = "PinDo 0.5 预览版 6";
        internal static readonly BitmapFrame Large;
        private static readonly BitmapFrame Small;

        static AppBrand()
        {
            using (Stream stream = OpenIcon())
            {
                var frames = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad).Frames;
                Large = frames.First(f => f.PixelWidth == 128);
                Small = frames.First(f => f.PixelWidth == 32);
                Large.Freeze();
                Small.Freeze();
            }
        }

        private static Stream OpenIcon()
        {
            return typeof(AppBrand).Assembly.GetManifestResourceStream("PinDo.ico");
        }

        internal static System.Drawing.Icon TrayIcon()
        {
            using (Stream stream = OpenIcon())
                return new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
        }

        internal static Image Mark(double size)
        {
            var image = new Image { Source = size <= 24 ? Small : Large, Width = size, Height = size, ToolTip = Name };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(image, Name);
            return image;
        }
    }
}
