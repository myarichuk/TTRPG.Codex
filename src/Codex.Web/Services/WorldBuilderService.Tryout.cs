using System.Text;
using Codex.Core.WorldBuilder;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Components;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>What the abilities of one proposed entry did when they were tried; null <paramref name="Rows"/>: they could not be.</summary>
public sealed record EntryTryout(IReadOnlyList<AbilityTryoutRow>? Rows)
{
    /// <summary>The game master should look: something could not be tried, or does less than its text says.</summary>
    public bool Doubtful => Rows == null || Rows.Any(r => r.Mark is TryoutMark.Partly or TryoutMark.Broken);
}

/// <summary>A homebrew entry as it is stored after an apply.</summary>
/// <param name="Differs">What is not as the game master accepted it, by the name the form gives it; empty when nothing; null when the entry could not be read.</param>
public sealed record ReadBack(string Name, IReadOnlyList<string>? Differs);

// The world builder's words held against what happened (docs/WORLD_BUILDER.md, "Says and does"): the abilities of a proposal tried before it is saved, and its entries read again after.
public sealed partial class WorldBuilderService
{
    private const int MaxReport = 8_000;

    private static readonly Lazy<ComponentRegistry> Basic = new(() =>
    {
        var registry = new ComponentRegistry();
        registry.Register<AttributesComponent>();
        registry.Register<ResourcePoolComponent>();
        registry.Register<StatModifierComponent>();
        registry.Register<TagsComponent>();
        registry.Register<ActiveEffectsComponent>();
        return registry;
    });

    /// <summary>Tries the abilities of every homebrew entry <paramref name="bundle"/> makes or changes (<see cref="AbilityTryout"/>), by the entry's ref. Of a changed entry, only the abilities
    /// that changed. A proposed script counts as accepted, unless the game master accepted other words for it. Entries without abilities are not in it.</summary>
    /// <param name="culture">The language the lists and numbers are named in.</param>
    /// <param name="only">Try only the entry with this ref; the others are there for it to name.</param>
    public async Task<IReadOnlyDictionary<string, EntryTryout>> TryOutAsync(CampaignDocument campaign, CampaignAccess access, WorldBundle bundle, string culture, string? only = null)
    {
        DmOnly(access);
        var tried = new Dictionary<string, EntryTryout>(StringComparer.Ordinal);
        if ((await SystemOfAsync(campaign))?.Canonical is not { } system) return tried;
        var carriers = SystemParts.CarrierTypes(system).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var drafts = bundle.Drafts.Where(d => d.Type != null && carriers.Contains(d.Type) && !d.Remove && (d.Kind == DraftKinds.Homebrew || EditsHomebrew(d) && (d.Properties.Count > 0 || d.Scripts.Count > 0))).ToList();
        if (drafts.Count == 0) return tried;

        var made = drafts.ToDictionary(d => d, d => Proposed(system, bundle, d));
        var known = new WithProposed(await CachedEntryResolver.LoadAsync(library, campaign, access, system), made.Values.ToArray());
        var shown = system.Localize(culture);
        var name = Localizer.For(culture)["Actor.Script.Try.SampleName"];
        foreach (var (draft, entry) in made.Where(m => only == null || m.Key.Ref == only))
        {
            try
            {
                var rows = await AbilityTryout.RunAsync(system, shown, known, components ?? Basic.Value, entry, name);
                tried[draft.Ref] = new EntryTryout(draft.Kind == DraftKinds.Edit ? Changed(system, draft, entry, rows) : rows);
            }
            catch (Exception ex)
            {
                // An entry the rules can't play is worth more as a warning than as a proposal nobody sees.
                log?.LogWarning(ex, "Campaign {CampaignId}: the proposed entry {Name} could not be tried", campaign.Id, draft.Name);
                tried[draft.Ref] = new EntryTryout((IReadOnlyList<AbilityTryoutRow>?)null);
            }
        }

        return tried;
    }

    private static bool EditsHomebrew(WorldDraft draft) => draft.Kind == DraftKinds.Edit && WorldBundle.ParseTarget(draft.Target ?? string.Empty, out _) == EditTarget.Homebrew;

    /// <summary>The entry as it would be stored, but for its id: the draft's ref, which is what the others of the proposal call it by.</summary>
    private static ContentEntry Proposed(SystemDefinition system, WorldBundle bundle, WorldDraft draft, bool onlyAccepted = false, Func<WorldDraft, string?>? idOf = null)
    {
        var entry = EntryOf(draft);
        entry.SystemId = system.Id;
        entry.Description = draft.Body ?? draft.Before ?? draft.Pitch;
        entry.Properties = bundle.SettleReferences(entry.Properties, idOf ?? (d => d.Ref));
        foreach (var script in draft.Scripts.Where(s => !onlyAccepted || !string.IsNullOrWhiteSpace(s.Accepted)))
        {
            entry.Properties = AbilityScripts.With(system, entry, script.Ability, script.Accepted ?? script.Script) ?? entry.Properties;
        }

        return entry;
    }

