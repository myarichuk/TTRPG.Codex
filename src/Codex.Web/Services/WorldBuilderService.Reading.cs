using System.Globalization;
using System.Text;
using System.Text.Json;
using Codex.Core;
using Codex.Core.AI;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;

namespace Codex.Web.Services;

// The world builder's reading: what the world-building chat's model is told and what its tools read about the campaign.
public sealed partial class WorldBuilderService
{
    /// <summary>The campaign as the chat's system prompt describes it.</summary>
    public async Task<WorldChatRequest> ChatRequestAsync(CampaignDocument campaign, CampaignAccess access)
    {
        DmOnly(access);
        // A chat stays open while the settings change on another page or in another tab: what it is told is what is stored now.
        campaign = await campaigns.GetAsync(campaign.Id) ?? campaign;
        var system = await SystemOfAsync(campaign);
        var types = await HomebrewTypesAsync(campaign, access, system);
        return new WorldChatRequest(
            catalog.GetDisplayName(campaign.SystemId),
            AiPrompts.WithSetting(CampaignContext(campaign), system?.Canonical.Setting),
            types.Select(t => $"{t.Type} ({PromptLabel(t.Type, t)}{(t.ActorBlueprint ? ", a " + (system?.Canonical.Ai.Creature ?? "creature") : "")})").ToList(),
            Lang,
            system?.Canonical.Ai.Creature ?? "creature",
            system?.Canonical.Ai.CreatureExamples,
            await OutlinesAsync(access),
            HazardsOf(system),
            await PartyOfAsync(system, access),
            types.FirstOrDefault(t => t.ActorBlueprint)?.Type,
            campaign.WorldNotes,
            CampaignDirections.Clean(campaign.Directions),
            string.IsNullOrWhiteSpace(campaign.Tagline) && string.IsNullOrWhiteSpace(campaign.Description));
    }

    // The party as the prompt tells it: how many characters, and their levels where the sheets give a whole one. Null with no party members, so a campaign with none says nothing.
    private async Task<WorldChatParty?> PartyOfAsync(SystemDefinition? system, CampaignAccess access)
    {
        if (system == null) return null;
        var members = (await actorRepository.GetVisibleForCampaignAsync(access))
            .Where(a => a.Kind == ActorKind.PlayerCharacter && !a.Retired && SheetLayout.IsPartyMember(system, a.Sheet)).ToList();
        if (members.Count == 0) return null;
        var key = system.FieldRoles.Level;
        var levels = new List<int>();
        if (!string.IsNullOrWhiteSpace(key))
        {
            foreach (var member in members)
            {
                var number = member.Sheet.TryGetValue(key, out var raw) ? YamlValues.ToNumber(raw) : null;
                if (number is { } level && level == Math.Floor(level) && level > 0 && level < 1000) levels.Add((int)level);
            }
        }

        return new WorldChatParty(members.Count, levels.Order().ToList());
    }

    // Most characters of a history read_party gives when it reads the whole party; one character's is given as get_page gives a text.
    private const int PartyHistory = 2500;

