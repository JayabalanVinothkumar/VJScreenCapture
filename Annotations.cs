using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VJScreenCapture;

public enum Tool
{
    Select, Crop, Rectangle, Ellipse, Line, Arrow, Pen, Highlight, Text, Step, Blur, Pixelate
}

/// One editable object on top of the base image. All coordinates are in image pixels.
public sealed class Annotation
{
    public Tool Kind;
    public PointF P1, P2;
    public Color Color = Color.Red;
    public float Width = 3;
    public bool Filled;
    public string Text = "";
    public float FontSize = 24;
    public int Number;
    public List<PointF> Points = new();

    public Annotation Clone()
    {
        var c = (Annotation)MemberwiseClone();
        c.Points = new List<PointF>(Points);
        return c;
    }

    public RectangleF Bounds()
    {
        if (Kind is Tool.Pen or Tool.Highlight)
        {
            if (Points.Count == 0) return RectangleF.Empty;
            return RectangleF.FromLTRB(Points.Min(p => p.X), Points.Min(p => p.Y),
                                       Points.Max(p => p.X), Points.Max(p => p.Y));
        }
        if (Kind == Tool.Step) return new RectangleF(P1.X - 16, P1.Y - 16, 32, 32);
        return RectangleF.FromLTRB(Math.Min(P1.X, P2.X), Math.Min(P1.Y, P2.Y),
                                   Math.Max(P1.X, P2.X), Math.Max(P1.Y, P2.Y));
    }

    /// Applies a coordinate mapping (move, crop offset, rotate, flip, resize, border).
    public void Transform(Func<PointF, PointF> f)
    {
        P1 = f(P1);
        P2 = f(P2);
        for (int i = 0; i < Points.Count; i++) Points[i] = f(Points[i]);
    }

    public void Draw(Graphics g, Bitmap src)
    {
        using var pen = new Pen(Color, Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var r = Bounds();

        switch (Kind)
        {
            case Tool.Rectangle:
                {
                    if (Filled) { using var fb = new SolidBrush(Color); g.FillRectangle(fb, r); }
                    g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    break;
                }
            case Tool.Ellipse:
                {
                    if (Filled) { using var fb = new SolidBrush(Color); g.FillEllipse(fb, r); }
                    g.DrawEllipse(pen, r);
                    break;
                }
            case Tool.Line:
                g.DrawLine(pen, P1, P2);
                break;
            case Tool.Arrow:
                pen.CustomEndCap = new AdjustableArrowCap(Width * 2, Width * 2.5f);
                g.DrawLine(pen, P1, P2);
                break;
            case Tool.Pen:
                if (Points.Count > 1) g.DrawLines(pen, Points.ToArray());
                break;
            case Tool.Highlight:
                {
                    using var hp = new Pen(Color.FromArgb(100, Color), Width * 6) { StartCap = LineCap.Flat, EndCap = LineCap.Flat, LineJoin = LineJoin.Round };
                    if (Points.Count > 1) g.DrawLines(hp, Points.ToArray());
                    break;
                }
            case Tool.Text:
                {
                    using var f = new Font("Segoe UI", FontSize, FontStyle.Bold, GraphicsUnit.Point);
                    if (Filled)
                    {
                        var sz = g.MeasureString(Text, f);
                        using var bg = new SolidBrush(Color);
                        g.FillRectangle(bg, P1.X, P1.Y, sz.Width, sz.Height);
                    }
                    using var tb = new SolidBrush(Filled ? System.Drawing.Color.White : Color);
                    g.DrawString(Text, f, tb, P1);
                    break;
                }
            case Tool.Step:
                {
                    var c = new RectangleF(P1.X - 16, P1.Y - 16, 32, 32);
                    using var fb = new SolidBrush(Color);
                    g.FillEllipse(fb, c);
                    using var f = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Point);
                    using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(Number.ToString(), f, Brushes.White, c, sf);
                    break;
                }
            case Tool.Blur:
                Mosaic(g, src, r, 10, true);
                break;
            case Tool.Pixelate:
                Mosaic(g, src, r, 12, false);
                break;
        }
    }

    /// Shrinks the area and stretches it back: pixelate (nearest) or blur (bilinear).
    private static void Mosaic(Graphics g, Bitmap src, RectangleF area, int factor, bool smooth)
    {
        var r = Rectangle.Intersect(Rectangle.Round(area), new Rectangle(0, 0, src.Width, src.Height));
        if (r.Width < 2 || r.Height < 2) return;

        using var part = src.Clone(r, PixelFormat.Format32bppArgb);
        int w = Math.Max(1, r.Width / factor), h = Math.Max(1, r.Height / factor);
        using var small = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var sg = Graphics.FromImage(small))
        {
            sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            sg.DrawImage(part, 0, 0, w, h);
        }
        var prev = g.InterpolationMode;
        g.InterpolationMode = smooth ? InterpolationMode.Bilinear : InterpolationMode.NearestNeighbor;
        g.DrawImage(small, r);
        g.InterpolationMode = prev;
    }
}

public static class Renderer
{
    /// Flattens the base image and all annotations into a new bitmap.
    public static Bitmap Render(Bitmap baseImg, IEnumerable<Annotation> items)
    {
        var bmp = new Bitmap(baseImg.Width, baseImg.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawImage(baseImg, 0, 0, baseImg.Width, baseImg.Height);
        foreach (var a in items) a.Draw(g, baseImg);
        return bmp;
    }
}
