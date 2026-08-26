using MouseRemapper.Core;

namespace MouseRemapper.UI;

/// <summary>
/// La petite boîte « appuie sur ce que tu veux ». Trois façons d'assigner :
///   - taper une touche du clavier (n'importe laquelle, Tab / Alt / flèches comprises,
///     d'où le ProcessCmdKey) ;
///   - choisir un bouton de souris dans la liste — indispensable pour le clic molette,
///     qu'on ne peut pas forcément produire sur la souris qu'on est en train de configurer ;
///   - cliquer directement dans la zone prévue avec le bouton voulu.
/// </summary>
public sealed class CaptureDialog : Form
{
    private readonly MouseButtonId _trigger;
    private readonly Label _preview;
    private readonly Button _ok;
    private readonly ComboBox _mouseTargets;
    private Remap _result;

    public Remap Result => _result;

    public CaptureDialog(MouseButtonId trigger, Remap current)
    {
        _trigger = trigger;
        _result = current.Clone();

        Text = "Assigner " + Names.ShortButton(trigger);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 330);
        KeyPreview = true;

        var title = new Label
        {
            Text = "Que doit envoyer " + Names.Button(trigger) + " ?",
            Location = new Point(16, 14),
            Size = new Size(428, 22),
            Font = new Font(Font, FontStyle.Bold)
        };

        _preview = new Label
        {
            Text = current.IsActive ? current.Describe() : "En attente…",
            Location = new Point(16, 42),
            Size = new Size(428, 44),
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font(Font.FontFamily, 13f, FontStyle.Bold)
        };

        // ---- 1. Un bouton de souris, choisi dans une liste -------------------
        // C'est la voie principale pour « M4 → clic molette » : compter sur un vrai clic
        // molette supposerait que la souris en ait un et qu'il ne soit pas lui-même remappé.
        var mouseLabel = new Label
        {
            Text = "Envoyer un bouton de souris :",
            Location = new Point(16, 100),
            AutoSize = true
        };

        _mouseTargets = new ComboBox
        {
            Location = new Point(16, 122),
            Size = new Size(300, 24),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        foreach (var candidate in Names.AllButtons)
        {
            // Se remapper sur soi-même ne veut rien dire : on retire le déclencheur de la liste.
            if (candidate == trigger) continue;
            _mouseTargets.Items.Add(new ButtonChoice(candidate));
        }

        var applyMouse = new Button
        {
            Text = "Choisir",
            Location = new Point(324, 121),
            Size = new Size(120, 26)
        };
        applyMouse.Click += (_, _) =>
        {
            if (_mouseTargets.SelectedItem is not ButtonChoice choice) return;
            _result.Kind = ActionKind.MouseButton;
            _result.TargetButton = choice.Id;
            UpdatePreview();
        };

        if (current.Kind == ActionKind.MouseButton)
        {
            SelectInList(current.TargetButton);
        }
        else if (_mouseTargets.Items.Count > 0)
        {
            // Le clic molette est le cas d'usage de loin le plus demandé : on le présélectionne.
            if (!SelectInList(MouseButtonId.Middle)) _mouseTargets.SelectedIndex = 0;
        }

        // ---- 2. Une touche du clavier ---------------------------------------
        var keyLabel = new Label
        {
            Text = "…ou appuie simplement sur une touche du clavier (modificateurs compris).",
            Location = new Point(16, 158),
            Size = new Size(428, 20),
            ForeColor = SystemColors.GrayText
        };

        // ---- 3. Le clic direct dans la zone ---------------------------------
        var mouseZone = new Panel
        {
            Location = new Point(16, 182),
            Size = new Size(428, 50),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = SystemColors.ControlLight
        };
        var mouseHint = new Label
        {
            Text = "…ou clique ICI avec le bouton de souris à envoyer",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = SystemColors.GrayText
        };
        mouseHint.MouseDown += OnZoneMouseDown;
        mouseZone.MouseDown += OnZoneMouseDown;
        mouseZone.Controls.Add(mouseHint);

        // ---- Actions ---------------------------------------------------------
        var block = new Button
        {
            Text = "Bloquer le bouton",
            Location = new Point(16, 250),
            Size = new Size(140, 32)
        };
        block.Click += (_, _) =>
        {
            _result = new Remap { Trigger = trigger, Kind = ActionKind.Block };
            DialogResult = DialogResult.OK;
        };

        var passthrough = new Button
        {
            Text = "Comportement d'origine",
            Location = new Point(164, 250),
            Size = new Size(160, 32)
        };
        passthrough.Click += (_, _) =>
        {
            _result = new Remap { Trigger = trigger, Kind = ActionKind.Passthrough };
            DialogResult = DialogResult.OK;
        };

        _ok = new Button
        {
            Text = "Valider",
            Location = new Point(258, 290),
            Size = new Size(90, 30),
            DialogResult = DialogResult.OK,
            Enabled = current.IsActive
        };

        var cancel = new Button
        {
            Text = "Annuler",
            Location = new Point(354, 290),
            Size = new Size(90, 30),
            DialogResult = DialogResult.Cancel
        };

        Controls.AddRange(new Control[]
        {
            title, _preview, mouseLabel, _mouseTargets, applyMouse,
            keyLabel, mouseZone, block, passthrough, _ok, cancel
        });

        AcceptButton = _ok;
        CancelButton = cancel;
    }

