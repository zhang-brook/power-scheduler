using System.Drawing;
using System.Reflection;

namespace PowerSleeper;

/// <summary>
/// 托盘 / 窗口图标，取自编译进程序集的 app.ico，保证与 exe 文件图标一致。
/// </summary>
internal static class AppIcon
{
    private const string IconResourceName = "PowerSleeper.app.ico";

    internal static Icon Create()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(IconResourceName);
        if (stream is not null)
        {
            using var embedded = new Icon(stream);
            return (Icon)embedded.Clone();
        }

        // 资源缺失时的兜底：从项目根目录的 app.ico 读取（开发期）。
        var fallback = Path.Combine(AppContext.BaseDirectory, "app.ico");
        if (File.Exists(fallback))
        {
            using var file = new Icon(fallback);
            return (Icon)file.Clone();
        }

        return SystemIcons.Application;
    }
}
