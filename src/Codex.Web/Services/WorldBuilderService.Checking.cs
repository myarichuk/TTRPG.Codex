using System.Text.RegularExpressions;
using Codex.Core.AI;
using Codex.Core.WorldBuilder;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;

namespace Codex.Web.Services;

// The world builder's check of a proposal: what it would change, what it lacks, and each person's stats in the Library.
public sealed partial class WorldBuilderService
{
    /// <summary>Checks a proposal against what the campaign has, and finds each person's stats in the Library. Nothing is saved.</summary>
    public async Task<ProposalCheck> CheckAsync(CampaignDocument campaign, CampaignAccess access, string json)
    {
        DmOnly(access);
        var system = await SystemOfAsync(campaign);
        var types = await HomebrewTypesAsync(campaign, access, system);
        var spellings = TypeSpellings(types, campaign.SystemId);

        // The parser is pure, so the fields of every type the proposal names are looked up first.
        var fields = new Dictionary<string, IReadOnlyList<FieldSpec>>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in TypeField.Matches(json).Concat(HomebrewKey.Matches(json)))
        {
            if (spellings.GetValueOrDefault(match.Groups[1].Value) is { } key && !fields.ContainsKey(key))
            {
                var definition = system?.Canonical.FindType(key) ?? new ContentTypeDefinition { Type = key };
                fields[key] = await FieldSpecsAsync(campaign, access, system, definition);
            }
        }

