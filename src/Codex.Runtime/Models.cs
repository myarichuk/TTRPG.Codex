using Codex.Plugin.Abstractions;
namespace Codex.Runtime;

public enum CampaignRole
{
    DM,
    Player,
    /// <summary>Kept for members who already have it; no longer offered. Nothing checks it, so it reads as <see cref="Player"/>.</summary>
    Observer
}

public class CampaignMember
{
    public string UserId { get; set; } = string.Empty;
    public CampaignRole Role { get; set; } = CampaignRole.Player;
}

/// <summary>What the GM says about one Library entry for the campaign's characters: recommended, or off limits, and why.</summary>
public sealed record EntryWord(bool OffLimits, string? Reason = null)
{
    public const int MaxReason = 160;
}

public class CampaignDocument
{
    public string Id { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The id of the loaded <c>ICodexSystemPlugin</c> that rules this campaign (e.g. "dnd5e").
    /// Was named <c>System</c>; renamed so it reads as what it is - a foreign key into the plugin
    /// catalog, not a live .NET reflection object - and so it round-trips through the
    /// System-&gt;SystemId compare-exchange migration in <see cref="RavenDbService"/> (1.1).
    /// </summary>
    public string SystemId { get; set; } = string.Empty;

    /// <summary>The system as the campaign last played under it (overhaul section 4, rule 8): its version and file hashes. Set
    /// when the campaign is made or switched to another system, and when the GM accepts the system's changes; the campaign page
    /// tells the GM what changed when the loaded system differs. Null for a campaign stored before step 10 until it is next
    /// saved.</summary>
    public SystemStamp? SystemStamp { get; set; }

    /// <summary>The one-line pitch on the campaign's card and under its title; at most <see cref="MaxTagline"/> characters.</summary>
    public string Tagline { get; set; } = string.Empty;

    public const int MaxTagline = 160;

    /// <summary>A typed tagline as stored: one line, trimmed, cut to <see cref="MaxTagline"/>.</summary>
    public static string CleanTagline(string? text)
    {
        var line = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxTagline ? line : line[..MaxTagline].TrimEnd();
    }

    /// <summary>The full write-up (Markdown) on the campaign's overview.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>The GM's own notes on the world, for them and the AI that builds it: genre, tone, places, what to avoid, a published setting it follows. Plain text; players never see it.</summary>
    public string WorldNotes { get; set; } = string.Empty;

    public const int MaxWorldNotes = 4000;

    /// <summary>What kinds of play the campaign is heading for (<c>Codex.Core.WorldBuilder.CampaignDirections</c>), several at once if the GM likes; empty: not said. GM only.</summary>
    public List<string> Directions { get; set; } = new();

    /// <summary>What the AI is told about the campaign: the tagline, then as much of the description as fits in <paramref name="max"/> characters.</summary>
    public string Blurb(int max)
    {
        var tagline = Tagline.Trim();
        var room = max - tagline.Length - 1;
        var description = room > 20 ? Codex.Rules.TextFormatting.Summary(Description, room) : string.Empty;
        return string.Join(' ', new[] { tagline, description }.Where(p => p.Length > 0));
    }

    /// <summary>The tagline, or the start of the description when none is set: what a card shows. A method, so it is not stored.</summary>
    public string Pitch() => !string.IsNullOrWhiteSpace(Tagline) ? Tagline : Codex.Rules.TextFormatting.Summary(Description, MaxTagline);

    /// <summary>The older way a campaign stored its packs: the full list of pack ids in play, where an empty list meant "the defaults".
    /// A non-empty list keeps meaning exactly that until the next save from Settings, which writes <see cref="PacksOn"/> and
    /// <see cref="PacksOff"/> instead and clears this. New code reads packs through <c>PackSelection</c>, never from here.</summary>
    public List<string> ActivePacks { get; set; } = new();

    /// <summary>Packs that are off by default (<c>activeByDefault: false</c>) which this campaign switched on.</summary>
    public List<string> PacksOn { get; set; } = new();

    /// <summary>Packs that are on by default which this campaign switched off. A pack added later is on unless it is named here.</summary>
    public List<string> PacksOff { get; set; } = new();

    /// <summary>True only on the stand-in campaign a vault character is read against (<c>VaultService.CampaignFor</c>): a vault has no GM and
    /// no Settings, so it uses every pack of the system. Never stored.</summary>
    public bool AllPacks { get; set; }

    /// <summary>House rules: how strictly the system's sheet rules apply here. "inherit" (or null)
    /// uses the system's own setting; "strict", "warn" or "off" override it for this campaign.</summary>
    public string? RulesEnforcement { get; set; }

    /// <summary>House rules: engine rules this campaign switched off, by key (<c>Codex.Rules.HouseRules</c>; <c>coinBulk</c> stops coins weighing anything, <c>carriedWeight</c> stops tracking what is carried at all: no total, limits or Encumbered).
    /// Empty (the default, and every campaign stored before this existed): everything is on.</summary>
    public List<string> RulesOff { get; set; } = new();

    /// <summary>House rules: this campaign's own numbers for the system's encounter difficulty readout, by the keys of <c>Codex.Rules.DifficultyNumbers</c>. Only the ones that differ
    /// from the system's; empty (the default): all are the system's. Cleared when the campaign changes to another system.</summary>
    public Dictionary<string, int> DifficultyNumbers { get; set; } = new();

    /// <summary>How the campaign's book is laid out (<c>Codex.Core.Book.BookTemplates</c>, docs/BOOK_EXPORT.md 57); null leaves it to the app.</summary>
    public string? BookTemplate { get; set; }

    /// <summary>The GM edition's own template, when it is not to follow <see cref="BookTemplate"/>.</summary>
    public string? BookTemplateGm { get; set; }

    /// <summary>The party edition's own template, when it is not to follow <see cref="BookTemplate"/>.</summary>
    public string? BookTemplateParty { get; set; }

    /// <summary>Every user with access to this campaign, and what they can do here (1.4).</summary>
    public List<CampaignMember> Members { get; set; } = new();

    /// <summary>Shareable code a player redeems to join as a Member. Empty means invites are closed.</summary>
    public string InviteCode { get; set; } = string.Empty;

    /// <summary>When <see cref="InviteCode"/> stops working (UTC); null when it works until it is replaced (D14).</summary>
    public DateTime? InviteExpiresAt { get; set; }

    /// <summary>True when <see cref="InviteCode"/> lets one player in; <see cref="InviteUsedBy"/> is who used it (D14).</summary>
    public bool InviteSingleUse { get; set; }

    public string? InviteUsedBy { get; set; }

    public string? CurrentSessionId { get; set; }

    /// <summary>True once a cover image is stored as the "cover" attachment; <see cref="CoverVersion"/> busts caches.</summary>
    public bool HasCover { get; set; }
    public int CoverVersion { get; set; }

    /// <summary>The DM's shortlist of creatures for this campaign: ones in play and ones planned for later.</summary>
    public List<BestiaryEntry> Bestiary { get; set; } = new();

    /// <summary>Art the DM attached to pack entries in this campaign's Library, keyed
    /// <c>type/id</c>, valued by a version that busts caches. The bytes are attachments on this
    /// document (see <c>RavenMediaStore.PackArtName</c>); homebrew keeps its art on its own document.</summary>
    public Dictionary<string, int> PackArt { get; set; } = new();

    /// <summary>What the GM tells whoever makes a character here: the tone, what fits, what the party still needs. Plain text the players read, so
    /// never a secret.</summary>
    public string CharacterNote { get; set; } = string.Empty;

    public const int MaxCharacterNote = 1000;

    /// <summary>The entries the GM recommends or puts off limits for characters, keyed <c>type/id</c>.</summary>
    public Dictionary<string, EntryWord> EntryWords { get; set; } = new();

    /// <summary>The GM's word on an entry; null when there is none.</summary>
    public EntryWord? WordOn(string? type, string? id) =>
        string.IsNullOrEmpty(type) || string.IsNullOrEmpty(id) ? null : EntryWords.GetValueOrDefault(WordKey(type, id));

    /// <summary>Stores the GM's word on an entry; null takes it back.</summary>
    public void SetWord(string type, string id, EntryWord? word)
    {
        if (word == null)
        {
            EntryWords.Remove(WordKey(type, id));
            return;
        }

        var reason = string.Join(' ', (word.Reason ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (reason.Length > EntryWord.MaxReason) reason = reason[..EntryWord.MaxReason].TrimEnd();
        EntryWords[WordKey(type, id)] = word with { Reason = reason.Length == 0 ? null : reason };
    }

    private static string WordKey(string type, string id) => $"{type}/{id}".ToLowerInvariant();

    public Dictionary<string, object> WorldState { get; set; } = new();

    /// <summary>The DM put away the overview's getting-started checklist.</summary>
    public bool SetupDismissed { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public enum ActorKind
{
    PlayerCharacter,
    NonPlayerCharacter,
    Monster
}

public enum ActorVisibility
{
    /// <summary>Doesn't appear to players at all - not even a name.</summary>
    Hidden,

    /// <summary>Players know someone is there, a stranger they have met but not identified: they get only
    /// <see cref="ActorDocument.PublicName"/> and <see cref="ActorDocument.PublicDescription"/>, never the real name, history or sheet.</summary>
    Unknown,

    /// <summary>Fully visible to players with access to the campaign.</summary>
    Known
}

/// <summary>
/// A PC/NPC/Monster instance living in a campaign (1.2). Replaces the old bare
/// <c>CharacterDocument</c>, which had no notion of who could see or own it.
/// </summary>
public class ActorDocument
{
    public string Id { get; set; } = string.Empty;
    public string CampaignId { get; set; } = string.Empty;
    public ActorKind Kind { get; set; } = ActorKind.NonPlayerCharacter;

    /// <summary>Owning player's user id. Null for NPCs/Monsters, which the DM owns implicitly.</summary>
    public string? OwnerUserId { get; set; }

    /// <summary>
    /// Reference to the content-pack actor blueprint this instance was created from (e.g.
    /// "dnd5e:goblin"). A dangling reference (pack uninstalled) is expected to be handled by the
    /// UI showing "Missing Content," never by throwing.
    /// </summary>
    public string? BlueprintId { get; set; }

    public string Name { get; set; } = string.Empty;
    public ActorVisibility Visibility { get; set; } = ActorVisibility.Known;

    /// <summary>Set on a complex hazard that took a turn in initiative (HAZARDS_DESIGN.md 3.3): which Library entry it is and which placement it stands for. Null on every
    /// other actor. The table keeps the hazard's live state under this link, and takes the actor out of the order when the hazard is disabled or destroyed.</summary>
    public HazardActorLink? Hazard { get; set; }

    /// <summary>Taken out of play (D17): gone from the cast, pickers and the table, but still the actor every mention,
    /// <c>:::for</c> block, knower and linked page names. The DM can bring it back from Cast.</summary>
    public bool Retired { get; set; }

    public DateTime? RetiredAt { get; set; }

    /// <summary>What an Unknown actor shows players instead of the real name ("the hooded stranger").</summary>
    public string? PublicName { get; set; }

    /// <summary>What players see of an Unknown actor instead of the history: how they look, what they did in front of the party.</summary>
    public string? PublicDescription { get; set; }

    /// <summary>
    /// The schema-driven character sheet: attribute scores, resource values and the system's own
    /// actor fields (level, class, species...), keyed by the field keys of the system's actor
    /// schema. This is what players and the DM edit. Resource values are mirrored into
    /// <see cref="State"/> by <see cref="ActorSheetSync"/> so the live table and the sheet agree.
    /// </summary>
    public Dictionary<string, object> Sheet { get; set; } = new();

    /// <summary>Serialized ECS component snapshot; see <see cref="Codex.Plugin.Abstractions.ComponentRegistry"/>. Runtime-owned.</summary>
    public Dictionary<string, object> State { get; set; } = new();

    /// <summary>History, personality, goals: the prose the owner (or the DM) writes and the AI can polish.</summary>
    public string? Biography { get; set; }

    /// <summary>Never stored: on a player's own character, the blocks of its history the DM revealed to that player's
    /// characters (<c>:::for</c>). They are kept out of <see cref="Biography"/>, which the player edits, so a save cannot turn
    /// them into text everyone reads; the sheet shows them apart, read only.</summary>
    [Newtonsoft.Json.JsonIgnore]
    public string? RevealedToReader { get; set; }

    /// <summary>The DM's private notes on this actor. Stripped by the repository before a non-DM ever sees the document.</summary>
    public string? DmNotes { get; set; }

    /// <summary>The wiki page this character was promoted from (<see cref="WikiPageDocument.Id"/>), or empty.</summary>
    public string? WikiPageId { get; set; }

    /// <summary>On a vault character (no <see cref="CampaignId"/>): the game system it is built for. Empty on a campaign's
    /// actors, whose system is the campaign's (docs/SERVER_ACCESS_AND_VAULT.md 8).</summary>
    public string? SystemId { get; set; }

    /// <summary>On a campaign's copy of a vault character: the vault character it was brought in from (7).</summary>
    public string? VaultSourceId { get; set; }

    /// <summary>On a campaign's copy of a vault character: what the GM left out, swapped or edited when they accepted it, for
    /// its player to read until they dismiss it.</summary>
    public List<JoinNote> JoinNotes { get; set; } = new();

    /// <summary>On a vault character: Library entries of its own, which no pack has (<see cref="CarriedEntry"/>).</summary>
    public List<CarriedEntry> Carried { get; set; } = new();

    /// <summary>What this actor's sheet is read with: the campaign's Library, and the entries of its own.</summary>
    public Codex.Rules.IEntryResolver Reading(Codex.Rules.IEntryResolver library, SystemDefinition system) =>
        Carried.Count == 0 ? library : new Codex.Rules.WithProposed(library, Carried.Select(c => c.ToEntry(system.Id)).ToArray());

    /// <summary>Items its player made up and asks the GM for (<see cref="HomebrewProposal"/>). Beside the sheet, not in it: no rule reads them. Another player is not given them.</summary>
    public List<HomebrewProposal> Proposals { get; set; } = new();

    /// <summary>People, factions and places its player made up for the world (<see cref="WorldIdea"/>). Another player is not given them.</summary>
    public List<WorldIdea> WorldIdeas { get; set; } = new();

    /// <summary>What happened to the character while its player was not the one doing it: items and coins handed to it, a level the GM granted. Its player reads it and dismisses it.</summary>
    public List<ActorNews> News { get; set; } = new();

    /// <summary>A character in its owner's vault, outside every campaign.</summary>
    [Newtonsoft.Json.JsonIgnore]
    public bool IsVault => string.IsNullOrEmpty(CampaignId);

    /// <summary>True once a portrait is stored as the "portrait" attachment; <see cref="PortraitVersion"/> busts caches.</summary>
    public bool HasPortrait { get; set; }
    public int PortraitVersion { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One line of <see cref="ActorDocument.News"/>. Facts only: the sentence is made in the reader's language.</summary>
public sealed record ActorNews
{
    /// <summary>An item (<see cref="Type"/>, <see cref="Id"/>), <see cref="Count"/> of it.</summary>
    public const string Item = "item";

    /// <summary><see cref="Count"/> coins of the sheet field <see cref="Id"/>.</summary>
    public const string Coins = "coins";

    /// <summary>The character may take level <see cref="Count"/>.</summary>
    public const string LevelUp = "level";

    /// <summary>The most lines kept; the oldest go first.</summary>
    public const int Max = 30;

    public string Kind { get; init; } = Item;
    public string Type { get; init; } = string.Empty;
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int Count { get; init; } = 1;

    /// <summary>Adds a line; more of the same thing joins the line there is.</summary>
    public static void Add(List<ActorNews> news, ActorNews line)
    {
        var at = news.FindIndex(n => n.Kind == line.Kind && n.Id == line.Id && n.Type == line.Type);
        if (at >= 0) news[at] = line.Kind == LevelUp ? line : news[at] with { Count = news[at].Count + line.Count };
        else news.Add(line);
        if (news.Count > Max) news.RemoveAt(0);
    }
}

/// <summary>One creature on a campaign's bestiary shortlist: a Library entry (pack or homebrew)
/// the DM intends to use, with a note on where, and how many.</summary>
public class BestiaryEntry
{
    public string EntryType { get; set; } = "monster";
    public string EntryId { get; set; } = string.Empty;
    public bool IsHomebrew { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Note { get; set; }
    public int Count { get; set; } = 1;
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;

    public string Key => $"{(IsHomebrew ? "homebrew" : "pack")}:{EntryType}:{EntryId}";
}

/// <summary>The server-wide roles a <see cref="UserDocument"/> holds (not a campaign's <see cref="CampaignRole"/>).</summary>
public static class UserRoles
{
    public const string Player = "Player";

    /// <summary>May create campaigns when the server allows only Game Masters to (docs/SERVER_ACCESS_AND_VAULT.md 3).</summary>
    public const string GameMaster = "GameMaster";

    public const string ServerAdmin = "ServerAdmin";
}

/// <summary>Whether an account may use the server (docs/SERVER_ACCESS_AND_VAULT.md 3). An account stored before approval existed has
/// no value and reads as <see cref="Approved"/>: only a sign-up or an admin ever writes the others.</summary>
public enum AccountStatus
{
    Approved = 0,

    /// <summary>Signed up on a server that needs approval: may sign in, sees only "waiting for approval".</summary>
    Pending = 1,

    /// <summary>Turned off by an admin: may not sign in.</summary>
    Disabled = 2
}

public class PasswordReset
{
    /// <summary>SHA-256 of the code in the link; the code itself is never stored.</summary>
    public string CodeHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

public class UserDocument
{
    public string Id { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>The unused one-time link that sets a new password (docs/SERVER_ACCESS_AND_VAULT.md 17), or null.</summary>
    public PasswordReset? PasswordReset { get; set; }

    /// <summary>Changed when the password is reset: a session signed in with another value has ended. Null until the first reset.</summary>
    public string? SignInStamp { get; set; }

    public List<string> Roles { get; set; } = new();
    public AccountStatus Status { get; set; } = AccountStatus.Approved;

    /// <summary>When the account was made; null for accounts made before this was kept.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>This account's own storage limit, in MB (docs/SERVER_ACCESS_AND_VAULT.md 16): null follows the server's
    /// (<see cref="ServerSettingsDocument.StorageLimitMb"/>), 0 is no limit, more is that many MB.</summary>
    public int? StorageLimitMb { get; set; }

    public List<ExternalLogin> ExternalLogins { get; set; } = new();

    /// <summary>The chat-model providers this user configured (their own keys). Keys are stored
    /// protected by ASP.NET Data Protection, never in clear text.</summary>
    public List<AiProviderConfig> AiProviders { get; set; } = new();

    /// <summary>Which of <see cref="AiProviders"/> the AI buttons use. Null falls back to the server-wide configuration.</summary>
    public string? DefaultAiProviderId { get; set; }

    /// <summary>Image models for the art slots, kept apart from the chat models: the best writer
    /// rarely draws, and the two speak different protocols. Same shape, keys protected the same way.</summary>
    public List<AiProviderConfig> ImageProviders { get; set; } = new();

    public string? DefaultImageProviderId { get; set; }

    /// <summary>The user's own words for how every picture they draw should look (docs/BOOK_EXPORT.md 41.23), used as written in place of the
    /// built-in style phrases, so pictures drawn with the same model look alike. Null for the built-in style.</summary>
    public string? ImageStyle { get; set; }

    /// <summary>The language this user picked for the interface (en, ru, he). Null follows the server default.</summary>
    public string? Culture { get; set; }
}

/// <summary>One OpenAI-compatible chat endpoint a user has set up: OpenRouter, OpenAI, a local
/// Ollama or LM Studio, or anything else that speaks the chat-completions API.</summary>
public class AiProviderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;

    /// <summary>A preset key ("openrouter", "openai", "ollama", "custom"...). Only affects defaults and labels; the wire protocol is always OpenAI-compatible.</summary>
    public string Kind { get; set; } = "openai-compatible";

    public string BaseUrl { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;

    /// <summary>The API key, protected with Data Protection. Empty for local servers that need none.</summary>
    public string ProtectedApiKey { get; set; } = string.Empty;

    /// <summary>What the user pays per million input tokens, as they entered it. Null when they did not say: the app then shows
    /// tokens only and never guesses a price (providers are arbitrary, prices change). Text models only.</summary>
    public decimal? InputPricePerMTok { get; set; }

    /// <summary>What the user pays per million output tokens. See <see cref="InputPricePerMTok"/>.</summary>
    public decimal? OutputPricePerMTok { get; set; }

    /// <summary>What the user pays per million input tokens the provider read back from its prompt cache; null when they did not say, and
    /// those tokens are then counted at <see cref="InputPricePerMTok"/>. Text models only.</summary>
    public decimal? CachedInputPricePerMTok { get; set; }

    /// <summary>What the user pays per picture, as they entered it; null when they did not say. Image models only.</summary>
    public decimal? PricePerImage { get; set; }

    /// <summary>A short label for the currency the prices are in ("USD", "$", "credits"). Shown, never interpreted.</summary>
    public string PriceLabel { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class ExternalLogin
{
    public string Provider { get; set; } = string.Empty;
    public string ProviderKey { get; set; } = string.Empty;
}

public enum SessionStatus
{
    Planned,
    Live,
    Completed
}

/// <summary>What a system was, as a campaign or a session keeps it: the <see cref="SystemFingerprint"/> of the system it was
/// played under, with the system's id and when it was recorded.</summary>
public sealed class SystemStamp
{
    public string SystemId { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;

    /// <summary>Each file of the system's rules (<c>system.yaml</c>, <c>rules.js</c>, <c>Street.dll</c>) with its SHA-256.</summary>
    public Dictionary<string, string> Files { get; set; } = new();

    public DateTime RecordedAt { get; set; }

    public static SystemStamp Of(string systemId, SystemFingerprint fingerprint, DateTime recordedAt) => new()
    {
        SystemId = systemId,
        Version = fingerprint.Version,
        Files = new Dictionary<string, string>(fingerprint.Files),
        RecordedAt = recordedAt
    };

    public SystemFingerprint Fingerprint() => new(Version, Files);

    /// <summary>What differs in <paramref name="now"/> from this stamp; empty when it is the same system as it was, or when
    /// either is unknown (a stamp of another system says nothing about this one).</summary>
    public IReadOnlyList<SystemChange> ChangesTo(string systemId, SystemFingerprint? now) =>
        now == null || !string.Equals(SystemId, systemId, StringComparison.Ordinal) ? Array.Empty<SystemChange>() : now.ChangesSince(Fingerprint());
}

public class SessionDocument
{
    /// <summary>The system each time a table ran this session, in order, one entry per different system (overhaul section 6,
    /// "Determinism"): a session reopened after the rules changed says so.</summary>
    public List<SystemStamp> SystemStamps { get; set; } = new();

    public string Id { get; set; } = string.Empty;
    public string CampaignId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTime Date { get; set; } = DateTime.UtcNow;
    public SessionStatus Status { get; set; } = SessionStatus.Planned;

    /// <summary>The player-facing recap. Everyone in the campaign can read it.</summary>
    public string Recap { get; set; } = string.Empty;

    /// <summary>The DM's own summary, drafted from everything including secret notes and rolls. Never shown to players.</summary>
    public string DmSummary { get; set; } = string.Empty;
    public List<SessionNote> Notes { get; set; } = new();
    public List<SessionEvent> Events { get; set; } = new();
    public List<string> EncounterIds { get; set; } = new();

    /// <summary>The table's shared roll log (3.6) - every roll made through the live runtime,
    /// DM-secret ones included. Visibility filtering (a secret roll is DM-only until revealed)
    /// happens where this is read, never by omitting the entry here.</summary>
    public List<RollLogEntry> RollLog { get; set; } = new();
}

public class SessionNote
{
    /// <summary>Set when the note is added at the table, so it can be corrected or removed later. Empty on notes
    /// stored before ids existed; those can't be edited.</summary>
    public string Id { get; set; } = string.Empty;

    public string AuthorId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public bool IsSecret { get; set; }
    public NoteKind Kind { get; set; }

    /// <summary>Who said <see cref="Text"/>, when the note is a line of dialogue; null for a plain note.
    /// Players read the speaker by the name they know them by, and not at all if they can't see them.</summary>
    public string? SpeakerActorId { get; set; }

    /// <summary>Who else was in the conversation a line of dialogue was said in. Each viewer sees only the ones they can see.</summary>
    public List<string> WithActorIds { get; set; } = new();

    /// <summary>The encounter, round and acting combatant when the note was written; null outside an encounter.
    /// Stamped by the runtime, never typed. A viewer who can't see <see cref="TurnActorId"/> gets the round alone.</summary>
    public string? EncounterId { get; set; }
    public int? Round { get; set; }
    public string? TurnActorId { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

/// <summary>What a table note records. A line of dialogue is a <see cref="Note"/> with a speaker.</summary>
public enum NoteKind
{
    Note,
    Clue,
    Loot,
    Ruling,
    FollowUp
}

public class SessionEvent
{
    public string Type { get; set; } = string.Empty;

    /// <summary>The full account, written for the DM: real names, exact numbers. Players read it through
    /// <see cref="SessionEventRedactor"/>, never directly.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Every actor the description names. A viewer who can't see one of them doesn't see the event.</summary>
    public List<string> ActorIds { get; set; } = new();

    /// <summary>What anyone who may see the actors reads instead when <see cref="Description"/> carries numbers
    /// they may not know (a monster's exact damage). Null means the description is safe as it stands.</summary>
    public string? PlayerDescription { get; set; }

    /// <summary>The same account as <see cref="Description"/>, as messages to show in the reader's language. Empty for
    /// events logged before messages existed; those show <see cref="Description"/>.</summary>
    public List<EventMessage> Parts { get; set; } = new();

    /// <summary>The messages behind <see cref="PlayerDescription"/>.</summary>
    public List<EventMessage>? PlayerParts { get; set; }

    /// <summary>The improvised move this happened in: lines with the same id are told as one story, under the one of type "Story" that closes it. Null for most lines.</summary>
    public string? StoryId { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    /// <summary>The event written for <paramref name="l"/>'s language, game terms named by <paramref name="terms"/>; the stored
    /// English for an older event.</summary>
    public string Text(Codex.Localization.Localizer l, EventTermText? terms = null) =>
        Parts.Count == 0 ? Description : string.Join(" ", Parts.Select(p => p.Render(l, terms)));

    /// <summary>An event built from messages. <see cref="Description"/> stays filled, in English, for logs, the AI digest
    /// and anything that has no reader language.</summary>
    public static SessionEvent From(string type, IEnumerable<EventMessage> parts, IEnumerable<string>? actorIds = null, IEnumerable<EventMessage>? playerParts = null)
    {
        var en = Codex.Localization.Localizer.For("en");
        var evt = new SessionEvent { Type = type, Parts = parts.ToList() };
        evt.Description = evt.Text(en);
        if (actorIds != null) evt.ActorIds.AddRange(actorIds);
        if (playerParts != null)
        {
            evt.PlayerParts = playerParts.ToList();
            evt.PlayerDescription = string.Join(" ", evt.PlayerParts.Select(p => p.Render(en)));
        }

        return evt;
    }
}

/// <summary>The one note on a roll: the words, who wrote them last, and whether they replaced earlier ones, which are not kept.</summary>
public sealed record RollNoteText(string Text, string AuthorId, bool Edited)
{
    public const int MaxChars = 200;
}

/// <summary>One resolved dice roll (3.6), logged regardless of secrecy so the DM always has the
/// full record; a Player-facing projection filters <see cref="IsSecret"/> entries that aren't
/// theirs rather than never recording them.</summary>
public class RollLogEntry
{
    /// <summary>What someone wrote beside the roll; null when nobody did. It is read by whoever may read the roll, and changes nothing about it.</summary>
    public RollNoteText? Note { get; set; }

    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>The actor this roll was made for/by, if any (e.g. an attack roll) - null for a
    /// free-standing DM roll not tied to a specific actor.</summary>
    public string? ActorId { get; set; }

    public string RollerUserId { get; set; } = string.Empty;
    public string Expression { get; set; } = string.Empty;
    public string Result { get; set; } = string.Empty;
    public int Total { get; set; }
    public bool IsSecret { get; set; }

    /// <summary>What the roll was for ("Athletics check"); null for a free-standing roll.</summary>
    public string? Label { get; set; }

    /// <summary><see cref="Label"/> as a sentence each reader sees in their own language (the attack, damage, check or save, without what was added to it), beside the
    /// roller's text. Null for a roll that has no such words, and for entries from before this existed.</summary>
    public EventMessage? About { get; set; }

    /// <summary>What was added to the roll and why it has advantage, which <see cref="Label"/> says in brackets after <see cref="About"/>.</summary>
    public List<EventMessage> Why { get; set; } = new();

    /// <summary>The dice that counted, in the order rolled. Empty for entries that only have <see cref="Result"/> text (older rolls, death saves, hit dice).</summary>
    public List<int> Kept { get; set; } = new();

    public List<int> Dropped { get; set; } = new();
    public int Modifier { get; set; }

    /// <summary>Where in <see cref="Kept"/> the d20 a natural 20 or 1 is read from; null when the roll has no single check die
    /// (or predates this, R8).</summary>
    public int? CheckDieIndex { get; set; }

    /// <summary>For a roll made from the system's roll definition, its named outcome (<c>partial</c>); null otherwise.</summary>
    public string? Outcome { get; set; }

    /// <summary>The number the roll was graded against (an armor class or DC) when <see cref="Outcome"/> is a degree the roller asked for; null otherwise.</summary>
    public int? Dc { get; set; }

    /// <summary>How <see cref="Outcome"/> is marked: <c>critical</c>, <c>fumble</c> or null. The display marks from this, never
    /// from the dice.</summary>
    public string? Mark { get; set; }

    /// <summary>What the attack's weapon does on a critical success, for a roll that was graded and is one (<see cref="Mark"/> is <c>critical</c>): the effect the roller's sheet offered with the roll
    /// (<see cref="CheckGrading.AttachEffect"/>). Null for every other roll, degree and result, and for entries from before this existed.</summary>
    public RollLogEffect? CriticalEffect { get; set; }

    /// <summary>What the damage just rolled does to whoever it hits (<see cref="RollHarm"/>), so the GM can deal it from the roll. Null for every other roll.</summary>
    public RollHarm? Harm { get; set; }

    /// <summary>The entry has no dice: something was used that only puts a condition on (<see cref="OfferConditionsCommand"/>).</summary>
    [Newtonsoft.Json.JsonIgnore]
    public bool NothingRolled => Harm?.NoDamage == true && Expression.Length == 0;

    /// <summary>Which of the session's <see cref="SessionDocument.SystemStamps"/> the table ran under when this roll was made
    /// (its index; they are only ever appended to). Null for a roll made off the table, or before rolls were stamped.</summary>
    public int? SystemStamp { get; set; }

    /// <summary>For a roll made from the system's roll definition: the roll's own name as the rules know it (what <see cref="Label"/> starts with), so
    /// each reader can see it in their language (<see cref="RollLogText"/>). Null for any other roll, and for entries from before this existed.</summary>
    public string? Name { get; set; }

    /// <summary>What was chosen for the roll (the action, the position), in the rules' words, which <see cref="Label"/> says after <see cref="Name"/>. Empty when nothing was, and
    /// for older entries.</summary>
    public List<string> Choices { get; set; } = new();

    /// <summary>Whether the roll is a pool roll, where a bonus's amount is a number of dice.</summary>
    public bool Pool { get; set; }

    /// <summary>The bonuses the roller ticked, which <see cref="Label"/> says after <see cref="Name"/>. Empty when none, and for older entries.</summary>
    public List<RollLogBonus> Bonuses { get; set; } = new();

    /// <summary>What it takes to make this roll again (<see cref="RollReplay"/>). Null for a roll that cannot be rerolled: one made before this existed, a
    /// hazard's step check, a roll whose definition does more than roll.</summary>
    public RollReplay? Replay { get; set; }

    /// <summary>The id of the entry this roll is the reroll of; null for a roll that is not a reroll. A reroll is never rerolled.</summary>
    public string? RerollOf { get; set; }

    /// <summary>The id of the entry that rerolled this one, once one has. A roll is rerolled once, by any reroll.</summary>
    public string? RerolledBy { get; set; }

    /// <summary>The system's reroll (<see cref="RollSpendDefinition.Key"/>) this roll is the result of; null for a roll that is not a reroll.</summary>
    public string? RerollKey { get; set; }

    /// <summary>What was spent on the roll after it was made and added to <see cref="Total"/> (a <c>rollSpends</c> with <c>add</c>); 0 when nothing was.</summary>
    public int Added { get; set; }

    /// <summary>What the system's <c>rolled</c> event changed in the actor's pools for this roll, by key, so spending on the roll can take it back; null when nothing.</summary>
    public Dictionary<string, int>? Changed { get; set; }

    /// <summary>The turn the roll was made in (encounter, round and who was acting), set when the system hears of the roll; null outside an encounter.</summary>
    public string? Turn { get; set; }

    /// <summary>Whether the roll is the attack or damage of a weapon with the system's nonlethal trait (<c>vitals.nonlethal.trait</c>). The table's damage input starts with
    /// its Nonlethal tick set after the acting creature's latest roll was one. False for every other roll, and for entries from before this existed.</summary>
    public bool Nonlethal { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

/// <summary>The damage a roll deals: its type, and the saving throw against it.</summary>
public class RollHarm
{
    public string? DamageType { get; set; }

    /// <summary>The parts of the roll's total that are of other types than <see cref="DamageType"/>; empty when it is all of one, and for older entries.</summary>
    public List<Codex.Rules.DamagePart> Also { get; set; } = new();

    /// <summary>Reads how much of the roll is of each type its dice name (<c>1d12[electricity]+1d4[sonic]</c>). What names none, or a word that is no type of the system's, is of
    /// <see cref="DamageType"/>. When there is none it is of the first type named, or, with such a word among the names, of no type.</summary>
    internal void TypesOf(Codex.Plugin.Abstractions.Dice.DiceRollResult rolled, Codex.Plugin.Abstractions.SystemDefinition? system)
    {
        var typed = rolled.Kinds.Select(k => (Type: system?.Vitals?.Damage?.Types.FirstOrDefault(t => string.Equals(t, k.Label, StringComparison.OrdinalIgnoreCase)), k.Amount)).Where(k => k.Type != null).ToList();
        if (typed.Count == 0) return;
        // A word that is no type ("energy") says that the type is somebody's pick: the damage stays without one until the GM says it.
        if (typed.Count(k => k.Amount > 0) == rolled.Kinds.Count(k => k.Amount > 0)) DamageType ??= typed[0].Type;
        Also = typed.Where(k => k.Type != DamageType && k.Amount > 0).Select(k => new Codex.Rules.DamagePart(k.Type!, k.Amount)).ToList();
    }

    /// <summary>The attribute the target saves with, and the number to reach; null when nothing is saved against (a weapon's hit).</summary>
    public string? Save { get; set; }
    public int? SaveDc { get; set; }

    /// <summary>What a passed save does (<see cref="Codex.Rules.SaveDamage"/>); null when only the spell's text says.</summary>
    public string? OnSave { get; set; }

    /// <summary>The damage it leaves on whoever it hits, which the total does not hold (persistent fire); null for none.</summary>
    public Codex.Rules.LastingDamage? Lasting { get; set; }

    /// <summary>The conditions it puts on whoever it hits or whoever fails the save, for the GM to confirm; empty for none, and for older entries.</summary>
    public List<Codex.Rules.ImposedCondition> Conditions { get; set; } = new();

    /// <summary>The conditions are held up by the roller's concentration.</summary>
    public bool Concentration { get; set; }

    /// <summary>The entry is no damage roll (an attack that only grapples, a spell with no dice): its total deals nothing, and only the conditions are to be put on.</summary>
    public bool NoDamage { get; set; }

    /// <summary>The damage is a critical hit's, and the total is already that much.</summary>
    public bool Critical { get; set; }
}

/// <summary>How a roll is made again: which kind of roll it was, and what it was made from (the request, not its numbers). A dice expression keeps the number
/// it was rolled with; a named roll or a check is worked out again on the actor's sheet as the table has it now, so a condition put on since counts.</summary>
public class RollReplay
{
    public const string OfExpression = "expression";
    public const string OfDefinition = "definition";
    public const string OfCheck = "check";

    /// <summary><see cref="OfExpression"/> (a dice expression, graded against <see cref="Dc"/>), <see cref="OfDefinition"/> (a named roll of the system) or <see cref="OfCheck"/> (a check made through the check service).</summary>
    public string Kind { get; set; } = OfExpression;

    /// <summary>The number the roll was graded against, if the roller asked for a degree.</summary>
    public int? Dc { get; set; }

    /// <summary>For a dice expression: what was rolled (<c>attack</c>, <c>save</c>, <c>check</c>), and the lowest face that is a critical hit when the attack has one.</summary>
    public string? RollKind { get; set; }
    public int? CriticalFrom { get; set; }

    /// <summary>For a dice expression made for an attack: the critical effect its weapon had, so a roll made again that is a critical success carries it (<see cref="CheckGrading.AttachEffect"/>).</summary>
    public RollLogEffect? CriticalEffect { get; set; }

    /// <summary>For a definition: its key, the inputs supplied and who supplied each, and the opt-in bonuses ticked.</summary>
    public string? RollKey { get; set; }

    public Dictionary<string, object?> Inputs { get; set; } = new();
    public Dictionary<string, string> SuppliedBy { get; set; } = new();
    public List<string> OptIns { get; set; } = new();

    /// <summary>For a check: what was checked (as the request named it), how it was read, the GM's number, and any dice in place of the system's.</summary>
    public string? Check { get; set; }
    public string? CheckKind { get; set; }
    public int? Bonus { get; set; }
    public string? Dice { get; set; }
}

/// <summary>The critical effect an attack roll's weapon has for its roller (<see cref="RollLogEntry.CriticalEffect"/>), kept as canonical data, not as words: each reader's language says it when
/// it is displayed, as it does an outcome. Nothing is applied by it; the player may always decide not to. Entries stored before this had a roller's translated words in <see cref="Group"/> and a
/// <c>Text</c> that is no longer read: they load, and show the group as stored.</summary>
public class RollLogEffect
{
    /// <summary>The weapon group (or other value) the effect is for, as the entry writes it ("sword").</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>The entity type of the content entry whose line is the effect's text ("rule"); null when it could not be found.</summary>
    public string? RuleType { get; set; }

    /// <summary>The id of that entry ("critical-specialization").</summary>
    public string? RuleId { get; set; }

    /// <summary>What the roller must make true for it to apply, as the system writes it ("Target is off-guard"); empty when the effect always applies.</summary>
    public List<string> Conditions { get; set; } = new();
}

/// <summary>A bonus a roll counted, as its log line says it: the English words as the rules wrote them, which a reader's language may replace.</summary>
public class RollLogBonus
{
    /// <summary>The feature it comes from (<c>Deadly (Crew): Prowl</c>).</summary>
    public string Source { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
    public double Amount { get; set; }
}

/// <summary>Whether a participant is acting normally, holding their action to interrupt
/// (readied), or has pushed their turn later in the order (delayed) (3.5).</summary>
public enum TurnState
{
    Normal,
    Delayed,
    Readied
}

public class EncounterParticipant
{
    public string ActorId { get; set; } = string.Empty;
    public int InitiativeRoll { get; set; }

    /// <summary>Secondary roll/stat used to break an <see cref="InitiativeRoll"/> tie (e.g. a
    /// Dexterity-based tiebreak roll); higher goes first, same as the primary roll.</summary>
    public int TieBreak { get; set; }

    public bool HasActed { get; set; }

    /// <summary>Their start-of-turn effects have already ticked this round, so handing the turn back to
    /// them (after someone acted ahead of them, or after a step back) doesn't tick them twice.</summary>
    public bool TurnStarted { get; set; }

    /// <summary>When their turn last began (<see cref="TurnStarted"/> was last set); null before any turn of theirs has begun. The damage input reads only the rolls made since.</summary>
    public DateTime? TurnStartedAt { get; set; }

    /// <summary>The last round in which the timed effects counted on the start of their turn ticked (0: none yet). A round is counted once however often the pointer
    /// comes back to them in it, also after a step back into the round before, which <see cref="TurnStarted"/> alone would forget.</summary>
    public int StartTickedRound { get; set; }

    /// <summary>As <see cref="StartTickedRound"/>, for the end of their turn.</summary>
    public int EndTickedRound { get; set; }

    /// <summary>The last round in which the system's <c>turnStart</c> event was raised for them and their conditions that fall then fell. Apart from
    /// <see cref="StartTickedRound"/> because undoing the creature's last change takes these back and not the ticks.</summary>
    public int StartRaisedRound { get; set; }

    /// <summary>As <see cref="StartRaisedRound"/>, for <c>turnEnd</c>.</summary>
    public int EndRaisedRound { get; set; }

    public TurnState State { get; set; } = TurnState.Normal;
}

/// <summary>Live combat/scene state for one encounter within a session (1.3).</summary>
public class EncounterDocument
{
    public string Id { get; set; } = string.Empty;
    public string CampaignId { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public string? LocationId { get; set; }

    /// <summary>The prepared encounter this fight was started from (<see cref="PreparedEncounterDocument"/>), or null for one put together at the table.
    /// GM only: the table shows the plan's notes to the GM, never to players.</summary>
    public string? PreparedEncounterId { get; set; }

    public List<EncounterParticipant> Participants { get; set; } = new();

    /// <summary>Actors the GM took out of the order. Their players can't roll them back in; the GM can, which takes them off this list.</summary>
    public List<string> TakenOut { get; set; } = new();
    public int Round { get; set; } = 1;
    public int TurnIndex { get; set; }

    /// <summary>Set when the DM ends the encounter; an encounter with no end is restored when its session's table starts again.</summary>
    public DateTime? EndedAt { get; set; }

    /// <summary>Active status-effect/duration state not owned by a single actor (area effects, hazards).</summary>
    public Dictionary<string, object> ActiveEffects { get; set; } = new();
}
