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
    /// 执行真正的 S4 休眠。用 shutdown.exe 而不是 SetSuspendState：
    /// 前者在休眠不可用时会明确失败，后者会悄悄变成睡眠。
    /// </summary>
    /// <returns>shutdown.exe 的退出码；-1 表示启动失败，-2 表示超时未退出。</returns>
    public static int Hibernate()
    {
        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var exe = Path.Combine(system32, "shutdown.exe");

        if (!File.Exists(exe))
        {
            return -1;
        }

        var psi = new ProcessStartInfo(exe, "/h")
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
            return -1;
        }

        process.WaitForExit(8000);
        return process.HasExited ? process.ExitCode : -2;
    }
}
