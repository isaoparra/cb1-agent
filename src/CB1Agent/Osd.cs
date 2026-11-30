using Timer = System.Windows.Forms.Timer;

namespace CB1Agent;

/// <summary>
/// Short on-screen notification at the bottom centre of the screen under the cursor.
/// It never takes focus and lets clicks pass through.
/// </summary>
internal sealed class Osd : Form {
  private const int WsExTopmost = 0x8;
  private const int WsExTransparent = 0x20;

  private readonly Label _label;
  private readonly Panel _accentBar;
  private readonly Timer _hideTimer = new() { Interval = 1600 };

  protected override bool ShowWithoutActivation => true;

  protected override CreateParams CreateParams {
    get {
      CreateParams cp = base.CreateParams;
      cp.ExStyle |= Native.WsExNoActivate | Native.WsExToolWindow | WsExTransparent | WsExTopmost;
      return cp;
    }
  }

  public Osd() {
    FormBorderStyle = FormBorderStyle.None;
    ShowInTaskbar = false;
    TopMost = true;
    StartPosition = FormStartPosition.Manual;
    BackColor = Color.FromArgb(28, 30, 36);
    Opacity = 0.94;
    AutoSize = true;
    AutoSizeMode = AutoSizeMode.GrowAndShrink;
    Padding = new Padding(20, 12, 20, 12);

    _accentBar = new Panel { Dock = DockStyle.Left, Width = 6 };
    _label = new Label {
      AutoSize = true,
      ForeColor = Color.White,
      Font = new Font("Segoe UI Semibold", 15f),
      Padding = new Padding(12, 0, 0, 0),
    };
    Controls.Add(_label);
    Controls.Add(_accentBar);
    _hideTimer.Tick += (_, _) => {
      _hideTimer.Stop();
      Hide();
    };
  }

  public void Flash(string text, Color accent) {
    _label.Text = text;
    _accentBar.BackColor = accent;
    Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
    Size size = GetPreferredSize(Size.Empty);
    Location = new Point(area.Left + (area.Width - size.Width) / 2,
        area.Bottom - size.Height - 80);
    if (!Visible) {
      Show();
    }
    _hideTimer.Stop();
    _hideTimer.Start();
  }
}
