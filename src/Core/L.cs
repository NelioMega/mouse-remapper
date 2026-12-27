using System.Runtime.InteropServices;

namespace MouseRemapper.Core;

/// <summary>Français sur un Windows en français, anglais partout ailleurs.</summary>
public static class L
{
    // On interroge Windows directement : avec InvariantGlobalization,
    // CultureInfo.CurrentUICulture ne donne pas la langue du système.
    [DllImport("kernel32.dll")]
    private static extern ushort GetUserDefaultUILanguage();

    private static readonly bool French = (GetUserDefaultUILanguage() & 0x3FF) == 0x0C;

    public static string T(string en, string fr) => French ? fr : en;
}
