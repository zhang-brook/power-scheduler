using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PowerSleeper;

/// <summary>程序化生成一个托盘/窗口图标，省掉外部 .ico 文件。</summary>
internal static class AppIcon
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly Color Bg = Color.FromArgb(32, 36, 52);
    private static readonly Color Moon = Color.FromArgb(186, 214, 255);

    internal static Icon Create()
    {
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Bg);
            using var moonBrush = new SolidBrush(Moon);

            g.FillEllipse(bgBrush, 2, 2, 60, 60);
            g.FillEllipse(moonBrush, 15, 11, 36, 36);
            g.FillEllipse(bgBrush, 31, 7, 34, 34);
        }

        IntPtr handle = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }
}
