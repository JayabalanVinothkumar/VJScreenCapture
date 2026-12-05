using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VJScreenCapture;

public static class Program
{
    [STAThread]
    static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Directory.CreateDirectory(App.CaptureFolder);
        Application.Run(new TrayApp());
    }
}

/// Shared helpers: storage folder, delivery of a new capture, clipboard.
public static class App
{
    public static NotifyIcon? Tray;

    /// All captures and edits are stored here automatically (next to the EXE).
    public static string CaptureFolder => Path.Combine(AppContext.BaseDirectory, "Captures");

    /// Saves the capture, copies it to the clipboard and opens the editor. Takes ownership of bmp.
    public static void Deliver(Bitmap bmp)
    {
        Directory.CreateDirectory(CaptureFolder);
        var file = Path.Combine(CaptureFolder, $"Capture_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
        bmp.Save(file, ImageFormat.Png);
        CopyToClipboard(bmp);
        Tray?.ShowBalloonTip(1500, "VJ Screen Capture", "Saved and copied to clipboard", ToolTipIcon.Info);
        new EditorForm(bmp, file).Show();
    }

    public static void CopyToClipboard(Image img)
    {
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetImage(img); return; }
            catch (ExternalException) { Thread.Sleep(100); }
        }
    }
}

/// Tray icon + global PrtScn hotkey. PrtScn = region capture (default).
public sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray = new();
    private readonly HotkeyWindow _hotkey = new();
    private bool _busy;
    private readonly MainForm _main;

    public TrayApp()
    {
        App.Tray = _tray;
        _main = new MainForm(CaptureFromWindow, CaptureFullScreen, OpenFolder);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Show Window", null, (s, e) => ShowMain());
        menu.Items.Add("Capture Region\tPrtScn", null, (s, e) => CaptureRegion());
        menu.Items.Add("Capture Full Screen", null, (s, e) => CaptureFullScreen());
        menu.Items.Add("Open Captures Folder", null, (s, e) => OpenFolder());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (s, e) => ExitThread());

        _tray.Icon = SystemIcons.Application;
        _tray.Text = "VJ Screen Capture";
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (s, e) => ShowMain();
        _tray.Visible = true;

        _hotkey.OnHotkey = CaptureRegion;
        if (!_hotkey.Register(Keys.PrintScreen))
            _tray.ShowBalloonTip(4000, "VJ Screen Capture",
                "PrtScn is used by another app (e.g. Snipping Tool). Use the tray menu instead.",
                ToolTipIcon.Warning);

        _main.Show();
    }

    private void ShowMain()
    {
        _main.Show();
        _main.WindowState = FormWindowState.Normal;
        _main.Activate();
    }

    /// Called from the window's button: the window is hidden by CaptureRegion, then shown again.
    private void CaptureFromWindow() => CaptureRegion();

    private void CaptureRegion()
    {
        if (_busy) return;
        _busy = true;
        bool mainWasVisible = _main.Visible;
        try
        {
            // Hide our own window so it is not part of the screenshot.
            _main.Hide();
            Application.DoEvents();
            Thread.Sleep(200); // let menus close and the screen repaint
            var vs = SystemInformation.VirtualScreen;
            using var shot = Grab(vs);
            using var sel = new RegionSelector(shot, vs);
            if (sel.ShowDialog() == DialogResult.OK)
            {
                var r = sel.Selection;
                r.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
                if (r.Width > 2 && r.Height > 2)
                    App.Deliver(shot.Clone(r, PixelFormat.Format32bppArgb));
            }
        }
        finally
        {
            _busy = false;
            if (mainWasVisible) ShowMain();
        }
    }

    private void CaptureFullScreen()
    {
        if (_busy) return;
        _busy = true;
        bool mainWasVisible = _main.Visible;
        try
        {
            _main.Hide();
            Application.DoEvents();
            Thread.Sleep(200);
            App.Deliver(Grab(Screen.FromPoint(Cursor.Position).Bounds));
        }
        finally
        {
            _busy = false;
            if (mainWasVisible) ShowMain();
        }
    }

    private static Bitmap Grab(Rectangle area)
    {
        var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return bmp;
    }

    private static void OpenFolder()
    {
        Directory.CreateDirectory(App.CaptureFolder);
        Process.Start(new ProcessStartInfo(App.CaptureFolder) { UseShellExecute = true });
    }

    protected override void ExitThreadCore()
    {
        _hotkey.Unregister();
        _hotkey.DestroyHandle();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}

/// Hidden native window that receives WM_HOTKEY.
internal sealed class HotkeyWindow : NativeWindow
{
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x5643;
    public Action? OnHotkey;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    public bool Register(Keys key) => RegisterHotKey(Handle, HotkeyId, 0, (uint)key);
    public void Unregister() => UnregisterHotKey(Handle, HotkeyId);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId) OnHotkey?.Invoke();
        base.WndProc(ref m);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
