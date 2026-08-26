using MouseRemapper.Core;
using MouseRemapper.Native;
using Xunit;

namespace MouseRemapper.Tests;

/// <summary>
/// Tests de la logique de décision du hook. On n'installe évidemment pas de vrai hook :
/// on appelle <c>Decide</c> avec la structure que Windows nous passerait, et on regarde
/// d'une part si l'événement d'origine est avalé, d'autre part ce qui part à l'injection.
/// </summary>
public sealed class RemapEngineTests : IDisposable
{
    private readonly List<Win32.INPUT[]> _sent = new();
    private readonly InputInjector _injector;
    private readonly RemapEngine _engine;

    public RemapEngineTests()
    {
        _injector = new InputInjector(batch =>
        {
            lock (_sent) _sent.Add(batch);
            return (uint)batch.Length;
        });

        _engine = new RemapEngine(_injector)
        {
            // Hors session interactive, il n'y a pas de fenêtre à nous sous le curseur.
            OwnWindowProbe = _ => false
        };
    }

    public void Dispose() => _engine.Dispose();

    // ---- Outillage ---------------------------------------------------------

    private static Win32.MSLLHOOKSTRUCT Event(int xButton = 0, bool injected = false) => new()
    {
        pt = new Win32.POINT { x = 400, y = 300 },
        // Pour WM_XBUTTON*, Windows range le numéro du bouton dans le mot de poids fort.
        mouseData = (uint)(xButton << 16),
        flags = injected ? Win32.LLMHF_INJECTED : 0,
        time = 0,
        dwExtraInfo = IntPtr.Zero
    };

    private void UseProfile(params Remap[] bindings)
    {
        var profile = new Profile();
        profile.Bindings.AddRange(bindings);
        _engine.SetProfile(profile);
    }

    private static Remap ToMiddle(MouseButtonId trigger) => new()
    {
        Trigger = trigger,
        Kind = ActionKind.MouseButton,
        TargetButton = MouseButtonId.Middle
    };

    private List<Win32.INPUT[]> Drain()
    {
        _injector.Flush(TimeSpan.FromSeconds(2));
        lock (_sent) return _sent.ToList();
    }

    private static void AssertSingleMouseFlag(Win32.INPUT[] batch, uint expectedFlag)
    {
        var input = Assert.Single(batch);
        Assert.Equal((uint)Win32.INPUT_MOUSE, input.type);
        Assert.Equal(expectedFlag, input.U.mi.dwFlags);
        // La signature est ce qui empêche notre propre clic de repasser dans le hook.
        Assert.Equal(Win32.InjectionSignature, input.U.mi.dwExtraInfo);
    }

    // ---- Le cas qui nous intéresse : M4 / M5 vers le clic molette ----------

    [Theory]
    [InlineData(Win32.XBUTTON1, MouseButtonId.X1)]
    [InlineData(Win32.XBUTTON2, MouseButtonId.X2)]
    public void Un_bouton_pouce_remappe_envoie_un_vrai_clic_molette(int xButton, MouseButtonId trigger)
    {
        UseProfile(ToMiddle(trigger));

        var down = _engine.Decide(Win32.WM_XBUTTONDOWN, Event(xButton));
        var up = _engine.Decide(Win32.WM_XBUTTONUP, Event(xButton));

        // L'événement d'origine doit être avalé, sinon l'appli reçoit les deux.
        Assert.True(down, "l'appui sur le bouton pouce aurait dû être bloqué");
        Assert.True(up, "le relâchement aurait dû être bloqué");

        var batches = Drain();
        Assert.Equal(2, batches.Count);
        AssertSingleMouseFlag(batches[0], Win32.MOUSEEVENTF_MIDDLEDOWN);
        AssertSingleMouseFlag(batches[1], Win32.MOUSEEVENTF_MIDDLEUP);
    }

