using System.Drawing.Drawing2D;

namespace RizToolbox.Player;

internal static class Design
{
    internal static readonly Color Ink = Color.FromArgb(20, 46, 71);
    internal static readonly Color Muted = Color.FromArgb(77, 101, 121);
    internal static readonly Color Paper = Color.FromArgb(244, 248, 252);
    internal static readonly Color Line = Color.FromArgb(223, 233, 241);
    internal static readonly Color Blue = Color.FromArgb(0, 103, 199);
    internal static readonly Color Sky = Color.FromArgb(218, 241, 255);
    internal static readonly Color Mint = Color.FromArgb(97, 231, 213);

    internal static Font Type(float size, bool bold = false) =>
        new("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);

    internal static void TextLine(Graphics g, string text, Font font, Color color, Rectangle rect, bool right = false)
        => TextRenderer.DrawText(g, text, font, rect, color, TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis | (right ? TextFormatFlags.Right : TextFormatFlags.Left));
}

internal sealed class Banner : Control
{
    private readonly string _edition;
    private readonly string _version;
    internal bool DetailsFit { get; private set; }

    internal Banner(string edition, string version)
    {
        _edition = edition;
        _version = version;
        BackColor = Design.Ink;
        AccessibleName = $"RizToolbox Player {edition} {version}";
        DoubleBuffered = ResizeRedraw = true;
        TabStop = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int D(int value) => LogicalToDeviceUnits(value);
        using var disc = new Pen(Design.Mint, D(3));
        using var edge = new Pen(Color.FromArgb(86, 201, 233), D(2));
        var h = Height / 2;
        g.DrawEllipse(disc, D(28), h - D(20), D(40), D(40));
        g.DrawArc(edge, D(35), h - D(13), D(26), D(26), 188, 104);
        g.DrawArc(edge, D(35), h - D(13), D(26), D(26), 8, 104);
        g.FillEllipse(Brushes.White, D(44), h - D(4), D(8), D(8));
        using var title = new Font("Segoe UI", 19, FontStyle.Bold);
        using var label = new Font("Segoe UI", 10, FontStyle.Bold);
        using var edition = Design.Type(11, bold: true);
        using var version = Design.Type(9);
        Design.TextLine(g, "RizToolbox", title, Color.White, new(D(82),0,D(163),Height));
        Design.TextLine(g, "PLAYER", label, Design.Mint, new(D(235),D(3),D(83),Height));
        // Keep the play/browse distinction visible even at the minimum window width.
        var width = Math.Max(0, Width - D(340));
        var top = new Rectangle(D(312), h - D(24), width, D(24));
        var bottom = new Rectangle(D(312), h, width, D(22));
        bool Fits(string text, Font font, Rectangle area)
        {
            var size = TextRenderer.MeasureText(g, text, font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            return size.Width <= area.Width && size.Height <= area.Height;
        }
        DetailsFit = Fits(_edition, edition, top) && Fits(_version, version, bottom);
        Design.TextLine(g, _edition, edition, Design.Mint, top, right: true);
        Design.TextLine(g, _version, version, Design.Sky, bottom, right: true);
    }
}

internal sealed class ModOption : CheckBox
{
    private readonly string _description;
    private bool _hot;
    internal ModOption(string title, string description)
    {
        Text = title;
        _description = description;
        AccessibleName = title;
        AccessibleDescription = description;
        AccessibleRole = AccessibleRole.CheckButton;
        Font = Design.Type(10, true);
        BackColor = Color.White;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AutoSize = false;
        TabStop = true;
    }
    protected override void OnMouseEnter(EventArgs e) { _hot = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int D(int unit) => LogicalToDeviceUnits(unit);
        g.Clear(_hot && Enabled ? Color.FromArgb(240, 248, 255) : Color.White);
        using var rule = new Pen(Design.Line);
        g.DrawLine(rule, D(14), Height-1, Width-D(14), Height-1);
        var x = D(18);
        var y = Height/2-D(8);
        using var frame = new Pen(Color.FromArgb(135,159,179), D(1));
        using var blue = new SolidBrush(Enabled ? Design.Blue : Design.Muted);
        using var check = new Pen(Color.White, D(2)) { StartCap=LineCap.Round, EndCap=LineCap.Round };
        if (Checked)
        {
            g.FillRectangle(blue, x,y,D(17),D(17));
            g.DrawLines(check, new Point[] {new(x+D(4),y+D(8)),new(x+D(7),y+D(12)),new(x+D(14),y+D(5))});
        }
        else g.DrawRectangle(frame, x,y,D(16),D(16));
        using var description = Design.Type(9);
        Design.TextLine(g,Text,Font,Enabled ? Design.Ink : Design.Muted, new(D(50),0,D(118),Height));
        Design.TextLine(g,_description,description,Design.Muted,new(D(174),0,Width-D(192),Height));
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-D(4),-D(4)));
    }
}
