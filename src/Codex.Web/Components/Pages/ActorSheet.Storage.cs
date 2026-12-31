using System.Security.Claims;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;
using Codex.Web.Services;

namespace Codex.Web.Components.Pages;

/// <summary>Loading the character and the system it is read by, working the sheet out again, and saving it.</summary>
public partial class ActorSheet
{
    protected override async Task OnParametersSetAsync()
    {
        if (uiCulture.Length == 0) uiCulture = System.Globalization.CultureInfo.CurrentUICulture.Name;
        if (!subscribedToRules)
        {
            RuntimeManager.RulesChanged += OnRulesChanged;
            ActorRepo.RequestsChanged += OnRequestsChanged;
            Library.Changed += OnLibraryChanged;
            subscribedToRules = true;
        }

        await ReloadAsync();
    }

    private bool subscribedToRules;

    /// <summary>The GM answered something this character's player asked for (or the player asked from another window): the answer shows here, and nothing else on the page moves.</summary>
    private void OnRequestsChanged(string campaignId)
    {
        if (Vault || campaign?.Id != campaignId) return;
        InvokeAsync(async () =>
        {
            if (actor == null || access == null || await ActorRepo.GetVisibleAsync(actor.Id, access) is not { } now || actor?.Id != now.Id) return;
            actor.Proposals = now.Proposals;
            actor.WorldIdeas = now.WorldIdeas;
            StateHasChanged();
        });
    }

    /// <summary>The GM saved homebrew, or changed a book's spell or item, while this page was open: the sheet reads the entries again. What is typed and not yet saved stays.</summary>
    private void OnLibraryChanged(string campaignId, string type)
    {
        if (Vault || campaign?.Id != campaignId) return;
        InvokeAsync(async () =>
        {
            var mine = ++libraryLoads;
            if (campaign == null || access == null || actor == null || system == null || resolver == null) return;
            var fresh = await CachedEntryResolver.LoadAsync(Library, campaign, access, system, actor.Carried.Select(c => c.ToEntry(system.Id)));
            if (mine != libraryLoads || system == null) return;
            UseEntries(fresh);
            Reevaluate();
            StateHasChanged();
        });
    }

    private int libraryLoads;

    private void UseEntries(CachedEntryResolver? entries)
    {
        resolver = entries;
        engine = system != null && resolver != null ? new SheetRuleEngine(system, resolver) : null;
        inventoryOptions = Rules?.Inventory?.Types.ToDictionary(
            type => type,
            type => (IReadOnlyList<ContentEntry>)(resolver?.Candidates(type).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList() ?? new List<ContentEntry>()))
            ?? new Dictionary<string, IReadOnlyList<ContentEntry>>();
        var subclassType = system?.ActorFields.FirstOrDefault(f => f.Key == Rules?.Multiclass?.SubclassField)?.TargetEntityType;
        subclassCandidates = subclassType == null || resolver == null ? new List<ContentEntry>() : resolver.Candidates(subclassType).ToList();
    }

    /// <summary>The GM switched a house rule while this page was open: the sheet is worked out again under the new set, so a save does not write back what the old one derived.</summary>
    private void OnRulesChanged(string campaignId, IReadOnlyCollection<string> rulesOff)
    {
        if (Vault || campaign?.Id != campaignId) return;
        (resolver as CachedEntryResolver)?.UseRulesOff(rulesOff);
        InvokeAsync(async () =>
        {
            // The campaign's own conditions may have changed too: the page takes the definition as the table (or the campaign) has it now, and works the sheet out again under it.
            // Only what the system gives changes (the engine, the form's schema and layout, the hidden keys); what is typed and not yet saved stays.
            // Of two changes in quick succession the later load is the one installed.
            var mine = ++rulesLoads;
            if (campaign != null && actor != null && await ConditionSource.SheetDefinitionAsync(campaign, RuntimeManager.TryGet(CampaignId)?.System, uiCulture) is { } fresh
                && mine == rulesLoads && !ReferenceEquals(fresh, system))
            {
                system = fresh;
                if (resolver != null) engine = new SheetRuleEngine(fresh, resolver);
                ShapeFromSystem();
                layout = SheetLayout.For(fresh, editSheet);
            }

            Reevaluate();
            StateHasChanged();
        });
    }

    // This page's own language, read when it opens: a reload on a change another request made (the GM's save, in the GM's language) still localizes in this reader's.
    private string uiCulture = string.Empty;
    private int rulesLoads;

