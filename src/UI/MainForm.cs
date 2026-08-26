using System.Diagnostics;
using Microsoft.Win32;
using MouseRemapper.Core;
using MouseRemapper.Native;

namespace MouseRemapper.UI;

public sealed class MainForm : Form
{
    private const int HotkeyToggleId = 0xB0B;
    private const int HotkeyQuitId = 0xB0C;

    /// <summary>Message diffusé par une deuxième instance pour nous demander de nous montrer.</summary>
    public static readonly uint ShowWindowMessage = Win32.RegisterWindowMessage("MouseRemapper.ShowWindow");

    /// <summary>Windows le rediffuse quand l'explorateur redémarre : notre icône a disparu avec lui.</summary>
    private static readonly uint TaskbarCreatedMessage = Win32.RegisterWindowMessage("TaskbarCreated");

    private readonly RemapEngine _engine = new();
    private readonly Profile _profile = Profile.Load();

    private readonly Dictionary<MouseButtonId, Label> _valueLabels = new();
    private readonly CheckBox _masterToggle;
    private readonly CheckBox _trayOnClose;
    private readonly Label _status;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _watchdog;

    private bool _reallyExit;
    private bool _saveErrorShown;

    public MainForm()
    {
        Text = "Mouse Remapper";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 470);
        Icon = LoadAppIcon();

        _masterToggle = new CheckBox
        {
            Text = "Remap actif",
            Location = new Point(16, 14),
            AutoSize = true,
            Checked = _profile.EnabledOnStart,
            Font = new Font(Font, FontStyle.Bold)
        };
        _masterToggle.CheckedChanged += (_, _) =>
        {
            _engine.Enabled = _masterToggle.Checked;
            _profile.EnabledOnStart = _masterToggle.Checked;
            SaveProfile();
            UpdateStatus();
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

        table.Controls.Add(HeaderCell("Bouton"), 0, 0);
        table.Controls.Add(HeaderCell("Envoie"), 1, 0);
        table.Controls.Add(HeaderCell(""), 2, 0);
        table.Controls.Add(HeaderCell(""), 3, 0);

        var row = 1;
        foreach (var button in Names.AllButtons)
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

            var assign = new Button { Text = "Assigner…", Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 6) };
            assign.Click += (_, _) => Assign(captured);
            table.Controls.Add(assign, 2, row);

