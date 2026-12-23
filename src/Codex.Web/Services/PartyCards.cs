using Codex.Web.Components.Campaign;
using System.Globalization;
using System.Text.RegularExpressions;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>One number a character stands out with: "Dexterity 17 (+3)", "Stealth +7".</summary>
public sealed record PartyTrait(string Label, string Value);

/// <summary>A player's character as the GM builds the world around them: who they are, what they are best at, and what the world has for them already.</summary>
/// <param name="Summary">The fields the system lists for a summary, in order: the key, and the value as a person reads it.</param>
/// <param name="Pages">The wiki pages that mention them, by title.</param>
/// <param name="Ideas">Their player's ideas for the world that wait for the GM.</param>
public sealed record PartyCard(ActorDocument Actor, IReadOnlyList<(string Key, string Value)> Summary, IReadOnlyList<PartyTrait> Attributes, IReadOnlyList<PartyTrait> Skills,
    IReadOnlyList<WikiPageDocument> Pages, IReadOnlyList<WorldIdea> Ideas);

/// <summary>
/// The party as the GM's party view and the world builder's <c>read_party</c> tool show it (docs/WORLD_BUILDER.md). For the GM alone: it is made of what only the GM
/// may read whole (every history, every page). It never holds anyone's private notes or journal.
/// </summary>
public static class PartyCards
{
    private const int TopAttributes = 3;
    private const int TopSkills = 4;

