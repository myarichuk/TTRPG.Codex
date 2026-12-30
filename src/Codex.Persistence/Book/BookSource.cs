using Codex.Core.Book;
using Codex.Runtime;
namespace Codex.Persistence;

/// <summary>Who a book is for. <see cref="Dm"/> is the DM's prep book (secrets included, for the renderer to box);
/// <see cref="Party"/> is what a player who owns no character may read, so it is safe to hand out.</summary>
public enum BookAudience
{
    Dm,
    Party
}

/// <summary>The campaign as a book may know it: what the overview shows, and nothing about who is in it. No owner, members,
/// invite code or world state, so a book cannot carry them by accident.</summary>
public sealed record BookCampaign(string Id, string Name, string SystemId, string Tagline, string Description, IReadOnlyList<string> ActivePacks, bool HasCover = false);

/// <summary>
/// Everything a book may be built from, read for one <see cref="BookAudience"/> through the repositories' own access-scoped
/// reads (see <see cref="BookSourceReader"/>). It is the only input of the book builder, and its constructor is internal, so the
/// builder cannot be handed a <see cref="CampaignBundle"/> (the DM's raw view, <c>CampaignExportService</c>) or any other
/// unfiltered collection: nothing but the reader makes one.
/// </summary>
public sealed class BookSource
{
    internal BookSource(
        BookAudience audience,
        BookCampaign campaign,
        IReadOnlyList<ActorDocument> actors,
        IReadOnlyList<SessionDocument> sessions,
        IReadOnlyList<FactDocument> facts,
        IReadOnlyList<RegionDocument> regions,
        IReadOnlyList<WikiPageDocument> wiki,
        IReadOnlyList<NoteDocument> notes,
        IReadOnlyList<HomebrewEntryDocument> homebrew,
        IReadOnlyList<EncounterDocument> encounters)
    {
        Audience = audience;
        Campaign = campaign;
        Actors = actors;
        Sessions = sessions;
        Facts = facts;
        Regions = regions;
        Wiki = wiki;
        Notes = notes;
        Homebrew = homebrew;
        Encounters = encounters;
    }

    public BookAudience Audience { get; }
    public BookCampaign Campaign { get; }

    /// <summary>The cast: not retired, and for the party edition as a player sees them (a stranger is only a public name and look).</summary>
    public IReadOnlyList<ActorDocument> Actors { get; }

    /// <summary>The party edition holds completed sessions only: a planned or live one is prep, and its title alone can spoil.</summary>
    public IReadOnlyList<SessionDocument> Sessions { get; }

    /// <summary>For a player's own book (<see cref="BookSourceReader.ReadForPlayerAsync"/>): the characters they own, whose blocks it holds.
    /// Empty for the party and GM editions.</summary>
    public IReadOnlyList<string> OwnedActorIds { get; init; } = [];

    public IReadOnlyList<FactDocument> Facts { get; }
    public IReadOnlyList<RegionDocument> Regions { get; }
    public IReadOnlyList<WikiPageDocument> Wiki { get; }

    /// <summary>Public table notes only, in both editions: a player's private note is theirs even though the DM can open it.</summary>
    public IReadOnlyList<NoteDocument> Notes { get; }

    public IReadOnlyList<HomebrewEntryDocument> Homebrew { get; }

    /// <summary>Always empty in the party edition: encounters have no player-scoped read, and are the DM's.</summary>
    public IReadOnlyList<EncounterDocument> Encounters { get; }

    /// <summary>The fights and challenges the GM prepared, for the GM edition only; always empty in the party edition.</summary>
    public IReadOnlyList<PreparedEncounterDocument> Prepared { get; init; } = [];

    /// <summary>The map each place or region has now, with a picture: every one for the GM, those shown to players for the party.</summary>
    public IReadOnlyList<MapDocument> Maps { get; init; } = [];

    /// <summary>The Library's creatures and hazards in the GM's prepared encounters, whose numbers a one-shot prints beside the fight. Read for that
    /// template and the GM edition only; empty otherwise.</summary>
    public IReadOnlyList<BookCreature> Creatures { get; init; } = [];

    /// <summary>In a language, the credit of every pack whose numbers the book prints: a licence such as the SRD's asks for it wherever they are. Null when it
    /// prints none.</summary>
    public Func<string, IReadOnlyList<string>>? Credits { get; init; }

    /// <summary>A cast member's stat block in the book's language (<see cref="EntryChanges.InLanguage"/>); null: as its sheet has it.</summary>
    public Func<Codex.Plugin.Abstractions.ContentEntry, string?, string, Codex.Plugin.Abstractions.ContentEntry>? CreatureIn { get; init; }

    /// <summary>How the chapters are laid out (<see cref="BookTemplates"/>): the campaign's choice, or this edition's own.</summary>
    public string Template { get; init; } = BookTemplates.Classic;

    /// <summary>The edition's own choice of template; null when it follows the campaign.</summary>
    public string? TemplateOverride { get; init; }

    /// <summary>The template the campaign asks for, whatever this edition chose.</summary>
    public string CampaignTemplate { get; init; } = BookTemplates.Classic;
}

/// <summary>A pack's creature or hazard. <paramref name="In"/> gives it as it is shown in a language.</summary>
public sealed record BookCreature(string Type, string Id, Func<string, Codex.Plugin.Abstractions.ContentEntry> In);

/// <summary>A player who has a book of their own: their account and the names of the characters they own, which is how the GM picks them and
/// what the book's file and notes are named by.</summary>
public sealed record BookPlayer(string UserId, IReadOnlyList<string> Characters);
