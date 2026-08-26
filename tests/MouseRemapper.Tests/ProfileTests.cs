using MouseRemapper.Core;
using Xunit;

namespace MouseRemapper.Tests;

/// <summary>
/// Le profil est la seule chose qui survit à un redémarrage : un fichier douteux ne doit
/// jamais empêcher l'application de se lancer, ni ressusciter une assignation absurde.
///
/// Chaque test travaille dans son propre dossier jetable : hors de question d'écraser le
/// profil réel de la personne qui lance la suite.
/// </summary>
public sealed class ProfileTests : IDisposable
{
    private readonly string _sandbox;
    private readonly string _previousDirectory;

    public ProfileTests()
    {
        _previousDirectory = Profile.StorageDirectory;
        _sandbox = Path.Combine(Path.GetTempPath(), "MouseRemapper.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_sandbox);
        Profile.StorageDirectory = _sandbox;
    }

    public void Dispose()
    {
        Profile.StorageDirectory = _previousDirectory;
        try { Directory.Delete(_sandbox, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Un_profil_neuf_contient_les_cinq_boutons_en_passthrough()
    {
        var profile = Profile.CreateDefault();

        Assert.Equal(5, profile.Bindings.Count);
        Assert.All(profile.Bindings, b => Assert.False(b.IsActive));
        Assert.All(Names.AllButtons, b => Assert.Contains(profile.Bindings, x => x.Trigger == b));
    }

    [Fact]
    public void For_cree_le_binding_manquant_plutot_que_de_renvoyer_null()
    {
        var profile = new Profile();

        var binding = profile.For(MouseButtonId.X2);

        Assert.Equal(MouseButtonId.X2, binding.Trigger);
        Assert.Same(binding, profile.For(MouseButtonId.X2));
    }

    [Fact]
    public void CopyActionFrom_recopie_l_action_sans_toucher_au_declencheur()
    {
        var cible = new Remap { Trigger = MouseButtonId.X1 };
        var source = new Remap
        {
            Trigger = MouseButtonId.Left,
            Kind = ActionKind.MouseButton,
            TargetButton = MouseButtonId.Middle
        };

        cible.CopyActionFrom(source);

        Assert.Equal(MouseButtonId.X1, cible.Trigger);
        Assert.Equal(ActionKind.MouseButton, cible.Kind);
        Assert.Equal(MouseButtonId.Middle, cible.TargetButton);
    }

    [Fact]
    public void Un_remap_vers_la_molette_se_decrit_lisiblement()
    {
        var remap = new Remap
        {
            Trigger = MouseButtonId.X1,
            Kind = ActionKind.MouseButton,
            TargetButton = MouseButtonId.Middle
        };

        Assert.Contains("molette", remap.Describe(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Clone_est_bien_une_copie_independante()
    {
        // Le moteur fige une copie à l'appui : si Clone partageait l'état, changer
        // l'assignation en cours de clic relâcherait la mauvaise chose.
        var original = new Remap { Trigger = MouseButtonId.X1, Kind = ActionKind.Block };
        var copie = original.Clone();

        copie.Kind = ActionKind.Passthrough;

        Assert.Equal(ActionKind.Block, original.Kind);
    }

    [Fact]
    public void La_sauvegarde_est_atomique_et_relisible()
    {
        var profile = Profile.CreateDefault();
        profile.For(MouseButtonId.X1).Kind = ActionKind.MouseButton;
        profile.For(MouseButtonId.X1).TargetButton = MouseButtonId.Middle;

        var error = profile.TrySave();
        Assert.Null(error);

        // Pas de fichier temporaire laissé derrière : c'est lui qui trahirait une écriture
        // interrompue et un profil à moitié écrit.
        Assert.False(File.Exists(Profile.FilePath + ".tmp"));

        var reloaded = Profile.Load();
        var x1 = reloaded.For(MouseButtonId.X1);
        Assert.Equal(ActionKind.MouseButton, x1.Kind);
        Assert.Equal(MouseButtonId.Middle, x1.TargetButton);
    }

    [Fact]
    public void Un_profil_avec_un_bouton_remappe_sur_lui_meme_revient_au_passthrough()
    {
        var profile = Profile.CreateDefault();
        profile.For(MouseButtonId.Middle).Kind = ActionKind.MouseButton;
        profile.For(MouseButtonId.Middle).TargetButton = MouseButtonId.Middle;
        Assert.Null(profile.TrySave());

        var reloaded = Profile.Load();

        Assert.Equal(ActionKind.Passthrough, reloaded.For(MouseButtonId.Middle).Kind);
    }

    [Fact]
    public void Un_profil_avec_un_code_touche_impossible_revient_au_passthrough()
    {
        var profile = Profile.CreateDefault();
        profile.For(MouseButtonId.X2).Kind = ActionKind.Key;
        profile.For(MouseButtonId.X2).KeyCode = 9999;
        Assert.Null(profile.TrySave());

        var reloaded = Profile.Load();

        Assert.Equal(ActionKind.Passthrough, reloaded.For(MouseButtonId.X2).Kind);
    }

    [Fact]
    public void Un_profil_illisible_ne_bloque_pas_le_demarrage()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Profile.FilePath)!);
        File.WriteAllText(Profile.FilePath, "{ ceci n'est pas du JSON");

        var profile = Profile.Load();

        Assert.Equal(5, profile.Bindings.Count);
        Assert.All(profile.Bindings, b => Assert.False(b.IsActive));
    }
}
