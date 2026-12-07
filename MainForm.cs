using System.Drawing;
using System.Windows.Forms;

namespace PowerSleeper;

internal sealed class MainForm : Form
{
    private readonly NumericUpDown _hours = new();
    private readonly NumericUpDown _mins = new();
    private readonly NumericUpDown _secs = new();
    private readonly Button _btnStart = new();
    private readonly Button _btnCancel = new();
    private readonly Label _big = new();
    private readonly Label _hint = new();
    private readonly NotifyIcon _tray = new();
    private readonly ToolStripMenuItem _miCancel = new();
    private readonly System.Windows.Forms.Timer _tick = new();
    private readonly HibernateEngine _engine = new();
    private readonly Icon _appIcon;
    private readonly TimeSpan? _autoStartSpan;
    private readonly bool _startHidden;

    private DateTime _dueAt;
    private bool _forceQuit;

    public MainForm(TimeSpan? autoStartSpan, bool startHidden)
    {
        _autoStartSpan = autoStartSpan;
        _startHidden = startHidden;
        _appIcon = AppIcon.Create();

        Icon = _appIcon;
        Text = "定时休眠";
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(380, 320);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        BuildControls();
        BuildTray();

        _engine.Fired += OnEngineFired;
        _tick.Interval = 500;
        _tick.Tick += (_, _) => UpdateDisplay();

        UpdateDisplayIdle();
    }