    private bool SelectInList(MouseButtonId id)
    {
        for (var i = 0; i < _mouseTargets.Items.Count; i++)
        {
            if (_mouseTargets.Items[i] is ButtonChoice c && c.Id == id)
            {
                _mouseTargets.SelectedIndex = i;
                return true;
            }
        }
        return false;
    }

    private void OnZoneMouseDown(object? sender, MouseEventArgs e)
    {
        var target = e.Button switch
        {
            MouseButtons.Left => MouseButtonId.Left,
            MouseButtons.Right => MouseButtonId.Right,
            MouseButtons.Middle => MouseButtonId.Middle,
            MouseButtons.XButton1 => MouseButtonId.X1,
            MouseButtons.XButton2 => MouseButtonId.X2,
            _ => (MouseButtonId?)null
        };
        if (target is null) return;

        if (target.Value == _trigger)
        {
            _preview.Text = "Ce bouton ne peut pas s'envoyer lui-même.";
            return;
        }

        _result.Kind = ActionKind.MouseButton;
        _result.TargetButton = target.Value;
        SelectInList(target.Value);
        UpdatePreview();
    }

    /// <summary>
    /// ProcessCmdKey passe avant le routage normal du clavier : c'est le seul moyen
    /// d'attraper Tab, Échap, Entrée ou Alt sans que WinForms ne les consomme d'abord.
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;

        // Échap doit rester une annulation, sinon on ne peut plus sortir de la boîte
        // qu'en l'assignant — ce qui est exactement le piège qu'on veut éviter.
        if (key == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            return true;
        }

        // Un modificateur seul n'est pas une assignation valable : on attend la vraie touche.
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin
            or Keys.LControlKey or Keys.RControlKey or Keys.LShiftKey or Keys.RShiftKey
            or Keys.LMenu or Keys.RMenu)
        {
            return true;
        }

        if (key == Keys.None) return base.ProcessCmdKey(ref msg, keyData);

        _result.Kind = ActionKind.Key;
        _result.KeyCode = (int)key;
        _result.Ctrl = (keyData & Keys.Control) != 0;
        _result.Alt = (keyData & Keys.Alt) != 0;
        _result.Shift = (keyData & Keys.Shift) != 0;
        _result.Win = false;
        UpdatePreview();
        return true;
    }

    private void UpdatePreview()
    {
        _preview.Text = _result.Describe();
        _ok.Enabled = true;
    }

    /// <summary>Enveloppe pour que la ComboBox affiche un libellé propre.</summary>
    private sealed record ButtonChoice(MouseButtonId Id)
    {
        public override string ToString() => Names.Button(Id);
    }
}
