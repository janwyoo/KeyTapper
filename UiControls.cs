using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KeyTapper;

internal static class Theme
{
    public static readonly Color BgTop = Color.FromArgb(255, 255, 255);
    public static readonly Color BgBottom = Color.FromArgb(238, 242, 247);
    public static readonly Color Card = Color.FromArgb(255, 255, 255);
    public static readonly Color CardBorder = Color.FromArgb(221, 227, 235);
    public static readonly Color Accent = Color.FromArgb(13, 148, 136);
    public static readonly Color Text = Color.FromArgb(31, 41, 55);
    public static readonly Color Muted = Color.FromArgb(107, 114, 128);
    public static readonly Color Danger = Color.FromArgb(220, 38, 38);

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }

        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>圆角卡片：左上角小标题，可选右侧 −/+ 步进，可高亮边框。</summary>
internal sealed class FieldCard : Control
{
    private readonly Font _captionFont = new("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
    private bool _active;
    private int _hover; // 0 无, 1 减, 2 加

    public string Caption { get; set; } = "";

    public NumericUpDown? Stepper { get; set; }

    public bool Active
    {
        get => _active;
        set
        {
            _active = value;
            Invalidate();
        }
    }

    public FieldCard()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
    }

    private float K => DeviceDpi / 96f;

    private Rectangle MinusRect => new(Width - (int)(46 * K), (int)(Height * 0.34f), (int)(22 * K), Height - (int)(Height * 0.34f) - (int)(4 * K));

    private Rectangle PlusRect => new(Width - (int)(24 * K), (int)(Height * 0.34f), (int)(22 * K), Height - (int)(Height * 0.34f) - (int)(4 * K));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        for (var i = 3; i >= 1; i--)
        {
            var sr = new RectangleF(0.5f + i * 0.2f * K, 0.5f + i * 0.7f * K, Width - 1.5f - i * 0.4f * K, Height - 1.5f - i * 0.9f * K);
            using var sp = Theme.RoundRect(sr, 10 * K);
            using var sb = new Pen(Color.FromArgb(i == 3 ? 10 : i == 2 ? 14 : 20, 31, 41, 55), 1.4f * K);
            g.DrawPath(sb, sp);
        }

        using (var path = Theme.RoundRect(new RectangleF(1f * K, 0.8f * K, Width - 2f * K, Height - 3f * K), 10 * K))
        using (var fill = new SolidBrush(Theme.Card))
        using (var pen = new Pen(_active ? Theme.Accent : Theme.CardBorder, _active ? 1.6f : 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(
            g, Caption, _captionFont, new Point((int)(12 * K), (int)(7 * K)), Theme.Muted,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        if (Stepper != null)
        {
            DrawGlyph(g, MinusRect, false, _hover == 1);
            DrawGlyph(g, PlusRect, true, _hover == 2);
        }
    }

    private void DrawGlyph(Graphics g, Rectangle r, bool plus, bool hot)
    {
        var cx = r.X + r.Width / 2f;
        var cy = Height * 0.64f;
        var half = 4.5f * K;
        using var pen = new Pen(hot ? Theme.Accent : Theme.Muted, 1.6f * K) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, cx - half, cy, cx + half, cy);
        if (plus)
        {
            g.DrawLine(pen, cx, cy - half, cx, cy + half);
        }
    }

    private int HitTest(Point p)
    {
        if (Stepper == null)
        {
            return 0;
        }

        if (MinusRect.Contains(p))
        {
            return 1;
        }

        return PlusRect.Contains(p) ? 2 : 0;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var h = HitTest(e.Location);
        if (h != _hover)
        {
            _hover = h;
            Cursor = h != 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != 0)
        {
            _hover = 0;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || Stepper == null)
        {
            return;
        }

        var h = HitTest(e.Location);
        if (h == 1)
        {
            Stepper.DownButton();
        }
        else if (h == 2)
        {
            Stepper.UpButton();
        }
    }
}

/// <summary>圆角扁平按钮；运行中时用强调色渐变并带柔和光晕。</summary>
internal sealed class RoundButton : Button
{
    private bool _running;
    private bool _hover;
    private bool _down;

    public bool Running
    {
        get => _running;
        set
        {
            _running = value;
            Invalidate();
        }
    }