        var pages = (await wiki.GetVisibleForCampaignAsync(access)).GroupBy(p => p.Slug, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Title, StringComparer.OrdinalIgnoreCase);
        var places = (await regions.GetVisibleForCampaignAsync(access)).SelectMany(r => r.Locations).Select(l => l.Id).ToList();
        var castIds = (await actorRepository.GetVisibleForCampaignAsync(access)).Where(a => a.Kind != ActorKind.PlayerCharacter).Select(a => a.Id).ToList();
        var brews = (await homebrew.GetVisibleForCampaignAsync(access)).ToList();
        var brewKeys = brews.GroupBy(h => $"{h.Type}/{h.EntryId}", StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        var regionNames = (await regions.GetVisibleForCampaignAsync(access)).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Name);
        var factNames = (await facts.GetVisibleForCampaignAsync(access, new HashSet<string>())).GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First().Summary);
        var pageIds = (await wiki.GetVisibleForCampaignAsync(access)).GroupBy(p => p.Slug, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        // The checker runs only for a proposal that cites issues: it reads the whole campaign.
        var open = json.Contains("\"resolves\"", StringComparison.Ordinal) && consistency != null
            ? (await consistency.CheckAsync(campaign, access)).Open
            : Array.Empty<Codex.Core.Consistency.Issue>();
        var culture = Lang;
        // The characters whose sheet a proposal may change: those the sheet checks look at (not retired, not a creature, not the vault's).
        var sheetIds = json.Contains("\"sheet\"", StringComparison.Ordinal)
            ? (await actorRepository.GetVisibleForCampaignAsync(access)).Where(a => !a.IsVault && !a.Retired && ConsistencySnapshots.RoleOf(a) != Codex.Core.Consistency.ActorRole.Monster).Select(a => a.Id).ToList()
            : new List<string>();
        // Plans are read only for a proposal that mentions encounters (as a kind or a target).
        var existingEncounters = json.Contains("encounter", StringComparison.OrdinalIgnoreCase) ? await ExistingEncountersAsync(access) : new Dictionary<string, string>();
        var rules = new ProposalRules(spellings, pages, places, key => fields.GetValueOrDefault(key) ?? Array.Empty<FieldSpec>(),
            system == null ? null : (key, value) => system.CanonicalOption(culture, key, value), castIds, brewKeys,
            regionNames, factNames, HazardTypeOf(system), pageIds, system, sheetIds, existingEncounters, system == null ? null : CreatureTypes(system));
        var check = WorldBundleParser.ParseProposal(json, rules, open);

        await FindStatsAsync(campaign, access, check.Bundle);
        var editErrors = await FillEditsAsync(check.Bundle, access);
        foreach (var draft in check.Bundle.Drafts.Where(d => d is { Kind: DraftKinds.Edit, SuggestedStats: not null }))
        {
            draft.Stats = null;
            await FindStatsAsync(campaign, access, check.Bundle, draft);
            if (draft.Stats is not { } creature || system?.FindType(creature.Type)?.ActorBlueprint != true)
            {
                editErrors.Add($"{draft.Ref} (edit '{draft.Name}'): stats '{draft.SuggestedStats}' are not a creature in the Library; use type/id as search_library lists it.");
            }
        }

        var (sheetErrors, sheetWarnings) = await SheetsAsync(campaign, access, system, check.Bundle);
        editErrors.AddRange(sheetErrors);
        editErrors.AddRange(await VariantsAsync(campaign, access, check.Bundle));
        editErrors.AddRange(Scripts(system, check.Bundle));
        var (hazardErrors, hazardWarnings) = await HazardsAsync(campaign, access, system, check.Bundle);
        editErrors.AddRange(hazardErrors);
        editErrors.AddRange(await ConditionsAsync(campaign, access, system, check.Bundle));
        editErrors.AddRange(await ConditionListsAsync(campaign, access, system, check.Bundle));
        editErrors.AddRange(await PicksAsync(campaign, access, check.Bundle));
        var (encounterErrors, encounterWarnings) = await EncountersAsync(campaign, access, system, check.Bundle);
        editErrors.AddRange(encounterErrors);
        FillTagged(check.Bundle, (await wiki.GetVisibleForCampaignAsync(access)).ToList(), brews);
        var warnings = check.Warnings.ToList();
        warnings.AddRange(hazardWarnings);
        warnings.AddRange(sheetWarnings);
        warnings.AddRange(encounterWarnings);
        warnings.AddRange(check.Bundle.Drafts.SelectMany(d => d.LostScripts().Select(s =>
            $"{d.Ref} (edit '{d.Name}'): the ability \"{s.Name}\" has a script the game master wrote, and the edit has no ability by that name, so the script would be lost; keep the ability and its name, unless the game master asked to change them.")));
        warnings.AddRange(await FeaturesAsync(campaign, access, system, check.Bundle));
        warnings.AddRange(check.Bundle.Drafts.SelectMany(d => MissingOwners(system, d).Select(f =>
            $"{d.Ref} ({d.Kind} '{d.Name}'): has no {f.Key}, so no character is ever offered it; give the {f.Key} an id homebrew_fields lists, or the ref of a {f.TargetEntityType} entry in this proposal.")));
        foreach (var draft in check.Bundle.Drafts.Where(d => d is { Kind: DraftKinds.Npc, Stats: null } && d.SuggestedStats != null && ProposedCreature(check.Bundle, d, system) == null))
        {
            warnings.Add($"{draft.Ref} (npc '{draft.Name}'): stats '{draft.SuggestedStats}' are not in the Library, so the sheet starts blank; use a name search_library finds.");
        }

        return check with { Warnings = warnings, Errors = check.Errors.Concat(editErrors).ToList() };
    }

    /// <summary>Finds the ability each proposed script is for and the script it has now, for the review to show beside it. One that names no ability, or can't be read, is an error; one that
    /// changes nothing is dropped. An edit that is only scripts arrives unticked, and accepting a script ticks it.</summary>
    private static List<string> Scripts(SystemDefinition? system, WorldBundle bundle)
    {
        var errors = new List<string>();
        foreach (var draft in bundle.Drafts.Where(d => d.Scripts.Count > 0))
        {
            var label = $"{draft.Ref} ({draft.Kind} '{draft.Name}')";
            var entry = EntryOf(draft);
            var abilities = system == null ? Array.Empty<(string Name, IDictionary<string, object> Data)>() : AbilityScripts.Abilities(system.Canonical, entry);
            if (abilities.Count == 0 || system!.AbilityScriptsOff)
            {
                errors.Add($"{label}: {(system?.AbilityScriptsOff == true ? "scripts are turned off on this server" : "it has no abilities that can carry a script")}; leave out \"scripts\".");
                continue;
            }

            foreach (var script in draft.Scripts)
            {
                var named = abilities.Where(a => a.Name.Length > 0 && a.Name.Equals(script.Ability, StringComparison.OrdinalIgnoreCase)).ToList();
                if (named.Count == 0 && (script.Ability.Length == 0 || new[] { draft.Name, draft.Rename }.Contains(script.Ability, StringComparer.OrdinalIgnoreCase))) named = abilities.Where(a => a.Name.Length == 0).ToList();
                if (named.Count != 1)
                {
                    errors.Add($"{label}: {(named.Count == 0 ? "no ability" : "more than one ability")} is called \"{script.Ability}\", so its script has nowhere to go; it has {string.Join(", ", abilities.Select(a => $"\"{(a.Name.Length > 0 ? a.Name : draft.Name)}\""))}.");
                    continue;
                }

                script.Ability = named[0].Name;
                script.Before = named[0].Data.TryGetValue(AbilityScripts.Key, out var now) ? now?.ToString()?.ReplaceLineEndings("\n") ?? string.Empty : string.Empty;
                if (AbilityScripts.Check(script.Script).Problem is { } problem) errors.Add($"{label}: the script of \"{(script.Ability.Length > 0 ? script.Ability : draft.Name)}\" can't be used, {problem.Text}.");
            }

            errors.AddRange(draft.Scripts.GroupBy(s => s.Ability, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => $"{label}: \"{(g.Key.Length > 0 ? g.Key : draft.Name)}\" has more than one script; give one."));
            draft.Scripts.RemoveAll(s => s.Script.Trim() == s.Before.Trim());
            if (draft.Kind == DraftKinds.Edit && draft is { Properties.Count: 0, Rename: null, Retag: false } && (draft.Body ?? string.Empty) == (draft.Before ?? string.Empty)) draft.Selected = false;
        }

        return errors;
    }

    /// <summary>The homebrew entry <paramref name="draft"/> proposes, as far as the rules read it: what it changes over what is there now. An edit keeps the entry's own id.</summary>
    public static ContentEntry EntryOf(WorldDraft draft)
    {
        var id = draft.Target is { } target && WorldBundle.ParseTarget(target, out var known) == EditTarget.Homebrew ? known[(known.IndexOf('/') + 1)..] : draft.Ref;
        var entry = new ContentEntry { Id = id, Type = draft.Type ?? string.Empty, Name = draft.Name, Properties = new Dictionary<string, object>(draft.BeforeProperties ?? new()) };
        foreach (var (key, value) in draft.Properties) entry.Properties[key] = value;
        foreach (var key in draft.Cleared) entry.Properties.Remove(key);
        return entry;
    }

    /// <summary>The entry of an edit was saved, or deleted, since the proposal was checked, so applying it would be refused.</summary>
    public async Task<bool> OutdatedAsync(WorldDraft draft, CampaignAccess access)
    {
        if (draft.BeforeStamp == null || WorldBundle.ParseTarget(draft.Target ?? string.Empty, out var id) != EditTarget.Homebrew) return false;
        var entry = (await homebrew.GetVisibleForCampaignAsync(access)).FirstOrDefault(h => string.Equals($"{h.Type}/{h.EntryId}", id, StringComparison.OrdinalIgnoreCase));
        return entry == null || HomebrewStamp(entry) != draft.BeforeStamp;
    }

    /// <summary>What the campaign says of itself now, beside what an edit of it sets.</summary>
    private static CampaignChange Now(CampaignDocument campaign) => new()
    {
        Tagline = campaign.Tagline, Description = campaign.Description, WorldNotes = campaign.WorldNotes,
        Directions = CampaignDirections.Clean(campaign.Directions), BookLayout = Codex.Core.Book.BookTemplates.Known(campaign.BookTemplate) ?? string.Empty
    };

    /// <summary>
    /// What a sheet edit does to the character's sheet as it is now: names the entry after the character, keeps the values it replaces for the
    /// review card (and so apply can tell the sheet changed since), and asks <see cref="SheetProposal.Check"/> about the Library and the
    /// sheet rules. A sheet that is gone, retired or a creature's is an error: nothing is changed through a stale review.
    /// </summary>
    private async Task<(List<string> Errors, List<string> Warnings)> SheetsAsync(CampaignDocument campaign, CampaignAccess access, SystemDefinition? system, WorldBundle bundle)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var drafts = bundle.Drafts.Where(d => d is { Kind: DraftKinds.Edit, Target: { } t } && WorldBundle.ParseTarget(t, out _) == EditTarget.Sheet).ToList();
        if (drafts.Count == 0) return (errors, warnings);
        if (system == null)
        {
            errors.AddRange(drafts.Select(d => $"{d.Ref} (edit '{d.Name}'): the campaign's game system is not installed, so no sheet can be changed."));
            return (errors, warnings);
        }

        var resolver = await CachedEntryResolver.LoadAsync(library, campaign, access, system);
        var actors = (await actorRepository.GetVisibleForCampaignAsync(access)).ToList();
        var enforcement = SheetRuleEngine.EffectiveEnforcement(system, campaign.RulesEnforcement);
        foreach (var draft in drafts)
        {
            WorldBundle.ParseTarget(draft.Target!, out var id);
            var label = $"{draft.Ref} (edit '{draft.Name}')";
            if (actors.FirstOrDefault(a => a.Id == id) is not { Retired: false } actor)
            {
                errors.Add($"{label}: that character is gone or retired.");
                continue;
            }

            draft.Name = actor.Name;
            draft.OutlineName = actor.Name;
            draft.SharedWithPlayers = actor.Visibility == ActorVisibility.Known || actor.Kind == ActorKind.PlayerCharacter;
            var sheet = actor.Sheet ?? new Dictionary<string, object>();
            draft.BeforeSheet = SheetProposal.Current(sheet, draft.SheetSet.Keys.Concat(draft.SheetClear)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            draft.BeforeStamp = Stamp(string.Join("\n", draft.BeforeSheet.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value)));
            var (e, w) = SheetProposal.Check(system, resolver, enforcement, sheet, draft.SheetSet, draft.SheetClear, label, await LinkedSheetsAsync(system, access, sheet));
            errors.AddRange(e);
            warnings.AddRange(w);
        }

        return (errors, warnings);
    }

    /// <summary>The sheets the character's links point to, loaded as the sheet page loads them (the campaign's own access, a system with sheet kinds,
    /// the ids the sheet's link keys name); null when there is nothing to load. Without them the rules cannot tell what a link brings.</summary>
    private async Task<ILinkedSheets?> LinkedSheetsAsync(SystemDefinition system, CampaignAccess access, IReadOnlyDictionary<string, object> sheet)
    {
        if (system.SheetKinds.Count == 0) return null;
        var ids = Codex.Runtime.ActorLinkedSheets.LinkedIds(sheet);
        return ids.Count == 0 ? null : new Codex.Runtime.ActorLinkedSheets(await actorRepository.GetForRulesAsync(access, ids));
    }

    /// <summary>The system's hazard type (HAZARDS_DESIGN.md 5), or null when it has none: then a place's hazard is ignored and its trap stays text.</summary>
    internal static string? HazardTypeOf(SystemDefinition? system) => system?.Canonical.EntityTypes.FirstOrDefault(t => t.Hazard != null)?.Type;

    /// <summary>The fields a homebrew entry, or an edited one as it will be, leaves empty and without which no character is offered it (<see cref="EntryOwners"/>).</summary>
    internal static IReadOnlyList<FieldDefinition> MissingOwners(SystemDefinition? system, WorldDraft draft)
    {
        if (system == null || draft.Type == null || draft.Remove || draft.Kind is not (DraftKinds.Homebrew or DraftKinds.Edit)) return [];
        var properties = new Dictionary<string, object>(draft.BeforeProperties ?? new());
        foreach (var (key, value) in draft.Properties) properties[key] = value;
        return EntryOwners.Missing(system, draft.Type, properties);
    }

    /// <summary>What the features of a proposal's homebrew would not do on the sheet: spending from a pool nothing has, and grants the homebrew form
    /// would refuse. Warnings, not errors: the text still reads right, and the game master may mean to add the pool next.</summary>
    private async Task<List<string>> FeaturesAsync(CampaignDocument campaign, CampaignAccess access, SystemDefinition? system, WorldBundle bundle)
    {
        var warnings = new List<string>();
        if (system?.Canonical is not { } canonical) return warnings;
        var carriers = SystemParts.CarrierTypes(canonical).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var made = bundle.Drafts.Where(d => d.Type != null && carriers.Contains(d.Type) && d.Properties.Count > 0 && d.Kind is DraftKinds.Homebrew or DraftKinds.Edit)
            .Select(d => (Draft: d, Entry: new ContentEntry { Id = d.Ref, Type = d.Type!, Name = d.Name, Properties = d.Properties })).ToList();
        if (made.Count == 0) return warnings;
        var known = await FeatureEntriesAsync(campaign, access, canonical);
        known.AddRange(made.Select(m => m.Entry));
        foreach (var (draft, entry) in made)
        {
            var label = $"{draft.Ref} ({draft.Kind} '{draft.Name}')";
            warnings.AddRange(FeatureGrantCheck.Problems(canonical, entry).Select(p => $"{label}: {p}"));
            warnings.AddRange(SystemParts.UnknownPools(canonical, entry, known)
                .Select(u => $"{label}: {u.Feature} spends from \"{u.Key}\", which nothing has, so it gets no button on the sheet; list_parts lists the pools there are, or give a feature \"uses\" with that key."));
            warnings.AddRange(SystemParts.UnknownTargets(canonical, entry)
                .Select(u => $"{label}: {u.Feature} changes \"{u.Target}\", which no rule here reads, so it does nothing; homebrew_fields lists the targets."));
            warnings.AddRange(SystemParts.UnknownConditions(canonical, entry).Select(c => $"{label}: puts on the condition \"{c}\", which this system does not have, so nobody gets it."));
        }

        return warnings;
    }

    /// <summary>What is wrong with the hazards a proposal makes or places. A homebrew hazard (new, or an edit's result) is held to the shape's loader checks,
    /// whose problems are errors (a hazard the table cannot run); its numbers are read against <c>hazards.scaling</c>, whose problems are warnings, never
    /// refusals: they go to the proposal's warnings and to the entry's own card, and the game master decides. An edit reports only what the edit introduced,
    /// so a number the game master wrote by hand is not nagged about when only the trigger changes. A Library hazard on a feature that is not in the Library
    /// is dropped with a warning, like any other link that names nothing; one that is really a homebrew entry is placed as homebrew. Fills the name of a
    /// placed hazard for the review card.</summary>
    private async Task<(List<string> Errors, List<string> Warnings)> HazardsAsync(CampaignDocument campaign, CampaignAccess access, SystemDefinition? system, WorldBundle bundle)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        if (HazardTypeOf(system) is not { } hazardType || system!.Canonical.FindType(hazardType) is not { } type) return (errors, warnings);

        var said = Codex.Localization.Localizer.For(Lang);
        var shown = system.Canonical.Localize(Lang);
        var shownType = shown.FindType(hazardType) ?? type;
        ContentEntry EntryOf(WorldDraft draft, Dictionary<string, object> properties) => new() { Id = draft.Ref, Type = hazardType, Name = draft.Name, Properties = properties };

        // `before` is an edited entry's fields as they are now: problems it already had are not the edit's.
        void Judge(WorldDraft draft, Dictionary<string, object> properties, Dictionary<string, object>? before)
        {
            draft.Concerns.Clear();
            var entry = EntryOf(draft, properties);
            var knownShape = before == null ? new HashSet<string>() : HazardNumbers.Problems(EntryOf(draft, before), type, system.Canonical).ToHashSet();
            var knownScale = before == null ? new HashSet<string>() : HazardNumbers.ScalingProblems(EntryOf(draft, before), type, system.Canonical).ToHashSet();
            foreach (var problem in HazardNumbers.Problems(entry, type, system.Canonical).Where(p => !knownShape.Contains(p)))
            {
                errors.Add($"{draft.Ref} ({draft.Kind} '{draft.Name}'): {problem}");
            }

            // The warnings go to the model, in English; the card the game master reads says the same thing in their language, in the same order.
            // The card's messages name the fields and the severity through the reader's system translation; the localized type keeps the same fields in the same order.
            var theirs = HazardNumbers.ScalingProblems(entry, shownType, system.Canonical, (key, args) => said.Get(key, args), shown.DisplayValue).ToList();
            var scale = HazardNumbers.ScalingProblems(entry, type, system.Canonical).ToList();
            for (var i = 0; i < scale.Count; i++)
            {
                if (knownScale.Contains(scale[i])) continue;
                warnings.Add($"{draft.Ref} ({draft.Kind} '{draft.Name}'): {scale[i]}");
                draft.Concerns.Add(i < theirs.Count ? theirs[i] : scale[i]);
            }
        }

        foreach (var draft in bundle.Drafts.Where(d => d is { Kind: DraftKinds.Homebrew } && string.Equals(d.Type, hazardType, StringComparison.OrdinalIgnoreCase)))
        {
            Judge(draft, draft.Properties, null);
        }

        foreach (var draft in bundle.Drafts.Where(d => d is { Kind: DraftKinds.Edit, Properties.Count: > 0, BeforeProperties: not null } && string.Equals(d.Type, hazardType, StringComparison.OrdinalIgnoreCase)))
        {
            var merged = new Dictionary<string, object>(draft.BeforeProperties!);
            foreach (var (key, value) in draft.Properties) merged[key] = value;
            Judge(draft, merged, draft.BeforeProperties);
        }

        foreach (var draft in bundle.Drafts.Where(d => d is { Kind: DraftKinds.Place, Feature.HazardEntry: not null, Feature.HazardIsHomebrew: false }))
        {
            var feature = draft.Feature!;
            var key = feature.HazardEntry!;
            var id = key.Split('/')[1];
            // The model proposes a hazard for the place: it must come from a pack that is on (a hazard already placed is not checked here).
            var item = await library.GetOfferedAsync(campaign, access, hazardType, id, Lang);
            if (item == null)
            {
                warnings.Add($"{draft.Ref} (place '{draft.Name}'): hazard '{key}' is not in the Library, so it was ignored; use {hazardType}/<id> as search_library lists it, or propose a homebrew {hazardType} entry and give its ref.");
                feature.HazardEntry = null;
                if (feature is { Container: false, Lock: null, Trap: null, Concealment: null, Contents: null, Creature: null, HazardRef: null }) draft.Feature = null;
                continue;
            }

            feature.HazardEntry = $"{hazardType}/{id}";
            feature.HazardName = item.Entry.Name;
            // A Library id that is really the campaign's own homebrew entry is placed as homebrew, or the table would look for a pack entry that is not there.
            feature.HazardIsHomebrew = item.IsHomebrew;
        }

        return (errors, warnings);
    }

    /// <summary>
    /// What is wrong with the campaign conditions a proposal makes or edits (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 5.4): each draft of the system's condition type is held to
    /// <see cref="CampaignConditionsService.CheckAsync(CampaignDocument, ContentEntry, bool)"/>, the checks the homebrew form runs, against the campaign's merged definition (an edit of an
    /// existing one with <c>editing</c> true, so its own name is not a clash). Every problem is an error: the draft is not ready, and each goes back to the model with its field path and
    /// its English text so it can fix and propose again. Every edit that is not a delete is checked, not only one that changes the fields, so the save never meets a problem the model
    /// was not told of. Drafts of one proposal are also held against each other, so two cannot take one name, and one cannot bring another. A system with no condition type, or a
    /// builder with no conditions service, has nothing to check.
    /// </summary>
    private async Task<List<string>> ConditionsAsync(CampaignDocument campaign, CampaignAccess access, SystemDefinition? system, WorldBundle bundle) =>
        (await ConditionProblemsAsync(campaign, system, bundle.Drafts)).Select(p => $"{p.Draft.Ref} ({p.Draft.Kind} '{p.Draft.Name}'): {p.Problem}").ToList();

    /// <summary>The problems of the condition drafts among <paramref name="drafts"/>, each with its draft: the work of <see cref="ConditionsAsync"/>, and what the save asks before it stores anything.</summary>
    private async Task<List<(WorldDraft Draft, CampaignConditionProblem Problem)>> ConditionProblemsAsync(CampaignDocument campaign, SystemDefinition? system, IEnumerable<WorldDraft> drafts)
    {
        var found = new List<(WorldDraft Draft, CampaignConditionProblem Problem)>();
        if (conditions == null || system == null || CampaignConditions.TypeOf(system) is not { } type) return found;

        var list = drafts.ToList();
        bool IsCondition(WorldDraft d) => string.Equals(d.Type, type.Type, StringComparison.OrdinalIgnoreCase);
        var newOnes = list.Where(d => d is { Kind: DraftKinds.Homebrew } && IsCondition(d)).ToList();
        var edits = list.Where(d => d is { Kind: DraftKinds.Edit, Remove: false, BeforeProperties: not null } && IsCondition(d)).ToList();
        // The names the proposal's own conditions will have: one that brings another of them brings a campaign condition.
        var drafted = newOnes.Select(d => d.Name.Trim()).Concat(edits.Select(d => (d.Rename is { Length: > 0 } r ? r : d.Name).Trim())).ToList();

        // What the proposal has made so far, by the id it edits (null for a new one) and the name it will have: the next must not take the same.
        var seen = new List<(string? EntryId, string Name)>();

        async Task JudgeAsync(WorldDraft draft, string? entryId, string name, Dictionary<string, object> properties)
        {
            var entry = new ContentEntry
            {
                Id = entryId ?? string.Empty, Type = type.Type, Name = name, Description = draft.Body, Properties = properties,
                PackId = CampaignConditions.HomebrewPackPrefix + campaign.Id
            };
            var problems = (await conditions.CheckAsync(campaign, entry, editing: entryId != null)).ToList();
            var trimmed = name.Trim();
            var named = problems.Any(p => p.Path == "name");
            if (!named && seen.Any(s => string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase) && (entryId == null || s.EntryId != entryId)))
            {
                problems.Add(new CampaignConditionProblem(entry.Id, trimmed, "name", CampaignConditionProblems.NameClashCampaign, new object?[] { trimmed }));
            }

            seen.Add((entryId, trimmed));
            foreach (var problem in problems)
            {
                // "Unknown" for a name that is another draft of this proposal is the wrong reason: it is a campaign condition, which may not be brought.
                var brought = problem.Key == CampaignConditionProblems.ImpliesUnknown && problem.Args.FirstOrDefault() is string said
                    && !string.Equals(said.Trim(), trimmed, StringComparison.OrdinalIgnoreCase) && drafted.Any(n => string.Equals(n, said.Trim(), StringComparison.OrdinalIgnoreCase));
                found.Add((draft, brought ? problem with { Key = CampaignConditionProblems.ImpliesCampaign } : problem));
            }
        }

        foreach (var draft in newOnes)
        {
            await JudgeAsync(draft, null, draft.Name, draft.Properties);
        }

        foreach (var draft in edits)
        {
            WorldBundle.ParseTarget(draft.Target!, out var id);
            var merged = new Dictionary<string, object>(draft.BeforeProperties!);
            foreach (var (key, value) in draft.Properties) merged[key] = value;
            // The key may be written in any case; the entry id the merged definition holds is the one the check compares.
            var written = id[(id.IndexOf('/') + 1)..];
            var entryId = system.CampaignConditions.FirstOrDefault(c => CampaignConditions.SameId(c.EntryId, written))?.EntryId ?? written;
            await JudgeAsync(draft, entryId, draft.Rename is { Length: > 0 } rename ? rename : draft.Name, merged);
        }

        return found;
    }

    /// <summary>
    /// Settles the conditions a place or an encounter lists (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 6.1) against the merged definition: a book condition by its rules name (a name in the game master's
    /// language is turned into it first), a campaign condition of this proposal by its ref, and one the campaign has by <c>existing:homebrew:&lt;type&gt;/&lt;id&gt;</c>. A name that is none of them, a
    /// ref that is not a condition entry, and an entry the same proposal deletes go back to the model as a problem (the draft is not ready). Also fills, for a deleted campaign condition, the places and
    /// encounters it will be taken off, for the review card.
    /// </summary>
    private async Task<List<string>> ConditionListsAsync(CampaignDocument campaign, CampaignAccess access, SystemDefinition? system, WorldBundle bundle)
    {
        var errors = new List<string>();
        var type = system == null ? null : CampaignConditions.TypeOf(system);
        // A book name written in the game master's language is found in the view that speaks it, and stored as the rules' own name.
        var view = conditions != null && system != null && await conditions.LocalizedAsync(campaign, Lang) is { } localized ? localized : system;
        bool IsConditionDraft(WorldDraft d) => type != null && d.Kind == DraftKinds.Homebrew && string.Equals(d.Type, type.Type, StringComparison.OrdinalIgnoreCase);
        var deleted = bundle.Drafts.Where(d => d is { Kind: DraftKinds.Edit, Remove: true, Target: not null } && WorldBundle.ParseTarget(d.Target, out _) == EditTarget.Homebrew)
            .Select(d => { WorldBundle.ParseTarget(d.Target!, out var id); return id; }).ToList();

        foreach (var draft in bundle.Drafts.Where(d => WorldBundle.ListsConditions(d) && d.Conditions.Count > 0))
        {
            var who = $"{draft.Ref} ({draft.Kind} '{draft.Name}'): conditions";
            var settled = new List<DraftCondition>();
            foreach (var written in draft.Conditions)
            {
                var text = written.Written.Trim();
                if (system == null)
                {
                    errors.Add($"{who}: '{text}' cannot be checked, the campaign's system is not available.");
                    continue;
                }

                DraftCondition? result = null;
                var existing = WorldBundle.ExistingPrefix + WorldBundle.HomebrewPrefix;
                if (text.StartsWith(existing, StringComparison.OrdinalIgnoreCase))
                {
                    var key = text[existing.Length..];
                    var entryId = key[(key.IndexOf('/') + 1)..];
                    var isType = type != null && key.StartsWith(type.Type + "/", StringComparison.OrdinalIgnoreCase);
                    var found = isType ? system.CampaignConditions.FirstOrDefault(c => CampaignConditions.SameId(c.EntryId, entryId)) : null;
                    if (found == null) errors.Add($"{who}: '{text}' is not a campaign condition the campaign has; name a book condition, the ref of a condition entry in this proposal, or existing:homebrew:{type?.Type ?? "condition"}/<id> (the Library lists them).");
                    else if (deleted.Any(d => string.Equals(d, key, StringComparison.OrdinalIgnoreCase))) errors.Add($"{who}: '{found.Name}' is deleted by this same proposal, so nothing can list it.");
                    else result = new DraftCondition { Written = text, EntryId = found.EntryId, Shown = found.Name };
                }
                else if (bundle.Find(text) is { } target)
                {
                    if (!IsConditionDraft(target)) errors.Add($"{who}: '{text}' is the ref of {target.Kind} '{target.Name}', which is not a campaign condition; list a condition entry's ref, or a book condition's name.");
                    else result = new DraftCondition { Written = text, Ref = target.Ref, Shown = target.Name };
                }
                else if (bundle.Drafts.FirstOrDefault(d => IsConditionDraft(d) && string.Equals(d.Name.Trim(), text, StringComparison.OrdinalIgnoreCase)) is { } named)
                {
                    // The model wrote the new condition's name instead of its ref: the same entry, said another way.
                    result = new DraftCondition { Written = text, Ref = named.Ref, Shown = named.Name };
                }
                else if ((ConditionLists.Item(system, text) ?? ConditionLists.Item(view, text)) is { } item)
                {
                    if (CampaignConditions.ListEntryId(item) is { } campaignId)
                    {
                        // The item came from this definition or the localized view of it; if it names no campaign condition in this one, it is a problem, not a crash.
                        var found = system.CampaignConditions.FirstOrDefault(c => CampaignConditions.SameId(c.EntryId, campaignId));
                        if (found == null) errors.Add($"{who}: '{text}' is not a campaign condition the campaign has; name a book condition, the ref of a condition entry in this proposal, or existing:homebrew:{type?.Type ?? "condition"}/<id>.");
                        else if (deleted.Any(d => d.EndsWith("/" + found.EntryId, StringComparison.OrdinalIgnoreCase))) errors.Add($"{who}: '{found.Name}' is deleted by this same proposal, so nothing can list it.");
                        else result = new DraftCondition { Written = text, EntryId = found.EntryId, Shown = found.Name };
                    }
                    else
                    {
                        result = new DraftCondition { Written = text, Book = item, Shown = (view ?? system).DisplayCondition(item) };
                    }
                }
                else
                {
                    errors.Add($"{who}: '{text}' is not a condition of this system or of the campaign; name a book condition, the ref of a condition entry in this proposal, or existing:homebrew:{type?.Type ?? "condition"}/<id>.");
                }

                if (result != null && !settled.Any(s => string.Equals(s.Book, result.Book, StringComparison.OrdinalIgnoreCase) && string.Equals(s.Ref, result.Ref, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(s.EntryId, result.EntryId, StringComparison.OrdinalIgnoreCase)))
                {
                    settled.Add(result);
                }
            }

            draft.Conditions = settled;
        }

        // An edit that gives the list replaces it, and the model never saw the stored one in the proposal: the card tells what it was.
        var replacing = bundle.Drafts.Where(d => d is { Kind: DraftKinds.Edit, ConditionsGiven: true, Target: not null } && WorldBundle.ParseTarget(d.Target, out _) == EditTarget.Place).ToList();
        if (replacing.Count > 0)
        {
            var places = (await regions.GetVisibleForCampaignAsync(access)).SelectMany(r => r.Locations).ToList();
            foreach (var edit in replacing)
            {
                WorldBundle.ParseTarget(edit.Target!, out var placeId);
                if (places.FirstOrDefault(p => p.Id == placeId) is { } stored)
                {
                    edit.ConditionsBefore = ConditionLists.Describe(system, stored.Conditions);
                    edit.ConditionsBeforeItems = (stored.Conditions ?? new List<string>()).ToList();
                }
            }
        }

        // A deleted campaign condition takes itself off the lists that hold it: the card names them.
        if (conditions != null && type != null)
        {
            foreach (var removal in bundle.Drafts.Where(d => d is { Kind: DraftKinds.Edit, Remove: true, Target: not null } && WorldBundle.ParseTarget(d.Target, out _) == EditTarget.Homebrew))
            {
                WorldBundle.ParseTarget(removal.Target!, out var key);
                if (!key.StartsWith(type.Type + "/", StringComparison.OrdinalIgnoreCase)) continue;
                var entryId = key[(key.IndexOf('/') + 1)..];
                var found = system!.CampaignConditions.FirstOrDefault(c => CampaignConditions.SameId(c.EntryId, entryId));
                if (found == null || await conditions.ListedByEntryAsync(access, entryId, type.Type) is not { Any: true } listed) continue;
                removal.TakenOffNames = listed.Places.Concat(listed.Encounters).ToList();
            }
        }

        return errors;
    }

    /// <summary>Names each edit after what it changes and keeps that text as it is now, for the review card to show beside the new
    /// one, and notes when players can already read it (applying the edit changes what they see at once).</summary>
    private async Task<List<string>> FillEditsAsync(WorldBundle bundle, CampaignAccess access)
    {
        var errors = new List<string>();
        var edits = bundle.Drafts.Where(d => d.Kind == DraftKinds.Edit && d.Target != null).ToList();
        if (edits.Count == 0) return errors;

        var pages = (await wiki.GetVisibleForCampaignAsync(access)).ToList();
        var allRegions = (await regions.GetVisibleForCampaignAsync(access)).ToList();
        var actors = (await actorRepository.GetVisibleForCampaignAsync(access)).ToList();
        var brews = edits.Any(d => WorldBundle.ParseTarget(d.Target!, out _) == EditTarget.Homebrew) ? (await homebrew.GetVisibleForCampaignAsync(access)).ToList() : new List<HomebrewEntryDocument>();
        var factList = edits.Any(d => WorldBundle.ParseTarget(d.Target!, out _) == EditTarget.Fact)
            ? (await facts.GetVisibleForCampaignAsync(access, new HashSet<string>())).ToList()
            : new List<FactDocument>();
        var names = Names(actors, allRegions);
        // A region deleted takes every place in it. Nothing else in the proposal may add to it, change a place in it or move into it:
        // that work would be made and then wiped.
        var first = allRegions.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        foreach (var gone in edits.Where(d => d.Remove && WorldBundle.ParseTarget(d.Target!, out _) == EditTarget.Region))
        {
            WorldBundle.ParseTarget(gone.Target!, out var regionId);
            var doomed = allRegions.FirstOrDefault(r => r.Id == regionId);
            if (doomed == null) continue;
            bool Inside(string? key) => key != null && key.StartsWith(WorldBundle.ExistingPrefix + WorldBundle.PlacePrefix, StringComparison.OrdinalIgnoreCase)
                && doomed.Locations.Any(p => p.Id == key[(WorldBundle.ExistingPrefix + WorldBundle.PlacePrefix).Length..]);
            foreach (var other in bundle.Drafts.Where(d => d != gone))
            {
                var addsToIt = other.Kind == DraftKinds.Place && other.Parent == null
                    && (string.IsNullOrWhiteSpace(bundle.Region) ? first == doomed : string.Equals(bundle.Region.Trim(), doomed.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                var touchesIt = Inside(other.Parent) || (WorldBundle.IsEncounterPlan(other) && Inside(other.Place)) || (other.Kind == DraftKinds.Edit && other.Target != null && Inside(other.Target));
                if (addsToIt || touchesIt)
                {
                    errors.Add($"{other.Ref} ({other.Kind} '{other.Name}'): the region '{doomed.Name}' is deleted by {gone.Ref}, which would wipe this too; " +
                               "delete the region in a proposal of its own, or keep it.");
                }
            }
        }

        foreach (var draft in edits)
        {
            switch (WorldBundle.ParseTarget(draft.Target!, out var id))
            {
                case EditTarget.Homebrew:
                    if (brews.FirstOrDefault(h => string.Equals($"{h.Type}/{h.EntryId}", id, StringComparison.OrdinalIgnoreCase)) is { } brew)
                    {
                        draft.Name = brew.Name;
                        draft.Before = brew.Description;
                        draft.BeforeProperties = new Dictionary<string, object>(brew.Properties);
                        // The proposal can't hold scripts, so they come over from the entry. One with nowhere to go is the GM's to accept, like a delete.
                        if (draft.LostScripts().Count > 0) draft.Selected = false;
                        draft.BeforeTags = new List<string>(brew.Tags);
                        draft.BeforeStamp = HomebrewStamp(brew);
                        draft.SharedWithPlayers = brew.IsPublished;
                        draft.Type = brew.Type;
                        // No new text: the review shows the text it keeps, not an empty one.
                        if (draft.Body == null) draft.Body = brew.Description;
                    }

                    break;
                case EditTarget.Place:
                    if (allRegions.SelectMany(r => r.Locations).FirstOrDefault(p => p.Id == id) is { } place)
                    {
                        draft.Name = place.Name;
                        draft.Before = Plain(place.Description, names);
                        draft.BeforeStamp = Stamp(place.Description);
                        draft.SharedWithPlayers = place.Visibility == ActorVisibility.Known;
                        if (draft.Body != null)
                        {
                            TooLong(draft, place.Description);
                            KeepsSecrets(draft, place.Description, keepLinks: false);
                        }

                        if (draft.MoveTo) CheckMove(draft, place, allRegions);
                    }

                    break;
                case EditTarget.Region:
                    if (allRegions.FirstOrDefault(r => r.Id == id) is { } region)
                    {
                        draft.Name = region.Name;
                        draft.SharedWithPlayers = false;
                        if (draft.Remove && region.Locations.Count > 0)
                        {
                            draft.Before = $"{region.Locations.Count} place(s) go with it: {string.Join(", ", region.Locations.Take(8).Select(l => l.Name))}{(region.Locations.Count > 8 ? ", …" : string.Empty)}";
                        }
                    }

                    break;
                case EditTarget.Fact:
                    if (factList.FirstOrDefault(f => f.Id == id) is { } fact)
                    {
                        draft.Name = fact.Summary;
                        draft.Before = Plain(fact.Details, names);
                        draft.BeforeStamp = Stamp(fact.Details);
                        draft.SharedWithPlayers = fact.Visibility != FactVisibility.DmOnly;
                        if (draft.Body != null) TooLong(draft, fact.Details);
                    }

                    break;
                case EditTarget.Sheet:
                    break; // named, stamped and checked by SheetsAsync
                case EditTarget.Encounter:
                    break; // named, stamped and checked by EncountersAsync
                case EditTarget.Campaign:
                    if (draft.Campaign is { } change && await campaigns.GetAsync(access.CampaignId) is { } stored)
                    {
                        draft.Name = stored.Name;
                        draft.BeforeCampaign = Now(stored);
                        draft.SharedWithPlayers = change.PlayersRead();
                        if (change.Tagline?.Length > CampaignDocument.MaxTagline) errors.Add($"{draft.Ref} (the campaign): the tagline is {change.Tagline.Length} characters; it holds at most {CampaignDocument.MaxTagline}.");
                        if (change.WorldNotes?.Length > CampaignDocument.MaxWorldNotes) errors.Add($"{draft.Ref} (the campaign): worldNotes is {change.WorldNotes.Length} characters; it holds at most {CampaignDocument.MaxWorldNotes}.");
                    }

                    break;
                case EditTarget.Actor:
                    if (actors.FirstOrDefault(a => a.Id == id) is { } actor)
                    {
                        draft.Name = actor.Name;
                        draft.Before = Plain(actor.Biography, names);
                        draft.BeforeStamp = Stamp(actor.Biography);
                        draft.SharedWithPlayers = actor.Visibility == ActorVisibility.Known;
                        if (draft.Body != null)
                        {
                            TooLong(draft, actor.Biography);
                            KeepsSecrets(draft, actor.Biography, keepLinks: false);
                        }
                    }

                    break;
                default:
                    if (pages.FirstOrDefault(p => string.Equals(p.Slug, id, StringComparison.OrdinalIgnoreCase)) is { } page)
                    {
                        draft.Name = page.Title;
                        draft.Before = Plain(page.Body, names);
                        draft.BeforeStamp = Stamp(page.Body);
                        draft.SharedWithPlayers = page.Visibility == WikiVisibility.Party;
                        if (draft.Body != null)
                        {
                            TooLong(draft, page.Body);
                            KeepsSecrets(draft, page.Body, keepLinks: true);
                        }
                    }

                    break;
            }
        }

        return errors;

        // A place moves inside its new parent, and never inside itself or what it holds (a loop with no top). Every move of the
        // proposal is taken together, so two moves that would each be fine alone but chase each other round are caught here, not half
        // way through the save. A parent made by this proposal is followed up to the place it hangs from.
        void CheckMove(WorldDraft draft, LocationDocument place, List<RegionDocument> all)
        {
            var region = all.First(r => r.Locations.Any(p => p.Id == place.Id));
            var existing = WorldBundle.ExistingPrefix + WorldBundle.PlacePrefix;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parent = draft.Parent;
            var viaNew = false;
            while (parent != null && !parent.StartsWith(existing, StringComparison.OrdinalIgnoreCase) && bundle.Find(parent) is { } up && seen.Add(up.Ref))
            {
                viaNew = true;
                parent = up.Parent;
            }

            if (parent == null || !parent.StartsWith(existing, StringComparison.OrdinalIgnoreCase))
            {
                // Under a new top-level place, which lands in the proposal's region (or the first): art does not travel, so be sure it stays.
                if (viaNew && parent == null && PlaceTree.Subtree(region.Locations, place.Id).Any(p => p.HasArt))
                {
                    errors.Add($"{draft.Ref} (edit '{draft.Name}'): it, or a place inside it, has art, which cannot move to another region; put the new place it goes into inside '{region.Name}'.");
                }

                return;
            }

            // Climb from the new parent through the tree as this proposal leaves it: a place that is itself moved goes by its new parent.
            var at = parent[existing.Length..];
            for (var climbed = new HashSet<string>(); at != null && climbed.Add(at); at = ParentAfterMoves(at))
            {
                if (at == place.Id)
                {
                    errors.Add($"{draft.Ref} (edit '{draft.Name}'): it cannot go inside itself or a place it holds (counting the other moves in this proposal).");
                    return;
                }
            }

            var parentRegion = all.FirstOrDefault(r => r.Locations.Any(p => p.Id == parent[existing.Length..]));
            if (parentRegion != null && parentRegion != region && PlaceTree.Subtree(region.Locations, place.Id).Any(p => p.HasArt))
            {
                // Art is stored on its region and does not travel, so a place with art stays where it is.
                errors.Add($"{draft.Ref} (edit '{draft.Name}'): it, or a place inside it, has art, which cannot move to another region; make a new place there instead.");
            }

            string? ParentAfterMoves(string id)
            {
                if (bundle.Drafts.FirstOrDefault(d => d is { Kind: DraftKinds.Edit, MoveTo: true } && string.Equals(d.Target, existing + id, StringComparison.OrdinalIgnoreCase)) is { } moved)
                {
                    // Moved under a new place: that place's own parent, as proposed.
                    var next = moved.Parent;
                    for (var hops = 0; next != null && !next.StartsWith(existing, StringComparison.OrdinalIgnoreCase) && bundle.Find(next) is { } up && hops < WorldBundleParser.MaxDrafts; hops++) next = up.Parent;
                    return next != null && next.StartsWith(existing, StringComparison.OrdinalIgnoreCase) ? next[existing.Length..] : null;
                }

                return all.SelectMany(r => r.Locations).FirstOrDefault(p => p.Id == id)?.ParentId;
            }
        }

        // get_page shows only the first MaxPageText characters, so a longer text was never fully read, and "the complete new text"
        // written from it would cut the rest off. Measured as get_page shows it (Cap(Editable(...))), mentions written out as
        // [[actor:id|Name]], which is longer than the stored text: measuring the stored one let a text read cut short pass (D10).
        void TooLong(WorldDraft draft, string? stored)
        {
            var shown = Editable(stored, names).Length;
            if (shown > MaxPageText)
            {
                errors.Add($"{draft.Ref} (edit '{draft.Name}'): the current text is {shown} characters, more than get_page shows ({MaxPageText}), " +
                           "so it cannot be replaced as a whole without losing the end; put the new material in a new entry instead.");
            }
        }

        // The edit replaces the whole text, so a hidden block left out, rewritten or moved out of its markers would be lost or shown
        // to players. The DM may well miss that in a long diff; the model is told to keep them whole instead.
        void KeepsSecrets(WorldDraft draft, string? stored, bool keepLinks)
        {
            foreach (var words in LostSecrets(draft, bundle, stored, keepLinks))
            {
                errors.Add($"{draft.Ref} (edit '{draft.Name}'): the new text drops or changes the hidden block that starts \"{words}\". " +
                           "Copy every :::dm and :::for block whole, its marker lines included, exactly as get_page shows it, and keep it for the same readers; " +
                           "put new hidden material in a new :::dm block.");
            }
        }
    }

    /// <summary>The hidden blocks of <paramref name="stored"/> that the edit's new text would lose or expose, as their first words.
    /// Both texts go through the same link resolution, so a block copied back verbatim compares equal.</summary>
    private static IReadOnlyList<string> LostSecrets(WorldDraft draft, WorldBundle bundle, string? stored, bool keepLinks) =>
        SecretText.HasMarkers(stored)
            ? SecretText.LostSecrets(ResolveEditText(stored!, bundle, keepLinks), ResolveEditText(draft.Body ?? string.Empty, bundle, keepLinks))
            : Array.Empty<string>();

    private static readonly Regex TypeField = new("\"type\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

    // An edit of a homebrew entry fills the fields of the entry's type, named in its key.
    private static readonly Regex HomebrewKey = new("existing:homebrew:([^/\"]+)/", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Starts each variant from the Library entry it is based on: its fields, with the ones the model gave on top, and its
    /// text and tags unless the model wrote its own. The DM reviews the whole entry, not only what differs.</summary>
    private async Task<List<string>> VariantsAsync(CampaignDocument campaign, CampaignAccess access, WorldBundle bundle)
    {
        var errors = new List<string>();
        foreach (var draft in bundle.Drafts.Where(d => d is { Kind: DraftKinds.Homebrew, BasedOn: not null }))
        {
            var key = draft.BasedOn!;
            var homebrewKey = key.StartsWith(WorldBundle.ExistingPrefix + WorldBundle.HomebrewPrefix, StringComparison.OrdinalIgnoreCase);
            if (homebrewKey) key = key[(WorldBundle.ExistingPrefix + WorldBundle.HomebrewPrefix).Length..];
            var item = key.Split('/') is [var type, var id]
                ? homebrewKey ? await library.GetAsync(campaign, access, type, id, isHomebrew: true) : await library.GetOfferedAsync(campaign, access, type, id)
                : null;
            if (item == null)
            {
                errors.Add($"{draft.Ref} (homebrew '{draft.Name}'): basedOn '{draft.BasedOn}' is not a Library entry; use type/id as search_library lists it.");
                continue;
            }

            if (!string.Equals(item.Entry.Type, draft.Type, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"{draft.Ref} (homebrew '{draft.Name}'): basedOn '{draft.BasedOn}' is a {item.Entry.Type}, but the entry is a {draft.Type}; a variant has its base's type.");
                continue;
            }

            // A campaign condition describes itself in its own words: a book condition's text is not a starting point to copy (the campaign's own condition may be).
            if (!item.IsHomebrew && await SystemOfAsync(campaign) is { } rules && CampaignConditions.TypeOf(rules) is { } conditionType && string.Equals(conditionType.Type, draft.Type, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"{draft.Ref} (homebrew '{draft.Name}'): basedOn '{draft.BasedOn}' is a book {draft.Type}; a campaign condition is written in its own words, so leave out basedOn " +
                           "(basedOn may name only one of the campaign's own conditions, existing:homebrew:<type>/<id>).");
                continue;
            }

            var properties = item.Entry.Properties.ToDictionary(p => p.Key, p => p.Value);
            AbilityScripts.CarryOver(item.Entry.Properties, draft.Properties);
            foreach (var (name, value) in draft.Properties) properties[name] = value;
            draft.Properties = properties;
            draft.Body ??= item.Entry.Description;
            if (draft.Tags.Count == 0) draft.Tags = new List<string>(item.Entry.Tags);
            if (string.IsNullOrWhiteSpace(draft.Pitch)) draft.Pitch = TextFormatting.Summary(draft.Body ?? string.Empty, 300);
            draft.BasedOn = $"{item.Entry.Type}/{item.Entry.Id}";
            draft.BasedOnName = item.IsHomebrew ? item.Entry.Name : (await library.GetAsync(campaign, access, item.Entry.Type, item.Entry.Id, Lang))?.Entry.Name ?? item.Entry.Name;
            draft.ImportedFrom = item.IsHomebrew ? item.Homebrew!.ImportedFrom : item.SourceName;
        }

        return errors;
    }

    /// <summary>Finds the creature each Bestiary pick names in the Library. Unlike a person's stats, a pick that names nothing is an
    /// error: it is the whole entry.</summary>
    private async Task<List<string>> PicksAsync(CampaignDocument campaign, CampaignAccess access, WorldBundle bundle)
    {
        var errors = new List<string>();
        var system = await SystemOfAsync(campaign);
        foreach (var draft in bundle.Drafts.Where(d => d.Kind == DraftKinds.Bestiary))
        {
            draft.Stats = null;
            await FindStatsAsync(campaign, access, bundle, draft);
            if (draft.Stats is not { } creature)
            {
                errors.Add($"{draft.Ref} (bestiary '{draft.Name}'): '{draft.SuggestedStats}' is not a creature in the Library; use type/id as search_library lists it.");
                continue;
            }

            if (system?.FindType(creature.Type)?.ActorBlueprint != true)
            {
                errors.Add($"{draft.Ref} (bestiary '{draft.Name}'): '{creature.Type}/{creature.Id}' is not a creature, so it cannot go on the Bestiary.");
                continue;
            }

            draft.Name = draft.OutlineName = creature.Shown;
            draft.SharedWithPlayers = campaign.Bestiary.Any(b => string.Equals(b.EntryType, creature.Type, StringComparison.OrdinalIgnoreCase) && b.EntryId == creature.Id && b.IsHomebrew == creature.Homebrew);
        }

        return errors;
    }

    /// <summary>Names each thing a tags entry changes and records its tags as they are now, for the review card.</summary>
    private static void FillTagged(WorldBundle bundle, List<WikiPageDocument> pages, List<HomebrewEntryDocument> brews)
    {
        foreach (var draft in bundle.Drafts.Where(d => d.Kind == DraftKinds.Tags))
        {
            draft.Tagged = draft.Targets.Select(target =>
            {
                var kind = WorldBundle.ParseTarget(target, out var id);
                var page = kind == EditTarget.Page ? pages.FirstOrDefault(p => string.Equals(p.Slug, id, StringComparison.OrdinalIgnoreCase)) : null;
                var brew = kind == EditTarget.Homebrew ? brews.FirstOrDefault(h => string.Equals($"{h.Type}/{h.EntryId}", id, StringComparison.OrdinalIgnoreCase)) : null;
                return new TaggedThing { Key = target, Name = page?.Title ?? brew?.Name ?? id, Before = new List<string>(page?.Tags ?? brew?.Tags ?? new List<string>()) };
            }).ToList();
        }
    }

    /// <summary>The system's types whose entries can stand on the table with a stat block (monsters).</summary>
    private static List<string> CreatureTypes(SystemDefinition? system) =>
        system?.EntityTypes.Where(t => t.ActorBlueprint).Select(t => t.Type).ToList() ?? new List<string>();

    /// <summary>The Library creatures a person's stats may come from, as the DM reads them: the campaign's packs and its homebrew.</summary>
    public async Task<IReadOnlyList<LibraryItem>> CreaturesAsync(CampaignDocument campaign, CampaignAccess access)
    {
        var items = new List<LibraryItem>();
        foreach (var type in CreatureTypes(await SystemOfAsync(campaign)))
        {
            items.AddRange(await library.OptionsAsync(campaign, access, type, Lang));
        }

        return items;
    }

    /// <summary>Finds the creature each person's suggested stats name in the Library. Only an exact name (or id) counts: a near
    /// miss would give the person the wrong stat block, and a blank sheet is the safer start.</summary>
    public async Task FindStatsAsync(CampaignDocument campaign, CampaignAccess access, WorldBundle bundle, WorldDraft? only = null)
    {
        var system = await SystemOfAsync(campaign);
        var wanted = only != null ? new List<WorldDraft> { only }
            : bundle.Drafts.Where(d => d.Kind == DraftKinds.Npc && d.Stats == null && !string.IsNullOrWhiteSpace(d.SuggestedStats)).ToList();
        foreach (var draft in wanted)
        {
            var name = draft.SuggestedStats!.Trim();
            // "monster/veteran", as search_library lists it, is a type and an id.
            if (name.Split('/') is [var typeKey, var id] && await library.GetOfferedAsync(campaign, access, typeKey, id) is { } byId)
            {
                draft.Stats = await CreatureAsync(campaign, access, byId);
                continue;
            }

            foreach (var type in CreatureTypes(system))
            {
                // As the packs name it (the prompt asks for the English name), then in the DM's language, for a model that translated it anyway.
                var exact = (await library.SearchAsync(campaign, access, name, type, limit: 20)).FirstOrDefault(i => Names(i, name))
                            ?? (await library.SearchAsync(campaign, access, name, type, limit: 20, culture: Lang)).FirstOrDefault(i => Names(i, name));
                if (exact == null) continue;
                draft.Stats = await CreatureAsync(campaign, access, exact);
                break;
            }
        }

        static bool Names(LibraryItem item, string name) =>
            string.Equals(item.Entry.Name.Trim(), name, StringComparison.OrdinalIgnoreCase) || string.Equals(item.Entry.Id, name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The homebrew creature of the same proposal a person's stats name, by its ref or its name; null when they name none. It has no Library entry until
    /// the proposal is applied, which stores homebrew before the cast.</summary>
    public static WorldDraft? ProposedCreature(WorldBundle bundle, WorldDraft person, SystemDefinition? system)
    {
        if (person.Stats != null || person.SuggestedStats?.Trim().Trim('[', ']') is not { Length: > 0 } named) return null;
        var creatures = bundle.Drafts.Where(d => d is { Kind: DraftKinds.Homebrew, Type: { } type } && system?.FindType(type)?.ActorBlueprint == true).ToList();
        return creatures.FirstOrDefault(d => d.Ref == named) ?? creatures.FirstOrDefault(d => string.Equals(d.Name.Trim(), named, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A Library creature as a draft records it: the pack's own name, which the model reads, and the one the DM reads.</summary>
    public async Task<CreatureRef> CreatureAsync(CampaignDocument campaign, CampaignAccess access, LibraryItem item)
    {
        var shown = item.IsHomebrew ? item.Entry.Name : (await library.GetAsync(campaign, access, item.Entry.Type, item.Entry.Id, Lang))?.Entry.Name ?? item.Entry.Name;
        var name = item.IsHomebrew ? item.Entry.Name : (await library.GetAsync(campaign, access, item.Entry.Type, item.Entry.Id))?.Entry.Name ?? item.Entry.Name;
        return new CreatureRef(item.Entry.Type, item.Entry.Id, item.IsHomebrew, name, shown);
    }
}
