using System.Text.Json;
using System.Text.Json.Serialization;

namespace MouseRemapper.Core;

/// <summary>
/// L'ensemble des remaps, plus le chargement / la sauvegarde sur disque.
/// Le fichier vit dans %AppData%\MouseRemapper\profile.json.
/// </summary>
public sealed class Profile
{
    public List<Remap> Bindings { get; set; } = new();

    /// <summary>Le remap est-il actif au démarrage ?</summary>
    public bool EnabledOnStart { get; set; } = true;

    /// <summary>
    /// Fermer la fenêtre réduit dans la zone de notification au lieu de quitter.
    /// Décoché, la croix quitte pour de bon.
    /// </summary>
    public bool MinimizeToTrayOnClose { get; set; } = true;

    /// <summary>Déjà expliqué une fois à l'utilisateur que la croix ne quitte pas ?</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>
    /// Où vit le profil. Redirigeable — c'est ce qui permet aux tests d'écrire dans un dossier
    /// jetable au lieu d'écraser les assignations réelles de l'utilisateur.
    /// </summary>
    internal static string StorageDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MouseRemapper");

    [JsonIgnore]
    public static string FilePath => Path.Combine(StorageDirectory, "profile.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Un profil neuf : les cinq boutons présents, tous en passthrough.</summary>
    public static Profile CreateDefault()
    {
        var p = new Profile();
        foreach (MouseButtonId b in Enum.GetValues<MouseButtonId>())
        {
            p.Bindings.Add(new Remap { Trigger = b });
        }
        return p;
    }

    public Remap For(MouseButtonId button)
    {
        var found = Bindings.FirstOrDefault(b => b.Trigger == button);
        if (found is null)
        {
            found = new Remap { Trigger = button };
            Bindings.Add(found);
        }
        return found;
    }

    public static Profile Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return CreateDefault();

            var json = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<Profile>(json, JsonOptions);
            if (loaded is null) return CreateDefault();

            loaded.Sanitize();
            return loaded;
        }
        catch (Exception ex)
        {
            // Un profil corrompu ne doit pas empêcher l'app de démarrer.
            System.Diagnostics.Debug.WriteLine($"Profil illisible : {ex.Message}");
            return CreateDefault();
        }
    }

    /// <summary>
    /// Remet d'aplomb un profil venu du disque : boutons manquants, doublons, et surtout
    /// les combinaisons absurdes qu'une version plus ancienne a pu écrire.
    /// </summary>
    private void Sanitize()
    {
        // Un fichier trafiqué à la main peut contenir deux lignes pour le même bouton :
        // la seconde serait invisible dans l'UI mais bien présente dans le fichier.
        var seen = new HashSet<MouseButtonId>();
        Bindings.RemoveAll(b => !Enum.IsDefined(b.Trigger) || !seen.Add(b.Trigger));

        foreach (var binding in Bindings)
        {
            if (!Enum.IsDefined(binding.Kind)) binding.Kind = ActionKind.Passthrough;

            if (binding.Kind == ActionKind.MouseButton)
            {
                // Cible invalide, ou bouton remappé sur lui-même : retour au comportement d'origine.
                if (!Enum.IsDefined(binding.TargetButton) || binding.TargetButton == binding.Trigger)
                {
                    binding.Kind = ActionKind.Passthrough;
                }
            }
            else if (binding.Kind == ActionKind.Key && binding.KeyCode is <= 0 or > 255)
            {
                binding.Kind = ActionKind.Passthrough;
            }
        }

        // On complète les boutons absents (profil écrit par une version plus ancienne).
        foreach (MouseButtonId b in Enum.GetValues<MouseButtonId>())
        {
            For(b);
        }

        Bindings.Sort((a, b) => a.Trigger.CompareTo(b.Trigger));
    }

    /// <summary>
    /// Écriture atomique : on passe par un fichier temporaire puis on remplace. Une coupure
    /// de courant au mauvais moment laissait sinon un profile.json tronqué, donc illisible,
    /// et l'utilisateur perdait toutes ses assignations.
    /// </summary>
    /// <returns>null si tout s'est bien passé, sinon le message d'erreur à afficher.</returns>
    public string? TrySave()
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);

            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));

            if (File.Exists(FilePath))
            {
                File.Replace(temp, FilePath, destinationBackupFileName: null);
            }
            else
            {
                File.Move(temp, FilePath);
            }

            return null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Sauvegarde impossible : {ex}");
            return ex.Message;
        }
    }
}
