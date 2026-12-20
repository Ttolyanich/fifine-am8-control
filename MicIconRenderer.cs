using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FifineAm8Control;

public static class MicIconRenderer
{
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>
    /// Draws a full-bleed Windows 11 microphone icon with a solid vivid green (Live)
    /// or red + diagonal slash (Muted) indicator so status is unmistakable at 16x16.
    /// </summary>
    public static void DrawWindowsMic(Graphics g, RectangleF bounds, bool? muted)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float s = Math.Min(bounds.Width, bounds.Height);
        float ox = bounds.X + (bounds.Width - s) / 2f;
        float oy = bounds.Y + (bounds.Height - s) / 2f;

        Color capsuleFill = muted switch
        {
            false => Color.FromArgb(34, 211, 102),   // vivid solid green
            true => Color.FromArgb(239, 68, 68),     // vivid solid red
            null => Color.FromArgb(130, 138, 160)    // offline gray
        };
        Color baseStroke = Color.FromArgb(232, 240, 250);

        float stroke = Math.Max(2.2f, s * 0.095f);
        float halfStroke = stroke / 2f;

        float capW = s * 0.36f;
        float capH = s * 0.56f;
        float capX = ox + (s - capW) / 2f;
        float capY = oy + s * 0.03f;

        // Solid vivid upper capsule
        using var capPath = CreateCapsulePath(new RectangleF(capX, capY, capW, capH));
        using (var fillBrush = new SolidBrush(capsuleFill))
        {
            g.FillPath(fillBrush, capPath);
        }

        // Crisp U-cradle + stem
        using var framePen = new Pen(baseStroke, stroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        float cradleW = s * 0.66f;
        float cradleH = s * 0.46f;
        float cradleX = ox + (s - cradleW) / 2f;
        float cradleY = oy + s * 0.30f;
        g.DrawArc(framePen, cradleX, cradleY, cradleW, cradleH, 0, 180);

        float cx = ox + s / 2f;
        float stemTop = cradleY + cradleH;
        float stemBot = oy + s - halfStroke - s * 0.01f;
        g.DrawLine(framePen, cx, stemTop, cx, stemBot);

        // Diagonal mute slash when muted (unmistakable at 16x16)
        if (muted == true)
        {
            float pad = s * 0.14f;
            using var shadowPen = new Pen(Color.FromArgb(220, 18, 20, 32), stroke * 1.65f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawLine(shadowPen, ox + pad, oy + pad, ox + s - pad, oy + s - pad);

            using var slashPen = new Pen(Color.FromArgb(255, 92, 92), stroke * 1.05f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawLine(slashPen, ox + pad, oy + pad, ox + s - pad, oy + s - pad);
        }
    }

    public static Icon CreateTrayIcon(bool? muted, int size = 32)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            DrawWindowsMic(g, new RectangleF(0, 0, size, size), muted);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateCapsulePath(RectangleF r)
    {
        var path = new GraphicsPath();
        float d = Math.Min(r.Width, r.Height);
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 180);
        path.AddArc(r.X, r.Bottom - d, d, d, 0, 180);
        path.CloseFigure();
        return path;
    }
}
