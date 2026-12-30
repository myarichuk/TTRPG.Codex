using Codex.Core;
using Codex.Core.AI;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Rules.Systems;
using Codex.Runtime;
using Codex.Web.Components.Shared;

namespace Codex.Web.Services;

/// <summary>Turns Library creatures (pack or homebrew), wiki people and world-builder people into cast members. DM only,
/// enforced by the repository. A creature added while the table is live joins it at once.</summary>
public sealed class CastService(CampaignRuntimeManager runtimes, IContentRegistry registry, ComponentRegistry components, ISystemCatalog catalog,
    IActorRepository actors, IWikiRepository wiki)
{
    public bool IsFightRunning(string campaignId) => runtimes.TryGet(campaignId)?.Snapshot.Encounter != null;

    public IActorDefinition? Blueprint(LibraryItem item, CampaignDocument campaign, SystemDefinition? system)
    {
        var type = system?.FindType(item.Entry.Type);
        if (item.IsChanged && registry.GetEntry(campaign.SystemId, item.Entry.Type, item.Entry.Id) is { } book)
        {
            // The campaign's version, from the book's own words: the item may be in the reader's language, and a sheet is not.
            return type is { ActorBlueprint: true } ? YamlContentPackLoader.ToActorBlueprint(EntryChanges.Apply(book, book, item.Changed, creature: true), type, system?.PrimaryResource) : null;
        }

        if (!item.IsHomebrew)
        {
            // A complex hazard is in the actor registry too (HAZARDS_DESIGN.md 3.3) but is no creature: it reaches the table only through the quick-add panel's
            // "Hazards" group, with its link. Only a type with the ActorBlueprint flag makes a cast member.
            // With no system to read the flag from, the actor's own `hazard` tag still keeps a hazard out.
            return type is { ActorBlueprint: false } || registry.GetActor($"{campaign.SystemId}:{item.Entry.Id}") is not { } actor || actor.Tags.Contains("hazard") ? null : actor;
        }

        return type is { ActorBlueprint: true } ? YamlContentPackLoader.ToActorBlueprint(item.Entry, type, system?.PrimaryResource) : null;
    }

    /// <summary>The name a copy of <paramref name="item"/> is stored under: the pack's translation in the language of the GM who adds it, else the blueprint's own name.
    /// It is table data from then on, like any name the GM types: everyone reads the same one, whatever language they use the app in.</summary>
    public string CopyName(LibraryItem item, IActorDefinition blueprint) =>
        QuickAddNames.Shown(registry, new Localizer(), blueprint, item.Entry.Type, item.IsHomebrew);

    /// <summary>Adds <paramref name="count"/> copies, numbered when more than one, as <paramref name="visibility"/> says: Hidden (the default: the Bestiary and the Library
    /// add creatures players do not see until revealed), or Unknown, seen by what it is (a prepared encounter's start, as Quick Add). An Unknown copy's public name
    /// is its own name, as Quick Add sets it, so players do not read "a stranger". With <paramref name="numberFrom"/> every copy is numbered, from that number on
    /// (a plan with two lines of one creature numbers across both). Returns the actors created.</summary>
    public async Task<IReadOnlyList<ActorDocument>> AddToCastAsync(LibraryItem item, CampaignDocument campaign, SystemDefinition? system, CampaignAccess access, int count = 1,
        ActorVisibility visibility = ActorVisibility.Hidden, int? numberFrom = null)
    {
        var blueprint = Blueprint(item, campaign, system);
        if (blueprint == null || !access.IsDm)
        {
            return Array.Empty<ActorDocument>();
        }

        var baseName = CopyName(item, blueprint);
        var created = new List<ActorDocument>();
        for (var i = 1; i <= Math.Clamp(count, 1, 20); i++)
        {
            var name = numberFrom is { } from ? $"{baseName} {from + i - 1}" : count > 1 ? $"{baseName} {i}" : baseName;
            var actor = new ActorDocument
            {
                Id = Guid.NewGuid().ToString(),
                CampaignId = campaign.Id,
                Kind = ActorKind.Monster,
                BlueprintId = item.IsHomebrew ? null : $"{blueprint.SystemId}:{blueprint.Id}",
                Name = name,
                Visibility = visibility,
                PublicName = visibility == ActorVisibility.Unknown ? name : null
            };
            // Before the seed, which makes the live pools of the kind; a blueprint with a kind of its own still wins.
            ApplySheetKind(actor, system);
            ActorSheetSync.SeedFromBlueprint(actor, blueprint, system, components);
            try
            {
                if (await runtimes.TryCreateActorAsync(actor, access))
                {
                    created.Add(actor);
                }
            }
            catch (Exception)
            {
                // The copy may have been saved before the table failed to take it: if it is stored it is one of the ones made, so the caller can clean it up or
                // go on with it, and no more copies are made. The caller sees the shortfall.
                try
                {
                    if (await actors.GetVisibleAsync(actor.Id, access) != null) created.Add(actor);
                }
                catch (Exception)
                {
                    // The store cannot be read either; the copy is taken as not made.
                }

                break;
            }
        }

        return created;
    }

    /// <summary>Fills <paramref name="actor"/>'s sheet with the system's defaults, so the first sheet view isn't a wall of blanks.</summary>
    public void SeedDefaults(ActorDocument actor, string systemId)
    {
        var schema = catalog.GetUISchemas(systemId).FirstOrDefault(s => s.EntityType == DataDrivenSystemPlugin.ActorSchemaType);
        foreach (var field in schema?.Fields ?? new List<FieldDefinition>())
        {
            if (YamlValues.SeedOf(field) is { } seed)
            {
                actor.Sheet[field.Key] = seed;
            }
        }
    }

    /// <summary>Starts a brand-new sheet: the system's defaults, then the modes that let hit points and armor class follow the
    /// rules. A <paramref name="draft"/> from the model goes over that, its attribute scores as the base scores (typed in, so
    /// no point-buy budget argues with them).</summary>
    public void NewSheet(ActorDocument actor, string systemId, SystemDefinition? system, CharacterDraft? draft = null, string? sheetKind = null)
    {
        SeedDefaults(actor, systemId);
        ApplySheetKind(actor, system, sheetKind);
        if (system != null)
        {
            new SheetRuleEngine(system, NullEntryResolver.Instance).InitializeSheet(actor.Sheet);
        }

        if (draft != null)
        {
            ApplyDraft(actor.Sheet, system, draft);
        }
        else if (actor.Kind != ActorKind.PlayerCharacter && YamlValues.GetString(actor.Sheet, SheetRuleEngine.MethodKey) == "point-buy")
        {
            // Nobody spends a point-buy budget on an innkeeper: they start average and typed in, not at the 8 (and −1) a player builds up from.
            ApplyDraft(actor.Sheet, system, new CharacterDraft(actor.Name, new Dictionary<string, object>(), null));
        }
    }

    /// <summary>Lays a model's <paramref name="draft"/> over a new sheet. Also how the drafter itself sees the sheet the draft
    /// will become, to ask the rules what that character may still pick.</summary>
    public static void ApplyDraft(Dictionary<string, object> sheet, SystemDefinition? system, CharacterDraft draft)
    {
        foreach (var (key, value) in draft.Sheet)
        {
            sheet[key] = value;
        }

        // The draft's scores are typed in. A score the model left out is the attribute's own default, not the point-buy floor the blank
        // sheet starts from: a character with a few scores missing would otherwise sit at 8 in those and look unfinished.
        var scored = false;
        foreach (var attribute in system?.Attributes ?? new List<AttributeDefinition>())
        {
            if (draft.Sheet.TryGetValue(attribute.Key, out var score))
            {
                sheet[SheetRuleEngine.BasePrefix + attribute.Key] = score;
                scored = true;
            }
        }

        if (system?.SheetRules?.Attributes != null || scored)
        {
            foreach (var attribute in (system?.Attributes ?? new List<AttributeDefinition>()).Where(a => !draft.Sheet.ContainsKey(a.Key)))
            {
                sheet[SheetRuleEngine.BasePrefix + attribute.Key] = (long)attribute.Default;
                sheet[attribute.Key] = (long)attribute.Default;
            }

            sheet[SheetRuleEngine.MethodKey] = "manual";
        }
    }

    /// <summary>The host role a sheet kind's <c>role</c> names, for an actor kind.</summary>
    public static string RoleOf(ActorKind kind) => kind switch
    {
        ActorKind.PlayerCharacter => "player",
        ActorKind.Monster => "creature",
        _ => "npc"
    };

    /// <summary>A system with sheet kinds records which one the sheet is (overhaul step 6): the one asked for, else the first for the
    /// actor's role, else the system's first. The actor kind stays the host's role for access and visibility.</summary>
    public static void ApplySheetKind(ActorDocument actor, SystemDefinition? system, string? requested = null)
    {
        if (system is not { SheetKinds.Count: > 0 }) return;
        var kind = system.SheetKinds.FirstOrDefault(k => string.Equals(k.Kind, requested, StringComparison.OrdinalIgnoreCase))
                   ?? SheetLayout.KindsFor(system, RoleOf(actor.Kind)).FirstOrDefault()
                   ?? system.SheetKinds[0];
        actor.Sheet[SheetModel.KindKey] = kind.Kind;
    }

    /// <summary>Takes a character out of play and off the live table; their document stays, so mentions still name them. False when not the DM.</summary>
    public Task<bool> RetireAsync(string actorId, CampaignAccess access) => runtimes.TryRetireActorAsync(actorId, access);

    /// <summary>Brings the live state of a character (attributes, resource pools) in line with the sheet just changed, as saving the sheet page does.</summary>
    public void SyncState(ActorDocument actor, SystemDefinition? system) => ActorSheetSync.ApplySheetToState(actor, system, components);

    /// <summary>Saves a character's sheet the way the sheet page does: through the table while it is live and holds the character (their changes are
    /// merged with the table's current state, field by field against <paramref name="baselineSheet"/>, the sheet as it was before the edit), otherwise
    /// as an ordinary guarded save. Without this, the table's copy of the character would be written back over the edit at its next event.</summary>
    public Task<bool> SaveSheetAsync(ActorDocument actor, IReadOnlyDictionary<string, object> baselineSheet, CampaignAccess access, SystemDefinition? system) =>
        runtimes.TrySaveActorAsync(actor, baselineSheet, access, system);

    /// <summary>Lays a creature's stat block over an existing character's sheet: what the block prints replaces the same entries and
    /// the rest of the sheet (notes, gear, anything the block does not print) stays. False, changing nothing, when the item is not a
    /// creature. The caller saves the actor.</summary>
    public bool Restat(ActorDocument actor, LibraryItem creature, CampaignDocument campaign, SystemDefinition? system)
    {
        if (Blueprint(creature, campaign, system) is not { } blueprint)
        {
            return false;
        }

        ActorSheetSync.SeedFromBlueprint(actor, blueprint, system, components);
        actor.BlueprintId = creature.IsHomebrew ? null : $"{blueprint.SystemId}:{blueprint.Id}";
        return true;
    }

    /// <summary>Adds a non-player character, hidden from players until revealed. The sheet comes from <see cref="NewNpc.Creature"/>'s
    /// stat block (a Library creature that plays like them), else <see cref="NewNpc.Draft"/>, else a blank sheet (the system's
    /// defaults and starting attributes); the character keeps their own name either way. Returns null when
    /// <paramref name="access"/> may not add to the cast.</summary>
    public async Task<ActorDocument?> AddNpcAsync(NewNpc npc, CampaignDocument campaign, SystemDefinition? system, CampaignAccess access)
    {
        if (!access.IsDm)
        {
            return null;
        }

        var blueprint = npc.Creature == null ? null : Blueprint(npc.Creature, campaign, system);
        var actor = new ActorDocument
        {
            Id = Guid.NewGuid().ToString(),
            CampaignId = campaign.Id,
            Kind = ActorKind.NonPlayerCharacter,
            BlueprintId = blueprint == null || npc.Creature!.IsHomebrew ? null : $"{blueprint.SystemId}:{blueprint.Id}",
            Name = npc.Name.Trim(),
            Visibility = ActorVisibility.Hidden,
            Biography = string.IsNullOrWhiteSpace(npc.Biography) ? null : npc.Biography.Trim(),
            DmNotes = string.IsNullOrWhiteSpace(npc.DmNotes) ? null : npc.DmNotes.Trim(),
            WikiPageId = npc.WikiPageId
        };
        if (blueprint != null)
        {
            // An NPC made from a stat block has a creature's sheet.
            ApplySheetKind(actor, system, system == null ? null : SheetLayout.KindsFor(system, RoleOf(ActorKind.Monster)).FirstOrDefault()?.Kind);
            ActorSheetSync.SeedFromBlueprint(actor, blueprint, system, components);
        }
        else
        {
            NewSheet(actor, campaign.SystemId, system, npc.Draft);
        }

        // Gear picked apart from the sheet (for a stat block, which lists none) wins over a draft's.
        if (npc.Equipment is { Count: > 0 } && system?.SheetRules?.Inventory is { } inventory)
        {
            actor.Sheet[inventory.Key] = npc.Equipment.ToList();
        }

        ActorSheetSync.ApplySheetToState(actor, system, components);
        return await runtimes.TryCreateActorAsync(actor, access) ? actor : null;
    }

    /// <summary>Promotes a wiki page to the cast: a hidden NPC named after the page, whose history is the page's text (page
    /// links reduced to their labels), linked both ways. The texts are copied once and then go their own ways, as a place's
    /// do. A page already promoted returns its character. Null when <paramref name="access"/> may not add to the cast.</summary>
    public async Task<ActorDocument?> PromotePageAsync(WikiPageDocument page, NewNpc npc, CampaignDocument campaign, SystemDefinition? system, CampaignAccess access)
    {
        if (!access.IsDm)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(page.ActorId) && await actors.GetVisibleAsync(page.ActorId, access) is { } existing)
        {
            return existing;
        }

        var actor = await AddNpcAsync(npc with
        {
            Name = string.IsNullOrWhiteSpace(npc.Name) ? page.Title : npc.Name,
            Biography = WikiText.WithoutPageLinks(page.Body),
            WikiPageId = page.Id
        }, campaign, system, access);
        if (actor == null)
        {
            return null;
        }

        // Only the link is written, onto the page as stored: the copy the caller holds may be older than an edit or a reveal.
        var linked = await wiki.TryLinkActorAsync(page.Id, actor.Id, WikiPageKind.Person, page.ActorId, access);
        if (linked != actor.Id)
        {
            // The page is gone, or someone promoted it first: this character would be a duplicate nobody links to.
            await runtimes.TryDeleteActorAsync(actor.Id, access);
            return linked == null ? null : await actors.GetVisibleAsync(linked, access);
        }

        page.Kind = WikiPageKind.Person;
        page.ActorId = actor.Id;
        return actor;
    }
}

/// <summary>A non-player character to add to the cast; see <see cref="CastService.AddNpcAsync"/>.</summary>
/// <param name="Equipment">Gear as the sheet stores it (<see cref="AiFeatures.StoredEquipment"/>).</param>
public sealed record NewNpc(string Name)
{
    public string? Biography { get; init; }
    public string? DmNotes { get; init; }
    public LibraryItem? Creature { get; init; }
    public CharacterDraft? Draft { get; init; }
    public IReadOnlyList<object>? Equipment { get; init; }
    public string? WikiPageId { get; init; }
}