    /// <summary>The party as the model reads it (docs/WORLD_BUILDER.md): each player's character with their best attributes and skills, history, the pages that mention them and
    /// their player's waiting ideas. Not in it: the GM's notes on them, anyone's journal, and who plays them.</summary>
    /// <param name="name">One character's name, or null for all of them.</param>
    public async Task<string> PartyAsync(CampaignDocument campaign, CampaignAccess access, string? name = null)
    {
        DmOnly(access);
        var system = (await SystemOfAsync(campaign))?.Canonical;
        var actors = (await actorRepository.GetVisibleForCampaignAsync(access)).ToList();
        IEntryResolver resolver = system == null ? NullEntryResolver.Instance : await CachedEntryResolver.LoadAsync(library, campaign, access, system);
        var party = PartyCards.Build(system, resolver, actors, (await wiki.GetVisibleForCampaignAsync(access)).ToList(), CultureInfo.InvariantCulture, entry => entry.Name);
        if (party.Count == 0) return "The campaign has no player characters yet.";
        var asked = name?.Trim() ?? string.Empty;
        var chosen = asked.Length == 0 ? party : party.Where(c => c.Actor.Name.Contains(asked, StringComparison.OrdinalIgnoreCase)).ToList();
        if (chosen.Count == 0) return $"No player character is called \"{asked}\". The party: {string.Join(", ", party.Select(c => c.Actor.Name))}.";

        var names = Names(actors, (await regions.GetVisibleForCampaignAsync(access)).ToList());
        var sb = new StringBuilder();
        foreach (var card in chosen)
        {
            sb.AppendLine($"# {card.Actor.Name}");
            if (card.Summary.Count > 0) sb.AppendLine(string.Join("; ", card.Summary.Select(s => $"{s.Key}: {s.Value}")));
            if (card.Attributes.Count > 0) sb.AppendLine("Best attributes: " + string.Join(", ", card.Attributes.Select(t => $"{t.Label} {t.Value}")));
            if (card.Skills.Count > 0) sb.AppendLine("Best skills: " + string.Join(", ", card.Skills.Select(t => $"{t.Label} {t.Value}")));
            sb.AppendLine(card.Pages.Count == 0 ? "No wiki page mentions them yet."
                : "Pages that mention them: " + string.Join(", ", card.Pages.Take(ContextCap).Select(p => $"{p.Title} (existing:{p.Slug})")));
            foreach (var idea in card.Ideas) sb.AppendLine($"Their player asks the world to have (not approved yet): {idea.Name}, a {idea.Kind.ToString().ToLowerInvariant()}: {idea.Text}");
            var history = Plain(card.Actor.Biography, names).Trim();
            var room = chosen.Count == 1 ? MaxPageText : PartyHistory;
            sb.AppendLine(history.Length == 0 ? "History: none written yet."
                : "History:\n" + (history.Length > room ? history[..room] + $"\n[...] (cut{(chosen.Count == 1 ? "" : "; read_party with this character's name gives more")})" : history));
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    // The one line the prompt carries about hazards: the type, its level field and the columns of the system's scaling table (names only).
    private static WorldChatHazards? HazardsOf(SystemDefinition? system) =>
        HazardTypeOf(system) is { } key && system!.Canonical.FindType(key) is { Hazard: { } hazard }
            ? new WorldChatHazards(key, hazard.Level,
                (system.Canonical.Hazards?.Scaling ?? new()).SelectMany(row => row.Keys).Where(k => k != HazardNumbers.ScalingLevelKey && k != HazardNumbers.ScalingSeverityKey).Distinct(StringComparer.Ordinal).ToList(),
                hazard.Severity, HazardNumbers.Severities(system.Canonical))
            : null;

    // The DM's template for each kind of page the builder writes, as the model is shown it.
    private async Task<IReadOnlyDictionary<string, string>?> OutlinesAsync(CampaignAccess access)
    {
        if (templates == null)
        {
            return null;
        }

        var all = await templates.GetAsync(access, new Localizer());
        var outlines = new Dictionary<string, string>();
        foreach (var kind in new[] { WikiPageKind.Person, WikiPageKind.Place, WikiPageKind.Faction, WikiPageKind.Quest })
        {
            if (TemplateSet.ForKind(all, kind) is { } template && !string.IsNullOrWhiteSpace(template.Body))
            {
                outlines[kind.ToString().ToLowerInvariant()] = LiveTemplate.Sample(template.Body);
            }
        }

        return outlines;
    }

    /// <summary>Pages, places and cast members whose name (or a page's text) holds <paramref name="query"/>; with no query, an
    /// overview of what the campaign has. One line each, with the key a proposal uses to point at it.</summary>
    public async Task<string> SearchWorldAsync(CampaignDocument campaign, CampaignAccess access, string? query)
    {
        DmOnly(access);
        var q = query?.Trim() ?? string.Empty;
        bool Hit(string? text) => q.Length == 0 || (text?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);

        var pages = (await wiki.GetVisibleForCampaignAsync(access)).ToList();
        var allRegions = (await regions.GetVisibleForCampaignAsync(access)).ToList();
        var actors = (await actorRepository.GetVisibleForCampaignAsync(access)).ToList();
        var names = Names(actors, allRegions);
        var lines = new List<string>();
        lines.AddRange(pages.Where(p => Hit(p.Title) || Hit(p.Body)).Take(ContextCap)
            .Select(p => $"page existing:{p.Slug} - {p.Title} ({p.Kind.ToString().ToLowerInvariant()}): {TextFormatting.Summary(Plain(p.Body, names), 140)}"));
        lines.AddRange(allRegions.Where(r => Hit(r.Name)).Take(ContextCap)
            .Select(r => $"region existing:{WorldBundle.RegionPrefix}{r.Id} - {r.Name} ({r.Kind.ToString().ToLowerInvariant()}, {r.Locations.Count} places)"));
        lines.AddRange((await facts.GetVisibleForCampaignAsync(access, new HashSet<string>())).Where(f => Hit(f.Summary) || Hit(f.Details)).Take(ContextCap)
            .Select(f => $"secret existing:{WorldBundle.FactPrefix}{f.Id} - {f.Summary}"));
        foreach (var region in allRegions)
        {
            lines.AddRange(region.Locations.Where(l => Hit(l.Name)).Take(ContextCap)
                .Select(l => $"place existing:{WorldBundle.PlacePrefix}{l.Id} - {l.Name} ({KindName(l.Kind)}) in {Path(region, l)}"));
        }

        lines.AddRange(actors.Where(a => a.Kind != ActorKind.PlayerCharacter && Hit(a.Name)).Take(ContextCap)
            .Select(a => $"cast existing:{WorldBundle.ActorPrefix}{a.Id} - {a.Name} ({(a.Kind == ActorKind.Monster ? "monster" : "npc")}){(PageOf(a, pages) is { } page ? $", page existing:{page.Slug}" : "")}"));
        lines.AddRange(actors.Where(a => a.Kind == ActorKind.PlayerCharacter && Hit(a.Name)).Take(12).Select(a => $"player character - {a.Name}"));

        if (lines.Count == 0)
        {
            return q.Length == 0 ? "The campaign has no pages, places or cast members yet." : $"Nothing in the campaign mentions \"{q}\".";
        }

        return string.Join('\n', lines);
    }

    /// <summary>What the ticked entries' text links to by name that neither the proposal nor the campaign has (a page's title or slug,
    /// a place, a cast member): things the model mentioned and did not write. The DM can ask for them one by one.</summary>
    public async Task<IReadOnlyList<MissingMention>> MissingMentionsAsync(CampaignAccess access, WorldBundle bundle)
    {
        DmOnly(access);
        var known = new List<string>();
        foreach (var page in await wiki.GetVisibleForCampaignAsync(access))
        {
            known.Add(page.Title);
            known.Add(page.Slug);
        }

        var allRegions = (await regions.GetVisibleForCampaignAsync(access)).ToList();
        known.AddRange(allRegions.Select(r => r.Name));
        known.AddRange(allRegions.SelectMany(r => r.Locations).Select(l => l.Name));
        known.AddRange((await actorRepository.GetVisibleForCampaignAsync(access)).Select(a => a.Name));
        return WorldBundleParser.MissingMentions(bundle, known);
    }

    /// <summary>One page's full text (mentions as names), by its slug or title; null when there is no such page.</summary>
    public async Task<string?> PageAsync(CampaignAccess access, string slugOrTitle, CampaignDocument? campaign = null)
    {
        DmOnly(access);
        var key = slugOrTitle.Trim();
        if (key.StartsWith(WorldBundle.ExistingPrefix, StringComparison.OrdinalIgnoreCase))
        {
            // A place's description and a cast member's history are texts of their own, which an edit can replace.
            switch (WorldBundle.ParseTarget(key, out var targetId))
            {
                case EditTarget.Place: return await PlaceTextAsync(targetId, access, campaign);
                case EditTarget.Actor: return await ActorTextAsync(targetId, access);
                case EditTarget.Fact: return await FactTextAsync(targetId, access);
                case EditTarget.Region: return await RegionTextAsync(targetId, access);
                case EditTarget.Sheet: return await SheetTextAsync(targetId, campaign, access);
                case EditTarget.Encounter: return campaign == null ? null : await EncounterAsync(campaign, access, key);
                case EditTarget.Campaign: return CampaignText(await campaigns.GetAsync(access.CampaignId) ?? campaign);
            }

            key = key[WorldBundle.ExistingPrefix.Length..];
        }

        var pages = (await wiki.GetVisibleForCampaignAsync(access)).ToList();
        var page = pages.FirstOrDefault(p => string.Equals(p.Slug, key, StringComparison.OrdinalIgnoreCase))
                   ?? pages.FirstOrDefault(p => string.Equals(p.Slug, WikiText.Slugify(key), StringComparison.OrdinalIgnoreCase));
        if (page == null) return null;

        var names = Names((await actorRepository.GetVisibleForCampaignAsync(access)).ToList(), (await regions.GetVisibleForCampaignAsync(access)).ToList());
        var text = Cap(Editable(page.Body, names));
        return $"# {page.Title}\nkey: existing:{page.Slug}; kind: {page.Kind.ToString().ToLowerInvariant()}; {(page.Visibility == WikiVisibility.Party ? "shared with the party" : "GM only")}\n\n{text}";
    }

    /// <summary>The campaign's own settings as an edit of them (<c>existing:campaign:settings</c>) replaces them.</summary>
    private static string? CampaignText(CampaignDocument? campaign)
    {
        if (campaign == null) return null;
        static string Or(string? text) => string.IsNullOrWhiteSpace(text) ? "(none)" : text.Trim();
        return $"# {campaign.Name}\nkey: {WorldBundle.ExistingPrefix}{WorldBundle.CampaignKey}\ntagline (players read it): {Or(campaign.Tagline)}\n" +
               $"directions: {Or(string.Join(", ", CampaignDirections.Clean(campaign.Directions)))}\nbookLayout: {Codex.Core.Book.BookTemplates.Known(campaign.BookTemplate) ?? "(automatic)"}\n\n" +
               $"description (players read it):\n{Or(campaign.Description)}\n\nworldNotes (game master only):\n{Or(campaign.WorldNotes)}";
    }

    /// <summary>The conditions a place or an encounter lists, as one line for the model: an edit that gives <c>conditions</c> replaces the list, so the model must see what is stored to keep it.</summary>
    private async Task<string> ConditionsLineAsync(CampaignDocument? campaign, IReadOnlyCollection<string>? stored)
    {
        if (stored == null || stored.Count == 0) return "conditions: none";
        var system = campaign == null ? null : await SystemOfAsync(campaign);
        return "conditions (an edit that gives conditions replaces all of these; write them back to keep them): " + ConditionLists.Describe(system, stored);
    }

    private async Task<string?> PlaceTextAsync(string id, CampaignAccess access, CampaignDocument? campaign = null)
    {
        var allRegions = (await regions.GetVisibleForCampaignAsync(access)).ToList();
        foreach (var region in allRegions)
        {
            if (region.Locations.FirstOrDefault(p => p.Id == id) is not { } place) continue;
            var pages = (await wiki.GetVisibleForCampaignAsync(access)).ToList();
            var names = Names((await actorRepository.GetVisibleForCampaignAsync(access)).ToList(), allRegions);
            var page = string.IsNullOrEmpty(place.WikiPageId) ? null : pages.FirstOrDefault(p => p.Id == place.WikiPageId);
            return $"# {place.Name}\nkey: existing:{WorldBundle.PlacePrefix}{place.Id}; place in {Path(region, place)}; " +
                   $"this is the place's short description, which players read once the place is revealed ({(place.Visibility == ActorVisibility.Known ? "revealed: players can read it now" : "hidden from players for now")})" +
                   $"{(page != null ? $"; its page, which may hold what the place hides: existing:{page.Slug}" : "")}\n{await ConditionsLineAsync(campaign, place.Conditions)}\n\n{Cap(Editable(place.Description, names))}";
        }

        return null;
    }

    private async Task<string?> FactTextAsync(string id, CampaignAccess access)
    {
        if ((await facts.GetVisibleForCampaignAsync(access, new HashSet<string>())).FirstOrDefault(f => f.Id == id) is not { } fact) return null;
        var names = Names((await actorRepository.GetVisibleForCampaignAsync(access)).ToList(), (await regions.GetVisibleForCampaignAsync(access)).ToList());
        return $"# {fact.Summary}\nkey: existing:{WorldBundle.FactPrefix}{fact.Id}; a secret or rumour in Lore, {(fact.Visibility == FactVisibility.DmOnly ? "known only to the game master" : "already known to players")}; " +
               $"the title above is the fact itself and the text below is its details\n\n{Cap(Editable(fact.Details, names))}";
    }

    /// <summary>A character's sheet as an edit sees it: the keys a sheet edit may set, each with how it is written and its value now. Only for a
    /// character a sheet edit may change; derived values are not listed because they cannot be set.</summary>
    private async Task<string?> SheetTextAsync(string id, CampaignDocument? campaign, CampaignAccess access)
    {
        if (campaign == null || await actorRepository.GetVisibleAsync(id, access) is not { Retired: false } actor || actor.IsVault
            || ConsistencySnapshots.RoleOf(actor) == Codex.Core.Consistency.ActorRole.Monster) return null;
        var system = await SystemOfAsync(campaign);
        var keys = SheetProposal.EditableKeys(system);
        var sheet = actor.Sheet ?? new Dictionary<string, object>();
        var sb = new StringBuilder();
        sb.AppendLine($"# {actor.Name}");
        sb.AppendLine($"key: existing:{WorldBundle.SheetPrefix}{actor.Id}; the character's sheet values, which an edit with \"sheet\": {{\"key\": value}} sets (null clears a key). Only these keys can be set; hit points, armor class and bonuses are computed from them.");
        foreach (var key in keys)
        {
            var how = key.Kind switch
            {
                SheetKeyKind.Number => "number" + (key.Min != null || key.Max != null ? $" {key.Min?.ToString(CultureInfo.InvariantCulture)}..{key.Max?.ToString(CultureInfo.InvariantCulture)}" : string.Empty),
                SheetKeyKind.Boolean => "true or false",
                SheetKeyKind.Choice => "one of: " + string.Join(", ", key.Options ?? new List<string>()),
                SheetKeyKind.Reference => $"id of a Library {key.TargetTypes[0]}",
                SheetKeyKind.Picks => $"list of Library ids ({string.Join("/", key.TargetTypes)}), each \"id\" or \"id|choice:n\"",
                SheetKeyKind.References => $"the whole list of Library {key.TargetTypes[0]} ids: an edit sets the full new list, so write the ones to keep as well as the ones to add",
                SheetKeyKind.Tags => "list of words",
                _ => "text"
            };
            sb.AppendLine($"- {key.Key} ({key.Label}; {how}): {SheetProposal.Display(SheetProposal.ToJson(sheet.TryGetValue(key.Key, out var value) ? value : null))}");
        }

        return Cap(sb.ToString().TrimEnd());
    }

    private async Task<string?> RegionTextAsync(string id, CampaignAccess access)
    {
        if ((await regions.GetVisibleForCampaignAsync(access)).FirstOrDefault(r => r.Id == id) is not { } region) return null;
        return $"# {region.Name}\nkey: existing:{WorldBundle.RegionPrefix}{region.Id}; a region ({region.Kind.ToString().ToLowerInvariant()}) holding {region.Locations.Count} place(s); " +
               "it has no text: it can be renamed, changed to another regionKind, or deleted with every place in it. list_places shows its places.";
    }

    private async Task<string?> ActorTextAsync(string id, CampaignAccess access)
    {
        if (await actorRepository.GetVisibleAsync(id, access) is not { } actor) return null;
        var pages = (await wiki.GetVisibleForCampaignAsync(access)).ToList();
        var names = Names((await actorRepository.GetVisibleForCampaignAsync(access)).ToList(), (await regions.GetVisibleForCampaignAsync(access)).ToList());
        var page = PageOf(actor, pages);
        var text = Cap(Editable(actor.Biography, names));
        return $"# {actor.Name}\nkey: existing:{WorldBundle.ActorPrefix}{actor.Id}; this is the character's history, which players read once the character is revealed " +
               $"({(actor.Visibility == ActorVisibility.Known ? "revealed: players can read it now" : "hidden from players for now")})" +
               $"{(page != null ? $"; their page: existing:{page.Slug}" : "")}\n\n{text}";
    }

    /// <summary>Every region and the places in it as a tree, with the key a proposal uses as a place's parent.</summary>
    public async Task<string> PlacesAsync(CampaignAccess access)
    {
        DmOnly(access);
        var sb = new StringBuilder();
        foreach (var region in (await regions.GetVisibleForCampaignAsync(access)).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine((region.Kind == RegionKind.General ? $"Region: {region.Name}" : $"Region: {region.Name} ({region.Kind.ToString().ToLowerInvariant()})") + $" key: existing:{WorldBundle.RegionPrefix}{region.Id}");
            foreach (var (place, depth) in PlaceTree.Ordered(region.Locations))
            {
                sb.AppendLine($"{new string(' ', 2 + depth * 2)}- {place.Name} ({KindName(place.Kind)}{FeatureNotes(place.Feature)}) key: existing:{WorldBundle.PlacePrefix}{place.Id}");
            }
        }

        return sb.Length == 0 ? "The campaign has no places yet. New top-level places go into a region named by the proposal's \"region\"." : sb.ToString().TrimEnd();
    }


    // "; locked: DC 15; creature: a mimic": what a feature hides, so the model neither repeats nor contradicts it.
    private static string FeatureNotes(PlaceFeature? feature)
    {
        if (feature == null) return string.Empty;
        var notes = new List<string>();
        if (feature.Container) notes.Add("container");
        if (feature.Lock is { Length: > 0 } locked) notes.Add($"lock: {locked}");
        if (feature.Trap is { Length: > 0 } trap) notes.Add($"trap: {trap}");
        if (feature.Hazard is { } hazard) notes.Add($"hazard: {(hazard.IsHomebrew ? WorldBundle.ExistingPrefix + WorldBundle.HomebrewPrefix : string.Empty)}{hazard.Entry}");
        if (feature.Concealment is { Length: > 0 } hidden) notes.Add($"hidden: {hidden}");
        if (feature.Creature is { Length: > 0 } creature) notes.Add($"creature: {creature}");
        if (feature.Contents is { Length: > 0 } contents) notes.Add($"contents: {TextFormatting.Summary(contents, 120)}");
        return notes.Count == 0 ? string.Empty : "; " + string.Join("; ", notes);
    }

    /// <summary>A Library search, for a person's stats or for what exists already: "type/id: Name" lines. Without a type it
    /// searches the system's creatures.</summary>
    public async Task<string> SearchLibraryAsync(CampaignDocument campaign, CampaignAccess access, string? query, string? type)
    {
        DmOnly(access);
        var system = await SystemOfAsync(campaign);
        // With no type, words are looked for in everything (a name before a mention, so a creature asked for by name is still first); no words list the creatures.
        var searched = !string.IsNullOrWhiteSpace(type) ? new List<string?> { type.Trim() }
            : string.IsNullOrWhiteSpace(query) ? CreatureTypes(system).ToList<string?>() : new List<string?> { null };
        var lines = new List<string>();
        foreach (var t in searched)
        {
            lines.AddRange((await library.SearchAsync(campaign, access, query?.Trim() ?? string.Empty, t, limit: 20))
                .Select(i => $"{i.Entry.Type}/{i.Entry.Id}: {i.Entry.Name}" + (i.Homebrew is { } brew
                    ? $" (homebrew, key existing:{WorldBundle.HomebrewPrefix}{brew.Type}/{brew.EntryId}{(brew.Tags.Count > 0 ? "; tags: " + string.Join(", ", brew.Tags) : "")})"
                    : "")));
        }

        return lines.Count == 0 ? "No Library entry matches." : string.Join('\n', lines.Take(ContextCap));
    }

    /// <summary>One Library entry in full, by <c>type/id</c> or a homebrew entry's key: where it comes from, its tags, every field
    /// with its value (as JSON) and its rules text. What a variant starts from and what an edit of a homebrew entry changes.</summary>
    public async Task<string> EntryAsync(CampaignDocument campaign, CampaignAccess access, string key)
    {
        DmOnly(access);
        var text = key.Trim();
        var homebrewKey = text.StartsWith(WorldBundle.ExistingPrefix + WorldBundle.HomebrewPrefix, StringComparison.OrdinalIgnoreCase);
        if (homebrewKey) text = text[(WorldBundle.ExistingPrefix + WorldBundle.HomebrewPrefix).Length..];
        if (text.Split('/') is not [var type, var id] || type.Length == 0 || id.Length == 0)
        {
            return $"\"{key}\" is not an entry key; give type/id as search_library lists it (\"spell/fireball\").";
        }

        var item = homebrewKey ? await library.GetAsync(campaign, access, type, id, isHomebrew: true) : await library.GetOfferedAsync(campaign, access, type, id);
        if (item == null) return $"There is no Library entry {type}/{id}. Use search_library to find one.";

        var sb = new StringBuilder($"# {item.Entry.Name}\n");
        sb.AppendLine(item.Homebrew is { } brew
            ? $"type: {brew.Type}; homebrew of this campaign, key existing:{WorldBundle.HomebrewPrefix}{brew.Type}/{brew.EntryId} (an edit can change it); {(brew.IsPublished ? "published: players can read it" : "a draft, hidden from players")}"
            : $"type: {item.Entry.Type}; from the pack \"{item.SourceName}\", which cannot be changed: make a homebrew variant with \"basedOn\": \"{item.Entry.Type}/{item.Entry.Id}\"");
        if (item.Entry.Tags.Count > 0) sb.AppendLine("tags: " + string.Join(", ", item.Entry.Tags));
        if (item.Entry.Properties.Count > 0)
        {
            sb.AppendLine("properties:");
            foreach (var (name, value) in item.Entry.Properties) sb.AppendLine($"- {name}: {PropertyJson(value)}");
        }

        var description = item.Entry.Description ?? string.Empty;
        sb.AppendLine().Append(description.Length > MaxPageText ? description[..MaxPageText] + "\n[...]" : description);
        return sb.ToString().TrimEnd();
    }

    /// <summary>A field's value as the model reads it: JSON, whatever shape the database or a pack gave it.</summary>
    internal static string PropertyJson(object? value, bool asStored = false)
    {
        System.Text.Json.Nodes.JsonNode? Node(object? v) => v switch
        {
            null => null,
            // The database gives "2" back as the number 2.
            string text when asStored && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) => System.Text.Json.Nodes.JsonValue.Create(number),
            string text => System.Text.Json.Nodes.JsonValue.Create(text),
            bool b => System.Text.Json.Nodes.JsonValue.Create(b),
            long or int or short or byte => System.Text.Json.Nodes.JsonValue.Create(Convert.ToInt64(v, CultureInfo.InvariantCulture)),
            double or float or decimal => System.Text.Json.Nodes.JsonValue.Create(Convert.ToDouble(v, CultureInfo.InvariantCulture)),
            JsonElement element => System.Text.Json.Nodes.JsonNode.Parse(element.GetRawText()),
            System.Collections.IDictionary map => new System.Text.Json.Nodes.JsonObject(map.Keys.Cast<object>().Select(k => KeyValuePair.Create(k.ToString() ?? string.Empty, Node(map[k])))),
            System.Collections.IEnumerable list => new System.Text.Json.Nodes.JsonArray(list.Cast<object?>().Select(Node).ToArray()),
            _ => System.Text.Json.Nodes.JsonValue.Create(Convert.ToString(v, CultureInfo.InvariantCulture))
        };

        return Node(value)?.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "null";
    }

    /// <summary>The tags the campaign's wiki pages and homebrew entries use, most used first, so new ones match them.</summary>
    public async Task<string> TagsAsync(CampaignAccess access)
    {
        DmOnly(access);
        var pages = (await wiki.GetVisibleForCampaignAsync(access)).SelectMany(p => p.Tags).ToList();
        var brews = (await homebrew.GetVisibleForCampaignAsync(access)).SelectMany(h => h.Tags).ToList();
        var tags = pages.Select(t => (Tag: t, Page: true)).Concat(brews.Select(t => (Tag: t, Page: false)))
            .GroupBy(t => t.Tag.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Tag: g.First().Tag.Trim(), Pages: g.Count(t => t.Page), Homebrew: g.Count(t => !t.Page)))
            .OrderByDescending(t => t.Pages + t.Homebrew).ThenBy(t => t.Tag, StringComparer.OrdinalIgnoreCase)
            .Take(ContextCap * 2)
            .ToList();
        return tags.Count == 0
            ? "Nothing in the campaign is tagged yet."
            : string.Join('\n', tags.Select(t => $"{t.Tag}: {(t.Pages > 0 ? $"{t.Pages} page(s)" : "")}{(t.Pages > 0 && t.Homebrew > 0 ? ", " : "")}{(t.Homebrew > 0 ? $"{t.Homebrew} homebrew" : "")}"));
    }

    // How many subclasses the model writes with a new class. Guidance, not a check: the game master may ask for another number.
    private const int MinSubclasses = 2;
    private const int MaxSubclasses = 5;

    /// <summary>The fields a homebrew entry of <paramref name="type"/> fills, as "key: label, type, options; help" lines.</summary>
    public async Task<string> HomebrewFieldsAsync(CampaignDocument campaign, CampaignAccess access, string type)
    {
        DmOnly(access);
        var system = await SystemOfAsync(campaign);
        var key = TypeSpellings(await HomebrewTypesAsync(campaign, access, system), campaign.SystemId).GetValueOrDefault(type.Trim());
        if (key == null) return $"\"{type}\" is not a homebrew type.";
        var definition = system?.Canonical.FindType(key) ?? new ContentTypeDefinition { Type = key, Label = CampaignLibrary.Humanize(key) };
        var sb = new StringBuilder($"Fields of a {PromptLabel(key, definition)} (type \"{key}\"):\n");
        foreach (var f in await FieldSpecsAsync(campaign, access, system, definition))
        {
            var detail = f.Options is { Count: > 0 } ? ", options: " + string.Join(" | ", f.Options)
                : f.Min.HasValue || f.Max.HasValue ? $", {f.Min?.ToString() ?? "?"}-{f.Max?.ToString() ?? "?"}"
                : "";
            var hint = string.IsNullOrWhiteSpace(f.Hint) ? "" : "; " + f.Hint.Trim();
            if (f.TargetType != null) hint = $", or the ref of a {f.TargetType} entry in the same proposal{hint}";
            sb.AppendLine($"- {f.Key}: {f.Label}, {f.Type}{detail}{hint}");
        }

        // Where the system reads features or rolls off this type, say how an entry states what it does on the sheet.
        if (system != null && Codex.Core.AI.EntryGuide.For(system.Canonical, key) is { } grants) sb.AppendLine().AppendLine(grants);

        if (system != null && EntryOwners.Subclasses(system.Canonical) is { } sub && sub.ClassType == key)
        {
            sb.AppendLine().AppendLine($"A character of a class chooses one of its entries of type \"{sub.Type}\" at level {sub.Level}. A class has none until they are written, so write between {MinSubclasses} and {MaxSubclasses} with every new {key}, in the same proposal and with \"{sub.Property}\" " +
                $"set to this entry's ref, unless the game master asks for another number or for the {key} alone. If you know the {key} from a published or well-known homebrew, use the subclasses you remember it having, by name and in your own words, " +
                $"up to {MaxSubclasses}, and tell the game master that they come from memory and may differ from the original; never present one you made up as part of it. Otherwise, or where you remember fewer than {MinSubclasses}, make them up from the lore of the {key} and of this campaign: " +
                $"one for each really different path, order or source of power it suggests, and no more than that. " +
                $"More than {MinSubclasses} are too long for one call: propose the {key} with the first {MinSubclasses}, then add the others with \"add\": true, one or two at a time, before you answer. Read homebrew_fields for \"{sub.Type}\" first. What it gives at each level goes in the {sub.Type}'s own features, from level {sub.Level} on; " +
                $"the {key} has a feature at level {sub.Level} saying that the choice is made, and says at which later levels the choice brings more.");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>The working parts the campaign's system has for a homebrew ability to draw on (<see cref="SystemParts"/>).</summary>
    public async Task<string> PartsAsync(CampaignDocument campaign, CampaignAccess access)
    {
        DmOnly(access);
        var system = (await SystemOfAsync(campaign))?.Canonical;
        var parts = (system == null ? null : SystemParts.Describe(system, await FeatureEntriesAsync(campaign, access, system)))
                    ?? "This system reads no effects from homebrew entries: write what an ability does as text.";
        return system != null && SystemRuleText.Describe(system) is { } rules ? $"{parts}\n\n{rules}" : parts;
    }

    /// <summary>How a script on an ability is written, with the names of the campaign's system (<see cref="AbilityScriptTypings"/>).</summary>
    public async Task<string> ScriptGuideAsync(CampaignDocument campaign, CampaignAccess access)
    {
        DmOnly(access);
        var system = await SystemOfAsync(campaign);
        if (system == null || SystemParts.CarrierTypes(system.Canonical).Count == 0) return "This system runs no scripts on homebrew abilities: write what an ability does as text.";
        if (system.AbilityScriptsOff) return "Scripts are turned off on this server: use the working parts list_parts gives, or write what the ability does as text.";
        return $$"""
            A script is a JavaScript module on one ability. It exports one or more of {{string.Join(", ", AbilityScripts.Functions)}}. Each is called as (ev, sheet, ctx) after that happened to the character who
            has the ability, and returns a list of requests, which the app checks and carries out; a request it cannot carry out cancels them all. It changes only its own character, remembers nothing
            between calls, and has no import, network, timers or page. An ability with uses that acts on its own must check ctx.me.uses and ask for { uses: { by: -1 } } itself; its Use button spends one already.
            Keep it short, with a comment only where a rule is not plain. Example:

            /** @type {OnDamaged} */
            export function onDamaged(ev, sheet, ctx) {
              if (!ev.wentDown || ev.died || ctx.me.uses < 1) return [];
              return [{ uses: { by: -1 } }, { heal: { amount: 1 } }, { log: "Refuses to fall" }];
            }

            What it is handed and what it may ask for, as TypeScript:

            {{AbilityScriptTypings.For(system.Canonical)}}
            """;
    }

    private async Task<List<ContentEntry>> FeatureEntriesAsync(CampaignDocument campaign, CampaignAccess access, SystemDefinition system)
    {
        var entries = new List<ContentEntry>();
        foreach (var type in SystemParts.CarrierTypes(system)) entries.AddRange((await library.OptionsAsync(campaign, access, type)).Select(i => i.Entry));
        return entries;
    }
}
