using System.Text;
using System.Text.Json.Serialization;

namespace MouseRemapper.Core;

/// <summary>Les boutons de souris qu'on sait intercepter.</summary>
public enum MouseButtonId
{
    Left = 1,   // M1
    Right = 2,  // M2
    Middle = 3, // M3
    X1 = 4,     // M4 (pouce, "précédent")
    X2 = 5      // M5 (pouce, "suivant")
}

/// <summary>Ce qu'on envoie à la place du bouton d'origine.</summary>
public enum ActionKind
{
    /// <summary>Le bouton garde son comportement normal.</summary>
    Passthrough = 0,

    /// <summary>Le bouton est purement et simplement avalé.</summary>
    Block = 1,

    /// <summary>On envoie une touche clavier (avec ses modificateurs éventuels).</summary>
    Key = 2,

    /// <summary>On envoie un autre bouton de souris.</summary>
    MouseButton = 3
}

/// <summary>Une ligne de la table de remap. Sérialisée telle quelle dans le profil JSON.</summary>
public sealed class Remap
{
    public MouseButtonId Trigger { get; set; }

    public ActionKind Kind { get; set; } = ActionKind.Passthrough;

    /// <summary>Virtual-key code de la touche de sortie (voir <see cref="Keys"/>), si Kind == Key.</summary>
    public int KeyCode { get; set; }

    public bool Ctrl { get; set; }
    public bool Alt { get; set; }
    public bool Shift { get; set; }
    public bool Win { get; set; }

    /// <summary>Bouton de sortie, si Kind == MouseButton.</summary>
    public MouseButtonId TargetButton { get; set; } = MouseButtonId.Middle;

    [JsonIgnore]
    public bool IsActive => Kind != ActionKind.Passthrough;

    public Remap Clone() => (Remap)MemberwiseClone();

    /// <summary>Libellé lisible pour l'UI, ex. "Ctrl + Shift + A".</summary>
    public string Describe()
    {
        switch (Kind)
        {
            case ActionKind.Passthrough:
                return L.T("— (default behavior)", "— (comportement d'origine)");

            case ActionKind.Block:
                return L.T("Disabled (button blocked)", "Désactivé (bouton avalé)");

            case ActionKind.MouseButton:
                return L.T("Mouse: ", "Souris : ") + Names.Button(TargetButton);

            case ActionKind.Key:
                var sb = new StringBuilder();
                if (Ctrl) sb.Append("Ctrl + ");
                if (Alt) sb.Append("Alt + ");
                if (Shift) sb.Append("Shift + ");
                if (Win) sb.Append("Win + ");
                sb.Append(Names.Key(KeyCode));
                return sb.ToString();

            default:
                return "?";
        }
    }
}

public static class Names
{
    public static string Button(MouseButtonId b) => b switch
    {
        MouseButtonId.Left => L.T("M1 (left click)", "M1 (clic gauche)"),
        MouseButtonId.Right => L.T("M2 (right click)", "M2 (clic droit)"),
        MouseButtonId.Middle => L.T("M3 (wheel)", "M3 (molette)"),
        MouseButtonId.X1 => L.T("M4 (back thumb)", "M4 (pouce arrière)"),
        MouseButtonId.X2 => L.T("M5 (front thumb)", "M5 (pouce avant)"),
        _ => b.ToString()
    };

    public static string ShortButton(MouseButtonId b) => "M" + (int)b;

    /// <summary>Nom affichable d'un virtual-key code.</summary>
    public static string Key(int vk)
    {
        var k = (Keys)vk;
        return k switch
        {
            >= Keys.D0 and <= Keys.D9 => ((char)('0' + (k - Keys.D0))).ToString(),
            >= Keys.A and <= Keys.Z => k.ToString(),
            Keys.Space => L.T("Space", "Espace"),
            Keys.Return => L.T("Enter", "Entrée"),
            Keys.Escape => L.T("Esc", "Échap"),
            Keys.Back => L.T("Backspace", "Retour arrière"),
            Keys.Tab => "Tab",
            Keys.Left => "←",
            Keys.Right => "→",
            Keys.Up => "↑",
            Keys.Down => "↓",
            Keys.Prior => L.T("Page Up", "Page préc."),
            Keys.Next => L.T("Page Down", "Page suiv."),
            Keys.Oem3 => "²/&",
            _ => k.ToString()
        };
    }
}
