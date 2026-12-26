namespace GallowsGame.DTOs;

public record GameSessionDTO(
    Guid SessionId,
    string DisplayWord,
    string GuessedLetters,
    string WrongLetters,
    int MistakesCount,
    int MaxMistakes,
    string Status,
    Guid? DailyChallengeId,
    Guid? RoomId,
    long Version);

public record GuessResultDTO(
    GameSessionDTO Session,
    DailyChallengeStatsDTO? DailyStats);