    private void BuildControls()
    {
        var lblPre = new Label
        {
            Text = "让电脑在",
            AutoSize = true,
            Location = new Point(24, 22)
        };

        ConfigureUnit(_hours, 0, 23, 0, new Point(84, 17));
        ConfigureUnit(_mins, 0, 59, 30, new Point(152, 17));
        ConfigureUnit(_secs, 0, 59, 0, new Point(220, 17));

        var lblHour = new Label { Text = "时", AutoSize = true, Location = new Point(134, 22) };
        var lblMin = new Label { Text = "分", AutoSize = true, Location = new Point(202, 22) };
        var lblSec = new Label { Text = "秒", AutoSize = true, Location = new Point(270, 22) };

        var lblPost = new Label
        {
            Text = "后休眠",
            AutoSize = true,
            Location = new Point(288, 22)
        };

        _big.Location = new Point(16, 54);
        _big.Size = new Size(348, 100);
        _big.TextAlign = ContentAlignment.MiddleCenter;
        _big.Font = new Font("Segoe UI", 34f, FontStyle.Bold);
        _big.Text = "30:00";

        _hint.Location = new Point(20, 156);
        _hint.Size = new Size(340, 48);
        _hint.TextAlign = ContentAlignment.MiddleCenter;
        _hint.ForeColor = Color.FromArgb(110, 110, 110);
        _hint.Text = "到点进入 S4 休眠（不是睡眠）\r\n中途系统自动睡眠也会被唤醒执行";

        _btnStart.Text = "开始";
        _btnStart.Location = new Point(72, 214);
        _btnStart.Size = new Size(110, 42);
        _btnStart.Click += (_, _) => StartCountdown(GetDuration());

        _btnCancel.Text = "取消";
        _btnCancel.Location = new Point(198, 214);
        _btnCancel.Size = new Size(110, 42);
        _btnCancel.Enabled = false;
        _btnCancel.Click += (_, _) =>
        {
            if (_engine.IsRunning)
            {
                StopCountdown("已取消，本次不执行休眠");
            }
            else
            {
                _forceQuit = true;
                Close();
            }
        };

        var foot = new Label
        {
            Text = "关闭窗口会缩到托盘，倒计时继续",
            Location = new Point(16, 276),
            Size = new Size(348, 20),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.Gray,
            Font = new Font("Microsoft YaHei UI", 8f)
        };

        Controls.AddRange(new Control[]
        {
            lblPre, _hours, lblHour, _mins, lblMin, _secs, lblSec, lblPost,
            _big, _hint, _btnStart, _btnCancel, foot
        });

        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
            {
                Hide();
            }
        };
    }

    private static void ConfigureUnit(NumericUpDown box, int min, int max, int value, Point location)
    {
        box.Location = location;
        box.Size = new Size(48, 26);
        box.Minimum = min;
        box.Maximum = max;
        box.Value = value;
        box.TextAlign = HorizontalAlignment.Center;
    }

    private void BuildTray()
    {
        _tray.Icon = _appIcon;
        _tray.Text = "定时休眠";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowFromTray();

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开窗口", null, (_, _) => ShowFromTray());

        _miCancel.Text = "取消计时";
        _miCancel.Enabled = false;
        _miCancel.Click += (_, _) => StopCountdown("已取消，本次不执行休眠");
        menu.Items.Add(_miCancel);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) =>
        {
            _forceQuit = true;
            Close();
        });

        _tray.ContextMenuStrip = menu;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        if (_autoStartSpan is TimeSpan span)
        {
            SetDuration(span);
            StartCountdown(span);

            if (_startHidden)
            {
                Hide();
            }
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_forceQuit && e.CloseReason == CloseReason.UserClosing && _engine.IsRunning)
        {
            e.Cancel = true;
            Hide();
            _tray.ShowBalloonTip(2000, "定时休眠",
                $"倒计时继续，{FormatRemain(_dueAt - DateTime.Now)} 后休眠。", ToolTipIcon.Info);
            return;
        }

        if (_forceQuit)
        {
            _engine.Stop();
            _tick.Stop();
            _tray.Visible = false;
        }

        base.OnFormClosing(e);
    }

    private TimeSpan GetDuration()
    {
        return TimeSpan.FromSeconds(
            (int)_hours.Value * 3600 + (int)_mins.Value * 60 + (int)_secs.Value);
    }

    private void SetDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        int totalSeconds = (int)span.TotalSeconds;
        _hours.Value = Math.Clamp(totalSeconds / 3600, (int)_hours.Minimum, (int)_hours.Maximum);
        _mins.Value = (totalSeconds % 3600) / 60;
        _secs.Value = totalSeconds % 60;
    }

    private void StartCountdown(TimeSpan delay)
    {
        if (delay < TimeSpan.FromSeconds(1))
        {
            MessageBox.Show(this, "时间至少要有 1 秒。", "时间无效",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!HibernateEngine.IsHibernateEnabled(out var hiberFile))
        {
            MessageBox.Show(this,
                $"这台电脑没有启用休眠，无法执行。\r\n\r\n检测位置：{hiberFile}\r\n\r\n" +
                "如需启用，请用管理员身份运行：powercfg /hibernate on",
                "无法休眠", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _dueAt = DateTime.Now.Add(delay);

        try
        {
            _engine.Start(delay, allowWake: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "创建计时器失败：\r\n" + ex.Message,
                "出错", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        SetRunningUi(true);
        _tick.Start();
        UpdateDisplay();
    }

    private void StopCountdown(string message)
    {
        _engine.Stop();
        _tick.Stop();
        SetRunningUi(false);

        _big.Text = FormatRemain(GetDuration());
        _hint.Text = message;
        Text = "定时休眠";
        _tray.Text = "定时休眠";
    }

    private void SetRunningUi(bool running)
    {
        _hours.Enabled = !running;
        _mins.Enabled = !running;
        _secs.Enabled = !running;
        _btnStart.Enabled = !running;
        _btnCancel.Enabled = running;
        _miCancel.Enabled = running;
    }

    private void UpdateDisplay()
    {
        var remain = _dueAt - DateTime.Now;
        if (remain < TimeSpan.Zero)
        {
            remain = TimeSpan.Zero;
        }

        var text = FormatRemain(remain);
        _big.Text = text;
        Text = "定时休眠 — " + text;
        _hint.Text = $"将于 {_dueAt:HH:mm:ss} 进入休眠";
        _tray.Text = "定时休眠 " + text;
    }

    private void UpdateDisplayIdle()
    {
        _big.Text = FormatRemain(GetDuration());
        Text = "定时休眠";
        _tray.Text = "定时休眠";
    }

    private void OnEngineFired()
    {
        if (!IsHandleCreated || IsDisposed)
        {
            return;
        }

        try
        {
            BeginInvoke(new Action(DoHibernate));
        }
        catch (ObjectDisposedException)
        {
            // 窗口已销毁，忽略。
        }
    }

    private void DoHibernate()
    {
        _tick.Stop();
        _big.Text = "00:00";
        _hint.Text = "正在进入休眠…";
        _btnStart.Enabled = false;
        _btnCancel.Enabled = false;
        _miCancel.Enabled = false;
        Update();

        int exitCode = HibernateEngine.Hibernate();

        _engine.Stop();
        SetRunningUi(false);
        UpdateDisplayIdle();

        if (exitCode == 0)
        {
            _hint.Text = "已下发休眠指令，电脑应立即进入休眠";
            _tray.ShowBalloonTip(3000, "定时休眠", "已进入休眠", ToolTipIcon.Info);
        }
        else
        {
            var reason = exitCode switch
            {
                -1 => "找不到 shutdown.exe",
                -2 => "shutdown /h 超时未返回",
                _ => $"shutdown /h 返回退出码 {exitCode}"
            };

            _hint.Text = "休眠失败：" + reason;
            ShowFromTray();
            MessageBox.Show(this,
                $"{reason}。\r\n\r\n常见原因：休眠被组策略或安全软件禁用、电源策略不允许。",
                "休眠失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private static string FormatRemain(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        int hours = (int)time.TotalHours;
        return hours > 0
            ? $"{hours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes:00}:{time.Seconds:00}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _engine.Dispose();
            _tray.Dispose();
            _tick.Dispose();
        }

        base.Dispose(disposing);
    }
}