    public RoundButton()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor,
            true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _down = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        _down = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _down = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // 背景在 OnPaint 里自己画（按钮父窗口的渐变切片），这里什么都不做
    }

    private void PaintBackdrop(Graphics g)
    {
        var p = Parent;
        if (p == null || p.ClientRectangle.Width <= 0 || p.ClientRectangle.Height <= 0)
        {
            return;
        }

        var pr = p.ClientRectangle;
        using var b = new LinearGradientBrush(new Rectangle(-Left, -Top, pr.Width, pr.Height), Theme.BgTop, Theme.BgBottom, LinearGradientMode.Vertical);
        g.FillRectangle(b, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        PaintBackdrop(g);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var k = DeviceDpi / 96f;
        var inset = 4 * k;
        var body = new RectangleF(inset, inset, Width - inset * 2 - 1, Height - inset * 2 - 1);
        var radius = 10 * k;

        Color top, bottom, text;
        if (_running)
        {
            for (var i = 3; i >= 1; i--)
            {
                var r = RectangleF.Inflate(body, i * 1.3f * k, i * 1.3f * k);
                using var gp = Theme.RoundRect(r, radius + i * 1.3f * k);
                using var gb = new SolidBrush(Color.FromArgb(i == 3 ? 14 : i == 2 ? 22 : 34, Theme.Accent));
                g.FillPath(gb, gp);
            }

            top = Color.FromArgb(45, 212, 191);
            bottom = Color.FromArgb(13, 148, 136);
            text = Color.White;
        }
        else
        {
            top = Color.FromArgb(55, 65, 81);
            bottom = Color.FromArgb(31, 41, 55);
            text = Color.White;
        }

        var adj = _down ? -14 : _hover ? 12 : 0;
        top = Shift(top, adj);
        bottom = Shift(bottom, adj);

        using (var path = Theme.RoundRect(body, radius))
        using (var br = new LinearGradientBrush(body, top, bottom, LinearGradientMode.Vertical))
        {
            g.FillPath(br, path);
            if (!_running)
            {
                using var pen = new Pen(Color.FromArgb(17, 24, 39), 1f);
                g.DrawPath(pen, path);
            }
        }

        TextRenderer.DrawText(
            g, Text, Font, Rectangle.Round(body), text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
            | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    private static Color Shift(Color c, int d) => Color.FromArgb(
        c.A,
        Math.Clamp(c.R + d, 0, 255),
        Math.Clamp(c.G + d, 0, 255),
        Math.Clamp(c.B + d, 0, 255));
}

/// <summary>小开关：左边胶囊滑块，右边文字；点击切换。</summary>
internal sealed class SwitchBox : Control
{
    private bool _checked;
    private bool _hover;

    public event EventHandler? CheckedChanged;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value)
            {
                return;
            }

            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public SwitchBox()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable,
            true);
        TabStop = false;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnClick(EventArgs e)
    {
        Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs pe)
    {
        var g = pe.Graphics;
        var p = Parent;
        if (p != null && p.ClientRectangle.Width > 0 && p.ClientRectangle.Height > 0)
        {
            using var b = new LinearGradientBrush(new Rectangle(-Left, -Top, p.ClientRectangle.Width, p.ClientRectangle.Height), Theme.BgTop, Theme.BgBottom, LinearGradientMode.Vertical);
            g.FillRectangle(b, ClientRectangle);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        var k = DeviceDpi / 96f;
        var w = 30 * k;
        var h = 16 * k;
        var y = (Height - h) / 2f;
        var track = new RectangleF(1, y, w, h);
        using (var path = Theme.RoundRect(track, h / 2))
        using (var fill = new SolidBrush(_checked ? Theme.Accent : Color.FromArgb(_hover ? 190 : 203, 209, 218)))
        {
            g.FillPath(fill, path);
        }

        var d = h - 4 * k;
        var x = _checked ? track.Right - d - 2 * k : track.X + 2 * k;
        using (var knob = new SolidBrush(Color.White))
        {
            g.FillEllipse(knob, x, y + 2 * k, d, d);
        }

        TextRenderer.DrawText(
            g, Text, Font, new Point((int)(w + 8 * k), (int)((Height - Font.GetHeight(g)) / 2f)),
            _checked ? Theme.Text : Theme.Muted,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}
