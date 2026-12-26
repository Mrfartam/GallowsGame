namespace GallowsGame.Models;

public class GameSession
{
    public Guid Id { get; set; }
    public int UserId { get; set; }
    public Guid WordId { get; set; }

    // Exactly one of RoomId and DailyChallengeId is set for new sessions.
    public Guid? RoomId { get; set; }
    public Guid? DailyChallengeId { get; set; }

    // Letters are stored in invariant uppercase form.
    public string GuessedLetters { get; set; } = string.Empty;
    public string WrongLetters { get; set; } = string.Empty;

    public int MistakesCount { get; set; }
    public int MaxMistakes { get; set; } = 6;
    public string Status { get; set; } = "Play";

    // Optimistic concurrency token. Incremented on every accepted guess.
    public long Version { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public virtual User User { get; set; } = null!;
    public virtual Word Word { get; set; } = null!;
    public virtual Room? Room { get; set; }
    public virtual DailyChallenge? DailyChallenge { get; set; }
}
