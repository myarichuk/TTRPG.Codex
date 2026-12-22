namespace Codex.Runtime;

/// <summary>A command changed the table, but some of what it changed could not be written to the store. Not a refusal: the change stands at the table and
/// every console shows it, and what is unsaved is written with the next command, so doing it again would do it twice. The store's own error is the
/// <see cref="Exception.InnerException"/>.</summary>
public sealed class TableNotSavedException(Exception inner)
    : Exception("The change was made at the table but could not be saved; it will be saved with the next change.", inner);

/// <summary>The table takes no more commands: it was ended, or left idle and put away. An <see cref="InvalidOperationException"/>, as the runtime always
/// answered then.</summary>
public sealed class TableClosedException() : InvalidOperationException("Campaign runtime is no longer accepting commands.");
