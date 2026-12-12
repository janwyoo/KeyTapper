using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KeyTapper;

internal sealed class MainForm : Form
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int LlkhfInjected = 0x10;

    private readonly object _sync = new();
    private readonly Label _keyBox;
    private readonly NumericUpDown _interval;
    private readonly RoundButton _toggle;
    private readonly FieldCard _keyCard;
    private readonly Label _status;
    private readonly Label _hint;
    private readonly SwitchBox _bgSwitch;
    private readonly Label _target;
    private const string HintForeground = "Home 任意窗口启停 · 启动后切到目标窗口 · 关闭即退出";
    private const string HintBackground = "后台模式：在目标窗口按 Home 锁定 · 部分游戏收不到，请用前台模式";
    private bool _background;
    private IntPtr _targetWnd;
    private IntPtr _targetChild;
    private IntPtr _heldTarget;
    private IntPtr _heldChild;

    private int _vk = (int)Keys.A;
    private string _keyName = "A";
    private double _intervalSeconds = 1.0;
    private int _holdMs = 50;
    private volatile int _heldVk;
    private readonly NumericUpDown _hold;
    private volatile bool _capturing;
    private bool _running;
    private int _count;
    private CancellationTokenSource? _cts;
    private IntPtr _hook;
    private LowLevelKeyboardProc? _hookProc;

    public MainForm()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        Text = "秒按 · KeyTapper";
        ClientSize = new Size(480, 150);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        try
        {
            // 窗口标题栏和任务栏使用 exe 自带的图标
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                Icon = Icon.ExtractAssociatedIcon(exePath);
            }
        }
        catch
        {
            // 取不到就用默认图标
        }
        BackColor = Theme.BgTop;
        DoubleBuffered = true;
        KeyPreview = true;

        var valueFont = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold, GraphicsUnit.Point);

        _keyCard = new FieldCard { Caption = "按键 · 点击后按键", Location = new Point(20, 16), Size = new Size(140, 56) };
        _keyBox = new Label
        {
            Text = "A",
            Location = new Point(12, 25),
            Size = new Size(116, 26),
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            Font = valueFont,
            Cursor = Cursors.Hand,
        };
        _keyBox.Click += (_, _) => BeginCapture();
        _keyCard.Click += (_, _) => BeginCapture();
        _keyCard.Controls.Add(_keyBox);

        var intervalCard = new FieldCard { Caption = "间隔（秒）", Location = new Point(170, 16), Size = new Size(140, 56) };
        _interval = new NumericUpDown
        {
            Location = new Point(0, 0),
            Size = new Size(116, 26),
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            DecimalPlaces = 2,
            Minimum = 0.05m,
            Maximum = 3600m,
            Increment = 0.1m,
            Value = 1m,
            TextAlign = HorizontalAlignment.Left,
            Font = valueFont,
        };
        _interval.ValueChanged += (_, _) =>
        {
            lock (_sync)
            {
                _intervalSeconds = (double)_interval.Value;
            }
        };
        intervalCard.Stepper = _interval;
        intervalCard.Controls.Add(Clip(_interval));

        var holdCard = new FieldCard { Caption = "按住（毫秒）", Location = new Point(320, 16), Size = new Size(140, 56) };
        _hold = new NumericUpDown
        {
            Location = new Point(0, 0),
            Size = new Size(116, 26),
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            DecimalPlaces = 0,
            Minimum = 10m,
            Maximum = 5000m,
            Increment = 10m,
            Value = 50m,
            TextAlign = HorizontalAlignment.Left,
            Font = valueFont,
        };
        _hold.ValueChanged += (_, _) =>
        {
            lock (_sync)
            {
                _holdMs = (int)_hold.Value;
            }
        };
        holdCard.Stepper = _hold;
        holdCard.Controls.Add(Clip(_hold));

        _toggle = new RoundButton
        {
            Text = "开始 (Home)",
            Location = new Point(16, 78),
            Size = new Size(158, 48),
            Font = new Font(Font.FontFamily, 10.5F, FontStyle.Bold),
        };
        _toggle.Click += (_, _) => ToggleRunning(IntPtr.Zero, IntPtr.Zero);

        _status = new Label
        {
            Text = "● 已停止",
            AutoSize = true,
            Location = new Point(188, 82),
            ForeColor = Theme.Muted,
            BackColor = Color.Transparent,
            Font = new Font(Font.FontFamily, 10F),
        };

        _bgSwitch = new SwitchBox
        {
            Text = "后台模式",
            Location = new Point(188, 108),
            Size = new Size(92, 20),
            Font = new Font(Font.FontFamily, 9F),
        };
        _bgSwitch.CheckedChanged += (_, _) => OnBackgroundChanged();

        _target = new Label
        {
            Text = "",
            AutoSize = false,
            AutoEllipsis = true,
            Location = new Point(284, 109),
            Size = new Size(176, 18),
            ForeColor = Theme.Accent,
            BackColor = Color.Transparent,
            Font = new Font(Font.FontFamily, 8.5F),
        };

        _hint = new Label
        {
            Text = HintForeground,
            AutoSize = true,
            Location = new Point(20, 130),
            ForeColor = Color.FromArgb(140, 148, 160),
            BackColor = Color.Transparent,
            Font = new Font(Font.FontFamily, 8F),
        };

        Controls.AddRange(new Control[] { _keyCard, intervalCard, holdCard, _toggle, _status, _bgSwitch, _target, _hint });

        LoadSettings();
        _keyBox.Text = _keyName;
        _bgSwitch.Checked = _background;
        _hint.Text = _background ? HintBackground : HintForeground;
    }

    // 数字框比容器宽一截，容器把系统自带的上下箭头裁掉；步进用卡片右侧自绘的 − / +。
    private static Panel Clip(NumericUpDown nud)
    {
        var host = new Panel { Location = new Point(12, 25), Size = new Size(84, 26), BackColor = Theme.Card };
        host.Controls.Add(nud);
        return host;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var r = ClientRectangle;
        if (r.Width <= 0 || r.Height <= 0)
        {
            base.OnPaintBackground(e);
            return;
        }

        using var b = new LinearGradientBrush(r, Theme.BgTop, Theme.BgBottom, LinearGradientMode.Vertical);
        e.Graphics.FillRectangle(b, r);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private static int Bgr(Color c) => c.R | (c.G << 8) | (c.B << 16);

    private void ApplyTitleBarTheme()
    {
        try
        {
            var dark = 0;
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);          // 深色标题栏
            var cap = Bgr(Theme.BgTop);
            DwmSetWindowAttribute(Handle, 35, ref cap, 4);           // 标题栏颜色（Win11）
            DwmSetWindowAttribute(Handle, 34, ref cap, 4);           // 边框颜色
            var txt = Bgr(Theme.Text);
            DwmSetWindowAttribute(Handle, 36, ref txt, 4);           // 标题文字颜色
        }
        catch
        {
            // 旧系统不支持就算了
        }
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ActiveControl = null; // 启动时不要停在输入框里，避免误改数字
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardHookData
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBarTheme();

        if (_hook != IntPtr.Zero)
        {
            return;
        }

        // 用低级键盘钩子而不是 RegisterHotKey：
        // 1) 不占用系统热键表，Home 被别的程序注册时也能用；
        // 2) 能识别并忽略“模拟按键”，不会自己触发自己。
        _hookProc = KeyboardHookCallback;
        _hook = SetWindowsHookEx(WhKeyboardLl, _hookProc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            _hint.Text = "Home 热键注册失败，请用按钮启停 · 关闭即退出";
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown))
        {
            var data = Marshal.PtrToStructure<KeyboardHookData>(lParam);
            var injected = (data.Flags & LlkhfInjected) != 0;

            if (!injected && !_capturing && data.VirtualKey == (uint)Keys.Home)
            {
                // 在钩子里立刻取前台窗口：按 Home 时它就是游戏窗口。
                var fg = NativeInput.ForegroundWindow();
                var focus = fg != IntPtr.Zero ? NativeInput.FocusChildOf(fg) : IntPtr.Zero;
                try
                {
                    BeginInvoke(new Action(() => ToggleRunning(fg, focus)));
                }
                catch (InvalidOperationException)
                {
                    // 窗口正在销毁，忽略
                }
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!_capturing)
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;
        e.SuppressKeyPress = true;

        // 只按修饰键时继续等待
        if (e.KeyCode is Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin or Keys.CapsLock)
        {
            return;
        }

        if (e.KeyCode == Keys.Escape)
        {
            EndCapture();
            return;
        }

        if (e.KeyCode == Keys.Home)
        {
            EndCapture();
            SetStatus("Home 已用于启停，请换一个键", Color.Firebrick);
            return;
        }

        lock (_sync)
        {
            _vk = e.KeyValue;
        }

        _keyName = KeyName(e.KeyCode);
        EndCapture();
        SaveSettings();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        StopRunning();
        ReleaseHeldKey();

        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        SaveSettings();
        base.OnFormClosing(e);
    }

    private void BeginCapture()
    {
        if (_running)
        {
            StopRunning();
        }

        _capturing = true;
        _keyBox.Text = "请按键…";
        _keyBox.ForeColor = Theme.Accent;
        _keyCard.Active = true;
        SetStatus("等待按键（Esc 取消）", Color.DimGray);
        Activate();
    }

    private void EndCapture()
    {
        _capturing = false;
        _keyBox.Text = _keyName;
        _keyBox.ForeColor = Theme.Text;
        _keyCard.Active = false;
        SetStatus("已停止", Color.DimGray);
    }

    private void OnBackgroundChanged()
    {
        _background = _bgSwitch.Checked;
        if (_running)
        {
            StopRunning();
        }

        _hint.Text = _background ? HintBackground : HintForeground;
        _target.Text = "";
        SaveSettings();
    }

    /// <param name="fg">按下 Home 时的前台窗口；用按钮启停时为 Zero。</param>
    private void ToggleRunning(IntPtr fg, IntPtr focus)
    {
        if (_running)
        {
            StopRunning();
        }
        else
        {
            StartRunning(fg, focus);
        }
    }

    private void StartRunning(IntPtr fg, IntPtr focus)
    {
        if (_running)
        {
            return;
        }

        IntPtr target = IntPtr.Zero;
        if (_background)
        {
            // 后台模式必须有明确的目标窗口：只有在目标窗口里按 Home 才知道是哪个。
            if (fg == IntPtr.Zero || NativeInput.OwnerProcessId(fg) == (uint)Environment.ProcessId)
            {
                SetStatus("请切到目标窗口后按 Home 启动", Color.Firebrick);
                return;
            }

            if (NativeInput.IsShellWindow(fg))
            {
                SetStatus("桌面/任务栏不能作为目标", Color.Firebrick);
                return;
            }

            target = fg;
            _targetWnd = fg;
            _targetChild = focus;
            var title = NativeInput.WindowTitle(fg);
            _target.Text = "→ " + (title.Length == 0 ? NativeInput.WindowClass(fg) : title);
        }

        if (_capturing)
        {
            EndCapture();
        }

        _count = 0;
        _running = true;
        lock (_sync)
        {
            _intervalSeconds = (double)_interval.Value;
            _holdMs = (int)_hold.Value;
        }

        NativeInput.timeBeginPeriod(1);
        _toggle.Text = "停止 (Home)";
        _toggle.Running = true;
        SetStatus("运行中 · 已按 0 次", Color.SeaGreen);
        ActiveControl = null; // 让回车/空格不会误触按钮

        _cts = new CancellationTokenSource();
        var child = _targetChild;
        var token = _cts.Token;
        _ = Task.Run(() => LoopAsync(token, target, child));
        SaveSettings();
    }

    private void StopRunning()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _cts?.Cancel();
        _cts = null;
        NativeInput.timeEndPeriod(1);

        _target.Text = "";
        _toggle.Text = "开始 (Home)";
        _toggle.Running = false;
        SetStatus(_count > 0 ? $"已停止 · 本次共按 {_count} 次" : "已停止", Color.DimGray);
    }

    private async Task LoopAsync(CancellationToken token, IntPtr target, IntPtr child)
    {
        var background = target != IntPtr.Zero;
        var clock = Stopwatch.StartNew();
        double nextAt = 0;

        try
        {
            while (!token.IsCancellationRequested)
            {
                int vk;
                int holdMs;
                double interval;
                lock (_sync)
                {
                    vk = _vk;
                    interval = _intervalSeconds;
                    holdMs = _holdMs;
                }

                if (background && !NativeInput.WindowExists(target))
                {
                    OnTargetClosed();
                    return;
                }

                // 按下 → 按住一段时间 → 抬起。游戏通常按帧轮询按键，按得太快会漏掉。
                _heldVk = vk;
                if (background)
                {
                    _heldChild = child;
                    _heldTarget = target;
                    NativeInput.PostDown(target, child, vk);
                    await Task.Delay(holdMs).ConfigureAwait(false);
                    NativeInput.PostUp(target, child, vk);
                    _heldTarget = IntPtr.Zero;
                }
                else
                {
                    NativeInput.Down(vk);
                    await Task.Delay(holdMs).ConfigureAwait(false); // 不带取消令牌，保证一定会抬起
                    NativeInput.Up(vk);
                }

                _heldVk = 0;
                var count = Interlocked.Increment(ref _count);
                ShowCount(count);

                nextAt += interval;
                var wait = nextAt - clock.Elapsed.TotalSeconds;
                if (wait <= 0)
                {
                    nextAt = clock.Elapsed.TotalSeconds;
                    continue;
                }

                await Task.Delay(TimeSpan.FromSeconds(wait), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnTargetClosed()
    {
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (!_running)
                {
                    return;
                }

                StopRunning();
                SetStatus("目标窗口已关闭，已停止", Color.Firebrick);
            }));
        }
        catch (InvalidOperationException)
        {
            // 窗口正在关闭时忽略
        }
    }

    private void ReleaseHeldKey()
    {
        var vk = _heldVk;
        if (vk != 0)
        {
            var t = _heldTarget;
            if (t != IntPtr.Zero)
            {
                NativeInput.PostUp(t, _heldChild, vk);
                _heldTarget = IntPtr.Zero;
            }
            else
            {
                NativeInput.Up(vk);
            }

            _heldVk = 0;
        }
    }

    private void ShowCount(int count)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(new Action(() =>
            {
                if (_running)
                {
                    SetStatus($"运行中 · 已按 {count} 次", Color.SeaGreen);
                }
            }));
        }
        catch (InvalidOperationException)
        {
            // 窗口正在关闭时忽略
        }
    }

    private void SetStatus(string text, Color color)
    {
        _status.Text = "● " + text;
        _status.ForeColor = color == Color.SeaGreen ? Theme.Accent : color == Color.Firebrick ? Theme.Danger : Theme.Muted;
    }

    private static string KeyName(Keys key)
    {
        var code = (int)key;

        if (code >= (int)Keys.A && code <= (int)Keys.Z)
        {
            return key.ToString();
        }

        if (code >= (int)Keys.D0 && code <= (int)Keys.D9)
        {
            return ((char)('0' + (code - (int)Keys.D0))).ToString();
        }

        if (code >= (int)Keys.NumPad0 && code <= (int)Keys.NumPad9)
        {
            return "小键盘 " + (code - (int)Keys.NumPad0);
        }

        if (code >= (int)Keys.F1 && code <= (int)Keys.F24)
        {
            return key.ToString();
        }

        return key switch
        {
            Keys.Space => "空格",
            Keys.Enter => "回车",
            Keys.Tab => "Tab",
            Keys.Back => "退格",
            Keys.Escape => "Esc",
            Keys.Up => "↑",
            Keys.Down => "↓",
            Keys.Left => "←",
            Keys.Right => "→",
            Keys.Insert => "Insert",
            Keys.Delete => "Delete",
            Keys.Home => "Home",
            Keys.End => "End",
            Keys.PageUp => "PageUp",
            Keys.PageDown => "PageDown",
            Keys.Oemtilde => "`",
            Keys.OemMinus => "-",
            Keys.Oemplus => "=",
            Keys.OemOpenBrackets => "[",
            Keys.OemCloseBrackets => "]",
            Keys.OemPipe => "\\",
            Keys.OemSemicolon => ";",
            Keys.OemQuotes => "'",
            Keys.Oemcomma => ",",
            Keys.OemPeriod => ".",
            Keys.OemQuestion => "/",
            Keys.Multiply => "*",
            Keys.Add => "+",
            Keys.Subtract => "-",
            Keys.Divide => "/",
            Keys.Decimal => ".",
            _ => key.ToString(),
        };
    }

    private static string RoamingSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "KeyTapper",
        "settings.ini");

    private static string PortableSettingsPath => Path.Combine(AppContext.BaseDirectory, "settings.ini");

    private void LoadSettings()
    {
        try
        {
            var path = File.Exists(RoamingSettingsPath) ? RoamingSettingsPath : PortableSettingsPath;
            if (!File.Exists(path))
            {
                return;
            }

            foreach (var line in File.ReadAllLines(path))
            {
                var parts = line.Split(new[] { '=' }, 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                var value = parts[1].Trim();
                switch (parts[0].Trim())
                {
                    case "vk":
                        if (int.TryParse(value, out var vk) && vk > 0 && vk < 0xFF)
                        {
                            lock (_sync)
                            {
                                _vk = vk;
                            }

                            _keyName = KeyName((Keys)vk);
                        }

                        break;

                    case "background":
                        _background = value == "1";
                        break;

                    case "hold":
                        if (int.TryParse(value, out var holdMs) && holdMs >= 10 && holdMs <= 5000)
                        {
                            _hold.Value = holdMs;
                        }

                        break;

                    case "interval":
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                            && seconds >= 0.05 && seconds <= 3600)
                        {
                            _interval.Value = (decimal)seconds;
                        }

                        break;
                }
            }
        }
        catch
        {
            // 配置读不出来就用默认值，不影响使用
        }

        lock (_sync)
        {
            _intervalSeconds = (double)_interval.Value;
            _holdMs = (int)_hold.Value;
        }
    }

    private void SaveSettings()
    {
        // 优先存到用户配置目录；不可写时退回到 exe 同目录（绿色便携模式）。
        try
        {
            WriteSettings(RoamingSettingsPath);
        }
        catch
        {
            try
            {
                WriteSettings(PortableSettingsPath);
            }
            catch
            {
                // 保存失败不影响主功能
            }
        }
    }

    private void WriteSettings(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        File.WriteAllLines(path, new[]
        {
            "vk=" + _vk.ToString(CultureInfo.InvariantCulture),
            "interval=" + ((double)_interval.Value).ToString("0.###", CultureInfo.InvariantCulture),
            "hold=" + ((int)_hold.Value).ToString(CultureInfo.InvariantCulture),
            "background=" + (_background ? "1" : "0"),
        });
    }
}
