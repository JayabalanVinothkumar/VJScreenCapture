using System.Drawing;
using System.Windows.Forms;

namespace VJScreenCapture;

/// Small launch window so the app visibly opens. Closing it hides it to the tray.
public sealed class MainForm : Form
{
    public MainForm(Action captureRegion, Action captureFull, Action openFolder)
    {
        Text = "VJ Screen Capture";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(360, 230);

        var info = new Label
        {
            Text = "VJ Screen Capture is running.\nPress PrtScn for region capture, or use the buttons below.\nThe app also stays in the system tray.",
            Left = 16, Top = 14, Width = 328, Height = 64
        };
        var bRegion = new Button { Text = "Capture Region (PrtScn)", Left = 16, Top = 88, Width = 328, Height = 36 };
        var bFull = new Button { Text = "Capture Full Screen", Left = 16, Top = 130, Width = 328, Height = 36 };
        var bFolder = new Button { Text = "Open Captures Folder", Left = 16, Top = 172, Width = 328, Height = 36 };

        bRegion.Click += (s, e) => captureRegion();
        bFull.Click += (s, e) => captureFull();
        bFolder.Click += (s, e) => openFolder();

        Controls.AddRange(new Control[] { info, bRegion, bFull, bFolder });

        // Closing the window keeps the app running in the tray.
        FormClosing += (s, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }
}