    [Fact]
    public void Le_bouton_pouce_non_remappe_passe_sans_rien_injecter()
    {
        UseProfile(ToMiddle(MouseButtonId.X1));

        Assert.False(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON2)));
        Assert.False(_engine.Decide(Win32.WM_XBUTTONUP, Event(Win32.XBUTTON2)));
        Assert.Empty(Drain());
    }

    [Fact]
    public void Le_clic_molette_injecte_ne_se_re_declenche_pas_lui_meme()
    {
        // Le scénario de la boucle infinie : notre propre clic molette repasse par le hook.
        UseProfile(ToMiddle(MouseButtonId.X1), new Remap
        {
            Trigger = MouseButtonId.Middle,
            Kind = ActionKind.MouseButton,
            TargetButton = MouseButtonId.X1
        });

        var injected = Event(injected: true);
        Assert.False(_engine.Decide(Win32.WM_MBUTTONDOWN, injected));
        Assert.Empty(Drain());
    }

    [Fact]
    public void Un_bouton_remappe_sur_lui_meme_est_ignore()
    {
        UseProfile(new Remap
        {
            Trigger = MouseButtonId.X1,
            Kind = ActionKind.MouseButton,
            TargetButton = MouseButtonId.X1
        });

        Assert.False(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1)));
        Assert.Empty(Drain());
    }

    // ---- Cohérence appui / relâchement -------------------------------------

    [Fact]
    public void Couper_le_remap_entre_l_appui_et_le_relachement_ne_laisse_rien_d_enfonce()
    {
        UseProfile(ToMiddle(MouseButtonId.X1));

        Assert.True(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1)));

        // L'utilisateur coupe tout au kill-switch, bouton encore enfoncé.
        _engine.Enabled = false;

        var batches = Drain();
        Assert.Equal(2, batches.Count);
        AssertSingleMouseFlag(batches[0], Win32.MOUSEEVENTF_MIDDLEDOWN);
        AssertSingleMouseFlag(batches[1], Win32.MOUSEEVENTF_MIDDLEUP);
    }

    [Fact]
    public void Changer_d_assignation_pendant_l_appui_relache_bien_l_ancienne()
    {
        UseProfile(ToMiddle(MouseButtonId.X1));
        Assert.True(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1)));

        // L'utilisateur réassigne M4 sur le clic droit alors qu'il le tient enfoncé.
        UseProfile(new Remap
        {
            Trigger = MouseButtonId.X1,
            Kind = ActionKind.MouseButton,
            TargetButton = MouseButtonId.Right
        });

        Assert.True(_engine.Decide(Win32.WM_XBUTTONUP, Event(Win32.XBUTTON1)));

        var batches = Drain();
        Assert.Equal(2, batches.Count);
        AssertSingleMouseFlag(batches[0], Win32.MOUSEEVENTF_MIDDLEDOWN);
        // C'est bien la molette qu'on relâche, pas le clic droit qu'on n'a jamais enfoncé.
        AssertSingleMouseFlag(batches[1], Win32.MOUSEEVENTF_MIDDLEUP);
    }

    [Fact]
    public void Le_moteur_en_pause_laisse_tout_passer()
    {
        UseProfile(ToMiddle(MouseButtonId.X1));
        _engine.Enabled = false;

        Assert.False(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1)));
        Assert.Empty(Drain());
    }

    [Fact]
    public void Le_mode_capture_laisse_tout_passer()
    {
        UseProfile(ToMiddle(MouseButtonId.X1));
        _engine.CaptureMode = true;

        Assert.False(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1)));
        Assert.Empty(Drain());
    }

    [Fact]
    public void Un_clic_sur_notre_propre_fenetre_n_est_jamais_avale()
    {
        // Sinon, remapper M1 rendrait l'application impossible à piloter.
        UseProfile(new Remap { Trigger = MouseButtonId.Left, Kind = ActionKind.Block });
        _engine.OwnWindowProbe = _ => true;

        Assert.False(_engine.Decide(Win32.WM_LBUTTONDOWN, Event()));
        Assert.Empty(Drain());
    }

    [Fact]
    public void Bloquer_un_bouton_l_avale_sans_rien_envoyer()
    {
        UseProfile(new Remap { Trigger = MouseButtonId.X2, Kind = ActionKind.Block });

        Assert.True(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON2)));
        Assert.True(_engine.Decide(Win32.WM_XBUTTONUP, Event(Win32.XBUTTON2)));
        Assert.Empty(Drain());
    }

    // ---- Remap vers le clavier ---------------------------------------------

    [Fact]
    public void Une_touche_avec_modificateurs_part_en_un_seul_lot_bien_ordonne()
    {
        UseProfile(new Remap
        {
            Trigger = MouseButtonId.X1,
            Kind = ActionKind.Key,
            KeyCode = (int)Keys.A,
            Ctrl = true,
            Shift = true
        });

        Assert.True(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1)));
        Assert.True(_engine.Decide(Win32.WM_XBUTTONUP, Event(Win32.XBUTTON1)));

        var batches = Drain();
        Assert.Equal(2, batches.Count);

        // Appui : Ctrl, Shift, puis la touche.
        Assert.Equal(3, batches[0].Length);
        Assert.All(batches[0], i => Assert.Equal((uint)Win32.INPUT_KEYBOARD, i.type));
        Assert.All(batches[0], i => Assert.Equal(0u, i.U.ki.dwFlags & Win32.KEYEVENTF_KEYUP));

        // Relâchement : la touche d'abord, les modificateurs ensuite.
        Assert.Equal(3, batches[1].Length);
        Assert.All(batches[1], i => Assert.NotEqual(0u, i.U.ki.dwFlags & Win32.KEYEVENTF_KEYUP));
    }

    // ---- Panneau Diagnostic -------------------------------------------------

    [Fact]
    public void Sans_observateur_rien_n_est_journalise()
    {
        UseProfile(ToMiddle(MouseButtonId.X1));

        _engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1));

        Assert.False(_engine.TryReadTrace(out _));
    }

    [Fact]
    public void Le_diagnostic_voit_aussi_les_boutons_non_remappes()
    {
        // C'est tout l'intérêt : l'utilisateur doit voir arriver un bouton même quand il ne
        // fait rien. C'est l'ABSENCE de ligne qui lui apprend que le bouton n'atteint pas Windows.
        UseProfile();
        _engine.Observing = true;

        Assert.False(_engine.Decide(Win32.WM_LBUTTONDOWN, Event()));

        Assert.True(_engine.TryReadTrace(out var trace));
        Assert.Equal(TraceSource.Mouse, trace.Source);
        Assert.Contains("M1", trace.Label);
        Assert.False(trace.Injected);
        Assert.False(trace.Swallowed);
    }

    [Fact]
    public void Le_diagnostic_signale_ce_qui_a_ete_bloque_et_remplace()
    {
        UseProfile(ToMiddle(MouseButtonId.X1));
        _engine.Observing = true;

        Assert.True(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1)));

        Assert.True(_engine.TryReadTrace(out var trace));
        Assert.Contains("M4", trace.Label);
        Assert.True(trace.Swallowed);
    }

    [Fact]
    public void Le_diagnostic_distingue_l_injecte_du_physique()
    {
        UseProfile();
        _engine.Observing = true;

        _engine.Decide(Win32.WM_MBUTTONDOWN, Event(injected: true));

        Assert.True(_engine.TryReadTrace(out var trace));
        Assert.True(trace.Injected);
        Assert.Contains("injecté", trace.Describe());
    }

    [Fact]
    public void La_file_du_diagnostic_ne_grossit_pas_sans_fin()
    {
        // Un panneau figé ou mal fermé ne doit pas faire enfler la mémoire indéfiniment.
        UseProfile();
        _engine.Observing = true;

        for (var i = 0; i < 5000; i++)
        {
            _engine.Decide(Win32.WM_LBUTTONDOWN, Event());
        }

        var lues = 0;
        while (_engine.TryReadTrace(out _)) lues++;

        Assert.InRange(lues, 1, 2100);
    }

    [Fact]
    public void Les_touches_partent_en_scancode_et_pas_en_virtual_key()
    {
        // Beaucoup de jeux lisent le clavier en Raw Input et ignorent les virtual-keys.
        UseProfile(new Remap { Trigger = MouseButtonId.X1, Kind = ActionKind.Key, KeyCode = (int)Keys.A });

        Assert.True(_engine.Decide(Win32.WM_XBUTTONDOWN, Event(Win32.XBUTTON1)));

        var input = Assert.Single(Drain()[0]);
        Assert.NotEqual(0u, input.U.ki.dwFlags & Win32.KEYEVENTF_SCANCODE);
        Assert.Equal(0, input.U.ki.wVk);
        Assert.NotEqual(0, input.U.ki.wScan);
    }
}