    /// <summary>The player characters in play that count as the party (a familiar does not).</summary>
    public static IReadOnlyList<ActorDocument> Members(SystemDefinition? system, IEnumerable<ActorDocument> actors) =>
        actors.Where(a => a.Kind == ActorKind.PlayerCharacter && !a.Retired && SheetLayout.IsPartyMember(system, a.Sheet))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <param name="actors">Every actor of the campaign: the party is picked from them, and a sheet's links (a scoundrel's crew) are read from them.</param>
    /// <param name="nameOf">An entry's name for the reader.</param>
    public static IReadOnlyList<PartyCard> Build(SystemDefinition? system, IEntryResolver resolver, IReadOnlyCollection<ActorDocument> actors, IReadOnlyCollection<WikiPageDocument> pages,
        CultureInfo culture, Func<ContentEntry, string> nameOf)
    {
        var linked = new ActorLinkedSheets(actors);
        var engine = system == null ? null : new SheetRuleEngine(system, resolver) { Options = false };
        return Members(system, actors).Select(actor =>
        {
            var evaluation = engine?.Evaluate(actor.Sheet, linked);
            return new PartyCard(actor,
                system == null ? Array.Empty<(string, string)>() : Summary(system, actor.Sheet, culture, (type, id) => resolver.Resolve(type, id) is { } entry ? nameOf(entry) : null).ToList(),
                system == null ? Array.Empty<PartyTrait>() : BestAttributes(system, evaluation!, actor.Sheet, culture),
                system == null ? Array.Empty<PartyTrait>() : BestSkills(system, evaluation!, resolver, actor.Sheet, linked, culture),
                pages.Where(p => Mentions(p, actor)).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
                actor.WorldIdeas.Where(i => i.Waiting).ToList());
        }).ToList();
    }

    /// <summary>The fields the system lists for a one-line summary (<see cref="FieldRoles.Summary"/>) that the sheet has, an entry by its name.</summary>
    public static IEnumerable<(string Key, string Value)> Summary(SystemDefinition system, IReadOnlyDictionary<string, object> sheet, CultureInfo culture, Func<string, string, string?> entryName)
    {
        foreach (var key in system.FieldRoles.Summary)
        {
            var value = SheetView.Text(sheet, key, culture);
            if (string.IsNullOrWhiteSpace(value)) continue;
            var field = system.ActorFields.FirstOrDefault(f => f.Key == key);
            yield return (key, field?.TargetEntityType is { } type ? entryName(type, value) ?? value : field?.Display(value) ?? value);
        }
    }

    // The highest scores. On a sheet nobody has filled in every score is the same, and none stands out.
    private static IReadOnlyList<PartyTrait> BestAttributes(SystemDefinition system, SheetEvaluation evaluation, IReadOnlyDictionary<string, object> sheet, CultureInfo culture)
    {
        var scores = system.Attributes
            .Select(a => (Attribute: a, Score: evaluation.Attributes?.Totals is { } totals && totals.TryGetValue(a.Key, out var total) ? total : YamlValues.GetInt(sheet, a.Key) ?? a.Default))
            .ToList();
        if (scores.Count == 0) return Array.Empty<PartyTrait>();
        var lowest = scores.Min(s => s.Score);
        return scores.Where(s => s.Score > lowest).OrderByDescending(s => s.Score).Take(TopAttributes)
            .Select(s => new PartyTrait(s.Attribute.Label,
                s.Attribute.IsModifier ? Signed(s.Score, culture)
                : s.Attribute.ModifierFor(s.Score) is { } modifier ? $"{s.Score.ToString(culture)} ({Signed(modifier, culture)})"
                : s.Score.ToString(culture)))
            .ToList();
    }

    // The best of the skills the character trained. A system with no skill rules keeps its skills or actions in a sheet kind's keyed list, where one counts once it has a rating.
    private static IReadOnlyList<PartyTrait> BestSkills(SystemDefinition system, SheetEvaluation evaluation, IEntryResolver resolver, IReadOnlyDictionary<string, object> sheet, ILinkedSheets linked, CultureInfo culture)
    {
        if (evaluation.Skills.Count > 0)
        {
            return evaluation.Skills.Where(s => s.Rank > 0 || s.Proficient).OrderByDescending(s => s.Bonus).ThenByDescending(s => s.Rank).Take(TopSkills)
                .Select(s => new PartyTrait(s.Label, Signed(s.Bonus, culture))).ToList();
        }

        if (SheetLayout.KindOf(system, sheet) is not { KeyedLists.Count: > 0 } kind) return Array.Empty<PartyTrait>();
        var model = new SheetModel(system, resolver, sheet, linked);
        foreach (var list in kind.KeyedLists)
        {
            if (list.ItemFields.FirstOrDefault(f => f.Type.Equals("Number", StringComparison.OrdinalIgnoreCase))?.Key is not { } rating) continue;
            var shown = list.Derive.ContainsKey("value") ? "value" : rating;
            var rated = model.Rows(list.Key, new[] { rating, shown }.Distinct())
                .Where(r => YamlValues.ToNumber(r.Cells[rating]) > 0)
                .OrderByDescending(r => YamlValues.ToNumber(r.Cells[shown]) ?? 0).Take(TopSkills)
                .Select(r => new PartyTrait(r.Label, SheetView.Format(r.Cells[shown], culture))).ToList();
            if (rated.Count > 0) return rated;
        }

        return Array.Empty<PartyTrait>();
    }

    private static string Signed(int number, CultureInfo culture) => number.ToString("+0;-0;+0", culture);

    // First words of a name that are no name of their own.
    private static readonly HashSet<string> Titles = new(StringComparer.OrdinalIgnoreCase) { "the", "sir", "lord", "lady", "dame", "brother", "sister", "father", "mother", "captain", "doctor" };

    /// <summary>Whether a page is about the character or names them: as a mention, in full, or by the first name, which is what a GM usually types. One the GM let their
    /// player alone read counts too (an approved idea of theirs).</summary>
    public static bool Mentions(WikiPageDocument page, ActorDocument actor)
    {
        if (page.ActorId == actor.Id || page.KnownTo.Contains(actor.Id) || actor.WorldIdeas.Any(i => i.PageSlug == page.Slug)) return true;
        var text = page.Title + "\n" + page.Body;
        if (text.Contains(SessionMentions.Token(MentionKind.Actor, actor.Id), StringComparison.Ordinal)) return true;
        var name = actor.Name.Trim();
        if (name.Length == 0) return false;
        var first = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
        return Named(text, name, RegexOptions.IgnoreCase) || (first.Length > 2 && !Titles.Contains(first) && Named(text, first, RegexOptions.None));
    }

    private static bool Named(string text, string name, RegexOptions options) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", options | RegexOptions.CultureInvariant);
}

/// <summary>What the party's cards need, read together.</summary>
/// <param name="Players">The players' usernames by their ids.</param>
public sealed record PartyView(IReadOnlyList<PartyCard> Cards, IReadOnlyDictionary<string, string> Players, MentionDirectory Mentions, List<WikiPageDocument> Pages);

/// <summary>Reads the party for the screens that show its cards: the GM's party view, and the world builder's party tab.</summary>
public sealed class PartyCardSource(IWikiRepository wiki, IUserRepository users, MentionSources mentionSources, CampaignLibrary library, IContentRegistry registry, Localizer L)
{
    public async Task<PartyView> LoadAsync(CampaignContext ctx)
    {
        var players = await MemberNames.LoadAsync(users, ctx.Campaign);
        var mentions = await mentionSources.DirectoryAsync(ctx.Campaign, ctx.Access, ctx.AllActors);
        var pages = (await wiki.GetVisibleForCampaignAsync(ctx.Access)).ToList();
        IEntryResolver resolver = ctx.System == null ? NullEntryResolver.Instance : await CachedEntryResolver.LoadAsync(library, ctx.Campaign, ctx.Access, ctx.System);
        return new PartyView(PartyCards.Build(ctx.System, resolver, ctx.AllActors, pages, L.Culture, entry => registry.Name(entry, L.Culture.Name)), players, mentions, pages);
    }
}
