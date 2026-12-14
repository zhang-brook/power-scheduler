using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace PowerSleeper;

internal enum PowerAction
{
    Hibernate = 0,
    Sleep = 1,
    Shutdown = 2,
    Restart = 3,
    WindowsUpdate = 4
}

/// <summary>到点以后实际执行的动作。</summary>
internal static class PowerActionExecutor
{
    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSuspendState(
        [MarshalAs(UnmanagedType.Bool)] bool hibernate,
        [MarshalAs(UnmanagedType.Bool)] bool forceCritical,
        [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);

    public static string DisplayName(PowerAction action) => action switch
    {
        PowerAction.Hibernate => "休眠",
        PowerAction.Sleep => "睡眠",
        PowerAction.Shutdown => "关机",
        PowerAction.Restart => "重启",
        PowerAction.WindowsUpdate => "安装更新",
        _ => "休眠"
    };

    public static string Summary(PowerAction action) => action switch
    {
        PowerAction.Hibernate => "到点进入 S4 休眠（不是睡眠）\r\n中途系统自动睡眠也会被唤醒执行",
        PowerAction.Sleep => "到点进入睡眠（S0 现代待机）\r\n程序仍留在内存中，会继续耗电",
        PowerAction.Shutdown => "到点关机，会强制关闭所有程序\r\n未保存的内容会丢失",
        PowerAction.Restart => "到点重启，会强制关闭所有程序",
        PowerAction.WindowsUpdate => "到点检查并安装系统更新，需要管理员权限\r\n没有可用更新时什么都不做",
        _ => string.Empty
    };

    public static bool IsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static (bool ok, string message) Execute(PowerAction action)
    {
        return action switch
        {
            PowerAction.Hibernate => Hibernate(),
            PowerAction.Sleep => Sleep(),
            PowerAction.Shutdown => RunShutdown("/s /f /t 0", "关机"),
            PowerAction.Restart => RunShutdown("/r /f /t 0", "重启"),
            PowerAction.WindowsUpdate => InstallUpdates(),
            _ => (false, "未知动作")
        };
    }

    private static (bool ok, string message) Hibernate()
    {
        if (!HibernateEngine.IsHibernateEnabled(out var hiberFile))
        {
            return (false, $"没有启用休眠（缺少 {hiberFile}），可执行 powercfg /hibernate on 启用");
        }

        var result = HibernateEngine.Hibernate();

        if (result.Dispatched)
        {
            return (true, "已下发休眠指令，电脑应立即进入休眠");
        }

        var detail = string.IsNullOrWhiteSpace(result.ConsoleText)
            ? $"退出码 {result.ExitCode?.ToString() ?? "未知"}"
            : result.ConsoleText;
        return (false, $"shutdown /h 失败：{detail}");
    }

    private static (bool ok, string message) Sleep()
    {
        try
        {
            if (SetSuspendState(false, false, false))
            {
                return (true, "已下发睡眠指令");
            }

            return (false, $"睡眠失败，Win32 错误码 {Marshal.GetLastWin32Error()}");
        }
        catch (Exception ex)
        {
            return (false, "睡眠失败：" + ex.Message);
        }
    }

    private static (bool ok, string message) RunShutdown(string arguments, string label)
    {
        try
        {
            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var exe = Path.Combine(system32, "shutdown.exe");

            if (!File.Exists(exe))
            {
                return (false, "找不到 shutdown.exe");
            }

            var psi = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = system32
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return (false, "无法启动 shutdown.exe");
            }

            if (!process.WaitForExit(8000))
            {
                return (false, $"shutdown 超时未返回");
            }

            return process.ExitCode == 0
                ? (true, $"已下发{label}指令")
                : (false, $"{label}失败，退出码 {process.ExitCode}");
        }
        catch (Exception ex)
        {
            return (false, $"{label}失败：" + ex.Message);
        }
    }

    private static readonly string UpdateScript = """
        $ErrorActionPreference = 'Stop'
        try {
            $session = New-Object -ComObject Microsoft.Update.Session
            $searcher = $session.CreateUpdateSearcher()
            $result = $searcher.Search("IsInstalled=0 and Type='Software' and IsHidden=0")
            if ($result.Updates.Count -eq 0) {
                Write-Output 'NO_UPDATES'
                exit 0
            }
            $coll = New-Object -ComObject Microsoft.Update.UpdateColl
            foreach ($u in $result.Updates) {
                if (-not $u.EulaAccepted) { $u.AcceptEula() | Out-Null }
                $coll.Add($u) | Out-Null
            }
            $installer = $session.CreateUpdateInstaller()
            $installer.Updates = $coll
            $r = $installer.Install()
            Write-Output ("COUNT=" + $result.Updates.Count + " RESULT=" + $r.ResultCode + " REBOOT=" + $r.RebootRequired)
            exit 0
        } catch {
            Write-Output ("ERROR=" + $_.Exception.Message)
            exit 1
        }
        """;

    private static (bool ok, string message) InstallUpdates()
    {
        if (!IsAdmin())
        {
            return (false, "安装系统更新需要管理员权限，请以管理员身份启动本程序");
        }

        try
        {
            var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var powershell = Path.Combine(system32, @"WindowsPowerShell\v1.0\powershell.exe");

            if (!File.Exists(powershell))
            {
                return (false, "找不到 powershell.exe");
            }

            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(UpdateScript));

            var psi = new ProcessStartInfo(powershell,
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = system32
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return (false, "无法启动 powershell.exe");
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(30 * 60 * 1000))
            {
                try { process.Kill(true); } catch { }
                return (false, "安装更新超过 30 分钟仍未结束，已终止");
            }

            var output = outputTask.GetAwaiter().GetResult().Trim();
            var error = errorTask.GetAwaiter().GetResult().Trim();

            if (output.Contains("NO_UPDATES", StringComparison.Ordinal))
            {
                return (true, "没有可用更新，本次未做任何操作");
            }

            if (output.StartsWith("ERROR=", StringComparison.Ordinal))
            {
                return (false, "安装更新出错：" + output["ERROR=".Length..]);
            }

            // COUNT=n RESULT=2 REBOOT=True
            bool reboot = output.Contains("REBOOT=True", StringComparison.Ordinal);
            bool failed = output.Contains("RESULT=4", StringComparison.Ordinal)
                          || output.Contains("RESULT=5", StringComparison.Ordinal);

            if (failed)
            {
                return (false, "更新安装失败：" + (string.IsNullOrEmpty(error) ? output : error));
            }

            if (reboot)
            {
                var restart = RunShutdown("/r /f /t 0", "重启");
                return restart.ok
                    ? (true, "更新已安装，正在重启")
                    : (true, "更新已安装，但需要手动重启（" + restart.message + "）");
            }

            return (true, "更新已安装，无需重启");
        }
        catch (Exception ex)
        {
            return (false, "安装更新失败：" + ex.Message);
        }
    }
}
