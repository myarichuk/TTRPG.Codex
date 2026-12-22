using System.Runtime.InteropServices;

namespace Codex.Launcher;

/// <summary>Turns a logout, a shutdown or <c>kill</c> into a clean quit.</summary>
internal sealed class QuitSignals : IDisposable
{
    // Kept for as long as this object is: a collected registration unregisters itself.
    private readonly List<PosixSignalRegistration> registrations = new();

    public QuitSignals(Action quit, params PosixSignal[] signals)
    {
        foreach (var signal in signals)
        {
            registrations.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                quit();
            }));
        }
    }

    public void Dispose()
    {
        foreach (var registration in registrations) registration.Dispose();
        registrations.Clear();
    }
}
