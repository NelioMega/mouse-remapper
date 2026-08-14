using MouseRemapper.Native;

namespace MouseRemapper.Core;

/// <summary>
/// Fabrique les entrées de remplacement via SendInput.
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

    public static void SendKey(int vk, bool down)
    {
        var scan = (ushort)Win32.MapVirtualKey((uint)vk, Win32.MAPVK_VK_TO_VSC_EX);

        uint flags = Win32.KEYEVENTF_SCANCODE;
        if (!down) flags |= Win32.KEYEVENTF_KEYUP;
        if (Extended.Contains(vk) || (scan & 0xE000) == 0xE000) flags |= Win32.KEYEVENTF_EXTENDEDKEY;

        // Si Windows ne connaît pas de scancode pour cette touche, on retombe sur le virtual-key.
        if (scan == 0)
        {
            flags &= ~Win32.KEYEVENTF_SCANCODE;
        }

        var input = new Win32.INPUT
        {
            type = Win32.INPUT_KEYBOARD,
            U = new Win32.InputUnion
            {
                ki = new Win32.KEYBDINPUT
                {
                    wVk = (flags & Win32.KEYEVENTF_SCANCODE) != 0 ? (ushort)0 : (ushort)vk,
                    wScan = (ushort)(scan & 0xFF),
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = Win32.InjectionSignature
                }
            }
        };

        Win32.SendInput(1, new[] { input }, System.Runtime.InteropServices.Marshal.SizeOf<Win32.INPUT>());
    }

    public static void SendMouseButton(MouseButtonId button, bool down)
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
                return;
        }

        var input = new Win32.INPUT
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

        Win32.SendInput(1, new[] { input }, System.Runtime.InteropServices.Marshal.SizeOf<Win32.INPUT>());
    }
}
