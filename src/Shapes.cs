using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace LegendaTV
{
    // Rounded rectangles for the custom-drawn controls and the logo.
    static class Shapes
    {
        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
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

        public static void Fill(Graphics g, Color color, RectangleF r, float radius)
        {
            using (GraphicsPath path = Rounded(r, radius))
            using (var brush = new SolidBrush(color))
                g.FillPath(brush, path);
        }

        // Strokes inside r, so the line is never clipped by the control's edge.
        public static void Stroke(Graphics g, Color color, float width, RectangleF r, float radius, float[] dashes = null)
        {
            var inner = new RectangleF(r.X + width / 2, r.Y + width / 2, r.Width - width, r.Height - width);
            using (GraphicsPath path = Rounded(inner, Math.Max(0, radius - width / 2)))
            using (var pen = new Pen(color, width))
            {
                if (dashes != null) pen.DashPattern = dashes;
                g.DrawPath(pen, path);
            }
        }
    }
}