    /// <summary>Before a save works the sheet out: takes the campaign's switched-off rules as stored now, for a page opened before the GM changed them (and one whose circuit missed the notice).</summary>
    private async Task RefreshRulesOffAsync()
    {
        if (Vault || campaign == null || resolver is not CachedEntryResolver cached) return;
        if (await CampaignRepo.GetAsync(campaign.Id) is { } stored) cached.UseRulesOff(stored.RulesOff);
    }

    private async Task ReloadAsync()
    {
        loading = true;
        var authState = await AuthStateProvider.GetAuthenticationStateAsync();
        currentUserId = authState.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        ActorDocument? own = null;
        if (Vault)
        {
            own = currentUserId == null ? null : await VaultRepo.GetAsync(ActorId, currentUserId);
            campaign = own == null ? null : Codex.Web.Services.VaultService.CampaignFor(own.SystemId!);
            access = own == null ? null : CampaignAccess.Vault(currentUserId!);
        }
        else
        {
            campaign = await CampaignRepo.GetAsync(CampaignId);
            access = campaign != null && currentUserId != null ? await AccessResolver.ResolveAsync(CampaignId, currentUserId) : null;
        }

        if (campaign != null && access != null)
        {
            if (access.IsDm) memberNames = await MemberNames.LoadAsync(UserRepo, campaign);
            actor = Vault ? own : await ActorRepo.GetVisibleAsync(ActorId, access);
            gmWords = actor?.Kind == ActorKind.PlayerCharacter ? new GmWords(campaign, access.IsDm) : null;
            if (actor != null)
            {
                // The sheet shows the system in the reader's language; the rules engine still matches the original words (see AttributeDefinition.CanonicalLabel).
                // While the table runs, the sheet is the table's: the definition it started with, even if the system was reloaded
                // since (overhaul step 10), so what the page shows and saves is what the table's rules do.
                // The campaign's own conditions are in it, so a held one lowers the same numbers here as at the table.
                // A vault sheet has no campaign (and no table): the service gives the catalog's definition for it.
                system = await ConditionSource.SheetDefinitionAsync(campaign, Vault ? null : RuntimeManager.TryGet(CampaignId)?.System, uiCulture);
                ShapeFromSystem();

                ActorSheetSync.ApplyStateToSheet(actor, system, Components);
                wikiPage = string.IsNullOrEmpty(actor.WikiPageId) || access == null ? null
                    : await WikiRepo.GetVisibleByIdAsync(actor.WikiPageId, access);
                editName = actor.Name;
                audience.Visibility = actor.Visibility;
                audience.PublicName = actor.PublicName ?? "";
                audience.Kind = actor.Kind;
                audience.OwnerId = actor.OwnerUserId ?? "";
                editSheet = new Dictionary<string, object>(actor.Sheet);
                loadedSheet = new Dictionary<string, object>(actor.Sheet);

                await LoadReferenceOptionsAsync();
                // A vault character reads its sheet against the packs and the entries it carries itself.
                UseEntries(system != null ? await CachedEntryResolver.LoadAsync(Library, campaign, access, system, actor.Carried.Select(c => c.ToEntry(system.Id))) : null);
                layout = system != null ? SheetLayout.For(system, editSheet) : SheetLayout.Builtin;
                await LoadLinkedSheetsAsync();
                Reevaluate();
                baselineSheet = new Dictionary<string, object>(editSheet);
                // The conditions the load brings, worked out again on open (a Library item's Bulk may have changed since the sheet was stored): a corrected key is a change nobody
                // has saved, so it counts as one and Save writes it, where the rest of what the rules recompute on load is only written with some other edit.
                if (loadedSheet.TryGetValue(SheetModel.DerivedConditionsKey, out var storedDerived)) baselineSheet[SheetModel.DerivedConditionsKey] = storedDerived;
                else baselineSheet.Remove(SheetModel.DerivedConditionsKey);
                SeeOnSetValues();
                levelUpClassId = evaluation?.Classes.FirstOrDefault(c => c.IsFirst)?.Id ?? "";
                await LoadLinkedEntriesAsync();
                var visibleActors = Vault ? new List<ActorDocument>() : (await ActorRepo.GetVisibleForCampaignAsync(access)).ToList();
                var (sessions, writings, mentions) = Vault
                    ? ((IReadOnlyList<SessionDocument>)Array.Empty<SessionDocument>(), MentionWritings.Empty, MentionDirectory.Empty)
                    : await MentionSources.NotesAsync(campaign, access, visibleActors, forWriting: CanEdit);
                said = SessionQuotes.SaidBy(sessions, actor.Id, access.IsDm);
                mentionedIn = SessionMentions.NotesMentioning(sessions, MentionKind.Actor, actor.Id, access.IsDm);
                writtenIn = writings.Mentioning(MentionKind.Actor, actor.Id);
                noteMentions = mentions;
                noteActors = visibleActors.ToDictionary(a => a.Id);
                mentionsJson = CanEdit ? MentionLinks.Json(mentions, visibleActors) : "[]";
                // The DM's templates (a template can hold the DM's secrets, so a player's boxes get none).
                templates = access.IsDm ? await TemplateRepo.GetAsync(access, L) : null;
                editBiography = mentions.ForEditing(actor.Biography ?? "");
                editDmNotes = mentions.ForEditing(actor.DmNotes ?? "");
                audience.PublicDescription = mentions.ForEditing(actor.PublicDescription ?? "");
            }
        }

        loading = false;
    }

