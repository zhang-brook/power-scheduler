using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PowerSleeper;

/// <summary>
/// 用内核可唤醒定时器实现"N 分钟后休眠"。
/// 相比 Thread.Sleep，内核定时器在系统睡眠期间仍然计时，并且可以唤醒系统。
/// </summary>
internal sealed class HibernateEngine : IDisposable
{
    private IntPtr _timer = IntPtr.Zero;
    private EventWaitHandle? _cancelEvent;
    private Thread? _worker;
    private volatile bool _running;
    private volatile bool _wakeArmed;

    /// <summary>定时器到点，在后台线程触发。</summary>
    public event Action? Fired;

    public bool IsRunning => _running;

    /// <summary>本次定时是否成功挂上了"唤醒系统"标志。</summary>
    public bool WakeArmed => _wakeArmed;

    public void Start(TimeSpan delay, bool allowWake)
    {
        Stop();

        if (delay <= TimeSpan.Zero)
        {
            delay = TimeSpan.FromSeconds(1);
        }

        _timer = Native.CreateWaitableTimerW(IntPtr.Zero, false, null);
        if (_timer == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "创建内核定时器失败");
        }

        long dueTime = -delay.Ticks; // 负数 = 相对时间，单位 100ns

        _wakeArmed = allowWake;
        bool ok = Native.SetWaitableTimer(_timer, ref dueTime, 0, IntPtr.Zero, IntPtr.Zero, allowWake);

        if (!ok && allowWake)
        {
            // 没有唤醒权限时降级为普通定时器，至少保证计时本身可用。
            int firstError = Marshal.GetLastWin32Error();
            _wakeArmed = false;
            ok = Native.SetWaitableTimer(_timer, ref dueTime, 0, IntPtr.Zero, IntPtr.Zero, false);
            if (!ok)
            {
                Native.CloseHandle(_timer);
                _timer = IntPtr.Zero;
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    $"设置定时器失败（可唤醒模式错误码 {firstError}）");
            }
        }
        else if (!ok)
        {
            Native.CloseHandle(_timer);
            _timer = IntPtr.Zero;
            throw new Win32Exception(Marshal.GetLastWin32Error(), "设置定时器失败");
        }

        _running = true;
        _cancelEvent = new EventWaitHandle(false, EventResetMode.ManualReset);
        _worker = new Thread(WaitLoop) { IsBackground = true, Name = "PowerSleeper.Wait" };
        _worker.Start();
    }

    private void WaitLoop()
    {
        var handles = new IntPtr[2];
        handles[0] = _timer;
        handles[1] = _cancelEvent!.SafeWaitHandle.DangerousGetHandle();

        uint result = Native.WaitForMultipleObjects(2, handles, false, Native.INFINITE);

        if (result == Native.WAIT_OBJECT_0)
        {
            _running = false;
            Fired?.Invoke();
        }
        else
        {
            // WAIT_OBJECT_0 + 1 = 被取消；其余是异常，都当作停止处理。
            _running = false;
        }
    }

    public void Stop()
    {
        _running = false;

        if (_cancelEvent is not null)
        {
            try { _cancelEvent.Set(); } catch (ObjectDisposedException) { }
        }

        if (_worker is not null)
        {
            _worker.Join(1500);
            _worker = null;
        }

        _cancelEvent?.Dispose();
        _cancelEvent = null;

        if (_timer != IntPtr.Zero)
        {
            Native.CancelWaitableTimer(_timer);
            Native.CloseHandle(_timer);
            _timer = IntPtr.Zero;
        }
    }

    public void Dispose() => Stop();

    /// <summary>
    /// 检查 S4 休眠是否可用。hiberfil.sys 不存在时，shutdown /h 必然失败，
    /// 而 SetSuspendState(hibernate) 会静默降级成睡眠——所以必须先拦下来。
    /// </summary>
    public static bool IsHibernateEnabled(out string hiberFile)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var root = Path.GetPathRoot(windows) ?? @"C:\";
        hiberFile = Path.Combine(root, "hiberfil.sys");

        try
        {
            return File.Exists(hiberFile);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 休眠指令下发结果。
    /// </summary>
    /// <param name="Dispatched">指令已交给系统；正常情况下机器随后就会进入休眠。
    /// 若进程在等待窗口内自行退出且退出码非 0，视为下发被拒绝。</param>
    /// <param name="ExitCode">shutdown.exe 退出码；未退出时为 null。</param>
    /// <param name="ConsoleText">shutdown.exe 输出的 stdout/stderr，用于失败时定位原因。</param>
    public readonly record struct HibernateResult(bool Dispatched, int? ExitCode, string ConsoleText)
    {
        public bool Success => Dispatched;
    }

    /// <summary>
    /// 执行真正的 S4 休眠。用 shutdown.exe 而不是 SetSuspendState：
    /// 前者在休眠不可用时会明确失败，后者会悄悄变成睡眠。
    /// </summary>
    /// <remarks>
    /// 成功下发后 shutdown.exe 通常会驻留到系统挂起，不会自己退出；
    /// 因此等待窗口内未退出属于正常情况，按"指令已下发"处理，不算失败。
    /// </remarks>
    public static HibernateResult Hibernate()
    {
        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var exe = Path.Combine(system32, "shutdown.exe");

        if (!File.Exists(exe))
        {
            return new HibernateResult(false, null, "找不到 shutdown.exe");
        }

        var psi = new ProcessStartInfo(exe, "/h")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = system32
        };

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Exception ex)
        {
            return new HibernateResult(false, null, "无法启动 shutdown.exe：" + ex.Message);
        }

        if (process is null)
        {
            return new HibernateResult(false, null, "无法启动 shutdown.exe");
        }

        using (process)
        {
            // 先读完输出，避免管道缓冲写满后子进程阻塞。
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();

            process.WaitForExit(WaitExitMilliseconds);

            var consoleText = (stdoutTask.IsCompleted ? stdoutTask.Result : string.Empty)
                .Trim();
            var stderr = stderrTask.IsCompleted ? stderrTask.Result : string.Empty;
            if (!string.IsNullOrWhiteSpace(stderr))
            {
                consoleText = string.IsNullOrWhiteSpace(consoleText)
                    ? stderr.Trim()
                    : consoleText + Environment.NewLine + stderr.Trim();
            }

            if (process.HasExited)
            {
                // 进程自行退出：退出码 0 才算成功；非 0 是 shutdown 明确拒绝（策略、占用等）。
                return new HibernateResult(process.ExitCode == 0, process.ExitCode, consoleText);
            }

            // 等待窗口内未退出：指令已被系统接收，shutdown 正在等待挂起，属于正常路径。
            try { process.CloseMainWindow(); } catch { /* 忽略 */ }
            return new HibernateResult(true, null, consoleText);
        }
    }

    /// <summary>下发后等待 shutdown.exe 自行退出的窗口；超时不代表失败。</summary>
    private const int WaitExitMilliseconds = 6000;
}
