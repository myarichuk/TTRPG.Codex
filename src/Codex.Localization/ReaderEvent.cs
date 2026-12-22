using System.Globalization;

namespace Codex.Localization;

/// <summary>
/// An event that open pages of different people listen to. A plain event runs its handlers in the language of whoever raised it, and a page
/// that redraws from one then takes that language: a GM reading Hebrew turned every player's page Hebrew. This one remembers the language each
/// handler was added in, its reader's, and calls it in that. Use it behind any event one person's action raises on another's page:
/// <code>
/// private readonly ReaderEvent&lt;Action&lt;string&gt;&gt; _changed = new();
/// public event Action&lt;string&gt;? Changed { add => _changed.Add(value); remove => _changed.Remove(value); }
/// _changed.Raise(handler => handler(id));
/// </code>
/// </summary>
public sealed class ReaderEvent<THandler> where THandler : Delegate
{
    private sealed record Listener(THandler Handler, CultureInfo Culture, CultureInfo UICulture);

    private readonly object _gate = new();
    private volatile Listener[] _listeners = [];

    /// <summary>How many handlers are listening now.</summary>
    public int Count => _listeners.Length;

    public void Add(THandler? handler)
    {
        if (handler == null) return;
        var listener = new Listener(handler, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        lock (_gate) _listeners = [.. _listeners, listener];
    }

    /// <summary>Removes the handler added last, as a plain event does; one that isn't there is ignored.</summary>
    public void Remove(THandler? handler)
    {
        lock (_gate)
        {
            var index = Array.FindLastIndex(_listeners, l => l.Handler.Equals(handler));
            if (index >= 0) _listeners = [.. _listeners[..index], .. _listeners[(index + 1)..]];
        }
    }

    /// <summary>Calls every handler in the order they were added, each in its own language. As with a plain event, one that throws stops the rest.</summary>
    public void Raise(Action<THandler> call)
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            foreach (var listener in _listeners)
            {
                (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (listener.Culture, listener.UICulture);
                call(listener.Handler);
            }
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }
}
