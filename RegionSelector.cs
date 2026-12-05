using System.Drawing;
using System.Windows.Forms;

namespace VJScreenCapture;

/// Full-screen dimmed overlay. Drag to select a region; Esc cancels.
public sealed class RegionSelector : Form
{
    private readonly Bitmap _shot;
    private Point _start;
    private Rectangle _sel;
    private bool _dragging;

    public Rectangle Selection => _sel;

    public RegionSelector(Bitmap shot, Rectangle screen)
    {
        _shot = shot;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = screen;
        TopMost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
        KeyPreview = true;

        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        MouseDown += (s, e) =>
        {
            if (e.Button == MouseButtons.Left) { _start = e.Location; _dragging = true; }
        };
        MouseMove += (s, e) =>
        {
            if (!_dragging) return;
            _sel = Rectangle.FromLTRB(Math.Min(_start.X, e.X), Math.Min(_start.Y, e.Y),
                                      Math.Max(_start.X, e.X), Math.Max(_start.Y, e.Y));
            Invalidate();
        };
        MouseUp += (s, e) =>
        {
            if (!_dragging || e.Button != MouseButtons.Left) return;
            _dragging = false;
            if (_sel.Width > 2 && _sel.Height > 2) DialogResult = DialogResult.OK;
        };
        Paint += OnPaint;
    }

    private void OnPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImage(_shot, 0, 0, _shot.Width, _shot.Height);
        using var dim = new SolidBrush(Color.FromArgb(110, 0, 0, 0));
        g.FillRectangle(dim, ClientRectangle);

        if (_sel.Width > 0 && _sel.Height > 0)
        {
            g.DrawImage(_shot, _sel, _sel, GraphicsUnit.Pixel);
            using var pen = new Pen(Color.DeepSkyBlue, 2);
            g.DrawRectangle(pen, _sel);

            var label = $"{_sel.Width} x {_sel.Height}";
            using var font = new Font("Segoe UI", 9, FontStyle.Bold);
            var size = g.MeasureString(label, font);
            float x = _sel.Left, y = Math.Max(0, _sel.Top - 24);
            g.FillRectangle(Brushes.Black, x, y, size.Width + 10, size.Height + 4);
            g.DrawString(label, font, Brushes.White, x + 5, y + 2);
        }
    }
}
