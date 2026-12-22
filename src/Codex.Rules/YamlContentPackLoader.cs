using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Codex.Plugin.Abstractions;
using Codex.Rules.Models;
using Codex.Rules.Systems;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Codex.Rules;

/// <summary>
/// Loads a content pack - a directory or a <c>.zip</c>/<c>.cdx</c> archive - into the
/// <see cref="IContentRegistry"/>. Layout:
/// <code>
/// manifest.yaml (or manifest.json)
/// abilities/*.yaml      TRCE abilities (executable)
/// actors/*.yaml         NPC/monster blueprints in the legacy ActorDefinition shape
/// locations/*.yaml      LocationDefinition
/// &lt;type-folder&gt;/*.yaml  generic ContentEntry, typed by the system's entity type for that folder
///                       (or by the folder name itself when the system declares no schema for it)
/// flavor/&lt;type&gt;/*.yaml  lore and art prompts for entries other packs define: each item is an id plus
///                       properties (<see cref="ContentEntry.FlavorKeys"/> and the type's own fields) merged
///                       into that entry; the pack must depend on the one that defines it
/// </code>
/// Each YAML file holds either one item or a list of items.
/// </summary>
public class YamlContentPackLoader : IContentPackLoader
{
    public const string ManifestYaml = "manifest.yaml";
    public const string ManifestJson = "manifest.json";

    private const string FlavorFolder = "flavor";
    private static readonly string[] ReservedFolders = { "abilities", "actors", "locations", FlavorFolder };

    private readonly IContentRegistry _registry;
    private readonly IDeserializer _yamlDeserializer;
    private readonly ILogger _logger;

    private readonly ILogger<YamlContentPackLoader>? _typedLogger;

    /// <summary>On a staging loader: the registry its content replaces on <see cref="Commit"/>.</summary>
    private readonly ContentRegistry? _stagedFor;

    public YamlContentPackLoader(IContentRegistry registry, ILogger<YamlContentPackLoader>? logger = null)
    {
        _registry = registry;
        _typedLogger = logger;
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _yamlDeserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();
    }

    private YamlContentPackLoader(ContentRegistry fresh, ContentRegistry stagedFor, ILogger<YamlContentPackLoader>? logger) : this(fresh, logger)
    {
        _stagedFor = stagedFor;
    }

    /// <summary>A loader over a fresh registry whose content replaces this one's on <see cref="Commit"/>. Only a
    /// <see cref="ContentRegistry"/> can be replaced in one step; over any other registry the packs load in place.</summary>
    public IContentPackLoader Staging() =>
        _registry is ContentRegistry live ? new YamlContentPackLoader(new ContentRegistry(), live, _typedLogger) : this;

    public void Commit()
    {
        if (_stagedFor != null && _registry is ContentRegistry fresh) _stagedFor.ReplaceWith(fresh);
    }

    private readonly List<string> _problems = new();

    public IReadOnlyList<string> TakeProblems()
    {
        lock (_problems)
        {
            var taken = _problems.ToList();
            _problems.Clear();
            return taken;
        }
    }

    // An entry the DM wrote that did not load: logged, and kept for the About page, so it does not just vanish from the
    // Library (R13).
    private void Problem(string template, params object?[] args) => Problem(null, template, args);

    private void Problem(Exception? ex, string template, params object?[] args)
    {
        _logger.LogError(ex, template, args);
        var index = 0;
        var message = System.Text.RegularExpressions.Regex.Replace(template, @"\{\w+\}", _ => index < args.Length ? $"{args[index++]}" : string.Empty);
        lock (_problems) _problems.Add(message);
    }

