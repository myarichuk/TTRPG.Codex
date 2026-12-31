using Codex.Core;
using Codex.Runtime;
using Codex.Core.WorldBuilder;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Web.Services;

// A proposed homebrew entry in the homebrew form, before anything of it is stored (docs/WORLD_BUILDER.md, "Says and does").
public sealed partial class WorldBuilderService
{
    /// <summary>The proposed entry as the homebrew form edits it: whole, with every proposed script in its place, accepted or not. Its id is the draft's ref (for an edit, the entry's own).</summary>
    public async Task<HomebrewEntryDocument> ForHandAsync(CampaignDocument campaign, WorldBundle bundle, WorldDraft draft) =>
        ForHand((await SystemOfAsync(campaign))!.Canonical, bundle, draft, campaign);

    private static HomebrewEntryDocument ForHand(SystemDefinition system, WorldBundle bundle, WorldDraft draft, CampaignDocument campaign)
    {
        var entry = EntryOf(draft);
        foreach (var script in draft.Scripts) entry.Properties = AbilityScripts.With(system, entry, script.Ability, script.Accepted ?? script.Script) ?? entry.Properties;
        return new HomebrewEntryDocument
        {
            CampaignId = campaign.Id, SystemId = campaign.SystemId, Type = entry.Type, EntryId = entry.Id, Name = (draft.Rename ?? draft.Name).Trim(), Properties = entry.Properties,
            IsPublished = draft.SharedWithPlayers,
            Description = WorldBundleParser.ResolveLinks(draft.Body ?? draft.Before ?? draft.Pitch, bundle, keepLinks: false),
            Tags = [.. draft.Kind == DraftKinds.Edit && !draft.Retag ? draft.BeforeTags ?? [] : draft.Tags]
        };
    }

    /// <summary>Puts what the game master made of the entry (<see cref="ForHandAsync"/>) into the proposal. A script they did not touch stays as undecided as it was; one they changed is accepted as they left it.</summary>
    public async Task TakeHandAsync(CampaignDocument campaign, WorldBundle bundle, WorldDraft draft, HomebrewEntryDocument edited)
    {
        var system = (await SystemOfAsync(campaign))!.Canonical;
        var opened = ForHand(system, bundle, draft, campaign);
        var abilities = AbilityScripts.Abilities(system, new ContentEntry { Id = edited.EntryId, Type = edited.Type, Name = edited.Name, Properties = edited.Properties });
        foreach (var script in draft.Scripts.ToList())
        {
            var shown = script.Accepted ?? script.Script;
            string? On(IDictionary<string, object> data) => data.TryGetValue(AbilityScripts.Key, out var text) ? text?.ToString() : null;
            // By name; a renamed ability is the one that holds the script now.
            var found = abilities.Where(a => a.Name.Equals(script.Ability, StringComparison.OrdinalIgnoreCase)).ToList() is [var named] ? named : abilities.FirstOrDefault(a => On(a.Data) == shown);
            if (found.Data == null || On(found.Data) is not { } now || string.IsNullOrWhiteSpace(now))
            {
                draft.Scripts.Remove(script);
                continue;
            }

            script.Ability = found.Name;
            if (now != shown) script.Accepted = now;
            // The script waits beside the entry, not in it: leaving it out must bring the old one back.
            if (script.Before.Length > 0) found.Data[AbilityScripts.Key] = script.Before;
            else found.Data.Remove(AbilityScripts.Key);
        }

        if (edited.Description != opened.Description) draft.Body = edited.Description;
        if (draft.Kind == DraftKinds.Edit)
        {
            var before = draft.BeforeProperties ?? new();
            draft.Rename = edited.Name.Trim() == draft.Name ? null : edited.Name.Trim();
            draft.Properties = edited.Properties.Where(p => !Same(before.GetValueOrDefault(p.Key), p.Value)).ToDictionary(p => p.Key, p => p.Value);
            draft.Cleared = before.Keys.Where(k => !edited.Properties.ContainsKey(k)).ToList();
            draft.Retag = !edited.Tags.SequenceEqual(draft.BeforeTags ?? [], StringComparer.Ordinal);
        }
        else
        {
            draft.Name = edited.Name.Trim();
            draft.Properties = edited.Properties;
        }

        draft.Tags = edited.Tags;
        draft.ByHand = true;
    }

    /// <summary>The proposal was read again from what the model wrote (it added entries): what the game master changed by hand stays.</summary>
    internal static void KeepHand(WorldDraft theirs, WorldDraft draft)
    {
        (draft.Name, draft.Rename, draft.Body, draft.Tags, draft.Retag) = (theirs.Name, theirs.Rename, theirs.Body, theirs.Tags, theirs.Retag);
        (draft.Properties, draft.Cleared, draft.Scripts, draft.ByHand) = (theirs.Properties, theirs.Cleared, theirs.Scripts, true);
        draft.Selected = theirs.Selected;
    }

    /// <summary>What an entry's abilities do as it stands in the homebrew form. Null when it has none the system reads.</summary>
    /// <param name="among">The proposal it is part of, so it can name the others; null for the campaign's own homebrew.</param>
    public async Task<EntryTryout?> TryOutAsync(CampaignDocument campaign, CampaignAccess access, HomebrewEntryDocument entry, string culture, WorldBundle? among = null)
    {
        var id = entry.EntryId is { Length: > 0 } own ? own : "draft";
        // An edit's place in the proposal is under its ref, not the entry's id.
        var bundle = new WorldBundle
        {
            Drafts = [.. (among?.Drafts ?? []).Where(d => d.Ref != id && !(EditsHomebrew(d) && EntryOf(d).Id == id)), new WorldDraft { Ref = id, Kind = DraftKinds.Homebrew, Type = entry.Type, Name = entry.Name, Body = entry.Description, Properties = entry.Properties }]
        };
        var tried = (await TryOutAsync(campaign, access, bundle, culture, id)).GetValueOrDefault(id);
        return tried?.Rows is { Count: 0 } ? null : tried;
    }
}