    /// <summary>What the page derives from the system alone: the form's schema, the attribute keys, and the keys the generic form hides because the rules draw them. Run again
    /// when the system is replaced under an open page (the campaign's own conditions changed).</summary>
    private void ShapeFromSystem()
    {
        schema = system != null
            ? DataDrivenSystemPlugin.BuildActorSchema(system)
            : SystemCatalog.GetUISchemas(campaign!.SystemId).FirstOrDefault(s => s.EntityType == DataDrivenSystemPlugin.ActorSchemaType);
        attributeKeys = (system?.Attributes.Select(a => a.Key) ?? Enumerable.Empty<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        hiddenKeys = attributeKeys
            .Concat(attributeKeys.Select(k => SheetRuleEngine.BasePrefix + k))
            .Concat(attributeKeys.Select(k => SheetRuleEngine.BonusPrefix + k))
            .Append(SheetRuleEngine.MethodKey)
            .Concat(system?.SheetRules?.Lists.Select(l => l.Key) ?? Enumerable.Empty<string>())
            .Concat(system?.SheetRules?.Multiclass is { } mc ? new[] { mc.Key, mc.ClassLevelKey } : Array.Empty<string>())
            .Concat(system?.SheetRules?.HitPoints is { } hp ? new[] { hp.ModeKey, hp.RollsKey } : Array.Empty<string>())
            .Concat(system?.SheetRules?.ArmorClass is { } ac ? new[] { ac.Key, ac.ModeKey, ac.MiscField } : Array.Empty<string>())
            .Concat(system?.SheetRules?.Inventory is { } inv ? new[] { inv.Key }.Concat(inv.Coins?.Fields ?? new()) : Array.Empty<string>())
            .Concat(system?.SheetRules?.Skills is { } sk ? sk.SkillRanks().Concat(sk.SaveRanks()).Select(r => r.SheetKey) : Enumerable.Empty<string>())
            .Concat(system?.SheetRules is { } ranked ? ranked.Ranked.SelectMany(l => ranked.RanksFor(l)).Select(r => r.SheetKey) : Enumerable.Empty<string>())
            .Concat(system?.SheetRules?.Inherits.Select(i => i.AppliedKey) ?? Enumerable.Empty<string>())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // The sheets the actors this sheet links to have (docs/CREW_LINKS_DESIGN.md), for every evaluation, roll and intent on this page. Loaded with the
    // campaign's own access, not the viewer's: what a link brings never depends on who is looking (only the linked actor's name does).
    // None for a vault character, or a sheet that links to nobody: then a link is simply absent.
    private ILinkedSheets? linkedSheets;

    private async Task LoadLinkedSheetsAsync()
    {
        linkedSheets = null;
        if (Vault || access == null || system is not { SheetKinds.Count: > 0 }) return;
        var ids = ActorLinkedSheets.LinkedIds(editSheet);
        if (ids.Count == 0) return;
        linkedSheets = new ActorLinkedSheets(await ActorRepo.GetForRulesAsync(access, ids));
    }

    /// <summary>The link was changed in the widget: the new linked actor's sheet is loaded before the rules run again on it.</summary>
    private async Task OnLinkChangedAsync()
    {
        await LoadLinkedSheetsAsync();
        await OnRulesInputChanged();
    }

    /// <summary>Re-runs the rules after any edit: totals, derived values, allowed picker options and violations.</summary>
    private void Reevaluate()
    {
        if (engine == null)
        {
            evaluation = null;
            return;
        }

        // The stored sheet is recomputed in place, as it is saved: what its own conditions and values change is written to it. At a live table what
        // the table's statuses and values change is worked out on a copy (the live view) and kept in the evaluation alone, so none of it is saved.
        evaluation = engine.Recompute(editSheet, linkedSheets);
        if (LiveView() is { } live) evaluation = engine.Recompute(live, linkedSheets);
        // The tray's bonuses for the next roll follow the sheet: one whose feature went, or whose pool ran dry, is no longer ticked.
        bonusOffers = OptInsOfSheet();
        rollEdges = EdgesOfSheet();
        rollBonuses.Keep(bonusOffers);
        sheetView = system is { SheetKinds.Count: > 0 } && resolver != null ? new SheetView(system, resolver, editSheet, linkedSheets) : null;
        fieldOptions = evaluation.AllowedOptions.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<(string Id, string Name)>)kv.Value.Select(e => (e.Id, Nm(e)!)).ToList());
        // An open level-up follows the sheet: a pick or a score changed under it changes what the next level brings.
        if (levelUpPlan != null) PlanLevelUp();
    }