    private static IReadOnlyList<AbilityTryoutRow> Changed(SystemDefinition system, WorldDraft draft, ContentEntry entry, IReadOnlyList<AbilityTryoutRow> rows)
    {
        var before = new ContentEntry { Id = entry.Id, Type = entry.Type, Name = entry.Name, Properties = draft.BeforeProperties ?? new() };
        var old = AbilityScripts.Abilities(system, before).Select(a => PropertyJson(a.Data)).ToHashSet(StringComparer.Ordinal);
        var changed = AbilityScripts.Abilities(system, entry).Where(a => !old.Contains(PropertyJson(a.Data))).Select(a => a.Name.Length > 0 ? a.Name : entry.Name).ToList();
        return rows.Where(r => changed.Any(c => r.Name.Equals(c, StringComparison.OrdinalIgnoreCase) || r.Name.StartsWith(c + ": ", StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>What the tryout saw, for the model: it is all it may tell the game master the entries do. Null when nothing was tried.</summary>
    internal static string? Report(WorldBundle bundle, IReadOnlyDictionary<string, EntryTryout> tried)
    {
        var english = Localizer.For("en");
        string Say(IEnumerable<EventMessage> lines) => string.Join(" ", lines.Select(l => l.Render(english)));
        var sb = new StringBuilder();
        foreach (var draft in bundle.Drafts)
        {
            if (!tried.TryGetValue(draft.Ref, out var entry)) continue;
            sb.AppendLine($"{draft.Ref} \"{draft.Name}\":");
            if (entry.Rows == null)
            {
                sb.AppendLine("- could not be tried: its data breaks the rules engine.");
                continue;
            }

            foreach (var row in entry.Rows.Where(r => r.Mark != TryoutMark.TextOnly))
            {
                sb.Append($"- {row.Name}: {(row.Mark == TryoutMark.Works ? "works." : row.Mark == TryoutMark.Partly ? "partly." : "BROKEN.")} {Say(row.Does)}");
                if (row.Problems.Count > 0) sb.Append($" PROBLEM: {Say(row.Problems)}");
                if (row.Unbacked.Count > 0) sb.Append($" In the text, and nothing does it: {string.Join(", ", row.Unbacked)}.");
                sb.AppendLine();
            }

            if (entry.Rows.Where(r => r.Mark == TryoutMark.TextOnly).Select(r => r.Name).ToList() is { Count: > 0 } words) sb.AppendLine($"- text only, the app does nothing for: {string.Join(", ", words)}.");
        }

        var report = sb.ToString().TrimEnd();
        return report.Length == 0 ? null : report.Length > MaxReport ? report[..MaxReport] + "\n[cut; read the rest on the review screen]" : report;
    }

    /// <summary>Reads each homebrew entry the apply made or changed again from the database, and holds it against what the game master accepted.</summary>
    private async Task<IReadOnlyList<ReadBack>> ReadBackAsync(CampaignDocument campaign, CampaignAccess access, WorldBundle bundle, IReadOnlyDictionary<string, string> entryIds)
    {
        var drafts = Kept(bundle).Where(d => d.Kind == DraftKinds.Homebrew && !string.IsNullOrEmpty(d.Type) || EditsHomebrew(d) && !d.Remove).ToList();
        if (drafts.Count == 0) return [];
        try
        {
            var system = await SystemOfAsync(campaign);
            var shown = system?.Localize(Lang);
            var l = Localizer.For(Lang);
            var all = (await homebrew.GetVisibleForCampaignAsync(access)).ToList();
            var read = new List<ReadBack>();
            foreach (var draft in drafts)
            {
                var key = draft.Kind == DraftKinds.Homebrew ? $"{draft.Type}/{entryIds.GetValueOrDefault(draft.Ref)}" : WorldBundle.ParseTarget(draft.Target!, out var target) == EditTarget.Homebrew ? target : string.Empty;
                var id = draft.SavedAs.GetValueOrDefault("homebrew") ?? all.FirstOrDefault(e => string.Equals($"{e.Type}/{e.EntryId}", key, StringComparison.OrdinalIgnoreCase))?.Id;
                var name = (draft.Rename ?? draft.Name).Trim();
                // By its id: a query may answer from before the save.
                if (id == null || (await homebrew.GetVisibleAsync(id, access) ?? all.FirstOrDefault(e => e.Id == id)) is not { } stored)
                {
                    read.Add(new ReadBack(name, null));
                    continue;
                }

                var wanted = system == null ? EntryOf(draft) : Proposed(system.Canonical, bundle, draft, onlyAccepted: true, d => entryIds.GetValueOrDefault(d.Ref));
                IEnumerable<string> fields = draft.Scripts.Any(s => s.Accepted != null) ? wanted.Properties.Keys.Union(draft.Properties.Keys) : draft.Properties.Keys;
                fields = fields.Union(draft.Cleared);
                var differs = new List<string>();
                if (stored.Name != name) differs.Add(l["WorldChat.Tryout.PartName"]);
                if ((draft.Kind == DraftKinds.Homebrew ? draft.Body ?? draft.Pitch : draft.Body) is { } body && (stored.Description ?? string.Empty).Trim() != WorldBundleParser.ResolveLinks(body, bundle, keepLinks: false).Trim()) differs.Add(l["WorldChat.Tryout.PartText"]);
                differs.AddRange(fields.Where(f => !Same(stored.Properties.GetValueOrDefault(f), wanted.Properties.GetValueOrDefault(f)))
                    .Select(f => shown?.FindType(draft.Type ?? stored.Type)?.Fields.FirstOrDefault(x => x.Key.Equals(f, StringComparison.OrdinalIgnoreCase))?.Label ?? f));
                read.Add(new ReadBack(name, differs));
            }

            return read;
        }
        catch (Exception ex)
        {
            // Everything is stored by now: a check that fails must not say the apply did.
            log?.LogError(ex, "Campaign {CampaignId}: the entries an apply stored could not be read back", campaign.Id);
            return drafts.Select(d => new ReadBack((d.Rename ?? d.Name).Trim(), null)).ToList();
        }
    }
}
