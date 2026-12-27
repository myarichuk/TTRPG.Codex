using System.Collections.Concurrent;
using Codex.Core.Book;
using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Web.Book;

/// <summary>What a fetch of a draft's web addresses did: how many copies it made, what the draft keeps now, and what could not be fetched.</summary>
/// <param name="Changed">Copies were added or let go: the preview needs restyling. A fetch that changed nothing leaves it as it is.</param>
public sealed record BookWebReport(int Fetched, int Kept, long KeptBytes, IReadOnlyList<BookWebFailure> Failed, bool Changed);

/// <summary>
/// Keeps a draft's copies of the web addresses its stylesheet and its text name in step with them (docs/BOOK_EXPORT.md 41.14, 63): every address it
/// names that has no copy is fetched, the sheets those import are read for theirs, and a copy whose address the sheet no longer names is let go.
/// What to fetch is what <see cref="BookCss.Clean(string, out IReadOnlyList{string}, BookCssWeb?)"/> asked for and did not have, so the server
/// fetches exactly what the page would have written. Nothing is fetched while printing: the book prints from the copies.
/// <para>The stylesheet saves as the GM types, so a fetch for a draft gives way to the next one, and a failure is not remembered: the next save
/// tries that address again.</para>
/// </summary>
public sealed class BookDraftWebs(IBookDraftRepository store, BookWebFetcher fetcher, ILogger<BookDraftWebs> logger)
{
    private const int AtOnce = 4;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> running = new(StringComparer.Ordinal);

    /// <summary>Whether the stylesheet names any web address at all (a sheet that names none needs no fetch).</summary>
    public static bool NamesTheWeb(string css, BookCssWeb have)
    {
        BookCss.Clean(css, out _, have);
        return have.Used.Count > 0 || have.Files.Count > 0;
    }

    public Task<BookWebReport?> RefreshAsync(CampaignAccess dm, string edition, string language, string css, CancellationToken cancel) =>
        RefreshAsync($"{dm.CampaignId}/{edition}/{language}", () => store.WebAsync(dm, edition, language),
            (added, keep) => store.SaveWebAsync(dm, edition, language, added, keep), web => BookCss.Clean(css, out _, web), BookCssWeb.MaxTotalBytes, cancel);

    /// <summary>The same for a theme the GM brought in (docs/BOOK_EXPORT.md 41.22): its copies are kept with the theme, under the same bounds.</summary>
    public Task<BookWebReport?> RefreshThemeAsync(CampaignAccess dm, string themeKey, string css, CancellationToken cancel) =>
        RefreshAsync($"{dm.CampaignId}/theme/{themeKey}", () => store.ThemeWebAsync(dm, themeKey),
            (added, keep) => store.SaveThemeWebAsync(dm, themeKey, added, keep), web => BookCss.Clean(css, out _, web), BookCssWeb.MaxTotalBytes, cancel);

    /// <summary>The same for the pictures the draft's text names (docs/BOOK_EXPORT.md 63), kept apart from the stylesheet's copies.
    /// <paramref name="addresses"/> comes from the preview, whose renderer read the text: the one that will ask for the copies. An address that
    /// is not a whole https one is passed over.</summary>
    public Task<BookWebReport?> RefreshPicturesAsync(CampaignAccess dm, string edition, string language, IEnumerable<string> addresses, CancellationToken cancel)
    {
        var wanted = addresses.Where(a => BookCssWeb.Address(a, null) != null).Distinct(StringComparer.Ordinal).ToList();
        return RefreshAsync($"{dm.CampaignId}/{edition}/{language}/art", () => store.WebArtAsync(dm, edition, language),
            (added, keep) => store.SaveWebArtAsync(dm, edition, language, added, keep), web =>
            {
                foreach (var address in wanted) web.Want(address);
            }, BookCssWeb.MaxArtBytes, cancel);
    }

    // ask: asks the copies for every address the draft names (cleaning a stylesheet does), so what it had none of is what to fetch.
    private async Task<BookWebReport?> RefreshAsync(string key, Func<Task<BookCssWeb>> load,
        Func<IReadOnlyList<BookCssWebFile>, IReadOnlySet<string>, Task<BookDraftSave>> save, Action<BookCssWeb> ask, long most, CancellationToken cancel)
    {
        using var mine = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        running.AddOrUpdate(key, mine, (_, old) =>
        {
            try
            {
                old.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            return mine;
        });
        try
        {
            var have = await load();
            var files = have.Files.ToDictionary(f => f.Url, StringComparer.Ordinal);
            var tried = new HashSet<string>(StringComparer.Ordinal);
            var failed = new List<BookWebFailure>();
            var added = new List<BookCssWebFile>();
            // Each round finds what the sheets fetched in the last one import.
            for (var round = 0; round <= BookCssWeb.MaxImportDepth; round++)
            {
                var web = new BookCssWeb(files.Values);
                ask(web);
                var todo = web.Missing.Where(a => tried.Add(a.Url)).ToList();
                if (todo.Count == 0) break;
                foreach (var batch in todo.Chunk(AtOnce))
                {
                    mine.Token.ThrowIfCancellationRequested();
                    var room = most - files.Values.Sum(f => (long)f.Bytes.Length);
                    var results = await Task.WhenAll(batch.Select(a => files.Count + batch.Length > BookCssWeb.MaxFiles
                        ? Task.FromResult<(BookCssWebFile?, BookWebFailure?)>((null, new BookWebFailure(a.Url, BookWebProblem.Full)))
                        : fetcher.FetchAsync(a.Url, a.Kind, room, mine.Token)));
                    foreach (var (file, failure) in results)
                    {
                        if (file != null && files.Values.Sum(f => (long)f.Bytes.Length) + file.Bytes.Length > most)
                        {
                            failed.Add(new BookWebFailure(file.Url, BookWebProblem.Full));
                        }
                        else if (file != null)
                        {
                            files[file.Url] = file;
                            added.Add(file);
                        }
                        else if (failure != null)
                        {
                            failed.Add(failure);
                        }
                    }
                }
            }

            mine.Token.ThrowIfCancellationRequested();
            var final = new BookCssWeb(files.Values);
            ask(final);
            var keep = final.Used.Select(a => a.Url).ToHashSet(StringComparer.Ordinal);
            var kept = files.Values.Where(f => keep.Contains(f.Url)).ToList();
            var changed = added.Count > 0 || have.Files.Any(f => !keep.Contains(f.Url));
            if (changed)
            {
                var saved = await save(added.Where(f => keep.Contains(f.Url)).ToList(), keep);
                if (saved != BookDraftSave.Saved)
                {
                    logger.LogInformation("The book's web copies were not saved: {Result}", saved);
                    return null;
                }
            }

            return new BookWebReport(added.Count, kept.Count, kept.Sum(f => (long)f.Bytes.Length), failed, changed);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            running.TryRemove(new KeyValuePair<string, CancellationTokenSource>(key, mine));
        }
    }
}
