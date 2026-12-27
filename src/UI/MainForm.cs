using MouseRemapper.Core;
using MouseRemapper.Native;

namespace MouseRemapper.UI;

public sealed class MainForm : Form
{
    private const int HotkeyId = 0xB0B;

    private readonly RemapEngine _engine = new();
    private Profile _profile = Profile.Load();

    private readonly Dictionary<MouseButtonId, Label> _valueLabels = new();
    private readonly CheckBox _masterToggle;
    private readonly Label _status;
    private readonly NotifyIcon _tray;

    private bool _reallyExit;

    public MainForm()
    {
        Text = "Mouse Remapper";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 400);

        _masterToggle = new CheckBox
        {
            Text = L.T("Remapping on", "Remap actif"),
            Location = new Point(16, 14),
            AutoSize = true,
            Checked = _profile.EnabledOnStart,
            Font = new Font(Font, FontStyle.Bold)
        };
        _masterToggle.CheckedChanged += (_, _) =>
        {
            _engine.Enabled = _masterToggle.Checked;
            _profile.EnabledOnStart = _masterToggle.Checked;
            _profile.Save();
        };

        _status = new Label
        {
            Location = new Point(140, 15),
            AutoSize = true,
            ForeColor = SystemColors.GrayText
        };

        var table = new TableLayoutPanel
        {
            Location = new Point(16, 48),
            Size = new Size(588, 260),
            ColumnCount = 4,
            RowCount = 6,
            CellBorderStyle = TableLayoutPanelCellBorderStyle.Single
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));

        table.Controls.Add(HeaderCell(L.T("Button", "Bouton")), 0, 0);
        table.Controls.Add(HeaderCell(L.T("Sends", "Envoie")), 1, 0);
        table.Controls.Add(HeaderCell(""), 2, 0);
        table.Controls.Add(HeaderCell(""), 3, 0);

        var row = 1;
        foreach (MouseButtonId button in Enum.GetValues<MouseButtonId>())
        {
            var captured = button;

            table.Controls.Add(new Label
            {
                Text = Names.Button(captured),
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            }, 0, row);

            var value = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            _valueLabels[captured] = value;
            table.Controls.Add(value, 1, row);

            var assign = new Button { Text = L.T("Assign…", "Assigner…"), Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 6) };
            assign.Click += (_, _) => Assign(captured);
            table.Controls.Add(assign, 2, row);

            var clear = new Button { Text = "✕", Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 6) };
            clear.Click += (_, _) =>
            {
                var b = _profile.For(captured);
                b.Kind = ActionKind.Passthrough;
                _profile.Save();
                RefreshRows();
            };
            table.Controls.Add(clear, 3, row);

            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            row++;
        }

        var help = new Label
        {
            Text = L.T("Emergency shortcut: Ctrl + Alt + Shift + P turns remapping off or on from anywhere.\n"
                 + "Closing the window keeps it in the tray. Right-click the icon to quit.",
                   "Raccourci de secours : Ctrl + Alt + Shift + P coupe/rallume le remap depuis n'importe où.\n"
                 + "Fermer la fenêtre réduit dans la zone de notification — clic droit sur l'icône pour quitter."),
            Location = new Point(16, 320),
            Size = new Size(588, 44),
            ForeColor = SystemColors.GrayText
        };

        var openFolder = new LinkLabel
        {
            Text = L.T("Open the profile folder", "Ouvrir le dossier du profil"),
            Location = new Point(16, 366),
            AutoSize = true
        };
        openFolder.LinkClicked += (_, _) =>
        {
            var dir = Path.GetDirectoryName(Profile.FilePath)!;
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        };

        Controls.AddRange(new Control[] { _masterToggle, _status, table, help, openFolder });

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Mouse Remapper",
            Visible = true
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add(L.T("Open", "Ouvrir"), null, (_, _) => RestoreWindow());
        menu.Items.Add(L.T("Turn on / off", "Activer / désactiver"), null, (_, _) => _masterToggle.Checked = !_masterToggle.Checked);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("Quit", "Quitter"), null, (_, _) => { _reallyExit = true; Close(); });
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => RestoreWindow();

        _engine.SetProfile(_profile);
        _engine.EnabledChanged += OnEngineEnabledChanged;

        RefreshRows();
        UpdateStatus();
    }

    private static Label HeaderCell(string text) => new()
    {
        Text = text,
        AutoSize = false,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold)
    };

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        try
        {
            _engine.Start();
            _engine.Enabled = _masterToggle.Checked;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Mouse Remapper",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        // Kill-switch global. S'il est déjà pris par une autre app, on continue sans.
        Win32.RegisterHotKey(Handle, HotkeyId,
            Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_SHIFT | Win32.MOD_NOREPEAT, (uint)Keys.P);

        UpdateStatus();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            _masterToggle.Checked = !_masterToggle.Checked;
            _tray.ShowBalloonTip(1500, "Mouse Remapper",
                _masterToggle.Checked ? L.T("Remapping back on.", "Remap réactivé.") : L.T("Remapping off.", "Remap coupé."), ToolTipIcon.Info);
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_reallyExit && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        Win32.UnregisterHotKey(Handle, HotkeyId);
        _engine.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.OnFormClosing(e);
    }

    private void Assign(MouseButtonId button)
    {
        // Sans ça, remapper M1 empêcherait de cliquer dans la boîte de capture.
        _engine.CaptureMode = true;
        try
        {
            using var dialog = new CaptureDialog(button, _profile.For(button));
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            var target = _profile.For(button);
            var chosen = dialog.Result;
            target.Kind = chosen.Kind;
            target.KeyCode = chosen.KeyCode;
            target.Ctrl = chosen.Ctrl;
            target.Alt = chosen.Alt;
            target.Shift = chosen.Shift;
            target.Win = chosen.Win;
            target.TargetButton = chosen.TargetButton;

            _profile.Save();
            RefreshRows();
        }
        finally
        {
            _engine.CaptureMode = false;
        }
    }

    private void RefreshRows()
    {
        foreach (var (button, label) in _valueLabels)
        {
            var binding = _profile.For(button);
            label.Text = binding.Describe();
            label.ForeColor = binding.IsActive ? SystemColors.ControlText : SystemColors.GrayText;
        }
    }

    private void OnEngineEnabledChanged(bool enabled)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => OnEngineEnabledChanged(enabled));
            return;
        }
        if (_masterToggle.Checked != enabled) _masterToggle.Checked = enabled;
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (!_engine.IsRunning)
        {
            _status.Text = L.T("hook not installed", "hook non installé");
            _status.ForeColor = Color.Firebrick;
        }
        else if (_engine.Enabled)
        {
            _status.Text = L.T("listening to the mouse", "à l'écoute de la souris");
            _status.ForeColor = Color.SeaGreen;
        }
        else
        {
            _status.Text = L.T("paused", "en pause");
            _status.ForeColor = SystemColors.GrayText;
        }

        _tray.Text = "Mouse Remapper — " + _status.Text;
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }
}
