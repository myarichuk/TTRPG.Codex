namespace Codex.Runtime;

/// <summary>What a player's idea for the world is about; each becomes a wiki page of the same kind.</summary>
public enum WorldIdeaKind
{
    Person,
    Faction,
    Place
}

/// <summary>
/// Someone or something of the world a player made up from their character's history and asks the GM for (docs/CHARACTER_CREATION_DESIGN.md, "The player's
/// ideas for the world"). It waits on the character (<see cref="ActorDocument.WorldIdeas"/>) and nothing of it is in the wiki until the GM approves it. It then stays
/// there as the character's link to its page; turned down, it stays with the GM's answer until the player changes it and asks again, or takes it back.
/// </summary>
public class WorldIdea
{
    /// <summary>The most a character may hold, whatever became of them.</summary>
    public const int MaxPerCharacter = 20;

    public const int MaxName = 120;
    public const int MaxText = 2000;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public WorldIdeaKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public bool TurnedDown { get; set; }

    /// <summary>Why the GM turned it down, for the player to read. Null while it waits, or when they gave no reason.</summary>
    public string? Answer { get; set; }

    /// <summary>The slug of the wiki page it became. Null until the GM approves it.</summary>
    public string? PageSlug { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public bool Waiting => !TurnedDown && PageSlug == null;
}
