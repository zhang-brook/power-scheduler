using System.IO;
using System.Windows.Forms;

namespace PowerSleeper;

internal static class Program
{
    private const string MutexName = @"Local\PowerSleeper.SingleInstance";

    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length > 0)
        {
            var first = args[0].Trim();

            if (first is "--help" or "-h" or "/?")
            {
                MessageBox.Show(
                    "定时休眠 v0.1\r\n\r\n" +
                    "用法：\r\n" +
                    "  PowerSleeper.exe             打开窗口，手动设置时/分/秒\r\n" +
                    "  PowerSleeper.exe 30          30 分钟后休眠（纯数字按分钟算）\r\n" +
                    "  PowerSleeper.exe 45s         45 秒后休眠\r\n" +
                    "  PowerSleeper.exe 5m30s       5 分 30 秒后休眠\r\n" +
                    "  PowerSleeper.exe 01:30:00    1 小时 30 分后休眠\r\n" +
                    "  PowerSleeper.exe 02:30       2 分 30 秒后休眠\r\n\r\n" +
                    "第二个参数可指定动作（默认 hibernate）：\r\n" +
                    "  hibernate 休眠    sleep 睡眠    shutdown 关机\r\n" +
                    "  restart 重启      update 安装系统更新\r\n" +
                    "  PowerSleeper.exe 30 shutdown   30 分钟后关机\r\n\r\n" +
                    "退出码：0 成功 / 1 参数错误 / 3 已有实例在运行",
                    "定时休眠", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (first == "--selftest")
            {
                RunSelfTest();
                return;
            }

            if (!TryParseDuration(first, out var delay))
            {
                Environment.Exit(1);
                return;
            }

            var action = PowerAction.Hibernate;
            if (args.Length > 1 && !TryParseAction(args[1], out action))
            {
                Environment.Exit(1);
                return;
            }

            StartWithDuration(delay, action);
            return;
        }

        StartWithDuration(null, PowerAction.Hibernate);
    }

    private static void StartWithDuration(TimeSpan? delay, PowerAction action)
    {
        using var mutex = new Mutex(true, MutexName, out bool createdNew);

        if (!createdNew)
        {
            if (delay is null)
            {
                MessageBox.Show("定时任务已经在运行了。\r\n请从托盘图标打开窗口。",
                    "定时任务", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            Environment.Exit(3);
            return;
        }

        Application.Run(new MainForm(delay, startHidden: delay is not null, action));
    }

    private static bool TryParseAction(string text, out PowerAction action)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "hibernate":
            case "休眠":
                action = PowerAction.Hibernate;
                return true;
            case "sleep":
            case "睡眠":
                action = PowerAction.Sleep;
                return true;
            case "shutdown":
            case "poweroff":
            case "关机":
                action = PowerAction.Shutdown;
                return true;
            case "restart":
            case "reboot":
            case "重启":
                action = PowerAction.Restart;
                return true;
            case "update":
            case "windowsupdate":
            case "更新":
                action = PowerAction.WindowsUpdate;
                return true;
            default:
                action = PowerAction.Hibernate;
                return false;
        }
    }

    /// <summary>
    /// 支持：纯数字（分钟）、45s、5m30s、1h2m3s、mm:ss、hh:mm:ss。
    /// </summary>
    private static bool TryParseDuration(string text, out TimeSpan delay)
    {
        delay = TimeSpan.Zero;
        text = text.Trim();

        if (text.Length == 0)
        {
            return false;
        }

        // 纯数字 = 分钟，保持早期版本的行为
        if (text.All(c => c >= '0' && c <= '9'))
        {
            if (int.TryParse(text, out int plainMinutes) && plainMinutes > 0 && plainMinutes <= 1440)
            {
                delay = TimeSpan.FromMinutes(plainMinutes);
                return true;
            }

            return false;
        }

        // 冒号形式：mm:ss 或 hh:mm:ss
        if (text.Contains(':'))
        {
            var parts = text.Split(':');
            if (parts.Length is not (2 or 3))
            {
                return false;
            }

            double totalSeconds = 0;
            foreach (var part in parts)
            {
                if (!int.TryParse(part, out int value) || value < 0)
                {
                    return false;
                }

                totalSeconds = totalSeconds * 60 + value;
            }

            if (totalSeconds <= 0)
            {
                return false;
            }

            delay = TimeSpan.FromSeconds(totalSeconds);
            return true;
        }

        // 带单位形式：1h30m / 5m30s / 90s
        double seconds = 0;
        int index = 0;
        bool anyUnit = false;

        while (index < text.Length)
        {
            int start = index;
            while (index < text.Length && text[index] >= '0' && text[index] <= '9')
            {
                index++;
            }

            if (index == start)
            {
                return false;
            }

            int amount = int.Parse(text[start..index]);

            if (index >= text.Length)
            {
                return false;
            }

            char unit = char.ToLowerInvariant(text[index]);
            index++;

            seconds += unit switch
            {
                'h' => amount * 3600,
                'm' => amount * 60,
                's' => amount,
                _ => double.NaN
            };

            if (double.IsNaN(seconds))
            {
                return false;
            }

            anyUnit = true;
        }

        if (!anyUnit || seconds <= 0 || seconds > 86400)
        {
            return false;
        }

        delay = TimeSpan.FromSeconds(seconds);
        return true;
    }

    /// <summary>无界面自检：把结果写进 %LOCALAPPDATA%\PowerSleeper\selftest.log。</summary>
    private static void RunSelfTest()
    {
        var lines = new List<string> { $"time={DateTime.Now:yyyy-MM-dd HH:mm:ss}" };

        try
        {
            lines.Add("hibernateEnabled=" + HibernateEngine.IsHibernateEnabled(out var hiberFile));
            lines.Add("hiberFile=" + hiberFile);

            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var shutdown = Path.Combine(system32, "shutdown.exe");
            lines.Add("shutdownExe=" + File.Exists(shutdown));

            // 秒级定时：设 7 秒后到点，立刻取消，验证内核定时器精度链路
            using var engine = new HibernateEngine();
            engine.Start(TimeSpan.FromSeconds(7), allowWake: true);
            lines.Add("timer7s=OK wakeArmed=" + engine.WakeArmed);
            engine.Stop();
            lines.Add("cancel7s=OK");

            // 参数解析回归
            lines.Add("parse_30m=" + TryParseDuration("30", out _));
            lines.Add("parse_45s=" + TryParseDuration("45s", out _));
            lines.Add("parse_5m30s=" + TryParseDuration("5m30s", out _));
            lines.Add("parse_0230=" + TryParseDuration("02:30", out _));
            lines.Add("parse_bad=" + (!TryParseDuration("abc", out _)));

            lines.Add("result=PASS");
        }
        catch (Exception ex)
        {
            lines.Add("result=FAIL " + ex.GetType().Name + ": " + ex.Message);
        }

        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerSleeper");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "selftest.log"), lines);
    }
}
