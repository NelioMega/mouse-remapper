using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseRemapper.Native;

namespace MouseRemapper.Core;

/// <summary>
/// Le cœur du programme : un hook souris bas niveau (WH_MOUSE_LL) qui intercepte les
/// boutons, décide de les avaler ou non, et demande l'entrée de remplacement.
///
/// Règles de survie, toutes appliquées dans <see cref="Decide"/> :
///   1. on ignore ce qu'on a nous-mêmes injecté, sinon boucle infinie ;
///   2. on laisse toujours passer les clics qui atterrissent sur nos propres fenêtres,
///      sinon remapper M1 rend l'app impossible à piloter ;
///   3. on retient ce qui a été enfoncé pour toujours relâcher la bonne chose, même si
///      le profil change entre l'appui et le relâchement ;
///   4. le callback ne fait <b>aucun</b> appel bloquant — l'injection part dans une file
///      traitée par <see cref="InputInjector"/>. Un hook lent est désactivé par Windows.
/// </summary>
public sealed class RemapEngine : IDisposable
{
    /// <summary>Au-delà de ce silence alors que la souris bouge, on considère le hook mort.</summary>
    private static readonly TimeSpan SilenceBeforeRevival = TimeSpan.FromSeconds(3);

    private const int SlotCount = 6; // les MouseButtonId vont de 1 à 5

    private readonly Win32.HookProc _callback;   // gardé en champ : sinon le GC le ramasse
    private readonly uint _ownProcessId;
    private readonly InputInjector _injector;
    private readonly object _gate = new();

    private IntPtr _hookHandle = IntPtr.Zero;

    /// <summary>Table plate indexée par (int)MouseButtonId : lue par le hook sans allocation.</summary>
    private Remap?[] _lookup = new Remap?[SlotCount];

    /// <summary>Ce qui est actuellement enfoncé, par bouton déclencheur.</summary>
    private readonly Remap?[] _held = new Remap?[SlotCount];

    private volatile bool _enabled = true;
    private long _lastEventTicks = Environment.TickCount64;
    private Win32.POINT _lastCursor;

    /// <summary>Levé quand l'état actif/inactif change (kill-switch, UI…).</summary>
    public event Action<bool>? EnabledChanged;

    /// <summary>Levé quand le chien de garde a dû réinstaller le hook.</summary>
    public event Action? HookRevived;

    /// <summary>Nombre de réinstallations depuis le démarrage — affiché en diagnostic.</summary>
    public int RevivalCount { get; private set; }

    /// <summary>
    /// Le panneau Diagnostic est-il ouvert ? Tant qu'il ne l'est pas, l'observation ne coûte
    /// rien du tout : un test de booléen dans le callback, et c'est tout.
    /// </summary>
    public bool Observing { get; set; }

    private readonly ConcurrentQueue<InputTrace> _traces = new();
    private int _traceCount;

    /// <summary>Dépose une ligne pour le panneau Diagnostic. Ne bloque jamais, ne grossit pas sans fin.</summary>
    internal void Record(InputTrace trace)
    {
        // Si personne ne vide la file (panneau figé, fermé brutalement…), on cesse d'empiler.
        if (Volatile.Read(ref _traceCount) > 2000) return;
        Interlocked.Increment(ref _traceCount);
        _traces.Enqueue(trace);
    }

    /// <summary>Retire la plus ancienne ligne observée, s'il y en a une.</summary>
    public bool TryReadTrace(out InputTrace trace)
    {
        if (!_traces.TryDequeue(out trace)) return false;
        Interlocked.Decrement(ref _traceCount);
        return true;
    }

    /// <summary>
    /// Sonde « ce point est-il sur une de nos fenêtres ? ». C'est un champ et non un appel
    /// direct pour que les tests puissent la neutraliser : hors session interactive, il n'y a
    /// pas de vraie fenêtre sous le curseur.
    /// </summary>
    internal Func<Win32.POINT, bool> OwnWindowProbe { get; set; }

    public RemapEngine() : this(null) { }

    internal RemapEngine(InputInjector? injector)
    {
        _callback = HookCallback;
        _ownProcessId = (uint)Environment.ProcessId;
        _injector = injector ?? new InputInjector();
        OwnWindowProbe = IsOverOwnWindow;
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
    /// Vrai pendant qu'une boîte « appuie sur une touche » est ouverte : le hook laisse
    /// alors tout passer pour que l'utilisateur puisse cliquer normalement.
    /// </summary>
    public bool CaptureMode { get; set; }

    /// <summary>
    /// Publie une table de correspondance figée. Le hook ne touche jamais au <see cref="Profile"/>
    /// lui-même : celui-ci est une List que l'UI modifie, et la parcourir depuis le hook
    /// pendant une édition finirait en corruption.
    /// </summary>
    public void SetProfile(Profile profile)
    {
        var table = new Remap?[SlotCount];
        foreach (var binding in profile.Bindings)
        {
            var slot = (int)binding.Trigger;
            if (slot is <= 0 or >= SlotCount) continue;
            if (!binding.IsActive) continue;

            // Remapper un bouton sur lui-même n'a aucun sens et provoquerait un aller-retour
            // permanent entre le hook et l'injection. On le traite comme un passthrough.
            if (binding.Kind == ActionKind.MouseButton && binding.TargetButton == binding.Trigger) continue;

            table[slot] = binding.Clone();
        }

        Volatile.Write(ref _lookup, table);
    }

    public void Start()
    {
        if (IsRunning) return;

        var module = Win32.GetModuleHandle(null);
        _hookHandle = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _callback, module, 0);

        if (_hookHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "Impossible d'installer le hook souris (erreur " + Marshal.GetLastWin32Error() + ").");
        }