            var clear = new Button { Text = "✕", Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 6) };
            clear.Click += (_, _) =>
            {
                _profile.For(captured).Kind = ActionKind.Passthrough;
                ApplyProfile();
            };
            table.Controls.Add(clear, 3, row);

            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            row++;
        }

        _trayOnClose = new CheckBox
        {
            Text = "Fermer la fenêtre réduit dans la zone de notification (sinon, la croix quitte l'appli)",
            Location = new Point(16, 316),
            AutoSize = true,
            Checked = _profile.MinimizeToTrayOnClose
        };
        _trayOnClose.CheckedChanged += (_, _) =>
        {
            _profile.MinimizeToTrayOnClose = _trayOnClose.Checked;
            SaveProfile();
        };

        var help = new Label
        {
            Text = "Raccourcis globaux :  Ctrl + Alt + Shift + P  coupe/rallume le remap"
                 + "  ·  Ctrl + Alt + Shift + Q  quitte l'appli.",
            Location = new Point(16, 344),
            Size = new Size(588, 20),
            ForeColor = SystemColors.GrayText
        };

        var diagnosticHint = new Label
        {
            Text = "Un bouton ne réagit pas ? Le Diagnostic montre ce que Windows reçoit vraiment.",
            Location = new Point(16, 376),
            Size = new Size(588, 18),
            ForeColor = SystemColors.GrayText
        };

        var openFolder = new LinkLabel
        {
            Text = "Ouvrir le dossier du profil",
            Location = new Point(16, 412),
            AutoSize = true
        };
        openFolder.LinkClicked += (_, _) => OpenProfileFolder();

        var quit = new Button
        {
            Text = "Quitter",
            Location = new Point(504, 404),
            Size = new Size(100, 32)
        };
        quit.Click += (_, _) => ExitApplication();

        var hide = new Button
        {
            Text = "Réduire dans la zone de notification",
            Location = new Point(256, 404),
            Size = new Size(240, 32)
        };
        hide.Click += (_, _) => HideToTray();

        var diagnostic = new Button
        {
            Text = "Diagnostic…",
            Location = new Point(146, 404),
            Size = new Size(100, 32)
        };
        diagnostic.Click += (_, _) => ShowDiagnostic();

        Controls.AddRange(new Control[]
        {
            _masterToggle, _status, table, _trayOnClose, help, diagnosticHint, openFolder,
            diagnostic, hide, quit
        });

        _tray = new NotifyIcon
        {
            Icon = Icon ?? SystemIcons.Application,
            Text = "Mouse Remapper",
            Visible = true
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Ouvrir", null, (_, _) => RestoreWindow());
        menu.Items.Add("Activer / désactiver le remap", null, (_, _) => _masterToggle.Checked = !_masterToggle.Checked);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quitter", null, (_, _) => ExitApplication());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => RestoreWindow();

        // Le hook peut être désactivé par Windows sans prévenir : on vérifie régulièrement.
        _watchdog = new System.Windows.Forms.Timer { Interval = 3000 };
        _watchdog.Tick += (_, _) =>
        {
            if (_engine.EnsureAlive()) UpdateStatus();
        };

        _engine.SetProfile(_profile);
        _engine.EnabledChanged += OnEngineEnabledChanged;

        // Une session qui se termine ne doit pas être bloquée par notre réduction en zone
        // de notification, et surtout pas laisser une touche injectée enfoncée.
        SystemEvents.SessionEnding += OnSessionEnding;

        RefreshRows();
        UpdateStatus();
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        }
        catch
        {
            return SystemIcons.Application;
        }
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

        _watchdog.Start();
        UpdateStatus();
    }

    /// <summary>
    /// WinForms recrée le handle de la fenêtre à la moindre occasion (changement de style,
    /// de DPI…). Un raccourci enregistré une seule fois dans OnLoad se retrouverait alors
    /// attaché à un HWND mort : le kill-switch mourait en silence. On (ré)enregistre donc ici.
    /// </summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        // Si le raccourci est déjà pris par une autre appli, on continue sans : ce n'est pas
        // une raison pour refuser de démarrer.
        Win32.RegisterHotKey(Handle, HotkeyToggleId,
            Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_SHIFT | Win32.MOD_NOREPEAT, (uint)Keys.P);
        Win32.RegisterHotKey(Handle, HotkeyQuitId,
            Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_SHIFT | Win32.MOD_NOREPEAT, (uint)Keys.Q);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        Win32.UnregisterHotKey(Handle, HotkeyToggleId);
        Win32.UnregisterHotKey(Handle, HotkeyQuitId);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32.WM_HOTKEY)
        {
            switch (m.WParam.ToInt32())
            {
                case HotkeyToggleId:
                    _masterToggle.Checked = !_masterToggle.Checked;
                    Notify(_masterToggle.Checked ? "Remap réactivé." : "Remap coupé.");
                    return;
                case HotkeyQuitId:
                    ExitApplication();
                    return;
            }
        }
        else if (m.Msg == ShowWindowMessage && ShowWindowMessage != 0)
        {
            // Une deuxième instance vient d'être lancée : elle nous passe la main.
            RestoreWindow();
            return;
        }
        else if (m.Msg == TaskbarCreatedMessage && TaskbarCreatedMessage != 0)
        {
            // L'explorateur a redémarré. Sans ça l'icône disparaît définitivement — et comme
            // la fenêtre est souvent cachée, l'appli devient carrément injoignable.
            _tray.Visible = false;
            _tray.Visible = true;
            UpdateStatus();
        }
        else if (m.Msg == Win32.WM_QUERYENDSESSION || m.Msg == Win32.WM_ENDSESSION)
        {
            // Fermeture de session : on ne discute pas, on se laisse fermer.
            _reallyExit = true;
        }

        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        var userClickedTheCross = e.CloseReason == CloseReason.UserClosing;

        // On ne se réduit en zone de notification que si l'utilisateur l'a demandé, et
        // seulement quand c'est bien lui qui ferme. Un arrêt de Windows, un « fin de tâche »
        // ou un appel programmé doivent passer.
        //
        // Le « !Visible » compte : si la fenêtre est déjà cachée et qu'on reçoit encore une
        // demande de fermeture, elle ne vient pas de la croix — c'est le gestionnaire des
        // tâches. Refuser là, c'est exactement le processus qu'on n'arrive plus à tuer.
        if (!_reallyExit && userClickedTheCross && _profile.MinimizeToTrayOnClose && Visible)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        Shutdown();
        base.OnFormClosing(e);
    }

    private void Shutdown()
    {
        _watchdog.Stop();
        SystemEvents.SessionEnding -= OnSessionEnding;
        Win32.UnregisterHotKey(Handle, HotkeyToggleId);
        Win32.UnregisterHotKey(Handle, HotkeyQuitId);
        _engine.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        _reallyExit = true;
    }

    private void ExitApplication()
    {
        _reallyExit = true;
        Close();
        // Ceinture et bretelles : si un dialogue modal traînait, Close() peut ne pas suffire
        // à faire sortir la boucle de messages.
        Application.Exit();
    }

    private void HideToTray()
    {
        Hide();

        if (!_profile.TrayHintShown)
        {
            _profile.TrayHintShown = true;
            SaveProfile();
            Notify("L'appli continue de tourner ici. Clic droit sur l'icône pour quitter, "
                 + "ou Ctrl + Alt + Shift + Q.");
        }
    }

    private void Notify(string text)
    {
        if (!_tray.Visible) return;
        _tray.ShowBalloonTip(3000, "Mouse Remapper", text, ToolTipIcon.Info);
    }

    /// <summary>
    /// Ouvre le panneau Diagnostic. Le mode capture est activé pendant ce temps : le panneau
    /// sert justement à observer les boutons bruts, il ne faut surtout pas les remapper.
    /// </summary>
    private void ShowDiagnostic()
    {
        _engine.CaptureMode = true;
        try
        {
            using var panel = new DiagnosticForm(_engine);
            panel.ShowDialog(this);
        }
        finally
        {
            _engine.CaptureMode = false;
        }
    }

    private void Assign(MouseButtonId button)
    {
        // Sans ça, remapper M1 empêcherait de cliquer dans la boîte de capture.
        _engine.CaptureMode = true;
        try
        {
            using var dialog = new CaptureDialog(button, _profile.For(button));
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            _profile.For(button).CopyActionFrom(dialog.Result);
            ApplyProfile();
        }
        finally
        {
            _engine.CaptureMode = false;
        }
    }

    /// <summary>
    /// Republie le profil vers le moteur, sauvegarde, rafraîchit l'affichage.
    ///
    /// Le moteur travaille sur une copie figée : oublier le SetProfile ici, c'est éditer une
    /// assignation et voir l'ancienne continuer de s'appliquer.
    /// </summary>
    private void ApplyProfile()
    {
        _engine.SetProfile(_profile);
        SaveProfile();
        RefreshRows();
    }

    private void SaveProfile()
    {
        var error = _profile.TrySave();
        if (error is null || _saveErrorShown) return;

        // Une seule fois : un disque plein ferait sinon apparaître une boîte à chaque clic.
        _saveErrorShown = true;
        MessageBox.Show(this,
            "Les réglages n'ont pas pu être enregistrés dans :\n" + Profile.FilePath +
            "\n\n" + error + "\n\nLe remap continue de fonctionner pour cette session.",
            "Mouse Remapper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void OpenProfileFolder()
    {
        try
        {
            var dir = Path.GetDirectoryName(Profile.FilePath)!;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Mouse Remapper",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
            _status.Text = "hook non installé";
            _status.ForeColor = Color.Firebrick;
        }
        else if (_engine.Enabled)
        {
            _status.Text = "à l'écoute de la souris";
            _status.ForeColor = Color.SeaGreen;
        }
        else
        {
            _status.Text = "en pause";
            _status.ForeColor = SystemColors.GrayText;
        }

        if (_engine.RevivalCount > 0)
        {
            _status.Text += $" (hook réinstallé {_engine.RevivalCount}×)";
        }

        // Le texte de l'infobulle est limité à 63 caractères : au-delà, Windows refuse
        // silencieusement de mettre l'icône à jour.
        var tip = "Mouse Remapper — " + _status.Text;
        _tray.Text = tip.Length <= 63 ? tip : tip[..63];
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront();
        Activate();
    }
}
