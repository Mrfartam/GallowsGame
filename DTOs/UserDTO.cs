namespace GallowsGame.DTOs;

public record UserDTO(
    int Id,
    string Name,
    string Role,
    bool IsBanned,
    int DayOfStreak,
    DateTime LastEntry);

