using System.Text;
using System.Text.Json.Serialization;
using MouseRemapper.Native;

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

    /// <summary>Recopie l'action d'un autre remap sans toucher au déclencheur.</summary>
    public void CopyActionFrom(Remap other)
    {
        Kind = other.Kind;
        KeyCode = other.KeyCode;
        Ctrl = other.Ctrl;
        Alt = other.Alt;
        Shift = other.Shift;
        Win = other.Win;
        TargetButton = other.TargetButton;
    }

    /// <summary>Libellé lisible pour l'UI, ex. "Ctrl + Shift + A".</summary>
    public string Describe()
    {
        switch (Kind)
        {
            case ActionKind.Passthrough:
                return "— (comportement d'origine)";

            case ActionKind.Block:
                return "Désactivé (bouton avalé)";

            case ActionKind.MouseButton:
                return "Souris : " + Names.Button(TargetButton);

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
    public static readonly MouseButtonId[] AllButtons = Enum.GetValues<MouseButtonId>();

    public static string Button(MouseButtonId b) => b switch
    {
        MouseButtonId.Left => "M1 (clic gauche)",
        MouseButtonId.Right => "M2 (clic droit)",
        MouseButtonId.Middle => "M3 (clic molette)",
        MouseButtonId.X1 => "M4 (pouce arrière)",
        MouseButtonId.X2 => "M5 (pouce avant)",
        _ => b.ToString()
    };

    public static string ShortButton(MouseButtonId b) => "M" + (int)b;

    /// <summary>
    /// Nom affichable d'un virtual-key code.
    ///
    /// Les cas particuliers d'abord (Windows nomme mal les touches d'édition), puis on
    /// demande à Windows lui-même via GetKeyNameText : c'est le seul moyen d'afficher
    /// « ^ » plutôt que « Oem4 » sur un clavier AZERTY, et d'être correct sur les
    /// dispositions auxquelles on n'a pas pensé.
    /// </summary>
    public static string Key(int vk)
    {
        var k = (Keys)vk;

        switch (k)
        {
            case Keys.Space: return "Espace";
            case Keys.Return: return "Entrée";
            case Keys.Escape: return "Échap";
            case Keys.Back: return "Retour arrière";
            case Keys.Tab: return "Tab";
            case Keys.Left: return "←";
            case Keys.Right: return "→";
            case Keys.Up: return "↑";
            case Keys.Down: return "↓";
            case Keys.Prior: return "Page préc.";
            case Keys.Next: return "Page suiv.";
            case Keys.Home: return "Origine";
            case Keys.End: return "Fin";
            case Keys.Insert: return "Inser";
            case Keys.Delete: return "Suppr";
            case Keys.Apps: return "Menu contextuel";
            case Keys.LWin:
            case Keys.RWin: return "Win";
        }

        if (k is >= Keys.D0 and <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
        if (k is >= Keys.A and <= Keys.Z) return k.ToString();
        if (k is >= Keys.F1 and <= Keys.F24) return k.ToString();
        if (k is >= Keys.NumPad0 and <= Keys.NumPad9) return "Pavé " + (k - Keys.NumPad0);

        var fromWindows = FromLayout(vk);
        return string.IsNullOrWhiteSpace(fromWindows) ? k.ToString() : fromWindows;
    }

    private static string? FromLayout(int vk)
    {
        var scan = Win32.MapVirtualKey((uint)vk, Win32.MAPVK_VK_TO_VSC_EX);
        if (scan == 0) return null;

        // GetKeyNameText attend un lParam façon WM_KEYDOWN : scancode en bits 16-23,
        // bit 24 pour les touches étendues.
        var lParam = (int)((scan & 0xFF) << 16);
        if ((scan >> 8) == 0xE0) lParam |= 1 << 24;

        var buffer = new StringBuilder(64);
        return Win32.GetKeyNameText(lParam, buffer, buffer.Capacity) > 0 ? buffer.ToString() : null;
    }
}
