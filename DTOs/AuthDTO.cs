namespace GallowsGame.DTOs;

public record AuthResponseDTO(
    string Token,
    UserDTO User,
    bool StreakUpdated,
    int PreviousStreak);