        Interlocked.Exchange(ref _lastEventTicks, Environment.TickCount64);
        Win32.GetCursorPos(out _lastCursor);
    }

    public void Stop()
    {
        ReleaseAllHeld();
        if (!IsRunning) return;
        Win32.UnhookWindowsHookEx(_hookHandle);
        _hookHandle = IntPtr.Zero;
    }

    /// <summary>
    /// Chien de garde, à appeler périodiquement <b>depuis le thread qui a installé le hook</b>.
    ///
    /// Windows retire silencieusement un hook bas niveau qui a dépassé son budget de temps
    /// une fois de trop : l'appli continue de tourner, le statut reste au vert, et plus rien
    /// ne marche. Le seul symptôme observable, c'est qu'on ne reçoit plus d'événement alors
    /// que le curseur, lui, bouge toujours.
    /// </summary>
    /// <returns>true si le hook a dû être réinstallé.</returns>
    public bool EnsureAlive()
    {
        if (!IsRunning) return TryRevive();

        if (!Win32.GetCursorPos(out var cursor)) return false;

        var moved = cursor.x != _lastCursor.x || cursor.y != _lastCursor.y;
        _lastCursor = cursor;
        if (!moved) return false;

        var silence = Environment.TickCount64 - Interlocked.Read(ref _lastEventTicks);
        if (silence < SilenceBeforeRevival.TotalMilliseconds) return false;

        Debug.WriteLine($"Hook muet depuis {silence} ms alors que la souris bouge : réinstallation.");
        Stop();
        return TryRevive();
    }

    private bool TryRevive()
    {
        try
        {
            Start();
            RevivalCount++;
            HookRevived?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Réinstallation impossible : {ex.Message}");
            return false;
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // Le tout premier geste : dater l'événement, c'est ce qui alimente EnsureAlive.
        Interlocked.Exchange(ref _lastEventTicks, Environment.TickCount64);

        if (nCode < 0) return Win32.CallNextHookEx(_hookHandle, nCode, wParam, lParam);

        try
        {
            var message = (int)wParam;

            // Le déplacement est de très loin l'événement le plus fréquent : on sort avant
            // même de payer le marshalling de la structure.
            if (message != Win32.WM_MOUSEMOVE)
            {
                var data = Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam);
                if (Decide(message, in data)) return new IntPtr(1);
            }
        }
        catch (Exception ex)
        {
            // Une exception qui remonte dans un hook bas niveau fige la souris de tout
            // le système. On avale, on laisse passer l'événement, et on continue.
            Debug.WriteLine($"Hook : {ex}");
        }

        return Win32.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    /// <returns>true si l'événement d'origine doit être bloqué.</returns>
    internal bool Decide(int message, in Win32.MSLLHOOKSTRUCT data)
    {
        if (!TryDecode(message, in data, out var button, out var isDown)) return false;

        var injected = data.dwExtraInfo == Win32.InjectionSignature
                       || (data.flags & Win32.LLMHF_INJECTED) != 0;

        var swallowed = Resolve(button, isDown, injected, data.pt);

        // Le panneau Diagnostic veut voir *tout* ce qui arrive, y compris ce qu'on laisse
        // passer et ce qu'on a nous-mêmes injecté : c'est précisément l'absence d'une ligne
        // attendue qui renseigne l'utilisateur.
        if (Observing)
        {
            Record(new InputTrace(TraceSource.Mouse,
                $"{Names.ShortButton(button)} {(isDown ? "enfoncé" : "relâché")}", injected, swallowed));
        }

        return swallowed;
    }

    private bool Resolve(MouseButtonId button, bool isDown, bool injected, Win32.POINT pt)
    {
        // Règle 1 : nos propres entrées ne repassent jamais dans le moulin.
        if (injected) return false;

        var slot = (int)button;

        lock (_gate)
        {
            // Règle 3 : un relâchement en attente doit être honoré même si le remap vient
            // d'être coupé, sinon on laisse une touche coincée en position enfoncée.
            if (!isDown && _held[slot] is { } pending)
            {
                _held[slot] = null;
                Send(pending, down: false);
                return true;
            }
        }

        if (!_enabled || CaptureMode) return false;

        var remap = Volatile.Read(ref _lookup)[slot];
        if (remap is null) return false;

        // Règle 2 : on ne se tire pas une balle dans le pied en avalant les clics sur notre UI.
        // Volontairement placé après le test ci-dessus : c'est le seul appel un peu coûteux du
        // callback, inutile de le payer sur chaque clic d'un bouton non remappé.
        if (OwnWindowProbe(pt)) return false;

        if (!isDown)
        {
            // Relâchement sans appui enregistré (le bouton était déjà enfoncé quand le remap
            // a été activé) : on avale quand même pour rester cohérent.
            return remap.Kind == ActionKind.Block;
        }

        if (remap.Kind == ActionKind.Block) return true;

        lock (_gate)
        {
            _held[slot] = remap;
            Send(remap, down: true);
        }
        return true;
    }

    /// <summary>Construit le lot d'INPUT et le confie au thread d'injection. Ne bloque pas.</summary>
    private void Send(Remap remap, bool down)
    {
        switch (remap.Kind)
        {
            case ActionKind.Key:
            {
                var count = 1;
                if (remap.Ctrl) count++;
                if (remap.Alt) count++;
                if (remap.Shift) count++;
                if (remap.Win) count++;

                var batch = new Win32.INPUT[count];
                var i = 0;

                if (down)
                {
                    if (remap.Ctrl) batch[i++] = InputSender.BuildKey((int)Keys.ControlKey, true);
                    if (remap.Alt) batch[i++] = InputSender.BuildKey((int)Keys.Menu, true);
                    if (remap.Shift) batch[i++] = InputSender.BuildKey((int)Keys.ShiftKey, true);
                    if (remap.Win) batch[i++] = InputSender.BuildKey((int)Keys.LWin, true);
                    batch[i] = InputSender.BuildKey(remap.KeyCode, true);
                }
                else
                {
                    // Relâchement en ordre inverse : les modificateurs partent en dernier.
                    batch[i++] = InputSender.BuildKey(remap.KeyCode, false);
                    if (remap.Win) batch[i++] = InputSender.BuildKey((int)Keys.LWin, false);
                    if (remap.Shift) batch[i++] = InputSender.BuildKey((int)Keys.ShiftKey, false);
                    if (remap.Alt) batch[i++] = InputSender.BuildKey((int)Keys.Menu, false);
                    if (remap.Ctrl) batch[i] = InputSender.BuildKey((int)Keys.ControlKey, false);
                }

                _injector.Enqueue(batch);
                break;
            }

            case ActionKind.MouseButton:
                if (InputSender.TryBuildMouseButton(remap.TargetButton, down, out var input))
                {
                    _injector.Enqueue(new[] { input });
                }
                break;
        }
    }

    /// <summary>Relâche tout ce qui est encore enfoncé. Idempotent, appelable de n'importe où.</summary>
    public void ReleaseAllHeld()
    {
        lock (_gate)
        {
            for (var slot = 0; slot < SlotCount; slot++)
            {
                if (_held[slot] is not { } remap) continue;
                _held[slot] = null;
                Send(remap, down: false);
            }
        }
    }

    private bool IsOverOwnWindow(Win32.POINT pt)
    {
        var hwnd = Win32.WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) return false;
        Win32.GetWindowThreadProcessId(hwnd, out var pid);
        return pid == _ownProcessId;
    }

    private static bool TryDecode(int message, in Win32.MSLLHOOKSTRUCT data,
        out MouseButtonId button, out bool isDown)
    {
        button = default;

        bool isX;
        switch (message)
        {
            case Win32.WM_LBUTTONDOWN: button = MouseButtonId.Left; isDown = true; isX = false; break;
            case Win32.WM_LBUTTONUP: button = MouseButtonId.Left; isDown = false; isX = false; break;
            case Win32.WM_RBUTTONDOWN: button = MouseButtonId.Right; isDown = true; isX = false; break;
            case Win32.WM_RBUTTONUP: button = MouseButtonId.Right; isDown = false; isX = false; break;
            case Win32.WM_MBUTTONDOWN: button = MouseButtonId.Middle; isDown = true; isX = false; break;
            case Win32.WM_MBUTTONUP: button = MouseButtonId.Middle; isDown = false; isX = false; break;
            case Win32.WM_XBUTTONDOWN: isDown = true; isX = true; break;
            case Win32.WM_XBUTTONUP: isDown = false; isX = true; break;
            default: isDown = false; return false;
        }

        if (isX)
        {
            // Le numéro du bouton pouce est dans le mot de poids fort de mouseData.
            var which = (int)(data.mouseData >> 16);
            button = which == Win32.XBUTTON2 ? MouseButtonId.X2 : MouseButtonId.X1;
        }

        return true;
    }

    public void Dispose()
    {
        Stop();
        // Les relâchements qui viennent d'être empilés doivent partir avant qu'on ferme :
        // sinon on quitte en laissant une touche enfoncée chez l'utilisateur.
        _injector.Flush(TimeSpan.FromMilliseconds(500));
        _injector.Dispose();
    }
}
