using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace VJScreenCapture;

/// Snagit-style image editor: shapes, arrows, pen/highlighter, text, step callouts,
/// blur/pixelate, crop, rotate/flip, resize, border, zoom, undo/redo, copy/save.
public sealed class EditorForm : Form
{
    private sealed class CanvasPanel : Panel
    {
        public CanvasPanel() { DoubleBuffered = true; }
    }

    private Bitmap _base;
    private List<Annotation> _items = new();
    private Annotation? _draft;
    private Annotation? _selected;
    private (Bitmap, List<Annotation>)? _pending;
    private Tool _tool = Tool.Rectangle;
    private Color _color = Color.Red;
    private float _width = 3;
    private float _fontSize = 24;
    private bool _filled;
    private float _zoom = 1f;
    private bool _dirty;
    private bool _dragMoved;
    private bool _cropping;
    private PointF _lastPt;
    private RectangleF? _crop;
    private TextBox? _textBox;
    private PointF _textPt;
    private readonly Stack<(Bitmap, List<Annotation>)> _undo = new();
    private readonly Stack<(Bitmap, List<Annotation>)> _redo = new();

    private readonly CanvasPanel _canvas = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(60, 60, 64) };
    private readonly MenuStrip _menu = new();
    private readonly ToolStrip _tools = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _statusText = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripComboBox _zoomBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ToolStripComboBox _widthBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ToolStripButton _fillBtn = new("Fill") { CheckOnClick = true };
    private readonly Dictionary<Tool, ToolStripButton> _toolBtns = new();

    public EditorForm(Bitmap image, string? file)
    {
        _base = image;
        Text = "VJ Screen Capture - " + (file != null ? Path.GetFileName(file) : "Untitled");
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1200, 800);
        KeyPreview = true;

        BuildUi();
        KeyDown += OnKeyDown;
        Shown += (s, e) => FitZoom();
        // Edits are never lost: anything changed since the last save is stored on close.
        FormClosing += (s, e) => { if (_dirty) Export(NewEditPath()); };
    }

    // ---------- UI ----------

    private void BuildUi()
    {
        var file = new ToolStripMenuItem("File");
        file.DropDownItems.Add(Item("Save\tCtrl+S", Save));
        file.DropDownItems.Add(Item("Save As...\tCtrl+Shift+S", SaveAs));
        file.DropDownItems.Add(Item("Copy to Clipboard\tCtrl+C", CopyEdited));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(Item("Close", Close));

        var edit = new ToolStripMenuItem("Edit");
        edit.DropDownItems.Add(Item("Undo\tCtrl+Z", Undo));
        edit.DropDownItems.Add(Item("Redo\tCtrl+Y", Redo));
        edit.DropDownItems.Add(Item("Delete Selected\tDel", DeleteSelected));
        edit.DropDownItems.Add(Item("Paste as New Capture\tCtrl+V", PasteAsNew));

        var image = new ToolStripMenuItem("Image");
        image.DropDownItems.Add(Item("Apply Crop\tEnter", ApplyCrop));
        image.DropDownItems.Add(Item("Rotate Left", () => Rotate(false)));
        image.DropDownItems.Add(Item("Rotate Right", () => Rotate(true)));
        image.DropDownItems.Add(Item("Flip Horizontal", () => Flip(true)));
        image.DropDownItems.Add(Item("Flip Vertical", () => Flip(false)));
        image.DropDownItems.Add(Item("Resize (%)...", ResizeImage));
        image.DropDownItems.Add(Item("Add Border...", AddBorder));

        _menu.Items.AddRange(new ToolStripItem[] { file, edit, image });
        MainMenuStrip = _menu;

        foreach (var t in Enum.GetValues<Tool>())
        {
            var tool = t;
            var btn = new ToolStripButton(t.ToString()) { CheckOnClick = true };
            btn.Click += (s, e) => SetTool(tool);
            _toolBtns[t] = btn;
            _tools.Items.Add(btn);
        }
        _tools.Items.Add(new ToolStripSeparator());
        _tools.Items.Add(new ToolStripButton("Color", null, (s, e) => PickColor()));

        _widthBox.Items.AddRange(new object[] { 1f, 2f, 3f, 5f, 8f, 12f });
        _widthBox.SelectedItem = 3f;
        _widthBox.SelectedIndexChanged += (s, e) => { if (_widthBox.SelectedItem is float w) _width = w; };
        _tools.Items.Add(_widthBox);

        _fillBtn.Click += (s, e) => _filled = _fillBtn.Checked;
        _tools.Items.Add(_fillBtn);
        _tools.Items.Add(new ToolStripSeparator());
        _tools.Items.Add(new ToolStripButton("Undo", null, (s, e) => Undo()));
        _tools.Items.Add(new ToolStripButton("Redo", null, (s, e) => Redo()));
        _tools.Items.Add(new ToolStripSeparator());

        _zoomBox.Items.AddRange(new object[] { "Fit", "25%", "50%", "75%", "100%", "150%", "200%", "300%" });
        _zoomBox.SelectedIndexChanged += (s, e) => ApplyZoomText(_zoomBox.SelectedItem as string);
        _tools.Items.Add(_zoomBox);
        _tools.Items.Add(new ToolStripButton("Copy", null, (s, e) => CopyEdited()));
        _tools.Items.Add(new ToolStripButton("Save", null, (s, e) => Save()));

        _status.Items.Add(_statusText);

        // Fill control first, then edges (same order the WinForms designer uses).
        Controls.Add(_status);
        Controls.Add(_canvas);
        Controls.Add(_tools);
        Controls.Add(_menu);

        _canvas.Paint += CanvasPaint;
        _canvas.MouseDown += CanvasDown;
        _canvas.MouseMove += CanvasMove;
        _canvas.MouseUp += CanvasUp;

        _zoomBox.SelectedIndex = 0;
        SetTool(Tool.Rectangle);
        _statusText.Text = "Ready. Drag on the image to draw. Ctrl+S saves a copy to the Captures folder.";
    }

    private static ToolStripMenuItem Item(string text, Action action) =>
        new(text, null, (s, e) => action());

    private void SetTool(Tool t)
    {
        CommitText();
        _tool = t;
        foreach (var (k, b) in _toolBtns) b.Checked = k == t;
        if (t != Tool.Select) _selected = null;
        if (t != Tool.Crop) _crop = null;
        _canvas.Cursor = t == Tool.Text ? Cursors.IBeam : t == Tool.Select ? Cursors.Default : Cursors.Cross;
        _canvas.Invalidate();
    }

    private void PickColor()
    {
        using var dlg = new ColorDialog { Color = _color, FullOpen = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _color = dlg.Color;
        if (_selected != null)
        {
            PushUndo();
            _selected.Color = _color;
            _dirty = true;
            _canvas.Invalidate();
        }
    }

    // ---------- Coordinates & zoom ----------

    private Point Origin()
    {
        var ap = _canvas.AutoScrollPosition;
        int ox = Math.Max(0, (_canvas.ClientSize.Width - (int)(_base.Width * _zoom)) / 2);
        int oy = Math.Max(0, (_canvas.ClientSize.Height - (int)(_base.Height * _zoom)) / 2);
        return new Point(ap.X + ox, ap.Y + oy);
    }

    private PointF ToImage(Point p)
    {
        var o = Origin();
        return new PointF((p.X - o.X) / _zoom, (p.Y - o.Y) / _zoom);
    }

    private Point ToClient(PointF p)
    {
        var o = Origin();
        return new Point((int)(p.X * _zoom) + o.X, (int)(p.Y * _zoom) + o.Y);
    }

    private void FitZoom()
    {
        int cw = Math.Max(50, _canvas.ClientSize.Width - 40);
        int ch = Math.Max(50, _canvas.ClientSize.Height - 40);
        float z = Math.Min((float)cw / _base.Width, (float)ch / _base.Height);
        SetZoom(Math.Clamp(z, 0.05f, 1f));
    }

    private void ApplyZoomText(string? t)
    {
        if (t == null) return;
        if (t == "Fit") { FitZoom(); return; }
        if (float.TryParse(t.TrimEnd('%'), out var pct)) SetZoom(pct / 100f);
    }

    private void ZoomBy(float factor) => SetZoom(Math.Clamp(_zoom * factor, 0.1f, 4f));

    private void SetZoom(float z)
    {
        _zoom = z;
        _canvas.AutoScrollMinSize = new Size((int)(_base.Width * z) + 20, (int)(_base.Height * z) + 20);
        _canvas.Invalidate();
    }

    private void RefreshSize() => SetZoom(_zoom);

    // ---------- Painting ----------

    private void CanvasPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_canvas.BackColor);
        var o = Origin();
        g.TranslateTransform(o.X, o.Y);
        g.ScaleTransform(_zoom, _zoom);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        g.DrawImage(_base, 0, 0, _base.Width, _base.Height);
        foreach (var a in _items) a.Draw(g, _base);
        _draft?.Draw(g, _base);

        if (_crop is { } c)
        {
            using var shade = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
            g.FillRectangle(shade, 0, 0, _base.Width, _base.Height);
            g.DrawImage(_base, c, c, GraphicsUnit.Pixel);
            using var cp = new Pen(Color.White, 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(cp, c.X, c.Y, c.Width, c.Height);
        }
        if (_selected != null)
        {
            var b = _selected.Bounds();
            b.Inflate(4, 4);
            using var sp = new Pen(Color.DodgerBlue, 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(sp, b.X, b.Y, b.Width, b.Height);
        }
    }

    // ---------- Mouse ----------

    private void CanvasDown(object? sender, MouseEventArgs e)
    {
        CommitText();
        if (e.Button != MouseButtons.Left) return;
        var p = ToImage(e.Location);
        _lastPt = p;
        _dragMoved = false;

        switch (_tool)
        {
            case Tool.Select:
                _selected = HitTest(p);
                _pending = _selected != null ? Snap() : null;
                break;
            case Tool.Crop:
                _cropping = true;
                _crop = new RectangleF(p.X, p.Y, 0, 0);
                break;
            case Tool.Text:
                StartText(p);
                break;
            case Tool.Step:
                PushUndo();
                _items.Add(new Annotation
                {
                    Kind = Tool.Step,
                    P1 = p,
                    Color = _color,
                    Number = _items.Count(a => a.Kind == Tool.Step) + 1
                });
                _dirty = true;
                break;
            default:
                _draft = new Annotation { Kind = _tool, P1 = p, P2 = p, Color = _color, Width = _width, Filled = _filled };
                if (_tool is Tool.Pen or Tool.Highlight) _draft.Points.Add(p);
                break;
        }
        _canvas.Invalidate();
    }

    private void CanvasMove(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var p = ToImage(e.Location);

        if (_draft != null)
        {
            if (_draft.Kind is Tool.Pen or Tool.Highlight) _draft.Points.Add(p);
            else _draft.P2 = p;
        }
        else if (_selected != null && _tool == Tool.Select)
        {
            float dx = p.X - _lastPt.X, dy = p.Y - _lastPt.Y;
            _selected.Transform(q => new PointF(q.X + dx, q.Y + dy));
            _lastPt = p;
            _dragMoved = true;
        }
        else if (_cropping)
        {
            _crop = RectangleF.FromLTRB(Math.Min(_lastPt.X, p.X), Math.Min(_lastPt.Y, p.Y),
                                        Math.Max(_lastPt.X, p.X), Math.Max(_lastPt.Y, p.Y));
        }
        _canvas.Invalidate();
    }

    private void CanvasUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (_draft != null)
        {
            var d = _draft;
            _draft = null;
            bool keep = d.Kind is Tool.Pen or Tool.Highlight
                ? d.Points.Count > 1
                : Math.Abs(d.P2.X - d.P1.X) > 2 || Math.Abs(d.P2.Y - d.P1.Y) > 2;
            if (keep)
            {
                PushUndo();
                _items.Add(d);
                _dirty = true;
            }
        }
        else if (_selected != null && _dragMoved && _pending is { } before)
        {
            _undo.Push(before);
            _redo.Clear();
            _dirty = true;
        }

        _cropping = false;
        if (_crop is { } c && (c.Width < 2 || c.Height < 2)) _crop = null;
        _pending = null;
        _canvas.Invalidate();
    }

    private Annotation? HitTest(PointF p)
    {
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            var b = _items[i].Bounds();
            b.Inflate(6, 6);
            if (b.Contains(p)) return _items[i];
        }
        return null;
    }

    // ---------- Text ----------

    private void StartText(PointF p)
    {
        _textPt = p;
        _textBox = new TextBox
        {
            Multiline = true,
            BorderStyle = BorderStyle.FixedSingle,
            ForeColor = _color,
            BackColor = Color.White,
            Font = new Font("Segoe UI", Math.Max(6f, _fontSize * _zoom), FontStyle.Bold),
            Location = ToClient(p),
            Size = new Size(260, (int)(_fontSize * _zoom * 2.2f))
        };
        _textBox.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Escape) { CancelText(); e.Handled = e.SuppressKeyPress = true; }
        };
        _textBox.LostFocus += (s, e) => CommitText();
        _canvas.Controls.Add(_textBox);
        _textBox.Focus();
    }

    private void CommitText()
    {
        var tb = _textBox;
        if (tb == null) return;
        _textBox = null;
        var text = tb.Text;
        _canvas.Controls.Remove(tb);
        tb.Dispose();
        if (string.IsNullOrWhiteSpace(text)) return;

        using var f = new Font("Segoe UI", _fontSize, FontStyle.Bold, GraphicsUnit.Point);
        var sz = TextRenderer.MeasureText(text, f);
        PushUndo();
        _items.Add(new Annotation
        {
            Kind = Tool.Text,
            P1 = _textPt,
            P2 = new PointF(_textPt.X + sz.Width, _textPt.Y + sz.Height),
            Color = _color,
            Text = text,
            FontSize = _fontSize,
            Filled = _filled
        });
        _dirty = true;
        _canvas.Invalidate();
    }

    private void CancelText()
    {
        var tb = _textBox;
        _textBox = null;
        if (tb == null) return;
        _canvas.Controls.Remove(tb);
        tb.Dispose();
        _canvas.Focus();
    }

    // ---------- Undo / redo ----------

    private (Bitmap, List<Annotation>) Snap() => (_base, _items.Select(a => a.Clone()).ToList());

    private void PushUndo()
    {
        _undo.Push(Snap());
        _redo.Clear();
    }

    private void Undo()
    {
        CommitText();
        if (_undo.Count == 0) return;
        _redo.Push(Snap());
        Restore(_undo.Pop());
    }

    private void Redo()
    {
        CommitText();
        if (_redo.Count == 0) return;
        _undo.Push(Snap());
        Restore(_redo.Pop());
    }

    private void Restore((Bitmap, List<Annotation>) st)
    {
        _base = st.Item1;
        _items = st.Item2;
        _selected = null;
        _dirty = true;
        RefreshSize();
        _canvas.Invalidate();
    }

    // ---------- Image operations ----------

    private void ApplyCrop()
    {
        if (_crop is not { } c) return;
        var r = Rectangle.Round(c);
        r.Intersect(new Rectangle(0, 0, _base.Width, _base.Height));
        if (r.Width < 2 || r.Height < 2) return;
        PushUndo();
        _base = _base.Clone(r, PixelFormat.Format32bppArgb);
        foreach (var a in _items) a.Transform(p => new PointF(p.X - r.X, p.Y - r.Y));
        _crop = null;
        _dirty = true;
        RefreshSize();
    }

    private void Rotate(bool clockwise)
    {
        PushUndo();
        int w = _base.Width, h = _base.Height;
        var nb = (Bitmap)_base.Clone();
        nb.RotateFlip(clockwise ? RotateFlipType.Rotate90FlipNone : RotateFlipType.Rotate270FlipNone);
        foreach (var a in _items)
            a.Transform(p => clockwise ? new PointF(h - p.Y, p.X) : new PointF(p.Y, w - p.X));
        _base = nb;
        _dirty = true;
        RefreshSize();
    }

    private void Flip(bool horizontal)
    {
        PushUndo();
        int w = _base.Width, h = _base.Height;
        var nb = (Bitmap)_base.Clone();
        nb.RotateFlip(horizontal ? RotateFlipType.RotateNoneFlipX : RotateFlipType.RotateNoneFlipY);
        foreach (var a in _items)
            a.Transform(p => horizontal ? new PointF(w - p.X, p.Y) : new PointF(p.X, h - p.Y));
        _base = nb;
        _dirty = true;
        RefreshSize();
    }

    private void ResizeImage()
    {
        var input = Prompt("Resize", "Scale in percent (e.g. 50 or 200):", "100");
        if (!float.TryParse(input, out var pct) || pct <= 0 || pct > 1000) return;
        float f = pct / 100f;
        int w = Math.Max(1, (int)(_base.Width * f)), h = Math.Max(1, (int)(_base.Height * f));
        PushUndo();
        var nb = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(nb))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_base, 0, 0, w, h);
        }
        foreach (var a in _items) a.Transform(p => new PointF(p.X * f, p.Y * f));
        _base = nb;
        _dirty = true;
        RefreshSize();
    }

    private void AddBorder()
    {
        var input = Prompt("Border", "Border width in pixels:", "10");
        if (!int.TryParse(input, out var b) || b <= 0 || b > 500) return;
        PushUndo();
        var nb = new Bitmap(_base.Width + 2 * b, _base.Height + 2 * b, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(nb))
        {
            g.Clear(Color.White);
            g.DrawImage(_base, b, b, _base.Width, _base.Height);
        }
        foreach (var a in _items) a.Transform(p => new PointF(p.X + b, p.Y + b));
        _base = nb;
        _dirty = true;
        RefreshSize();
    }

    private string? Prompt(string title, string label, string value)
    {
        using var f = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(300, 110)
        };
        var lbl = new Label { Text = label, Left = 12, Top = 12, Width = 276 };
        var tb = new TextBox { Text = value, Left = 12, Top = 36, Width = 276 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 130, Top = 70, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 213, Top = 70, Width = 75 };
        f.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        return f.ShowDialog(this) == DialogResult.OK ? tb.Text : null;
    }

    private void DeleteSelected()
    {
        if (_selected == null) return;
        PushUndo();
        _items.Remove(_selected);
        _selected = null;
        _dirty = true;
        _canvas.Invalidate();
    }

    // ---------- Clipboard & files ----------

    private void CopyEdited()
    {
        CommitText();
        App.CopyToClipboard(Renderer.Render(_base, _items));
        _statusText.Text = "Copied to clipboard";
    }

    private void PasteAsNew()
    {
        if (!Clipboard.ContainsImage()) return;
        var img = Clipboard.GetImage();
        if (img == null) return;
        App.Deliver(new Bitmap(img));
    }

    private void Save() => Export(NewEditPath());

    private void SaveAs()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "PNG image|*.png|JPEG image|*.jpg|Bitmap|*.bmp",
            InitialDirectory = App.CaptureFolder,
            FileName = "Edited.png"
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) Export(dlg.FileName);
    }

    private static string NewEditPath()
    {
        Directory.CreateDirectory(App.CaptureFolder);
        return Path.Combine(App.CaptureFolder, $"Edit_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
    }

    private void Export(string path)
    {
        CommitText();
        using var img = Renderer.Render(_base, _items);
        var fmt = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => ImageFormat.Jpeg,
            ".bmp" => ImageFormat.Bmp,
            _ => ImageFormat.Png
        };
        img.Save(path, fmt);
        _dirty = false;
        _statusText.Text = "Saved: " + path;
    }

    // ---------- Keyboard ----------

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_textBox != null && ActiveControl == _textBox) return; // let the text box handle typing

        if (e.Control)
        {
            switch (e.KeyCode)
            {
                case Keys.Z: Undo(); break;
                case Keys.Y: Redo(); break;
                case Keys.S: if (e.Shift) SaveAs(); else Save(); break;
                case Keys.C: CopyEdited(); break;
                case Keys.V: PasteAsNew(); break;
                case Keys.Oemplus:
                case Keys.Add: ZoomBy(1.25f); break;
                case Keys.OemMinus:
                case Keys.Subtract: ZoomBy(0.8f); break;
                default: return;
            }
        }
        else
        {
            switch (e.KeyCode)
            {
                case Keys.Delete: DeleteSelected(); break;
                case Keys.Enter: if (_crop != null) ApplyCrop(); break;
                case Keys.Escape: _crop = null; _selected = null; _canvas.Invalidate(); break;
                default: return;
            }
        }
        e.Handled = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _base.Dispose();
            foreach (var (b, _) in _undo) b.Dispose();
            foreach (var (b, _) in _redo) b.Dispose();
        }
        base.Dispose(disposing);
    }
}
