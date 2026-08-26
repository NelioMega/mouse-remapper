namespace MouseRemapper.Core;

/// <summary>D'où vient l'entrée observée.</summary>
public enum TraceSource
{
    Mouse,
    Keyboard
}

/// <summary>
/// Une ligne du panneau Diagnostic : un événement d'entrée tel qu'il est arrivé jusqu'à nous.
///
/// C'est un struct et il est rempli sans allocation ni appel bloquant, parce qu'il est
/// produit depuis le callback d'un hook bas niveau.
/// </summary>
public readonly struct InputTrace
{
    public InputTrace(TraceSource source, string label, bool injected, bool swallowed)
    {
        Moment = DateTime.Now;
        Source = source;
        Label = label;
        Injected = injected;
        Swallowed = swallowed;
    }

    public DateTime Moment { get; }
    public TraceSource Source { get; }

    /// <summary>Nom lisible de l'événement, ex. « M4 enfoncé » ou « Touche F13 relâchée ».</summary>
    public string Label { get; }

    /// <summary>Fabriquée par un logiciel (nous ou un autre) plutôt que par un vrai geste.</summary>
    public bool Injected { get; }

    /// <summary>Bloquée par nos soins et remplacée par autre chose.</summary>
    public bool Swallowed { get; }

    public string Describe()
    {
        var origine = Injected ? "injecté" : "physique";
        var sort = Swallowed ? "  → bloqué et remplacé" : "";
        var canal = Source == TraceSource.Mouse ? "souris" : "clavier";
        return $"{Moment:HH:mm:ss.fff}  [{canal}]  {Label}  ({origine}){sort}";
    }
}
