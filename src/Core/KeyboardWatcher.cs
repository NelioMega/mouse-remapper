using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseRemapper.Native;

namespace MouseRemapper.Core;

/// <summary>
/// Hook clavier bas niveau, utilisé <b>uniquement</b> par le panneau Diagnostic et
/// <b>uniquement</b> tant que l'utilisateur l'a explicitement demandé.
///
/// Pourquoi une appli de remappage souris regarde-t-elle le clavier ? Parce que beaucoup de
/// souris « gaming » (Razer, Logitech…) laissent leur pilote convertir les boutons pouce en
/// frappes clavier avant que Windows ne voie quoi que ce soit. Dans ce cas M4 n'émet aucun
/// événement souris, et le seul moyen de le montrer à l'utilisateur est de regarder si une
/// touche arrive à la place.
///
/// Rien n'est jamais écrit sur disque, et le hook est retiré dès que le panneau se ferme.
/// </summary>
internal sealed class KeyboardWatcher : IDisposable
{
    private readonly Win32.HookProc _callback;  // gardé en champ : sinon le GC le ramasse
    private readonly Action<InputTrace> _sink;
    private IntPtr _hook = IntPtr.Zero;

    public KeyboardWatcher(Action<InputTrace> sink)
    {
        _sink = sink;
        _callback = HookCallback;
    }

    public bool IsRunning => _hook != IntPtr.Zero;

    public void Start()
    {
        if (IsRunning) return;
        _hook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _callback, Win32.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            Debug.WriteLine($"Hook clavier non installé, erreur {Marshal.GetLastWin32Error()}.");
        }
    }

    public void Stop()
    {
        if (!IsRunning) return;
        Win32.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var message = (int)wParam;
                var isDown = message is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
                var isUp = message is Win32.WM_KEYUP or Win32.WM_SYSKEYUP;

                if (isDown || isUp)
                {
                    var data = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
                    var injected = (data.flags & Win32.LLKHF_INJECTED) != 0
                                   || data.dwExtraInfo == Win32.InjectionSignature;

                    _sink(new InputTrace(
                        TraceSource.Keyboard,
                        $"Touche {Names.Key((int)data.vkCode)} {(isDown ? "enfoncée" : "relâchée")}",
                        injected,
                        swallowed: false));
                }
            }
            catch (Exception ex)
            {
                // Comme pour la souris : une exception qui remonte dans un hook bas niveau
                // fige les entrées de tout le système.
                Debug.WriteLine($"Hook clavier : {ex}");
            }
        }

        // On observe, on n'intercepte jamais : la frappe repart intacte.
        return Win32.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose() => Stop();
}
