using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FifineAm8Control;

public sealed class DarkTrayMenuRenderer : ToolStripProfessionalRenderer
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private static readonly Color BgColor = Color.FromArgb(19, 20, 38);         // #131426
    private static readonly Color HoverColor = Color.FromArgb(139, 61, 255);    // #8B3DFF
    private static readonly Color BorderColor = Color.FromArgb(88, 60, 150);
    private static readonly Color SepColor = Color.FromArgb(46, 49, 82);
    private static readonly Color TextColor = Color.FromArgb(242, 243, 250);
    private static readonly Color DisabledColor = Color.FromArgb(120, 125, 152);

    public DarkTrayMenuRenderer() : base(new DarkColorTable())
    {
        RoundedEdges = false;
    }

    public static void ApplyRoundedCorners(ContextMenuStrip menu)
    {
        menu.HandleCreated += (_, _) =>
        {
            int pref = DWMWCP_ROUND;
            try { DwmSetWindowAttribute(menu.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int)); } catch { }
        };
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(BgColor);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var p = new Pen(BorderColor, 1f);
        e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(6, 2, e.Item.Width - 12, e.Item.Height - 4);

        if (e.Item.Selected && e.Item.Enabled)
        {
            using var path = RoundedRect(rect, 6);
            using var b = new SolidBrush(HoverColor);
            g.FillPath(b, path);
        }
        else
        {
            using var b = new SolidBrush(BgColor);
            g.FillRectangle(b, new Rectangle(0, 0, e.Item.Width, e.Item.Height));
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var color = e.Item.Enabled ? TextColor : DisabledColor;
        var rect = new Rectangle(14, 0, Math.Max(10, e.Item.Width - 28), e.Item.Height);
        TextRenderer.DrawText(
            e.Graphics,
            e.Text,
            e.TextFont,
            rect,
            color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var p = new Pen(SepColor, 1f);
        e.Graphics.DrawLine(p, 12, y, e.Item.Width - 12, y);
    }

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => BgColor;
        public override Color ImageMarginGradientBegin => BgColor;
        public override Color ImageMarginGradientMiddle => BgColor;
        public override Color ImageMarginGradientEnd => BgColor;
        public override Color MenuBorder => BorderColor;
        public override Color MenuItemBorder => HoverColor;
        public override Color MenuItemSelected => HoverColor;
        public override Color SeparatorDark => SepColor;
        public override Color SeparatorLight => SepColor;
    }
}
