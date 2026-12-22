using Raven.Client.Documents.Session;
using Raven.Client.Exceptions;

namespace Codex.Persistence;

/// <summary>
/// The one write pattern for a document more than one writer touches (audit O1): load the stored
/// document, apply a small mutation to it, save under optimistic concurrency and, when another
/// writer got in between, reload and apply the mutation again. Callers never hand back a copy they
/// loaded earlier, so a save can only change the fields it names.
/// </summary>
internal static class RavenUpdate
{
    private const int MaxAttempts = 8;

    /// <summary>Applies <paramref name="mutate"/> to the stored document and returns it, or null when it does not exist.
    /// <paramref name="mutate"/> may run more than once (once per attempt), always against a fresh load.</summary>
    public static async Task<T?> RunAsync<T>(RavenDbService dbService, string id, Action<T> mutate) where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            using var session = dbService.Store.OpenAsyncSession();
            session.Advanced.UseOptimisticConcurrency = true;

            var document = await session.LoadAsync<T>(id);
            if (document == null)
            {
                return null;
            }

            mutate(document);
            try
            {
                await session.SaveChangesAsync();
                return document;
            }
            catch (ConcurrencyException) when (attempt < MaxAttempts)
            {
                // Someone else saved this document between our load and our save: go again.
            }
        }
    }

    /// <summary>As <see cref="RunAsync{T}(RavenDbService, string, Action{T})"/>, for a mutation that also needs the session (an attachment that goes with the change) or may refuse:
    /// it returns false to leave the document unsaved. Returns whether it was saved; false when it does not exist.</summary>
    public static async Task<bool> RunAsync<T>(RavenDbService dbService, string id, Func<IAsyncDocumentSession, T, Task<bool>> mutate) where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            using var session = dbService.Store.OpenAsyncSession();
            session.Advanced.UseOptimisticConcurrency = true;

            var document = await session.LoadAsync<T>(id);
            if (document == null || !await mutate(session, document))
            {
                return false;
            }

            try
            {
                await session.SaveChangesAsync();
                return true;
            }
            catch (ConcurrencyException) when (attempt < MaxAttempts)
            {
                // Someone else saved this document between our load and our save: go again.
            }
        }
    }

    /// <summary>As <see cref="RunAsync{T}(RavenDbService, string, Action{T})"/>, with the version (change vector) the document was loaded at passed to
    /// <paramref name="mutate"/>, which returns false to leave it unsaved. Returns the document with the version it was saved
    /// (or, unsaved, loaded) at, or null when it does not exist.</summary>
    public static async Task<(T Document, string? Version)?> RunVersionedAsync<T>(RavenDbService dbService, string id, Func<T, string?, bool> mutate) where T : class
    {
        for (var attempt = 1; ; attempt++)
        {
            using var session = dbService.Store.OpenAsyncSession();
            session.Advanced.UseOptimisticConcurrency = true;

            var document = await session.LoadAsync<T>(id);
            if (document == null)
            {
                return null;
            }

            if (!mutate(document, session.Advanced.GetChangeVectorFor(document)))
            {
                return (document, session.Advanced.GetChangeVectorFor(document));
            }

            try
            {
                await session.SaveChangesAsync();
                return (document, session.Advanced.GetChangeVectorFor(document));
            }
            catch (ConcurrencyException) when (attempt < MaxAttempts)
            {
                // Someone else saved this document between our load and our save: go again.
            }
        }
    }
}
