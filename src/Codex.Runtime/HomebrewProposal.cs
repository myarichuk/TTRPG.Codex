namespace Codex.Runtime;

/// <summary>
/// An item a player made up for their character and asks the GM for (docs/CHARACTER_CREATION_DESIGN.md, "The player's own item"). It waits on the character
/// (<see cref="ActorDocument.Proposals"/>), outside the sheet. When the GM approves it, it becomes a homebrew entry of the campaign and one goes into the
/// character's inventory; when they turn it down, it stays with their answer until the player changes it and asks again, or takes it back.
/// </summary>
public class HomebrewProposal
{
    /// <summary>The most a character may hold, waiting and turned down together.</summary>
    public const int MaxPerCharacter = 20;

    public const int MaxName = 120;
    public const int MaxText = 4000;
    public const int MaxAnswer = 300;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public CarriedEntry Entry { get; set; } = new();
    public bool TurnedDown { get; set; }

    /// <summary>Why the GM turned it down, for the player to read. Null while it waits, or when they gave no reason.</summary>
    public string? Answer { get; set; }
}
