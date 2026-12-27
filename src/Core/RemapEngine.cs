using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseRemapper.Native;

namespace MouseRemapper.Core;

/// <summary>
/// Le cœur du programme : un hook souris bas niveau (WH_MOUSE_LL) qui intercepte les
/// boutons, décide de les avaler ou non, et envoie l'entrée de remplacement.
///
/// Trois règles de survie, toutes appliquées dans <see cref="HookCallback"/> :
///   1. on ignore ce qu'on a nous-mêmes injecté, sinon boucle infinie ;
///   2. on laisse toujours passer les clics qui atterrissent sur nos propres fenêtres,
///      sinon remapper M1 rend l'app impossible à piloter ;
///   3. on retient ce qui a été enfoncé pour toujours relâcher la bonne chose, même si
///      le profil change entre l'appui et le relâchement.
/// </summary>
public sealed class RemapEngine : IDisposable
{
    private readonly Win32.HookProc _callback;   // gardé en champ : sinon le GC le ramasse
    private IntPtr _hookHandle = IntPtr.Zero;
    private readonly uint _ownProcessId;

    /// <summary>Ce qui est actuellement enfoncé, par bouton déclencheur.</summary>
    private readonly Dictionary<MouseButtonId, Remap> _held = new();

    private Profile _profile = Profile.CreateDefault();
    private bool _enabled = true;

    /// <summary>Levé quand l'état actif/inactif change (kill-switch, UI…).</summary>
    public event Action<bool>? EnabledChanged;

    public RemapEngine()
    {
        _callback = HookCallback;
        _ownProcessId = (uint)Environment.ProcessId;
    }

    public bool IsRunning => _hookHandle != IntPtr.Zero;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (!value) ReleaseAllHeld();
            EnabledChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Vrai pendant qu'une boîte "appuie sur une touche" est ouverte : le hook laisse
    /// alors tout passer pour que l'utilisateur puisse cliquer normalement.
    /// </summary>
    public bool CaptureMode { get; set; }

    public void SetProfile(Profile profile)
    {
        _profile = profile;
    }

    public void Start()
    {
        if (IsRunning) return;

        var module = Win32.GetModuleHandle(null);
        _hookHandle = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _callback, module, 0);

        if (_hookHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                L.T("Could not install the mouse hook (error ", "Impossible d'installer le hook souris (erreur ") + Marshal.GetLastWin32Error() + ").");
        }
    }

    public void Stop()
    {
        ReleaseAllHeld();
        if (!IsRunning) return;
        Win32.UnhookWindowsHookEx(_hookHandle);
        _hookHandle = IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return Win32.CallNextHookEx(_hookHandle, nCode, wParam, lParam);

        try
        {
            if (ShouldSwallow(wParam, lParam))
            {
                return new IntPtr(1);
            }
        }
        catch (Exception ex)
        {
            // Une exception qui remonte dans un hook bas niveau fige la souris de tout
            // le système. On avale, on laisse passer l'événement, et on continue.
            Debug.WriteLine($"Hook: {ex}");
        }

        return Win32.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    /// <returns>true si l'événement d'origine doit être bloqué.</returns>
    private bool ShouldSwallow(IntPtr wParam, IntPtr lParam)
    {
        var data = Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam);

        // Règle 1 : nos propres entrées ne repassent jamais dans le moulin.
        if (data.dwExtraInfo == Win32.InjectionSignature) return false;
        if ((data.flags & Win32.LLMHF_INJECTED) != 0) return false;

        if (!TryDecode((int)wParam, data.mouseData, out var button, out var isDown)) return false;

        // Un relâchement en attente doit être honoré même si le remap vient d'être coupé,
        // sinon on laisse une touche coincée en position enfoncée.
        if (!isDown && _held.TryGetValue(button, out var pending))
        {
            _held.Remove(button);
            Emit(pending, down: false);
            return true;
        }

        if (!_enabled || CaptureMode) return false;

        // Règle 2 : on ne se tire pas une balle dans le pied en avalant les clics sur notre UI.
        if (IsOverOwnWindow(data.pt)) return false;

        var remap = _profile.For(button);
        if (!remap.IsActive) return false;

        if (isDown)
        {
            if (remap.Kind == ActionKind.Block) return true;

            // Règle 3 : on fige la copie du remap au moment de l'appui.
            var snapshot = remap.Clone();
            _held[button] = snapshot;
            Emit(snapshot, down: true);
            return true;
        }

        // Relâchement sans appui enregistré (ex. le bouton était déjà enfoncé quand on a
        // activé le remap) : on avale quand même pour rester cohérent.
        return remap.Kind == ActionKind.Block;
    }

    private static void Emit(Remap remap, bool down)
    {
        switch (remap.Kind)
        {
            case ActionKind.Key:
                if (down)
                {
                    if (remap.Ctrl) InputSender.SendKey((int)Keys.ControlKey, true);
                    if (remap.Alt) InputSender.SendKey((int)Keys.Menu, true);
                    if (remap.Shift) InputSender.SendKey((int)Keys.ShiftKey, true);
                    if (remap.Win) InputSender.SendKey((int)Keys.LWin, true);
                    InputSender.SendKey(remap.KeyCode, true);
                }
                else
                {
                    InputSender.SendKey(remap.KeyCode, false);
                    if (remap.Win) InputSender.SendKey((int)Keys.LWin, false);
                    if (remap.Shift) InputSender.SendKey((int)Keys.ShiftKey, false);
                    if (remap.Alt) InputSender.SendKey((int)Keys.Menu, false);
                    if (remap.Ctrl) InputSender.SendKey((int)Keys.ControlKey, false);
                }
                break;

            case ActionKind.MouseButton:
                InputSender.SendMouseButton(remap.TargetButton, down);
                break;
        }
    }

    private void ReleaseAllHeld()
    {
        if (_held.Count == 0) return;
        foreach (var pair in _held.ToList())
        {
            Emit(pair.Value, down: false);
        }
        _held.Clear();
    }

    private bool IsOverOwnWindow(Win32.POINT pt)
    {
        var hwnd = Win32.WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) return false;
        Win32.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == _ownProcessId;
    }

    private static bool TryDecode(int message, uint mouseData, out MouseButtonId button, out bool isDown)
    {
        switch (message)
        {
            case Win32.WM_LBUTTONDOWN: button = MouseButtonId.Left; isDown = true; return true;
            case Win32.WM_LBUTTONUP: button = MouseButtonId.Left; isDown = false; return true;
            case Win32.WM_RBUTTONDOWN: button = MouseButtonId.Right; isDown = true; return true;
            case Win32.WM_RBUTTONUP: button = MouseButtonId.Right; isDown = false; return true;
            case Win32.WM_MBUTTONDOWN: button = MouseButtonId.Middle; isDown = true; return true;
            case Win32.WM_MBUTTONUP: button = MouseButtonId.Middle; isDown = false; return true;

            case Win32.WM_XBUTTONDOWN:
            case Win32.WM_XBUTTONUP:
                // Le numéro du bouton pouce est dans le mot de poids fort de mouseData.
                var which = (int)(mouseData >> 16);
                button = which == Win32.XBUTTON2 ? MouseButtonId.X2 : MouseButtonId.X1;
                isDown = message == Win32.WM_XBUTTONDOWN;
                return true;

            default:
                button = default;
                isDown = false;
                return false;
        }
    }

    public void Dispose() => Stop();
}
