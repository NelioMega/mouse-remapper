using MouseRemapper.Core;

namespace MouseRemapper.UI;

/// <summary>
/// La petite boîte "appuie sur ce que tu veux". Elle capture soit une touche du clavier
/// (n'importe laquelle, y compris Tab / Alt / les flèches, d'où le ProcessCmdKey), soit
/// un bouton de souris cliqué dans la zone prévue.
/// </summary>
public sealed class CaptureDialog : Form
{
    private readonly Label _preview;
    private readonly Button _ok;
    private Remap _result;

    public Remap Result => _result;

    public CaptureDialog(MouseButtonId trigger, Remap current)
    {
        _result = current.Clone();

        Text = L.T("Assign ", "Assigner ") + Names.ShortButton(trigger);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(430, 250);
        KeyPreview = true;

        var title = new Label
        {
            Text = L.T("Press the key to send when you press ", "Appuie sur la touche à envoyer quand tu presses ") + Names.Button(trigger) + ".",
            Location = new Point(16, 16),
            Size = new Size(400, 36),
            AutoSize = false
        };

        _preview = new Label
        {
            Text = current.IsActive ? current.Describe() : L.T("Waiting…", "En attente…"),
            Location = new Point(16, 58),
            Size = new Size(400, 40),
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font(Font.FontFamily, 13f, FontStyle.Bold)
        };

        // Zone dédiée au clic : capturer les boutons de souris n'importe où sur la boîte
        // rendrait les boutons Valider / Annuler inutilisables.
        var mouseZone = new Panel
        {
            Location = new Point(16, 108),
            Size = new Size(400, 56),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = SystemColors.ControlLight
        };
        var mouseHint = new Label
        {
            Text = L.T("…or click HERE with the mouse button to send", "…ou clique ICI avec le bouton de souris à envoyer"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = SystemColors.GrayText
        };
        mouseHint.MouseDown += OnZoneMouseDown;
        mouseZone.MouseDown += OnZoneMouseDown;
        mouseZone.Controls.Add(mouseHint);

        _ok = new Button
        {
            Text = L.T("OK", "Valider"),
            Location = new Point(232, 180),
            Size = new Size(90, 32),
            DialogResult = DialogResult.OK,
            Enabled = current.IsActive
        };

        var block = new Button
        {
            Text = L.T("Block the button", "Bloquer le bouton"),
            Location = new Point(16, 180),
            Size = new Size(140, 32)
        };
        block.Click += (_, _) =>
        {
            _result = new Remap { Trigger = trigger, Kind = ActionKind.Block };
            DialogResult = DialogResult.OK;
            Close();
        };

        var cancel = new Button
        {
            Text = L.T("Cancel", "Annuler"),
            Location = new Point(328, 180),
            Size = new Size(90, 32),
            DialogResult = DialogResult.Cancel
        };

        Controls.AddRange(new Control[] { title, _preview, mouseZone, block, _ok, cancel });
        AcceptButton = _ok;
        CancelButton = cancel;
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

        _result.Kind = ActionKind.MouseButton;
        _result.TargetButton = target.Value;
        UpdatePreview(_result);
    }

    /// <summary>
    /// ProcessCmdKey passe avant le routage normal du clavier : c'est le seul moyen
    /// d'attraper Tab, Échap, Entrée ou Alt sans que WinForms ne les consomme d'abord.
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;

        // Un modificateur seul n'est pas une assignation valable : on attend la vraie touche.
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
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
        UpdatePreview(_result);
        return true;
    }

    private void UpdatePreview(Remap remap)
    {
        _preview.Text = remap.Describe();
        _ok.Enabled = true;
    }
}
