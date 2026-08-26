using MouseRemapper.Core;

namespace MouseRemapper.UI;

/// <summary>
/// Le panneau « qu'est-ce que Windows reçoit vraiment ? ».
///
/// Il existe pour une raison précise : quand un bouton pouce ne fait rien, l'utilisateur n'a
/// aucun moyen de distinguer « l'appli est cassée » de « le bouton n'atteint jamais Windows ».
/// Beaucoup de souris gaming laissent leur pilote (Razer Synapse, Logitech G HUB…) avaler les
/// boutons pouce en amont : aucun hook, quel qu'il soit, ne peut voir ce qui ne lui parvient
/// pas. Ici, l'absence de ligne est justement l'information utile.
/// </summary>
public sealed class DiagnosticForm : Form
{
    private const int MaxLines = 500;

    private readonly RemapEngine _engine;
    private readonly KeyboardWatcher _keyboard;
    private readonly System.Windows.Forms.Timer _pump;

    private readonly ListBox _log;
    private readonly Label _verdict;
    private readonly CheckBox _watchKeyboard;

    private readonly HashSet<MouseButtonId> _seenButtons = new();
    private bool _seenAnyKey;

    public DiagnosticForm(RemapEngine engine)
    {
        _engine = engine;
        _keyboard = new KeyboardWatcher(t => _engine.Record(t));

        Text = "Diagnostic — que reçoit Windows ?";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(680, 520);
        MinimumSize = new Size(560, 400);

        var intro = new Label
        {
            Text = "Appuie sur tes boutons de souris, un par un. Chaque événement qui parvient "
                 + "à Windows s'affiche ci-dessous.\n"
                 + "Si un bouton ne produit AUCUNE ligne, c'est qu'il n'atteint jamais Windows : "
                 + "le pilote de la souris l'intercepte avant. Rien ne peut le remapper ici — "
                 + "il faut le remettre sur « bouton souris » dans le logiciel du fabricant.",
            Dock = DockStyle.Top,
            Height = 62,
            Padding = new Padding(10, 8, 10, 0)
        };

        _verdict = new Label
        {
            Dock = DockStyle.Top,
            Height = 52,
            Padding = new Padding(10, 6, 10, 6),
            Font = new Font(Font, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _log = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = new Font(FontFamily.GenericMonospace, 9f),
            IntegralHeight = false,
            HorizontalScrollbar = true
        };

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 84 };

        _watchKeyboard = new CheckBox
        {
            Text = "Surveiller aussi le clavier (si ta souris convertit ses boutons en touches)",
            Location = new Point(10, 6),
            AutoSize = true
        };
        _watchKeyboard.CheckedChanged += (_, _) =>
        {
            if (_watchKeyboard.Checked) _keyboard.Start();
            else _keyboard.Stop();
            UpdateVerdict();
        };

        var keyboardNote = new Label
        {
            Text = "Le clavier n'est écouté que pendant que cette fenêtre est ouverte et cette case cochée. "
                 + "Rien n'est enregistré sur disque.",
            Location = new Point(10, 28),
            Size = new Size(560, 18),
            ForeColor = SystemColors.GrayText
        };

        var clear = new Button
        {
            Text = "Effacer",
            Location = new Point(10, 50),
            Size = new Size(100, 28)
        };
        clear.Click += (_, _) =>
        {
            _log.Items.Clear();
            _seenButtons.Clear();
            _seenAnyKey = false;
            UpdateVerdict();
        };

        var copy = new Button
        {
            Text = "Copier le journal",
            Location = new Point(118, 50),
            Size = new Size(140, 28)
        };
        copy.Click += (_, _) => CopyLog();

        var close = new Button
        {
            Text = "Fermer",
            Location = new Point(266, 50),
            Size = new Size(100, 28),
            DialogResult = DialogResult.OK
        };

        bottom.Controls.AddRange(new Control[] { _watchKeyboard, keyboardNote, clear, copy, close });
        Controls.AddRange(new Control[] { _log, _verdict, intro, bottom });
        CancelButton = close;

        // On vide la file du moteur régulièrement plutôt que d'être rappelé depuis le hook :
        // le callback doit rendre la main immédiatement, il n'a rien à faire dans notre UI.
        _pump = new System.Windows.Forms.Timer { Interval = 100 };
        _pump.Tick += (_, _) => Drain();

        UpdateVerdict();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _engine.Observing = true;
        _pump.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _pump.Stop();
        _engine.Observing = false;
        _keyboard.Dispose();

        // On laisse la file propre pour la prochaine ouverture.
        while (_engine.TryReadTrace(out _)) { }

        base.OnFormClosed(e);
    }

    private void Drain()
    {
        var changed = false;

        while (_engine.TryReadTrace(out var trace))
        {
            _log.Items.Add(trace.Describe());
            if (_log.Items.Count > MaxLines) _log.Items.RemoveAt(0);
            changed = true;

            if (!trace.Injected)
            {
                if (trace.Source == TraceSource.Keyboard) _seenAnyKey = true;
                else RememberButton(trace.Label);
            }
        }

        if (!changed) return;

        _log.TopIndex = Math.Max(0, _log.Items.Count - 1);
        UpdateVerdict();
    }

    private void RememberButton(string label)
    {
        // Le libellé commence par « M1 »… « M5 ».
        if (label.Length < 2 || label[0] != 'M') return;
        if (!int.TryParse(label.AsSpan(1, 1), out var n)) return;
        if (Enum.IsDefined((MouseButtonId)n)) _seenButtons.Add((MouseButtonId)n);
    }

    private void UpdateVerdict()
    {
        var missing = Names.AllButtons.Where(b => !_seenButtons.Contains(b)).ToList();

        if (_seenButtons.Count == 0)
        {
            _verdict.Text = "Aucun bouton détecté pour l'instant — appuie sur tes boutons, un par un.";
            _verdict.ForeColor = SystemColors.GrayText;
            return;
        }

        if (missing.Count == 0)
        {
            _verdict.Text = "Les cinq boutons atteignent Windows. Tout est remappable ici.";
            _verdict.ForeColor = Color.SeaGreen;
            return;
        }

        var noms = string.Join(", ", missing.Select(Names.ShortButton));
        _verdict.Text = $"Pas encore vu : {noms}. Si ces boutons restent muets alors que tu appuies "
                      + "dessus, ils n'atteignent pas Windows — à corriger dans le logiciel de ta souris.";
        _verdict.ForeColor = Color.DarkOrange;

        if (_seenAnyKey)
        {
            _verdict.Text += "\nDes touches clavier arrivent : ton pilote convertit peut-être un bouton en touche.";
        }
    }

    private void CopyLog()
    {
        if (_log.Items.Count == 0) return;
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, _log.Items.Cast<string>()));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Copie impossible : " + ex.Message, "Mouse Remapper",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
