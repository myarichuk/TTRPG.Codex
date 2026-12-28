using System.Text.Json;
using System.Text.Json.Serialization;
using Codex.Plugin.Abstractions;

namespace Codex.Rules.Systems;

/// <summary>One system a release offers as an archive, as <c>systems.json</c> lists it.</summary>
/// <param name="File">The archive's file name, beside <c>systems.json</c> (<c>system-&lt;id&gt;-&lt;version&gt;.zip</c>).</param>
/// <param name="Size">The archive's size in bytes.</param>
/// <param name="Sha256">The archive's SHA-256, lower-case hex.</param>
/// <param name="LicenseUrl">Link to the licence's legal text.</param>
/// <param name="Attribution">The credit the licensor requires, word for word.</param>
/// <param name="Languages">The languages the system's own labels come in, English first. The entries' text may have fewer.</param>
/// <param name="Contents">How many Library entries of each type the archive holds, by type id.</param>
/// <param name="ContentHash">What the system's files are (<see cref="SystemArchive.ContentHash"/>), so a server can tell an older copy of it
/// even when nobody raised its version. A list from before 2026-12-28 has none.</param>
public sealed record SystemCatalogEntry(
    string Id,
    string Name,
    string Version,
    string? Description,
    string? License,
    string? Compatibility,
    bool Scripts,
    string File,
    long Size,
    string Sha256,
    string? LicenseUrl = null,
    string? Attribution = null,
    IReadOnlyList<string>? Languages = null,
    IReadOnlyDictionary<string, int>? Contents = null,
    string? ContentHash = null);

/// <summary>The list of separately released systems a release carries (<c>systems.json</c>): written by
/// <c>Codex.SystemCheck</c> when the release is packed, read by the app's catalog.</summary>
public sealed record SystemCatalogFile(int Format, IReadOnlyList<SystemCatalogEntry> Systems)
{
    /// <summary>The only format this build reads.</summary>
    public const int CurrentFormat = 1;

    public const string FileName = "systems.json";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly System.Text.RegularExpressions.Regex ArchiveNameRule =
        new(@"^system-[a-z0-9_-]+-[0-9A-Za-z.+-]+\.zip$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Whether <paramref name="file"/> is a name an archive may be released and fetched under: <c>system-&lt;id&gt;-&lt;version&gt;.zip</c>,
    /// with what a system id may hold (lower-case letters, digits, <c>-</c>, <c>_</c>) and no slash.</summary>
    public static bool IsArchiveName(string? file) => file != null && ArchiveNameRule.IsMatch(file);

    /// <summary>The name a system's archive is released under.</summary>
    public static string ArchiveName(SystemDefinition system) => $"system-{system.Id}-{system.Version}.zip";

    /// <summary>The entry for a system and the archive written from it (which is released as <see cref="ArchiveName"/>).</summary>
    public static SystemCatalogEntry EntryFor(SystemDefinition system, string archivePath, bool scripts, IReadOnlyDictionary<string, int>? contents = null, string? contentHash = null)
    {
        var file = new FileInfo(archivePath);
        using var stream = file.OpenRead();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
        return new SystemCatalogEntry(
            system.Id, system.Name, system.Version,
            TextOrNull(system.Description),
            TextOrNull(system.License?.Name),
            TextOrNull(system.Compatibility),
            scripts, ArchiveName(system), file.Length, hash,
            TextOrNull(system.License?.Url),
            TextOrNull(system.License?.Attribution),
            system.Translations.Keys.Where(l => l != "en").Order(StringComparer.Ordinal).Prepend("en").ToList(),
            contents is { Count: > 0 } ? contents : null,
            contentHash);
    }

    private static string? TextOrNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The catalog's text.</summary>
    public static string Write(IEnumerable<SystemCatalogEntry> entries) =>
        JsonSerializer.Serialize(new SystemCatalogFile(CurrentFormat, entries.OrderBy(e => e.Id, StringComparer.Ordinal).ToList()), Json);

    /// <summary>Reads a catalog; null when it is not one this build understands (not json, another format).</summary>
    public static SystemCatalogFile? TryRead(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize<SystemCatalogFile>(json, Json);
            return file is { Format: CurrentFormat, Systems: not null } ? file : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
