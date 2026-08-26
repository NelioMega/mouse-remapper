using System.Runtime.InteropServices;
using MouseRemapper.Native;

namespace MouseRemapper.Core;

/// <summary>
/// Fabrique les structures INPUT de remplacement. Ces méthodes sont <b>pures</b> : elles ne
/// parlent pas à Windows, elles se contentent de remplir des structs. C'est volontaire, car
/// elles tournent sur le thread du hook bas niveau, où le moindre appel bloquant est fatal
/// (voir <see cref="InputInjector"/>).
///
/// Détail qui compte : on envoie les touches en <b>scancode</b> et pas en virtual-key.
/// Beaucoup de jeux lisent le clavier via DirectInput / Raw Input et ignorent purement
/// et simplement les entrées virtual-key ; le scancode, lui, passe partout.
/// </summary>
internal static class InputSender
{
    /// <summary>Touches "étendues" : elles ont besoin du flag EXTENDEDKEY pour être correctes.</summary>
    private static readonly HashSet<int> Extended = new()
    {
        (int)Keys.Insert, (int)Keys.Delete, (int)Keys.Home, (int)Keys.End,
        (int)Keys.Prior, (int)Keys.Next,
        (int)Keys.Left, (int)Keys.Right, (int)Keys.Up, (int)Keys.Down,
        (int)Keys.NumLock, (int)Keys.Divide, (int)Keys.RControlKey, (int)Keys.RMenu,
        (int)Keys.PrintScreen, (int)Keys.LWin, (int)Keys.RWin, (int)Keys.Apps
    };

    public static Win32.INPUT BuildKey(int vk, bool down)
    {
        var scan = (ushort)Win32.MapVirtualKey((uint)vk, Win32.MAPVK_VK_TO_VSC_EX);

        uint flags = Win32.KEYEVENTF_SCANCODE;
        if (!down) flags |= Win32.KEYEVENTF_KEYUP;

        // MAPVK_VK_TO_VSC_EX renvoie 0xE0xx pour les touches étendues.
        if (Extended.Contains(vk) || (scan >> 8) == 0xE0) flags |= Win32.KEYEVENTF_EXTENDEDKEY;

        // Si Windows ne connaît pas de scancode pour cette touche, on retombe sur le virtual-key.
        if (scan == 0) flags &= ~Win32.KEYEVENTF_SCANCODE;

        var usesScancode = (flags & Win32.KEYEVENTF_SCANCODE) != 0;

        return new Win32.INPUT
        {
            type = Win32.INPUT_KEYBOARD,
            U = new Win32.InputUnion
            {
                ki = new Win32.KEYBDINPUT
                {
                    wVk = usesScancode ? (ushort)0 : (ushort)vk,
                    wScan = (ushort)(scan & 0xFF),
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = Win32.InjectionSignature
                }
            }
        };
    }

    public static bool TryBuildMouseButton(MouseButtonId button, bool down, out Win32.INPUT input)
    {
        uint flags;
        uint data = 0;

        switch (button)
        {
            case MouseButtonId.Left:
                flags = down ? Win32.MOUSEEVENTF_LEFTDOWN : Win32.MOUSEEVENTF_LEFTUP;
                break;
            case MouseButtonId.Right:
                flags = down ? Win32.MOUSEEVENTF_RIGHTDOWN : Win32.MOUSEEVENTF_RIGHTUP;
                break;
            case MouseButtonId.Middle:
                flags = down ? Win32.MOUSEEVENTF_MIDDLEDOWN : Win32.MOUSEEVENTF_MIDDLEUP;
                break;
            case MouseButtonId.X1:
                flags = down ? Win32.MOUSEEVENTF_XDOWN : Win32.MOUSEEVENTF_XUP;
                data = Win32.XBUTTON1;
                break;
            case MouseButtonId.X2:
                flags = down ? Win32.MOUSEEVENTF_XDOWN : Win32.MOUSEEVENTF_XUP;
                data = Win32.XBUTTON2;
                break;
            default:
                input = default;
                return false;
        }

        input = new Win32.INPUT
        {
            type = Win32.INPUT_MOUSE,
            U = new Win32.InputUnion
            {
                mi = new Win32.MOUSEINPUT
                {
                    dx = 0,
                    dy = 0,
                    mouseData = data,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = Win32.InjectionSignature
                }
            }
        };
        return true;
    }
}
