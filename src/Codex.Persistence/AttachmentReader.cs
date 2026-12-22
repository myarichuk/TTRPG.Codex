using Raven.Client.Documents;
using Raven.Client.Documents.Attachments;
using Raven.Client.Documents.Operations.Attachments;

namespace Codex.Persistence;

/// <summary>
/// Reads a document's attachments one after another. Each is a request of its own, and a session allows 30 of them, so a loop over
/// <c>session.Advanced.Attachments.GetAsync</c> throws on a document with more pictures than that (a book holds hundreds). These requests belong to no session.
/// </summary>
internal static class AttachmentReader
{
    /// <summary>Reads one attachment; the stream is open only while the callback runs, and comes straight from the database, not from memory.</summary>
    public delegate Task Read(string name, string contentType, Stream content);

    /// <summary>Every attachment of the document, or those <paramref name="include"/> names; none when the document does not exist. Returns how many were read.</summary>
    public static async Task<int> ForEachAsync(IDocumentStore store, string documentId, Read read, Func<string, bool>? include = null, CancellationToken ct = default)
    {
        List<string> names;
        using (var session = store.OpenAsyncSession())
        {
            if (await session.LoadAsync<object>(documentId, ct) is not { } document) return 0;
            names = session.Advanced.Attachments.GetNames(document).Select(a => a.Name).Where(n => include == null || include(n)).ToList();
        }

        return await ForEachAsync(store, documentId, names, read, ct);
    }

    /// <summary>The named attachments, in the order given; one that is not there is left out. Returns how many were read.</summary>
    public static async Task<int> ForEachAsync(IDocumentStore store, string documentId, IEnumerable<string> names, Read read, CancellationToken ct = default)
    {
        var count = 0;
        foreach (var name in names)
        {
            ct.ThrowIfCancellationRequested();
            using var stored = await store.Operations.SendAsync(new GetAttachmentOperation(documentId, name, AttachmentType.Document, null), token: ct);
            if (stored == null) continue;
            await read(name, stored.Details.ContentType, stored.Stream);
            count++;
        }

        return count;
    }
}
