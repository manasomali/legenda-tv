using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace LegendaTV
{
    // The app mark: a play button over two subtitle lines. tools\MakeIcon.cs draws the .exe icon with it
    // and the window header draws it directly, so both always match.
    static class Logo
    {
        static readonly Color Top = Color.FromArgb(0x7C, 0x6C, 0xF8);
        static readonly Color Bottom = Color.FromArgb(0x43, 0x38, 0xCA);
        static readonly Color SecondLine = Color.FromArgb(200, Color.White);

        public static void Draw(Graphics g, RectangleF bounds)
        {
            float s = Math.Min(bounds.Width, bounds.Height);
            float x = bounds.X, y = bounds.Y;
            using (GraphicsPath back = Shapes.Rounded(new RectangleF(x, y, s, s), s * 0.22f))
            using (var gradient = new LinearGradientBrush(new PointF(x, y - 1), new PointF(x + s, y + s + 1), Top, Bottom))
                g.FillPath(gradient, back);

            PointF[] play =
            {
                new PointF(x + s * 0.40f, y + s * 0.20f),
                new PointF(x + s * 0.40f, y + s * 0.52f),
                new PointF(x + s * 0.67f, y + s * 0.36f),
            };
            using (var white = new SolidBrush(Color.White))
                g.FillPolygon(white, play);

            // Thicker lines at icon sizes, where 9% of the height is less than two pixels.
            float line = Math.Max(s * 0.09f, Math.Min(2, s * 0.125f));
            Shapes.Fill(g, Color.White, new RectangleF(x + s * 0.20f, y + s * 0.64f, s * 0.60f, line), line / 2);
            Shapes.Fill(g, SecondLine, new RectangleF(x + s * 0.31f, y + s * 0.64f + line * 1.6f, s * 0.38f, line), line / 2);
        }
    }
}
