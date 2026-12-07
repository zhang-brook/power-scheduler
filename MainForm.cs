using System.Drawing;
using System.Windows.Forms;

namespace PowerSleeper;

internal sealed class MainForm : Form
{
    private readonly NumericUpDown _hours = new();
    private readonly NumericUpDown _mins = new();
    private readonly NumericUpDown _secs = new();
    private readonly ComboBox _actionBox = new();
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
    private readonly float _scale;

    private PowerAction _selectedAction;
    private DateTime _dueAt;
    private bool _forceQuit;

    public MainForm(TimeSpan? autoStartSpan, bool startHidden, PowerAction action)
    {
        _autoStartSpan = autoStartSpan;
        _startHidden = startHidden;
        _selectedAction = action;
        _appIcon = AppIcon.Create();
        _scale = GetDpiScale();

        AutoScaleMode = AutoScaleMode.None;
        Icon = _appIcon;
        Text = "定时任务";
        Font = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(S(430), S(328));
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

    private static float GetDpiScale()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return g.DpiX / 96f;
    }

    /// <summary>把 96 DPI 下的设计值换算成当前 DPI 的像素值。</summary>
    private int S(int dip) => (int)Math.Round(dip * _scale);

    private void BuildControls()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(S(16), S(14), S(16), S(10))
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // 第一行：让电脑在 [0] 时 [30] 分 [0] 秒 后
        var inputRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.None,
            Margin = new Padding(0)
        };

        ConfigureUnit(_hours, 0, 23, 0);
        ConfigureUnit(_mins, 0, 59, 30);
        ConfigureUnit(_secs, 0, 59, 0);

        var lblPre = new Label { Text = "让电脑在", AutoSize = true, Margin = new Padding(0, S(8), S(10), 0) };
        var lblHour = new Label { Text = "时", AutoSize = true, Margin = new Padding(0, S(8), S(10), 0) };
        var lblMin = new Label { Text = "分", AutoSize = true, Margin = new Padding(0, S(8), S(10), 0) };
        var lblSec = new Label { Text = "秒", AutoSize = true, Margin = new Padding(0, S(8), S(10), 0) };
        var lblPost = new Label { Text = "后", AutoSize = true, Margin = new Padding(0, S(8), 0, 0) };

        inputRow.Controls.AddRange(new Control[]
        {
            lblPre, _hours, lblHour, _mins, lblMin, _secs, lblSec, lblPost
        });
        root.Controls.Add(inputRow, 0, 0);

        // 第二行：执行 [休眠 / 睡眠 / 关机 / 重启 / 安装更新]
        var actionRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, S(6), 0, 0)
        };

        _actionBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _actionBox.Width = S(150);
        _actionBox.Items.AddRange(new object[]
        {
            "休眠（S4）",
            "睡眠",
            "关机",
            "重启",
            "安装系统更新"
        });
        _actionBox.SelectedIndex = (int)_selectedAction;
        _actionBox.Margin = new Padding(0);
        _actionBox.SelectedIndexChanged += (_, _) =>
        {
            if (_actionBox.SelectedIndex < 0)
            {
                return;
            }

            _selectedAction = (PowerAction)_actionBox.SelectedIndex;

            if (!_engine.IsRunning)
            {
                UpdateHintIdle();
            }
        };

        var lblAction = new Label { Text = "执行", AutoSize = true, Margin = new Padding(0, S(8), S(8), 0) };
        actionRow.Controls.Add(lblAction);
        actionRow.Controls.Add(_actionBox);
        root.Controls.Add(actionRow, 0, 1);

        _big.Dock = DockStyle.Fill;
        _big.TextAlign = ContentAlignment.MiddleCenter;
        _big.Font = new Font("Segoe UI", 36f, FontStyle.Bold);
        _big.Margin = new Padding(0, S(8), 0, S(8));
        _big.Text = "30:00";
        root.Controls.Add(_big, 0, 2);

        _hint.AutoSize = true;
        _hint.Anchor = AnchorStyles.None;
        _hint.TextAlign = ContentAlignment.MiddleCenter;
        _hint.ForeColor = Color.FromArgb(110, 110, 110);
        _hint.Margin = new Padding(0, 0, 0, S(10));
        _hint.Text = PowerActionExecutor.Summary(_selectedAction);
        root.Controls.Add(_hint, 0, 3);

        var btnRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, 0, 0, S(8))
        };

        _btnStart.Text = "开始";
        _btnStart.Size = new Size(S(124), S(42));
        _btnStart.Margin = new Padding(S(6), 0, S(6), 0);
        _btnStart.Click += (_, _) => StartCountdown(GetDuration());

        _btnCancel.Text = "取消";
        _btnCancel.Size = new Size(S(124), S(42));
        _btnCancel.Margin = new Padding(S(6), 0, S(6), 0);
        _btnCancel.Enabled = false;
        _btnCancel.Click += (_, _) =>
        {
            if (_engine.IsRunning)
            {
                StopCountdown();
            }
            else
            {
                _forceQuit = true;
                Close();
            }
        };

        btnRow.Controls.Add(_btnStart);
        btnRow.Controls.Add(_btnCancel);
        root.Controls.Add(btnRow, 0, 4);

        var foot = new Label
        {
            Text = "关闭窗口会缩到托盘，倒计时继续",
            AutoSize = true,
            Anchor = AnchorStyles.None,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.Gray,
            Font = new Font("Microsoft YaHei UI", 8f),
            Margin = new Padding(0)
        };
        root.Controls.Add(foot, 0, 5);

        Controls.Add(root);

        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
            {
                Hide();
            }
        };
    }

    private void ConfigureUnit(NumericUpDown box, int min, int max, int value)
    {
        box.Size = new Size(S(66), S(26));
        box.Minimum = min;
        box.Maximum = max;
        box.Value = value;
        box.TextAlign = HorizontalAlignment.Left;
        box.Margin = new Padding(0, 0, 0, 0);
    }

    private void BuildTray()
    {
        _tray.Icon = _appIcon;
        _tray.Text = "定时任务";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowFromTray();

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开窗口", null, (_, _) => ShowFromTray());

        _miCancel.Text = "取消计时";
        _miCancel.Enabled = false;
        _miCancel.Click += (_, _) => StopCountdown();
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
            _tray.ShowBalloonTip(2000, "定时任务",
                $"倒计时继续，{FormatRemain(_dueAt - DateTime.Now)} 后{PowerActionExecutor.DisplayName(_selectedAction)}。",
                ToolTipIcon.Info);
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

        if (_selectedAction == PowerAction.Hibernate && !HibernateEngine.IsHibernateEnabled(out var hiberFile))
        {
            MessageBox.Show(this,
                $"这台电脑没有启用休眠，无法执行。\r\n\r\n检测位置：{hiberFile}\r\n\r\n" +
                "如需启用，请用管理员身份运行：powercfg /hibernate on",
                "无法休眠", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_selectedAction == PowerAction.WindowsUpdate && !PowerActionExecutor.IsAdmin())
        {
            var answer = MessageBox.Show(this,
                "安装系统更新需要管理员权限。\r\n当前进程不是以管理员身份运行，到点执行时很可能失败。\r\n\r\n仍要继续吗？",
                "权限提示", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (answer != DialogResult.Yes)
            {
                return;
            }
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

    private void StopCountdown()
    {
        _engine.Stop();
        _tick.Stop();
        SetRunningUi(false);

        _big.Text = FormatRemain(GetDuration());
        _hint.Text = "已取消，本次不执行" + PowerActionExecutor.DisplayName(_selectedAction);
        Text = "定时任务";
        _tray.Text = "定时任务";

        // 几秒后恢复成动作说明
        var timer = new System.Windows.Forms.Timer { Interval = 4000 };
        timer.Tick += (s, _) =>
        {
            timer.Stop();
            timer.Dispose();
            if (!_engine.IsRunning)
            {
                UpdateHintIdle();
            }
        };
        timer.Start();
    }

    private void SetRunningUi(bool running)
    {
        _hours.Enabled = !running;
        _mins.Enabled = !running;
        _secs.Enabled = !running;
        _actionBox.Enabled = !running;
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
        Text = "定时任务 — " + text;
        _hint.Text = $"将于 {_dueAt:HH:mm:ss} {PowerActionExecutor.DisplayName(_selectedAction)}";
        _tray.Text = "定时任务 " + text;
    }

    private void UpdateDisplayIdle()
    {
        _big.Text = FormatRemain(GetDuration());
        Text = "定时任务";
        _tray.Text = "定时任务";
        UpdateHintIdle();
    }

    private void UpdateHintIdle()
    {
        _hint.Text = PowerActionExecutor.Summary(_selectedAction);
    }

    private void OnEngineFired()
    {
        if (!IsHandleCreated || IsDisposed)
        {
            return;
        }

        try
        {
            BeginInvoke(new Action(ExecuteAction));
        }
        catch (ObjectDisposedException)
        {
            // 窗口已销毁，忽略。
        }
    }

    private async void ExecuteAction()
    {
        var action = _selectedAction;

        _tick.Stop();
        _big.Text = "00:00";
        _hint.Text = action == PowerAction.WindowsUpdate
            ? "正在检查并安装更新…"
            : $"正在执行{PowerActionExecutor.DisplayName(action)}…";
        _btnStart.Enabled = false;
        _btnCancel.Enabled = false;
        _miCancel.Enabled = false;
        Update();

        (bool ok, string message) result;

        try
        {
            result = await Task.Run(() => PowerActionExecutor.Execute(action));
        }
        catch (Exception ex)
        {
            result = (false, ex.Message);
        }

        _engine.Stop();
        SetRunningUi(false);
        UpdateDisplayIdle();

        if (result.ok)
        {
            _hint.Text = result.message;
            _tray.ShowBalloonTip(3000, "定时任务", result.message, ToolTipIcon.Info);
        }
        else
        {
            _hint.Text = "失败：" + result.message;
            ShowFromTray();
            MessageBox.Show(this, result.message, "执行失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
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