    public static bool IsArchive(string path) =>
        File.Exists(path) && (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cdx", StringComparison.OrdinalIgnoreCase));

    public async Task<PackManifest> ReadManifestAsync(string packPath)
    {
        if (IsArchive(packPath))
        {
            using var archive = ZipFile.OpenRead(packPath);
            var yamlEntry = archive.GetEntry(ManifestYaml);
            if (yamlEntry != null)
            {
                return ParseManifestYaml(await new ArchiveText().ReadAsync(yamlEntry), packPath);
            }

            var jsonEntry = archive.GetEntry(ManifestJson) ?? throw new FileNotFoundException("Manifest not found in archive.");
            return JsonSerializer.Deserialize<PackManifest>(await new ArchiveText().ReadAsync(jsonEntry), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                   ?? throw new InvalidOperationException("Failed to deserialize manifest from archive.");
        }

        var yamlPath = Path.Combine(packPath, ManifestYaml);
        if (File.Exists(yamlPath))
        {
            return ParseManifestYaml(await File.ReadAllTextAsync(yamlPath), yamlPath);
        }

        var manifestPath = Path.Combine(packPath, ManifestJson);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"Manifest not found at {yamlPath} or {manifestPath}");

        var json = await File.ReadAllTextAsync(manifestPath);
        return JsonSerializer.Deserialize<PackManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
               ?? throw new InvalidOperationException("Failed to deserialize manifest.");
    }

    /// <summary>Reads the entries of one pack archive as text. An archive may come from anyone and is read on every start, so it is held to what an
    /// uploaded system is (<see cref="SystemArchive.MaxEntryBytes"/>, <see cref="SystemArchive.MaxBytes"/>), counted as it unpacks: what an entry says
    /// of its size is not believed, and a small file of deflated zeros stops at the limit.</summary>
    private sealed class ArchiveText
    {
        private long _total;

        /// <exception cref="InvalidDataException">The entry, or the entries read so far together, unpack to too much.</exception>
        public async Task<string> ReadAsync(ZipArchiveEntry entry)
        {
            using var input = entry.Open();
            using var unpacked = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer)) > 0)
            {
                _total += read;
                if (unpacked.Length + read > SystemArchive.MaxEntryBytes) throw new InvalidDataException($"{entry.FullName} unpacks to more than {SystemArchive.MaxEntryBytes / (1024 * 1024)} MB.");
                if (_total > SystemArchive.MaxBytes) throw new InvalidDataException($"it unpacks to more than {SystemArchive.MaxBytes / (1024 * 1024)} MB.");
                unpacked.Write(buffer, 0, read);
            }