    private async Task LoadReferenceOptionsAsync()
    {
        referenceOptions = new Dictionary<string, IReadOnlyList<(string, string)>>();
        if (campaign == null || access == null || schema == null) return;
        foreach (var target in schema.Fields.Where(f => f.Type == FieldType.EntityReference && f.TargetEntityType != null).Select(f => f.TargetEntityType!).Distinct())
        {
            referenceOptions[target] = (await Library.OptionsAsync(campaign, access, target, L.Culture.Name)).Select(i => (i.Entry.Id, i.Entry.Name))
                .Concat(actor?.Carried.Where(c => string.Equals(c.Type, target, StringComparison.OrdinalIgnoreCase)).Select(c => (c.EntryId, c.Name)) ?? Enumerable.Empty<(string, string)>())
                .DistinctBy(o => o.Item1)
                .ToList();

            // What the sheet already holds stays listed by its own name when its pack is off: only the offers are narrowed to the
            // active packs, never what a character already has.
            var heldIds = schema.Fields.Where(f => f.Type == FieldType.EntityReference && string.Equals(f.TargetEntityType, target, StringComparison.OrdinalIgnoreCase))
                .SelectMany(f => f.Multiple ? ReferenceValues.Split(editSheet.GetValueOrDefault(f.Key)).Select(v => (string?)v) : new[] { YamlValues.GetString(editSheet, f.Key) });
            referenceOptions[target] = await Library.WithHeldAsync(campaign, access, target, referenceOptions[target], heldIds, L.Culture.Name);
        }
    }

    private async Task LoadLinkedEntriesAsync()
    {
        linkedEntries = new List<(string, LibraryItem)>();
        if (campaign == null || access == null || schema == null) return;
        foreach (var field in schema.Fields.Where(f => f.Type == FieldType.EntityReference && f.TargetEntityType != null))
        {
            // A list field's values are read by the shared reader: an old typed name that stands for an entry links to it, free text links to nothing.
            var held = field.Multiple
                ? ReferenceValues.Resolve(editSheet.GetValueOrDefault(field.Key), referenceOptions.GetValueOrDefault(field.TargetEntityType!) ?? Array.Empty<(string Id, string Name)>()).Select(i => i.Id ?? i.Raw).ToList()
                : YamlValues.GetStrings(editSheet, field.Key);
            foreach (var id in held)
            {
                var item = await Library.GetAsync(campaign, access, field.TargetEntityType!, id, L.Culture.Name);
                if (item != null) linkedEntries.Add((field.Label, item));
            }
        }
    }


    private ActorDocument ApplyEdits(ActorDocument target)
    {
        target.Name = string.IsNullOrWhiteSpace(editName) ? target.Name : editName.Trim();
        engine?.ApplyAttributeTotals(editSheet);
        target.Sheet = new Dictionary<string, object>(editSheet);
        target.Biography = string.IsNullOrWhiteSpace(editBiography) ? null : noteMentions.Encode(editBiography.Trim());
        if (access!.IsDm)
        {
            target.DmNotes = string.IsNullOrWhiteSpace(editDmNotes) ? null : noteMentions.Encode(editDmNotes.Trim());
            target.Visibility = audience.Visibility;
            target.PublicName = string.IsNullOrWhiteSpace(audience.PublicName) ? null : audience.PublicName.Trim();
            target.PublicDescription = string.IsNullOrWhiteSpace(audience.PublicDescription) ? null : noteMentions.Encode(audience.PublicDescription.Trim());
            target.Kind = audience.Kind;
            target.OwnerUserId = audience.Kind == ActorKind.PlayerCharacter && !string.IsNullOrEmpty(audience.OwnerId) ? audience.OwnerId : (audience.Kind == ActorKind.PlayerCharacter ? target.OwnerUserId : null);
        }

        ActorSheetSync.ApplySheetToState(target, system, Components);
        return target;
    }

