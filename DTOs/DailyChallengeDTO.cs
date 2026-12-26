namespace GallowsGame.DTOs;

public record DailyChallengeStatsDTO(
    DateOnly Date,
    int NumberOfParticipants,
    int CompletedCount,
    double WinRate);

public record DailyChallengeSessionDTO(
    GameSessionDTO Session,
    DailyChallengeStatsDTO Stats);