            unpacked.Position = 0;
            using var reader = new StreamReader(unpacked);
            return await reader.ReadToEndAsync();
        }
    }

    private PackManifest ParseManifestYaml(string yaml, string source)
    {
        var manifest = _yamlDeserializer.Deserialize<PackManifest>(YamlLimits.Read(yaml))
                       ?? throw new InvalidOperationException($"Failed to deserialize manifest at {source}.");
        if (string.IsNullOrWhiteSpace(manifest.Id)) throw new InvalidDataException($"Manifest at {source} has no id.");
        if (string.IsNullOrWhiteSpace(manifest.SystemId)) throw new InvalidDataException($"Manifest at {source} has no systemId.");
        return manifest;
    }

    public async Task LoadPackAsync(string packPath, SystemDefinition? system = null)
    {
        var manifest = await ReadManifestAsync(packPath);
        // An archive is read whole before anything of it is registered, so one that is refused leaves nothing behind.
        var zipped = IsArchive(packPath) && !manifest.IsTranslation ? await ReadZipAsync(packPath) : null;
        _registry.RegisterPack(manifest);

        if (manifest.IsTranslation)
        {
            await LoadTranslationAsync(packPath, manifest, system);
            return;
        }

        if (zipped != null)
        {
            LoadFromZip(zipped, manifest, system);
            return;
        }

        var items = new PackItems();
        await LoadContentSubfolder<AbilityDefinition>(packPath, manifest, "abilities", (item, prio) => AddAbility(items, item, prio));
        await LoadContentSubfolder<ActorDefinition>(packPath, manifest, "actors", (item, prio) => AddActor(items, item, prio));
        await LoadContentSubfolder<LocationDefinition>(packPath, manifest, "locations", (item, prio) => _registry.RegisterLocation(item, prio));

        foreach (var folder in InOrder(Directory.GetDirectories(packPath)))
        {
            var folderName = Path.GetFileName(folder);
            if (ReservedFolders.Contains(folderName, StringComparer.OrdinalIgnoreCase) || folderName.StartsWith('.'))
            {
                continue;
            }

            var type = system?.FindType(folderName);
            var typeKey = type?.Type ?? folderName.ToLowerInvariant();
            foreach (var file in InOrder(Directory.GetFiles(folder, "*.yaml", SearchOption.AllDirectories)))
            {
                var yaml = await File.ReadAllTextAsync(file);
                DeserializeAndRegister<ContentEntry>(yaml, manifest, (entry, prio) => AddEntry(items, entry, typeKey, type, system, prio), file);
            }
        }

        items.Register();

        var flavorPath = Path.Combine(packPath, FlavorFolder);
        if (Directory.Exists(flavorPath))
        {
            foreach (var typeFolder in InOrder(Directory.GetDirectories(flavorPath)))
            {
                foreach (var file in InOrder(Directory.GetFiles(typeFolder, "*.yaml", SearchOption.AllDirectories)))
                {
                    ApplyFlavor(Path.GetFileName(typeFolder), await File.ReadAllTextAsync(file), manifest, system, file);
                }
            }
        }
    }

    /// <summary>Files or folders in the order of their names, the same on every machine: the order a disk lists them in is its own.</summary>
    private static IEnumerable<string> InOrder(IEnumerable<string> paths) => paths.OrderBy(p => p.Replace('\\', '/'), StringComparer.Ordinal);

    /// <summary>
    /// What a pack's files hold, kept until all of them are read. An item may inherit from one in a later file, so each is registered after the one it
    /// inherits from; apart from that they keep the order they were added in, and of two with one key the first is the pack's. A base that is not in the
    /// pack, and an item's own id (it replaces another pack's), are the registry's to find.
    /// </summary>
    private sealed class PackItems
    {
        private sealed record Item(string? Base, Action Register);

        private readonly List<Item> _items = new();
        private readonly Dictionary<string, Item> _byKey = new(StringComparer.Ordinal);

        public void Add(string key, string? baseKey, Action register)
        {
            var item = new Item(baseKey, register);
            _items.Add(item);
            _byKey.TryAdd(key, item);
        }

        public void Register()
        {
            var reached = new HashSet<Item>(ReferenceEqualityComparer.Instance);
            foreach (var item in _items)
            {
                // Up the chain, then back down it. A loop because a chain has no greatest length; items that inherit from each other end it where they
                // meet, and the one there finds no base.
                var chain = new Stack<Item>();
                for (var at = item; at != null && reached.Add(at); at = at.Base == null ? null : _byKey.GetValueOrDefault(at.Base)) chain.Push(at);
                while (chain.TryPop(out var next)) next.Register();
            }
        }
    }

    /// <summary>
    /// A translation pack (<c>locale</c> + <c>translationOf</c> in its manifest) uses the same type folders as the pack it
    /// translates, but each file only carries an entry's <c>id</c> and display text. Nothing is registered as an entry, so a
    /// translation can never replace or hide the original; it is overlaid on it at display time
    /// (<see cref="IContentRegistry.Localize"/>).
    /// </summary>
    private async Task LoadTranslationAsync(string packPath, PackManifest manifest, SystemDefinition? system)
    {
        if (IsArchive(packPath))
        {
            Problem("Translation pack {PackId} is an archive; only folder translation packs are supported, so it was skipped.", manifest.Id);
            return;
        }

        foreach (var folder in InOrder(Directory.GetDirectories(packPath)))
        {
            var folderName = Path.GetFileName(folder);
            if (folderName.StartsWith('.')) continue;

            foreach (var file in InOrder(Directory.GetFiles(folder, "*.yaml", SearchOption.AllDirectories)))
            {
                ApplyTranslation(folderName, await File.ReadAllTextAsync(file), manifest, system, file);
            }
        }
    }

    private void ApplyTranslation(string typeFolder, string yaml, PackManifest manifest, SystemDefinition? system, string source)
    {
        List<Dictionary<string, object>> items;
        try
        {
            var parsed = _yamlDeserializer.Deserialize<object>(YamlLimits.Read(yaml));
            items = parsed switch
            {
                System.Collections.IList list => list.OfType<System.Collections.IDictionary>().Select(ToStringKeyed).ToList(),
                System.Collections.IDictionary map => new List<Dictionary<string, object>> { ToStringKeyed(map) },
                _ => new List<Dictionary<string, object>>()
            };
        }
        catch (YamlDotNet.Core.YamlException ex)
        {
            Problem(ex, "Could not parse translation file {Source} in pack {PackId}: {Message}", source, manifest.Id, ex.Message);
            return;
        }

        var type = system?.FindType(typeFolder);
        var typeKey = type?.Type ?? typeFolder.ToLowerInvariant();

        // Only display text may be translated: free text and row tables, never dropdown values, tags or references,
        // which the rules compare against.
        var textFields = new HashSet<string>(ContentEntry.FlavorKeys, StringComparer.OrdinalIgnoreCase);
        foreach (var field in type?.Fields ?? new List<FieldDefinition>())
        {
            if (field.Type is FieldType.Text or FieldType.LongText or FieldType.Collection) textFields.Add(field.Key);
        }

        // A Text field's translation stays text however it reads ("2"), as the entry it translates does (TextKeys).
        var scalarText = TextKeys(type);
        object? Translated(string key, object? value) => scalarText.Contains(key) ? YamlValues.NormalizeText(value) : YamlValues.Normalize(value);

        var missing = new List<string>();
        foreach (var item in items)
        {
            var id = item.TryGetValue("id", out var rawId) ? rawId?.ToString() : null;
            if (string.IsNullOrWhiteSpace(id)) continue;

            var fields = new Dictionary<string, object>();
            if (item.TryGetValue("name", out var name) && name?.ToString() is { Length: > 0 } translatedName) fields["name"] = translatedName;
            if (item.TryGetValue("description", out var description) && description?.ToString() is { } translatedDescription) fields["description"] = translatedDescription;

            foreach (var (key, value) in item)
            {
                if (textFields.Contains(key) && Translated(key, value) is { } top) fields[key] = top;
            }

            if (item.TryGetValue("properties", out var props) && props is System.Collections.IDictionary propMap)
            {
                foreach (var (key, value) in ToStringKeyed(propMap))
                {
                    if (textFields.Contains(key) && Translated(key, value) is { } normalized) fields[key] = normalized;
                }
            }

            if (_registry.GetEntry(manifest.SystemId, typeKey, id) is { } original)
            {
                foreach (var key in fields.Keys.ToList())
                {
                    if (original.Properties.TryGetValue(key, out var was) && AsRows(was) is { } originalRows)
                    {
                        if (KeepRules(manifest, source, typeKey, id, key, originalRows, fields[key]) is { } kept) fields[key] = kept;
                        else fields.Remove(key);
                    }
                }
            }

            if (fields.Count == 0) continue;
            _registry.RegisterTranslation(manifest.SystemId, typeKey, id, manifest.Locale!, manifest.Id, fields);
            if (_registry.GetEntry(manifest.SystemId, typeKey, id) == null) missing.Add(id);
        }

        if (missing.Count > 0)
        {
            _logger.LogWarning("Translation {Source} (pack {PackId}, {Locale}) names {Count} {Type} entries that no loaded pack defines, such as {Ids}. Does the translation pack depend on {Original}?",
                source, manifest.Id, manifest.Locale, missing.Count, typeKey, string.Join(", ", missing.Take(5)), manifest.TranslationOf);
        }
    }

    /// <summary>The keys of a restated row that are words for a reader. A collection field is a list of rows with no schema of its own, so the field definitions cannot say which
    /// keys of a row are text; these are the ones the shipped systems use for words (a row's name, its description or text, the action it names, what it needs or lasts, an area, a
    /// depth, a severity). Every other key of a row (ids, checks, DCs, numbers, counts, flags, dice) is data the rules read. Known gap: a hazard's <c>conditions</c> rows name a
    /// condition in <c>name</c>, which is a reference and not a word; a per-property exception is not clean here, so a translation can still change it.</summary>
    private static readonly string[] RowTextKeys = { "name", "text", "description", "action", "needs", "lasts", "area", "depth", "severity" };

    /// <summary>The rows of a collection value (a list whose items are maps), or null when the value is anything else.</summary>
    private static List<IDictionary<string, object>>? AsRows(object value) =>
        value is System.Collections.IEnumerable and not string and not System.Collections.IDictionary && ((System.Collections.IEnumerable)value).Cast<object?>().ToList() is { Count: > 0 } items && items.All(i => i is IDictionary<string, object>)
            ? items.Cast<IDictionary<string, object>>().ToList()
            : null;

    /// <summary>
    /// A translation replaces a whole property, so one that restates rows could change what the rules read. This keeps the original's rows and takes only the words from the
    /// translation: a row whose ids, numbers or checks differ from the original is read from the original with the translated text laid over it, and a property with a different
    /// number of rows, or one that is no list of rows, is not applied at all. Each change is logged with the pack, entry and property. Null: nothing of the property is applied.
    /// </summary>
    private object? KeepRules(PackManifest manifest, string source, string type, string id, string key, List<IDictionary<string, object>> original, object translated)
    {
        var rows = translated is System.Collections.IEnumerable and not string and not System.Collections.IDictionary ? ((System.Collections.IEnumerable)translated).Cast<object?>().ToList() : null;
        if (rows == null || rows.Count != original.Count || rows.Any(r => r is not IDictionary<string, object>))
        {
            _logger.LogWarning("Translation {Source} (pack {PackId}, {Locale}) restates {Type} {Id} property {Property} with a different list of rows than the original, so the original is kept.",
                source, manifest.Id, manifest.Locale, type, id, key);
            return null;
        }

        var result = new List<object>();
        for (var i = 0; i < rows.Count; i++)
        {
            var changed = new List<string>();
            result.Add(MergeRow(original[i], (IDictionary<string, object>)rows[i]!, changed, string.Empty));
            if (changed.Count > 0)
            {
                _logger.LogWarning("Translation {Source} (pack {PackId}, {Locale}) changes {Keys} in row {Row} of {Type} {Id} property {Property}; the original values are kept and only its text is translated.",
                    source, manifest.Id, manifest.Locale, string.Join(", ", changed), i + 1, type, id, key);
            }
        }

        return result;
    }

    /// <summary>One restated row: its words are the translation's; every other key it states must say what the original says, or the original's value is used and the key is added
    /// to <paramref name="changed"/>. A key the translation leaves out is not a change and is not logged: it is copied from the original, because the localized entry replaces the
    /// whole property and is read by the level-up plan, the Library and the entry display, which need the row's numbers. Rows nested in a row (a feature's options) are held to the same.</summary>
    private static Dictionary<string, object> MergeRow(IDictionary<string, object> original, IDictionary<string, object> theirs, List<string> changed, string path)
    {
        var merged = new Dictionary<string, object>();
        foreach (var (k, value) in theirs)
        {
            original.TryGetValue(k, out var was);
            if (RowTextKeys.Contains(k))
            {
                merged[k] = value;
            }
            else if (was != null && SameValue(was, value))
            {
                // The original's own object, so a "3" typed as text does not replace the number 3.
                merged[k] = was;
            }
            else if (was != null && AsRows(was) is { } nestedOriginal && AsRows(value) is { } nestedTheirs && nestedOriginal.Count == nestedTheirs.Count)
            {
                merged[k] = nestedOriginal.Select((row, n) => (object)MergeRow(row, nestedTheirs[n], changed, path + k + ".")).ToList();
            }
            else
            {
                changed.Add(path + k);
                if (was != null) merged[k] = was;
            }
        }

        foreach (var (k, was) in original)
        {
            if (!merged.ContainsKey(k) && !theirs.ContainsKey(k)) merged[k] = was;
        }

        return merged;
    }

    /// <summary>Whether two values hold the same thing, comparing maps and lists by content.</summary>
    private static bool SameValue(object? a, object? b) => Describe(a) == Describe(b);

    private static string Describe(object? value) => value switch
    {
        null => "null",
        string s => s,
        IDictionary<string, object> map => "{" + string.Join(",", map.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + Describe(p.Value))) + "}",
        System.Collections.IEnumerable list => "[" + string.Join(",", list.Cast<object?>().Select(Describe)) + "]",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
    };

    private static Dictionary<string, object> ToStringKeyed(System.Collections.IDictionary map)
    {
        var result = new Dictionary<string, object>();
        foreach (System.Collections.DictionaryEntry entry in map)
        {
            if (entry.Key?.ToString() is { } key && entry.Value != null) result[key] = entry.Value;
        }
        return result;
    }

    /// <summary>
    /// Merges the items of one <c>flavor/&lt;type&gt;/*.yaml</c> file into the entries they name. Only
    /// <see cref="ContentEntry.FlavorKeys"/> and fields the type declares are accepted, so a flavor file
    /// can add lore but never change a rule. An id no loaded pack defines is logged, and its flavor is kept for homebrew entries with that id.
    /// </summary>
    private void ApplyFlavor(string typeFolder, string yaml, PackManifest manifest, SystemDefinition? system, string source)
    {
        List<Dictionary<string, object>>? items;
        try
        {
            items = _yamlDeserializer.Deserialize<List<Dictionary<string, object>>>(YamlLimits.Read(yaml));
        }
        catch (YamlDotNet.Core.YamlException ex)
        {
            Problem(ex, "Could not parse flavor file {Source} in pack {PackId}: {Message}", source, manifest.Id, ex.Message);
            return;
        }

        if (items == null) return;
        var type = system?.FindType(typeFolder);
        var typeKey = type?.Type ?? typeFolder.ToLowerInvariant();
        var allowed = new HashSet<string>(ContentEntry.FlavorKeys, StringComparer.OrdinalIgnoreCase);
        foreach (var field in type?.Fields ?? new List<FieldDefinition>()) allowed.Add(field.Key);

        var missing = new List<string>();
        foreach (var item in items)
        {
            var id = item.TryGetValue("id", out var rawId) ? rawId?.ToString() : null;
            if (string.IsNullOrWhiteSpace(id)) continue;

            var flavor = new Dictionary<string, object>();
            foreach (var (key, value) in item)
            {
                if (key.Equals("id", StringComparison.OrdinalIgnoreCase) || !allowed.Contains(key)) continue;
                if (YamlValues.Normalize(value) is { } normalized) flavor[key] = normalized;
            }

            // Remembered even when no loaded pack defines the entry: a campaign's homebrew may.
            _registry.RegisterFlavor(manifest.SystemId, typeKey, id, manifest.Id, flavor);

            var target = _registry.GetEntry(manifest.SystemId, typeKey, id);
            if (target == null) missing.Add(id);
            else target.AddFlavor(_registry.GetFlavor(manifest.SystemId, typeKey, id), overwrite: true);
        }

        if (missing.Count > 0)
        {
            _logger.LogWarning("Flavor in {Source} (pack {PackId}) names {Count} {Type} entries that no loaded pack defines, such as {Ids}. They only reach homebrew entries; if they should decorate another pack, does this pack depend on it?",
                source, manifest.Id, missing.Count, typeKey, string.Join(", ", missing.Take(5)));
        }
    }

    private void AddAbility(PackItems items, AbilityDefinition item, int prio) =>
        items.Add($"ability:{item.SystemId}:{item.Id}", $"ability:{item.Inherits}", () => RegisterAbility(item, prio));

    private void RegisterAbility(AbilityDefinition item, int prio)
    {
        if (!string.IsNullOrEmpty(item.Inherits))
        {
            var baseAbility = _registry.GetAbility(item.Inherits);
            if (baseAbility != null)
            {
                item.MergeFrom(baseAbility);
            }
            else
            {
                Problem("Ability {AbilityId} in pack {PackId} inherits from {BaseId}, which was not found. It will be registered without the inherited fields.",
                    item.Id, item.PackId, item.Inherits);
            }
        }

        // Ability scripts were a DynamicExpresso path that never ran at the table and was not a sandbox; it was removed.
        // A pack that still carries one loads, and its author is told the script is ignored.
        if (item.Effects?.Any(e => e.Params != null && e.Params.ContainsKey("Script")) == true)
        {
            Problem("Ability {AbilityId} in pack {PackId} has a Script effect. Scripts in packs are not supported and it is ignored.",
                item.Id, item.PackId);
        }

        _registry.RegisterAbility(item, prio);
    }

    private void AddActor(PackItems items, ActorDefinition item, int prio) =>
        items.Add($"actor:{item.SystemId}:{item.Id}", $"actor:{item.Inherits}", () => RegisterActor(item, prio));

    private void RegisterActor(ActorDefinition item, int prio)
    {
        if (!string.IsNullOrEmpty(item.Inherits))
        {
            var baseActor = _registry.GetActor(item.Inherits);
            if (baseActor != null)
            {
                item.MergeFrom(baseActor);
            }
            else
            {
                Problem("Actor {ActorId} in pack {PackId} inherits from {BaseId}, which was not found. It will be registered without the inherited fields.",
                    item.Id, item.PackId, item.Inherits);
            }
        }

        item.Properties = YamlValues.NormalizeMap(item.Properties);
        _registry.RegisterActor(item, prio);
    }

    /// <summary>The keys of the type's Text and LongText fields (names compare as the field writes them): the properties whose scalars stay text.</summary>
    private static HashSet<string> TextKeys(ContentTypeDefinition? type) =>
        new(type?.Fields.Where(f => f.Type is FieldType.Text or FieldType.LongText).Select(f => f.Key) ?? Array.Empty<string>(), StringComparer.Ordinal);

    private void AddEntry(PackItems items, ContentEntry entry, string typeKey, ContentTypeDefinition? type, SystemDefinition? system, int prio)
    {
        if (string.IsNullOrWhiteSpace(entry.Type)) entry.Type = typeKey;
        items.Add(Key((entry.SystemId, entry.Type, entry.Id)), BaseOf(entry) is { } inherited ? Key(inherited) : null, () => RegisterEntry(entry, typeKey, type, system, prio));

        static string Key((string System, string Type, string Id) e) => $"{e.System}:{e.Type.ToLowerInvariant()}:{e.Id}";
    }

    /// <summary>The entry this one inherits from: <c>id</c> (of its own type), <c>type:id</c> or <c>system:type:id</c>.</summary>
    private static (string System, string Type, string Id)? BaseOf(ContentEntry entry)
    {
        if (string.IsNullOrEmpty(entry.Inherits)) return null;
        var parts = entry.Inherits.Split(':');
        return parts.Length switch
        {
            3 => (parts[0], parts[1], parts[2]),
            2 => (entry.SystemId, parts[0], parts[1]),
            1 => (entry.SystemId, entry.Type, parts[0]),
            _ => null
        };
    }

    private void RegisterEntry(ContentEntry entry, string typeKey, ContentTypeDefinition? type, SystemDefinition? system, int prio)
    {
        var primary = system?.PrimaryResource;
        if (string.IsNullOrWhiteSpace(entry.Type))
        {
            entry.Type = typeKey;
        }

        if (string.IsNullOrWhiteSpace(entry.Id))
        {
            Problem("An entry named '{Name}' of type {Type} in pack {PackId} has no id and was skipped.", entry.Name, entry.Type, entry.PackId);
            return;
        }

        // A Text or LongText field keeps the text the pack printed ("2", a price of "0"), so one field has one type; a Number field and a property no field names read as numbers.
        entry.Properties = YamlValues.NormalizeMap(entry.Properties, TextKeys(type));

        if (!string.IsNullOrEmpty(entry.Inherits))
        {
            var baseEntry = BaseOf(entry) is { } inherited ? _registry.GetEntry(inherited.System, inherited.Type, inherited.Id) : null;
            if (baseEntry != null)
            {
                entry.MergeFrom(baseEntry);
            }
            else
            {
                Problem("Entry {Type}/{Id} in pack {PackId} inherits from {BaseId}, which was not found.", entry.Type, entry.Id, entry.PackId, entry.Inherits);
            }
        }

        _registry.RegisterEntry(entry, prio);

        if (type is { Hazard: not null } && system != null)
        {
            foreach (var message in HazardNumbers.Problems(entry, type, system))
            {
                Problem("Hazard {Type}/{Id} in pack {PackId}: {Message}", entry.Type, entry.Id, entry.PackId, message);
            }
        }

        if (system != null)
        {
            foreach (var message in SheetConditions.UnreachedKindModifiers(system, entry))
            {
                Problem("Entry {Type}/{Id} in pack {PackId}: {Message}", entry.Type, entry.Id, entry.PackId, message);
            }
        }

        if (type is { ActorBlueprint: true })
        {
            _registry.RegisterActor(ToActorBlueprint(entry, type, primary), prio);
        }
        else if (type is { Hazard: { } hazardBlock } && HazardNumbers.IsComplex(entry, type))
        {
            // The per-entry gate (HAZARDS_DESIGN.md 3.3): a hazard type registers only the entries whose `complex` field is true. It never sets the ActorBlueprint flag,
            // so the Bestiary, the homebrew wizard, the book and the world builder never see a hazard.
            _registry.RegisterActor(ToActorBlueprint(entry, type, hazardBlock, primary), prio);
        }
    }

    /// <summary>The actor a complex hazard becomes (HAZARDS_DESIGN.md 3.3): tagged <c>hazard</c>, <c>entryType = "hazard"</c>, its hit points read from the hazard block's
    /// <c>durability.hitPoints</c> field (not <c>HitPointsProperty</c>, which a hazard type does not set). The rest of the entry rides along in <c>Properties</c>, so its
    /// armor class, <c>initiative</c> and <c>routine</c> are on the sheet.</summary>
    public static ActorDefinition ToActorBlueprint(ContentEntry entry, ContentTypeDefinition type, HazardDefinition hazard, ResourceDefinition? primary = null) =>
        BuildActor(entry, "hazard", hazard.Durability?.HitPoints ?? "hitPoints", type, primary);

    /// <summary>
    /// Projects a creature entry (a monster stat block) onto the <see cref="IActorDefinition"/> shape
    /// the encounter tooling instantiates: hit points become the primary resource pool, mapped
    /// attributes land in <c>Properties</c> under the system's attribute keys, and the rest of the
    /// stat block rides along in <c>Properties</c> untouched. The pool is the system's primary resource
    /// (<paramref name="primary"/>: "Wounds", say); without one it is the conventional "HP".
    /// </summary>
    public static ActorDefinition ToActorBlueprint(ContentEntry entry, ContentTypeDefinition type, ResourceDefinition? primary = null) =>
        BuildActor(entry, type.Type, type.HitPointsProperty ?? "hitPoints", type, primary);

    private static ActorDefinition BuildActor(ContentEntry entry, string typeTag, string hitPointsProperty, ContentTypeDefinition type, ResourceDefinition? primary)
    {
        var actor = new ActorDefinition
        {
            Id = entry.Id,
            SystemId = entry.SystemId,
            PackId = entry.PackId,
            Name = entry.Name,
            Description = entry.Description,
            Tags = new List<string>(entry.Tags),
            Properties = new Dictionary<string, object>(entry.Properties)
        };

        actor.Tags.Insert(0, typeTag);

        var hp = YamlValues.GetInt(entry.Properties, hitPointsProperty);
        if (hp.HasValue)
        {
            actor.Resources[primary?.Key ?? "HP"] = hp.Value;
            if (primary == null || primary.MaxKey != null)
            {
                actor.Resources[primary?.MaxKey ?? "HP_Max"] = hp.Value;
            }
        }

        foreach (var (property, attributeKey) in type.AttributeProperties)
        {
            var value = YamlValues.GetInt(entry.Properties, property);
            if (value.HasValue)
            {
                actor.Properties[attributeKey] = (long)value.Value;
            }
        }

        if (type.AttributesAreModifiers) actor.Properties[SheetRuleEngine.PrintedModifiersKey] = true;
        actor.Metadata["entryType"] = typeTag;
        return actor;
    }

    /// <summary>The YAML files in an archive's folders, by the path each has there.</summary>
    private static async Task<List<(string FullName, string Yaml)>> ReadZipAsync(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var text = new ArchiveText();
        var files = new List<(string FullName, string Yaml)>();
        foreach (var entry in archive.Entries)
        {
            if (!entry.FullName.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)) continue;
            if (PathInZip(entry.FullName).Length < 2) continue;
            files.Add((entry.FullName, await text.ReadAsync(entry)));
        }

        return files;
    }

    private static string[] PathInZip(string fullName) => fullName.Replace('\\', '/').TrimStart('/').Split('/');

    private void LoadFromZip(List<(string FullName, string Yaml)> files, PackManifest manifest, SystemDefinition? system)
    {
        // As a folder's: by name, and flavor once the entries it is for are registered.
        var items = new PackItems();
        var ordered = files.Select(f => (f.FullName, f.Yaml, Path: PathInZip(f.FullName))).OrderBy(f => string.Join('/', f.Path), StringComparer.Ordinal)
            .ToLookup(f => f.Path[0].Equals(FlavorFolder, StringComparison.OrdinalIgnoreCase));
        foreach (var (fullName, yaml, segments) in ordered[false])
        {
            var firstSegment = segments[0];

            switch (firstSegment.ToLowerInvariant())
            {
                case "abilities":
                    DeserializeAndRegister<AbilityDefinition>(yaml, manifest, (item, prio) => AddAbility(items, item, prio), fullName);
                    break;
                case "actors":
                    DeserializeAndRegister<ActorDefinition>(yaml, manifest, (item, prio) => AddActor(items, item, prio), fullName);
                    break;
                case "locations":
                    DeserializeAndRegister<LocationDefinition>(yaml, manifest, (item, prio) => _registry.RegisterLocation(item, prio), fullName);
                    break;
                default:
                {
                    var type = system?.FindType(firstSegment);
                    var typeKey = type?.Type ?? firstSegment.ToLowerInvariant();
                    DeserializeAndRegister<ContentEntry>(yaml, manifest, (item, prio) => AddEntry(items, item, typeKey, type, system, prio), fullName);
                    break;
                }
            }
        }

        items.Register();
        foreach (var (fullName, yaml, segments) in ordered[true].Where(f => f.Path.Length >= 3)) ApplyFlavor(segments[1], yaml, manifest, system, fullName);
    }

    private void DeserializeAndRegister<T>(string yaml, PackManifest manifest, Action<T, int> registerAction, string source) where T : class
    {
        List<T>? loadedList = null;
        try
        {
            loadedList = _yamlDeserializer.Deserialize<List<T>>(YamlLimits.Read(yaml));
        }
        catch (YamlLimitException ex)
        {
            Problem(ex, "Could not parse {Source} in pack {PackId}: {Message}", source, manifest.Id, ex.Message);
            return;
        }
        catch (YamlDotNet.Core.YamlException)
        {
            // Not a list - fall through to the single-item shape.
        }

        if (loadedList != null)
        {
            foreach (var item in loadedList)
            {
                ApplyMetadata(item, manifest);
                registerAction(item, manifest.Priority);
            }

            return;
        }

        try
        {
            var loaded = _yamlDeserializer.Deserialize<T>(YamlLimits.Read(yaml));
            if (loaded != null)
            {
                ApplyMetadata(loaded, manifest);
                registerAction(loaded, manifest.Priority);
            }
        }
        catch (YamlDotNet.Core.YamlException ex)
        {
            Problem(ex, "Could not parse {Source} in pack {PackId}: {Message}", source, manifest.Id, ex.Message);
        }
    }

    private async Task LoadContentSubfolder<T>(string packDirectoryPath, PackManifest manifest, string defaultSubfolder, Action<T, int> registerAction) where T : class
    {
        var contentPath = Path.Combine(packDirectoryPath, defaultSubfolder);
        if (!Directory.Exists(contentPath)) return;

        foreach (var file in InOrder(Directory.GetFiles(contentPath, "*.yaml", SearchOption.AllDirectories)))
        {
            var yaml = await File.ReadAllTextAsync(file);
            DeserializeAndRegister(yaml, manifest, registerAction, file);
        }
    }

    private static void ApplyMetadata(object item, PackManifest manifest)
    {
        var type = item.GetType();
        type.GetProperty("SystemId")?.SetValue(item, manifest.SystemId);
        type.GetProperty("PackId")?.SetValue(item, manifest.Id);
    }
}
