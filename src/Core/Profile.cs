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

    [JsonIgnore]
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MouseRemapper",
        "profile.json");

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

            // On complète les boutons absents du fichier (profil écrit par une version plus ancienne).
            foreach (MouseButtonId b in Enum.GetValues<MouseButtonId>())
            {
                loaded.For(b);
            }
            return loaded;
        }
        catch (Exception ex)
        {
            // Un profil corrompu ne doit pas empêcher l'app de démarrer.
            System.Diagnostics.Debug.WriteLine($"Profil illisible : {ex.Message}");
            return CreateDefault();
        }
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
    }
}