    /// <summary>Saves through the live table when there is one (merging with whatever the table changed
    /// since this page loaded), and straight to the actor otherwise. <see cref="loadedSheet"/> is what
    /// tells the merge which fields were edited here. It is the sheet as stored, not <see cref="baselineSheet"/>
    /// (the sheet after the rules ran on load, which only decides what counts as unsaved): what the rules
    /// recomputed on load is written too, and a counter they moved (current hit points following a new
    /// maximum) is merged by that move, added to the table's value rather than put over it.</summary>
    // Set when the last save was refused with the edits left in the page: the DM changed the history while the player was
    // editing it, or someone saved the sheet since this page loaded it.
    private bool editsKept;

    private async Task<bool> TrySaveActorAsync()
    {
        editsKept = false;
        try
        {
            return Vault ? await VaultRepo.SaveAsync(actor!, currentUserId!) : await RuntimeManager.TrySaveActorAsync(actor!, loadedSheet, access!, system);
        }
        catch (LocalizedException ex) when (ex.Key == "Actor.Sheet.HistoryChanged")
        {
            editsKept = true;
            flash = Flash.Error(L[ex.Key]);
            return false;
        }
        catch (LocalizedException ex) when (ex.Key == "Actor.Sheet.ChangedMeanwhile")
        {
            // The page now replaces the version stored since, so a second Save is made knowing it (D3).
            if ((Vault ? await VaultRepo.GetAsync(actor!.Id, currentUserId!) : await ActorRepo.GetVisibleAsync(actor!.Id, access!)) is { } latest) DocumentVersions.Carry(actor, latest);
            editsKept = true;
            flash = Flash.Error(L[ex.Key]);
            return false;
        }
    }

    // A second Save (a double click, Ctrl+S twice) while one is still being written does nothing.
    private readonly SaveGate saveGate = new();

    // The save the guide makes by itself when a step is left. Save or Finish pressed while it is written waits for it: dropped as a second press, it did nothing.
    private Task keeping = Task.CompletedTask;

    private async Task SaveAsync()
    {
        await keeping;
        await saveGate.RunAsync(SaveNowAsync);
    }

    private async Task SaveNowAsync()
    {
        if (actor == null || access == null || campaign == null) return;
        flash = null; // a message from an earlier attempt must not outlive this one
        engine?.PruneChoices(editSheet, linkedSheets); // picks of an entry that left the sheet are dropped on save, not while it is being edited
        await RefreshRulesOffAsync();
        Reevaluate();
        if (evaluation is { HasViolations: true })
        {
            if (Enforcement == "strict" && !access.IsDm)
            {
                flash = Flash.Error(L["Actor.Sheet.NotSavedStrict", evaluation.Violations.Count]);
                openViolations = true;
                return;
            }

            if (Enforcement != "off")
            {
                flash = Flash.Info(L["Actor.Sheet.SavedWarnings", evaluation.Violations.Count]);
            }
        }

        var choiceChanges = ChoiceChanges();
        ApplyEdits(actor);
        var (before, mine) = (loadedSheet, new Dictionary<string, object>(editSheet));

        if (await TrySaveActorAsync())
        {
            await LogChoiceChangesAsync(choiceChanges);
            flash ??= Flash.Success(L["Common.Saved"]);
        }
        else
        {
            // Not reloaded, whatever the reason: the player's text stays in the editor for them to copy.
            if (!editsKept) flash = Flash.Error(access.SystemMissing ? L["Campaign.SystemMissing", campaign.SystemId] : L["Actor.Sheet.NoPermission"]);
            return;
        }

        await ReloadAsync();
        // Someone moved the same number while this page was open: both moves count, so what is stored is not what the page showed. Said, or it reads as a mistake.
        var together = CounterLabels().Where(c => mine.ContainsKey(c.Key) && !YamlValues.SameValue(before.GetValueOrDefault(c.Key), mine[c.Key]) && !YamlValues.SameValue(mine[c.Key], editSheet.GetValueOrDefault(c.Key)))
            .Select(c => $"{c.Label} {editSheet.GetValueOrDefault(c.Key)}").ToList();
        if (together.Count > 0) flash = Flash.Info(L["Actor.Sheet.SavedTogether", string.Join(", ", together)]);
    }

    /// <summary>The numbers the table and the sheet both move, by name: hit points, pools and the sheet kind's tracks.</summary>
    private IEnumerable<(string Key, string Label)> CounterLabels() =>
        (system?.Resources.Select(r => (r.Key, r.Label)) ?? Enumerable.Empty<(string, string)>())
            .Concat(sheetView?.Kind?.Tracks.Where(t => t.Each == null && t.Holds == null).Select(t => (t.Key, t.Label ?? t.Key)) ?? Enumerable.Empty<(string, string)>());
}
